"""内存作业注册表；与 RPC/订阅生命周期分离，不操作真实设备。"""

import asyncio
from collections import deque
import hashlib
import logging

from demo_common import (
    BusinessError, TERMINAL_STATES, build_mock_result, clone, ok_status,
    pb, read_mock_document, validate_job_id, validate_params,
)


LOGGER = logging.getLogger("laser-demo.jobs")


class Subscription:
    def __init__(self, snapshot):
        self.latest = snapshot
        # 单个作业只会进入 RUNNING 和一个终态，状态通知数量天然有界。
        self.states = deque(maxlen=3)
        self.progress = None
        self.changed = asyncio.Event()

    def publish(self, snapshot, state_changed):
        self.latest = snapshot
        if state_changed:
            self.progress = None
            self.states.append(snapshot)
        else:
            self.progress = snapshot
        self.changed.set()


class Job:
    def __init__(self, request, digest):
        self.params = clone(request.params)
        self.digest = digest
        self.snapshot = pb.GetJobReply(
            status=ok_status(), job_id=request.job_id,
            state=pb.JOB_STATE_QUEUED, revision=1,
        )
        self.cancel = asyncio.Event()
        self.subscribers = set()
        self.task = None


class JobManager:
    def __init__(self, data_dir, step_delay=0.4, max_jobs=128, max_watchers=32):
        self.data_dir = data_dir
        self.step_delay = step_delay
        self.max_jobs = max_jobs
        self.max_watchers = max_watchers
        self.jobs = {}
        self.active_id = None
        self.watcher_count = 0
        self.lock = asyncio.Lock()
        self.closing = False

    async def submit(self, request):
        validate_job_id(request.job_id)
        if not request.HasField("params"):
            raise BusinessError(pb.ERROR_CODE_MISSING_FIELD, "缺少 params。", "params")
        digest = hashlib.sha256(request.params.SerializeToString(deterministic=True)).digest()
        async with self.lock:
            existing = self.jobs.get(request.job_id)
            if existing is not None:
                if existing.digest != digest:
                    raise BusinessError(pb.ERROR_CODE_JOB_ID_CONFLICT, "该 job_id 已用于不同参数。", "job_id")
                return clone(existing.snapshot)
            validate_params(request.params)
            if self.closing or self.active_id is not None or len(self.jobs) >= self.max_jobs:
                raise BusinessError(pb.ERROR_CODE_SERVER_BUSY, "已有作业执行或内存记录已满（上限 {}）。".format(self.max_jobs))
            job = Job(request, digest)
            self.jobs[request.job_id] = job
            self.active_id = request.job_id
            job.task = asyncio.create_task(self._run(job))
            return clone(job.snapshot)

    def _find(self, job_id):
        validate_job_id(job_id)
        job = self.jobs.get(job_id)
        if job is None:
            raise BusinessError(pb.ERROR_CODE_JOB_NOT_FOUND, "内存中没有该作业；服务重启后记录不保留。", "job_id")
        return job

    async def get(self, job_id):
        async with self.lock:
            return clone(self._find(job_id).snapshot)

    async def subscribe(self, job_id):
        async with self.lock:
            job = self._find(job_id)
            initial = clone(job.snapshot)
            if initial.state in TERMINAL_STATES:
                return initial, None
            if self.watcher_count >= self.max_watchers:
                raise BusinessError(pb.ERROR_CODE_SERVER_BUSY, "订阅数量已达上限。")
            subscription = Subscription(initial)
            job.subscribers.add(subscription)
            self.watcher_count += 1
            return initial, subscription

    async def unsubscribe(self, job_id, subscription):
        if subscription is None:
            return
        async with self.lock:
            job = self.jobs.get(job_id)
            if job is not None and subscription in job.subscribers:
                job.subscribers.remove(subscription)
                self.watcher_count -= 1

    async def cancel_job(self, job_id):
        async with self.lock:
            job = self._find(job_id)
            if job.snapshot.state in TERMINAL_STATES:
                raise BusinessError(pb.ERROR_CODE_JOB_ALREADY_FINISHED, "作业已经结束。")
            job.cancel.set()
            # 这里只接受取消请求；观察到 CANCELED 终态才表示模拟处理停止。
            return clone(job.snapshot)

    async def _update(self, job, state=None, progress=None, result=None, error=None):
        async with self.lock:
            current = job.snapshot
            if current.state in TERMINAL_STATES:
                return
            target_state = state if state is not None else current.state
            if job.cancel.is_set():
                target_state, result, error = pb.JOB_STATE_CANCELED, None, None
            state_changed = target_state != current.state
            new_progress = current.progress_percent if progress is None else progress
            if not state_changed and new_progress == current.progress_percent:
                return
            updated = pb.GetJobReply(
                status=ok_status(), job_id=current.job_id, state=target_state,
                progress_percent=new_progress, revision=current.revision + 1,
            )
            if result is not None:
                updated.result.CopyFrom(result)
            if error is not None:
                updated.job_error.CopyFrom(error)
            job.snapshot = updated
            for subscriber in job.subscribers:
                subscriber.publish(clone(updated), state_changed)
            if target_state in TERMINAL_STATES and self.active_id == current.job_id:
                self.active_id = None

    async def _pause(self, job):
        try:
            await asyncio.wait_for(job.cancel.wait(), timeout=self.step_delay)
        except asyncio.TimeoutError:
            return not job.cancel.is_set()
        return False

    async def _run(self, job):
        try:
            await self._update(job, state=pb.JOB_STATE_RUNNING)
            if not await self._pause(job):
                await self._update(job, state=pb.JOB_STATE_CANCELED)
                return
            loop = asyncio.get_running_loop()
            document = await loop.run_in_executor(
                None, read_mock_document, self.data_dir, job.params.image_name
            )
            for progress in (10, 30, 55, 80, 100):
                if job.cancel.is_set():
                    await self._update(job, state=pb.JOB_STATE_CANCELED)
                    return
                await self._update(job, progress=progress)
                if not await self._pause(job):
                    await self._update(job, state=pb.JOB_STATE_CANCELED)
                    return
            result = build_mock_result(job.params, document)
            await self._update(job, state=pb.JOB_STATE_SUCCEEDED, result=result)
        except BusinessError as error:
            await self._update(job, state=pb.JOB_STATE_FAILED, error=error.status())
        except asyncio.CancelledError:
            await self._update(job, state=pb.JOB_STATE_CANCELED)
            raise
        except Exception:
            LOGGER.exception("模拟处理异常 job_id=%s", job.snapshot.job_id)
            await self._update(job, state=pb.JOB_STATE_FAILED, error=pb.Status(
                code=pb.ERROR_CODE_INTERNAL, message="服务内部异常，请查看服务端日志。"
            ))

    async def shutdown(self):
        async with self.lock:
            self.closing = True
            tasks = [job.task for job in self.jobs.values() if not job.task.done()]
            for task in tasks:
                task.cancel()
        if tasks:
            await asyncio.gather(*tasks, return_exceptions=True)
