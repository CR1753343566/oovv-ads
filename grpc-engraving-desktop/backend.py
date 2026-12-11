"""桌面客户端通信与本地记录；Tk 主线程只通过消息队列接收结果。"""
import asyncio
from collections import deque
from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import json
import math
import os
from pathlib import Path
import tempfile
import threading

from demo_bridge import (
    DEMO_DIR, PROJECT_DIR, BusinessError, GRPC_OPTIONS, MAX_MESSAGE_BYTES,
    ProtocolError, SnapshotTracker, TERMINAL_STATES, clone, grpc, load_pem,
    message_json, monitor_job, pb, require_ok, rpc, validate_job_id, validate_params,
)


def ensure_output_path(path):
    path = Path(path).expanduser().resolve()
    if path == DEMO_DIR or DEMO_DIR in path.parents:
        raise ValueError("桌面端不能写入原 grpc-engraving-demo 目录，请选择新目录。")
    return path


def atomic_json(path, value):
    path = ensure_output_path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile("w", encoding="utf-8", dir=str(path.parent), delete=False) as stream:
            temporary = stream.name
            json.dump(value, stream, ensure_ascii=False, indent=2, allow_nan=False)
            stream.write("\n")
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, str(path))
    finally:
        if temporary and os.path.exists(temporary):
            os.unlink(temporary)


@dataclass(frozen=True)
class ConnectionSettings:
    target: str = "localhost:50051"
    ca_cert: str = str(DEMO_DIR / "certs" / "ca.crt")
    client_cert: str = str(DEMO_DIR / "certs" / "client.crt")
    client_key: str = str(DEMO_DIR / "certs" / "client.key")
    timeout: float = 5.0
    idle_timeout: float = 30.0
    reconnect_attempts: int = 5
    without_client_certificate: bool = False
    result_dir: str = str(PROJECT_DIR / "data" / "results")
    tls: bool = True

    def validate(self):
        if not self.target.strip() or self.target != self.target.strip() or "://" in self.target:
            raise ValueError("连接地址使用 host:port（IPv6 使用 [address]:port），不加 http/https 前缀。")
        host, separator, port = self.target.rpartition(":")
        if not separator or not host or not port.isdigit() or not 1 <= int(port) <= 65535:
            raise ValueError("连接地址必须包含有效主机名与 1～65535 的端口。")
        for value in (self.timeout, self.idle_timeout):
            if not math.isfinite(value) or value <= 0:
                raise ValueError("RPC 超时和流静默超时必须为有限正数。")
        if not 0 <= self.reconnect_attempts <= 20:
            raise ValueError("恢复次数必须在 0～20 之间。")
        ensure_output_path(self.result_dir)
        if not self.tls and self.without_client_certificate:
            raise ValueError("不携带客户端证书的负例仅适用于 TLS 模式，请关闭负例开关。")

    def open_channel(self):
        self.validate()
        if not self.tls:
            return grpc.aio.insecure_channel(self.target, options=GRPC_OPTIONS)
        credentials = grpc.ssl_channel_credentials(
            root_certificates=load_pem(self.ca_cert),
            private_key=None if self.without_client_certificate else load_pem(self.client_key),
            certificate_chain=None if self.without_client_certificate else load_pem(self.client_cert),
        )
        # 不使用 ssl_target_name_override，不绕过主机名/SAN 校验。
        return grpc.aio.secure_channel(self.target, credentials, options=GRPC_OPTIONS)


class Archive:
    """按服务端地址隔离记录；提交响应未知时不允许换 ID 创建新任务。"""
    def __init__(self, settings):
        digest = hashlib.sha256(settings.target.encode("utf-8")).hexdigest()[:16]
        self.root = ensure_output_path(Path(settings.result_dir) / digest)
        self.target = settings.target
        self.pending_path = self.root / "pending.json"

    def pending(self):
        if not self.pending_path.exists():
            return None
        with self.pending_path.open("r", encoding="utf-8") as stream:
            value = json.load(stream)
        if value.get("target") != self.target:
            raise ValueError("本地作业记录的服务端地址不匹配。")
        return value

    def prepare(self, request):
        validate_job_id(request.job_id)
        pending = self.pending()
        if pending and not pending["resolved"] and pending["job_id"] != request.job_id:
            raise ValueError("本地还有未确认作业 {}。先使用该 ID 查询/订阅确认终态，不自动重新提交。".format(pending["job_id"]))
        path = self.root / (request.job_id + ".request.json")
        value = {"target": self.target, "job_id": request.job_id,
                 "saved_at": datetime.now(timezone.utc).isoformat(), "request": json.loads(message_json(request))}
        if path.exists():
            with path.open("r", encoding="utf-8") as stream:
                previous = json.load(stream)
            if previous["request"] != value["request"]:
                raise ValueError("这个 ID 已保存过不同参数；服务端会忽略同 ID 的新参数。要做新任务请生成新 UUID。")
        else:
            atomic_json(path, value)
        # 先持久化 ID 与完整请求，再调用 SubmitJob。
        atomic_json(self.pending_path, {"target": self.target, "job_id": request.job_id, "resolved": False})
        return path

    def resolve(self, job_id):
        pending = self.pending()
        if pending and pending["job_id"] == job_id:
            pending["resolved"] = True
            atomic_json(self.pending_path, pending)

    def save_terminal(self, snapshot):
        validate_job_id(snapshot.job_id)
        path = self.root / (snapshot.job_id + ".snapshot.json")
        atomic_json(path, {"target": self.target, "saved_at": datetime.now(timezone.utc).isoformat(),
                           "snapshot": json.loads(message_json(snapshot))})
        self.resolve(snapshot.job_id)
        return path


class Mailbox:
    """控制事件不丢弃，快照只合并同一作业的最新完整值，日志有界。"""
    def __init__(self):
        self.lock = threading.Lock()
        self.events = deque()
        self.logs = deque(maxlen=1000)
        self.snapshots = {}
        self.sequence = 0
        self.dropped_logs = 0

    def emit(self, kind, **data):
        with self.lock:
            self.sequence += 1
            event = dict(data, kind=kind, sequence=self.sequence,
                         time=datetime.now().strftime("%H:%M:%S"))
            if kind == "snapshot":
                self.snapshots[(data["target"], data["job_id"])] = event
            elif kind == "log":
                if len(self.logs) == self.logs.maxlen:
                    self.dropped_logs += 1
                self.logs.append(event)
            else:
                self.events.append(event)

    def drain(self):
        with self.lock:
            events = list(self.events) + list(self.logs) + list(self.snapshots.values())
            dropped = self.dropped_logs
            self.events.clear()
            self.logs.clear()
            self.snapshots.clear()
            self.dropped_logs = 0
        return sorted(events, key=lambda event: event["sequence"]), dropped


def describe_error(error):
    if isinstance(error, BusinessError):
        try:
            name = pb.ErrorCode.Name(error.code)
        except ValueError:
            name = "UNRECOGNIZED"
        return "业务错误 {} / {}：{}（字段：{}）".format(error.code, name, error, error.field or "无")
    if isinstance(error, grpc.aio.AioRpcError):
        return "传输错误 {}：{}".format(error.code().name, error.details())
    return "{}：{}".format(type(error).__name__, error)


class DesktopBackend:
    def __init__(self, emit):
        self.emit = emit
        self.monitor_task = None

    async def server_info(self, stub, settings):
        info = await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=settings.timeout)
        self.emit("server_info", json=message_json(info), target=settings.target)
        if info.api_version != "1.2":
            raise ProtocolError("服务端 API 为 {!r}，需要 1.2。".format(info.api_version))
        return info

    def snapshot(self, settings, kind, snapshot):
        self.emit("snapshot", target=settings.target, job_id=snapshot.job_id,
                  event_type=kind, json=message_json(snapshot))

    def save_terminal(self, archive, snapshot):
        path = archive.save_terminal(snapshot)
        self.emit("log", message="终态已保存：{}；不是 PLC 接收确认。".format(path))
        self.emit("archive_changed")

    async def execute(self, action, settings, job_id="", request=None, auto_watch=False, validate=True):
        settings.validate()
        archive = Archive(settings)
        if action == "watch":
            validate_job_id(job_id)
            self.start_monitor(settings, job_id)
            return
        async with settings.open_channel() as channel:
            stub = rpc.LaserProcessStub(channel)
            info = await self.server_info(stub, settings)
            if action == "info":
                self.emit("log", message="{} 连接成功，API 1.2 已确认。".format("mTLS" if settings.tls else "明文 gRPC（无加密 / 身份验证）"))
                return
            if action == "submit":
                if self.monitor_task and not self.monitor_task.done():
                    raise ValueError("请先停止本机订阅，再提交任务。")
                validate_job_id(request.job_id)
                if validate:
                    if not request.HasField("params"):
                        raise ValueError("缺少 params。")
                    validate_params(request.params)
                if request.ByteSize() > min(MAX_MESSAGE_BYTES, info.max_message_bytes or MAX_MESSAGE_BYTES):
                    raise ValueError("请求超过服务端/客户端单消息容量上限。")
                # 保存上一终态必须成功；否则禁止新提交把唯一远端记录覆盖。
                previous = await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=settings.timeout)
                try:
                    require_ok(previous)
                except BusinessError as error:
                    if error.code != pb.ERROR_CODE_JOB_NOT_FOUND:
                        raise
                else:
                    validate_job_id(previous.job_id)
                    SnapshotTracker(previous.job_id).accept(previous)
                    if previous.state in TERMINAL_STATES:
                        self.save_terminal(archive, previous)
                    elif previous.job_id != request.job_id:
                        raise ValueError("服务端有活动任务 {}，不能用新任务覆盖。".format(previous.job_id))
                saved = archive.prepare(request)
                self.emit("log", message="请求已冻结并保存：{}".format(saved))
                self.emit("archive_changed")
                self.emit("submitted_id", job_id=request.job_id, target=settings.target)
                try:
                    reply = await stub.SubmitJob(request, timeout=settings.timeout)
                    self.emit("reply", action="SubmitJob", json=message_json(reply))
                    require_ok(reply)
                    if reply.job_id != request.job_id or reply.state not in pb.JobState.values() or reply.state == 0:
                        raise ProtocolError("SubmitJob 返回的 ID 或状态无效。")
                except BusinessError:
                    archive.resolve(request.job_id)
                    raise
                except grpc.aio.AioRpcError:
                    self.emit("uncertain", message="提交响应未知；只查询原 ID，不自动重提。")
                    snapshot = await stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=settings.timeout)
                    SnapshotTracker(request.job_id).accept(snapshot)
                    self.snapshot(settings, "GetJob 提交兜底", snapshot)
                    if snapshot.state in TERMINAL_STATES:
                        self.save_terminal(archive, snapshot)
                        return
                if auto_watch:
                    self.start_monitor(settings, request.job_id)
                else:
                    self.emit("log", message="提交已确认；尚未订阅。请点击查询或订阅获取解析结果。")
                return
            if action in ("get", "cancel"):
                validate_job_id(job_id)
            if action == "cancel":
                reply = await stub.CancelJob(pb.CancelJobRequest(job_id=job_id), timeout=settings.timeout)
                self.emit("reply", action="CancelJob", json=message_json(reply))
                require_ok(reply)
                if reply.state not in pb.JobState.values() or reply.state == 0:
                    raise ProtocolError("CancelJob 返回无效状态。")
                self.emit("log", message="取消请求已接受；不代表已经 CANCELED，也不代表设备停机。")
                # 独立查询确认当前状态，持续订阅不受取消请求的短 RPC 影响。
                snapshot = await stub.GetJob(pb.GetJobRequest(job_id=job_id), timeout=settings.timeout)
            elif action == "get":
                snapshot = await stub.GetJob(pb.GetJobRequest(job_id=job_id), timeout=settings.timeout)
            elif action == "current":
                snapshot = await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=settings.timeout)
                require_ok(snapshot)
                job_id = snapshot.job_id
                validate_job_id(job_id)
            else:
                raise ValueError("未知操作：" + action)
            SnapshotTracker(job_id).accept(snapshot)
            self.snapshot(settings, action, snapshot)
            if snapshot.state in TERMINAL_STATES:
                self.save_terminal(archive, snapshot)

    def start_monitor(self, settings, job_id):
        if self.monitor_task and not self.monitor_task.done():
            raise ValueError("已有订阅；请先停止本机订阅。")
        self.monitor_job_id = job_id
        self.monitor_task = asyncio.create_task(self._monitor(settings, job_id))
        self.emit("monitor_started", job_id=job_id, target=settings.target)

    async def _monitor(self, settings, job_id):
        try:
            async with settings.open_channel() as channel:
                stub = rpc.LaserProcessStub(channel)
                await self.server_info(stub, settings)

                def report(message):
                    self.emit("uncertain", message=str(message))

                result = await monitor_job(
                    stub, job_id, unary_timeout=settings.timeout,
                    idle_timeout=settings.idle_timeout, reconnect_attempts=settings.reconnect_attempts,
                    notify=lambda kind, snapshot: self.snapshot(settings, kind, snapshot), report=report)
                self.save_terminal(Archive(settings), result)
        except asyncio.CancelledError:
            self.emit("log", message="已停止本机订阅，没有向服务端发送 CancelJob。")
        except Exception as error:
            self.emit("error", action="watch", message=describe_error(error))
        finally:
            self.emit("monitor_done", job_id=job_id)

    async def stop_monitor(self):
        task = self.monitor_task
        if task and not task.done():
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
            # task 首次运行前被取消时，协程内部 finally 尚未建立。
            if task.cancelled():
                self.emit("log", message="已停止尚未建立的本机订阅，没有取消远端作业。")
                self.emit("monitor_done", job_id=self.monitor_job_id)


class NetworkWorker:
    """一个后台 asyncio 循环，支持 WatchJob 期间独立执行 CancelJob。"""
    def __init__(self):
        self.mailbox = Mailbox()
        self.loop = asyncio.new_event_loop()
        self.backend = DesktopBackend(self.mailbox.emit)
        self.thread = threading.Thread(target=self._run, name="grpc-desktop-network", daemon=True)
        self.thread.start()

    def _run(self):
        asyncio.set_event_loop(self.loop)
        try:
            self.loop.run_forever()
        finally:
            self.loop.close()

    def dispatch(self, action, settings, **kwargs):
        async def operation():
            try:
                await self.backend.execute(action, settings, **kwargs)
            except asyncio.CancelledError:
                self.mailbox.emit("uncertain", message="本机操作已结束；远端状态需要按原 ID 查询确认。")
            except Exception as error:
                self.mailbox.emit("error", action=action, message=describe_error(error))
            finally:
                self.mailbox.emit("operation_done", action=action)
        return asyncio.run_coroutine_threadsafe(operation(), self.loop)

    def stop_monitor(self):
        asyncio.run_coroutine_threadsafe(self.backend.stop_monitor(), self.loop)

    def close(self):
        async def shutdown():
            tasks = [task for task in asyncio.all_tasks() if task is not asyncio.current_task()]
            for task in tasks:
                task.cancel()
            await asyncio.gather(*tasks, return_exceptions=True)
            self.loop.call_soon(self.loop.stop)
        asyncio.run_coroutine_threadsafe(shutdown(), self.loop)
