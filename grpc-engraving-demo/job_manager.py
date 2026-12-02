"""v1.2 单作业记录；完整快照与 RPC/订阅生命周期分离。"""

import asyncio
import logging

from demo_common import (
    MAX_MESSAGE_BYTES, BusinessError, TERMINAL_STATES, build_initial_result,
    build_mock_leap, clone, mock_leap_items, ok_status, pb,
    read_mock_document, validate_job_id, validate_params,
)

LOGGER = logging.getLogger("laser-demo.jobs")


class Subscription:
    def __init__(self, job):
        self.job = job
        self.latest = clone(job.snapshot)
        self.changed = asyncio.Event()

    def publish(self, snapshot):
        # 累计全量允许合并中间状态，只保留最新一份，避免慢订阅无限积压。
        self.latest = clone(snapshot)
        self.changed.set()


class Job:
    def __init__(self, request):
        self.params = clone(request.params)
        self.snapshot = pb.GetJobReply(
            status=ok_status(), job_id=request.job_id,
            state=pb.JOB_STATE_QUEUED, revision=1,
        )
        self.cancel = asyncio.Event()
        self.subscribers = set()
        self.task = None


class JobManager:
    def __init__(self, data_dir, step_delay=0.4, max_watchers=32):
        self.data_dir = data_dir
        self.step_delay = step_delay
        self.max_watchers = max_watchers
        self.max_snapshot_bytes = MAX_MESSAGE_BYTES - 4096
        self.current = None
        self.watcher_count = 0
        self.lock = asyncio.Lock()
        self.closing = False
        self.tasks = set()

    async def submit(self, request):
        validate_job_id(request.job_id)
        async with self.lock:
            if self.current is not None and request.job_id == self.current.snapshot.job_id:
                return clone(self.current.snapshot)
            if not request.HasField("params"):
                raise BusinessError(pb.ERROR_CODE_MISSING_FIELD, "缺少 params。", "params")
            validate_params(request.params)
            if self.closing or (self.current is not None and self.current.snapshot.state not in TERMINAL_STATES):
                raise BusinessError(pb.ERROR_CODE_SERVER_BUSY, "已有未结束的解析作业。")
            job = Job(request)
            self.current = job
            job.task = asyncio.create_task(self._run(job))
            self.tasks.add(job.task)
            job.task.add_done_callback(self.tasks.discard)
            return clone(job.snapshot)

    def _find(self, job_id):
        validate_job_id(job_id)
        if self.current is None or self.current.snapshot.job_id != job_id:
            raise BusinessError(pb.ERROR_CODE_JOB_NOT_FOUND, "没有该作业，可能已被替换或服务已重启。", "job_id")
        return self.current

    async def get(self, job_id):
        async with self.lock:
            return clone(self._find(job_id).snapshot)

    async def get_current(self):
        async with self.lock:
            if self.current is None:
                raise BusinessError(pb.ERROR_CODE_JOB_NOT_FOUND, "当前没有作业记录。")
            return clone(self.current.snapshot)

    async def subscribe(self, job_id):
        async with self.lock:
            job = self._find(job_id)
            initial = clone(job.snapshot)
            if initial.state in TERMINAL_STATES:
                return initial, None
            if self.watcher_count >= self.max_watchers:
                raise BusinessError(pb.ERROR_CODE_SERVER_BUSY, "订阅数量已达上限。")
            subscription = Subscription(job)
            job.subscribers.add(subscription)
            self.watcher_count += 1
            return initial, subscription

    async def unsubscribe(self, subscription):
        if subscription is None:
            return
        async with self.lock:
            # 新作业可能已替换旧记录，必须从订阅原来所属的作业解绑。
            if subscription in subscription.job.subscribers:
                subscription.job.subscribers.remove(subscription)
                self.watcher_count -= 1

    async def cancel_job(self, job_id):
        async with self.lock:
            job = self._find(job_id)
            if job.snapshot.state in TERMINAL_STATES:
                raise BusinessError(pb.ERROR_CODE_JOB_ALREADY_FINISHED, "作业已经结束。")
            job.cancel.set()
            return clone(job.snapshot)

    async def _update(self, job, state=None, progress=None, initial=None, leap=None, through=None, error=None):
        async with self.lock:
            current = job.snapshot
            if current.state in TERMINAL_STATES:
                return
            updated = clone(current)
            if job.cancel.is_set():
                updated.state = pb.JOB_STATE_CANCELED
            else:
                if state is not None:
                    updated.state = state
                if progress is not None:
                    updated.progress_percent = progress
                if initial is not None:
                    updated.initial_result.CopyFrom(initial)
                if leap is not None:
                    updated.leaps.add().CopyFrom(leap)
                if through is not None:
                    updated.parsed_through_col = through
                if error is not None:
                    updated.job_error.CopyFrom(error)
            if updated == current:
                return
            updated.revision = current.revision + 1
            limit = MAX_MESSAGE_BYTES - 16 if updated.state in TERMINAL_STATES else self.max_snapshot_bytes
            if updated.ByteSize() > limit:
                raise BusinessError(pb.ERROR_CODE_INTERNAL, "累计快照超过 Demo 容量上限；保留此前列表。")
            job.snapshot = updated
            for subscriber in job.subscribers:
                subscriber.publish(updated)

    async def _pause(self, job):
        try:
            await asyncio.wait_for(job.cancel.wait(), timeout=self.step_delay)
        except asyncio.TimeoutError:
            return not job.cancel.is_set()
        return False

    async def _run(self, job):
        try:
            await self._update(job, state=pb.JOB_STATE_RUNNING, progress=0)
            if not await self._pause(job):
                await self._update(job, state=pb.JOB_STATE_CANCELED)
                return
            document = await asyncio.get_running_loop().run_in_executor(
                None, read_mock_document, self.data_dir, job.params.image_name
            )
            initial = build_initial_result(job.params, document)
            await self._update(job, state=pb.JOB_STATE_READY, progress=10, initial=initial)
            if not await self._pause(job):
                await self._update(job, state=pb.JOB_STATE_CANCELED)
                return
            items = mock_leap_items(document) if job.params.leap_enabled else []
            last_end = -1
            for index, item in enumerate(items):
                leap = build_mock_leap(item, last_end, initial.total_columns)
                await self._update(job, leap=leap, through=leap.end_col,
                                   progress=10 + (index + 1) * 70 // len(items))
                last_end = leap.end_col
                if not await self._pause(job):
                    await self._update(job, state=pb.JOB_STATE_CANCELED)
                    return
            if not items:
                await self._update(job, progress=80)
                if not await self._pause(job):
                    await self._update(job, state=pb.JOB_STATE_CANCELED)
                    return
            await self._update(job, state=pb.JOB_STATE_SUCCEEDED, progress=100,
                               through=initial.total_columns - 1)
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
            tasks = list(self.tasks)
            for task in tasks:
                task.cancel()
        if tasks:
            await asyncio.gather(*tasks, return_exceptions=True)
