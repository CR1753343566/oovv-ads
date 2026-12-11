"""异步 gRPC 服务端：默认 mTLS，可显式关闭 TLS 用于本机明文调试。"""

import argparse
import asyncio
import logging
import math
from pathlib import Path
import sys

from demo_common import (
    BASE_DIR, MAX_MESSAGE_BYTES, SERVER_OPTIONS, BusinessError, TERMINAL_STATES,
    grpc, load_pem, pb, rpc,
)
from job_manager import JobManager
from rpc_logging import log_stream, log_unary


LOGGER = logging.getLogger("laser-demo.server")


class LaserService(rpc.LaserProcessServicer):
    def __init__(self, manager, heartbeat_interval=10, progress_interval=0.5):
        self.manager = manager
        self.heartbeat_interval = heartbeat_interval
        self.progress_interval = progress_interval

    @log_unary
    async def GetServerInfo(self, request, context):
        return pb.GetServerInfoReply(
            server_version="python-demo/1.2-simulation-only", api_version="1.2",
            max_message_bytes=MAX_MESSAGE_BYTES,
            supported_image_formats=["laser-process-mock-v1 (NOT a real image format)"],
        )

    @log_unary
    async def SubmitJob(self, request, context):
        try:
            snapshot = await self.manager.submit(request)
            return pb.SubmitJobReply(status=snapshot.status, job_id=request.job_id, state=snapshot.state)
        except BusinessError as error:
            return pb.SubmitJobReply(status=error.status(), job_id=request.job_id)

    @log_unary
    async def GetJob(self, request, context):
        try:
            return await self.manager.get(request.job_id)
        except BusinessError as error:
            return pb.GetJobReply(status=error.status(), job_id=request.job_id)

    @log_unary
    async def GetCurrentJob(self, request, context):
        try:
            return await self.manager.get_current()
        except BusinessError as error:
            return pb.GetJobReply(status=error.status())

    @log_unary
    async def CancelJob(self, request, context):
        try:
            snapshot = await self.manager.cancel_job(request.job_id)
            return pb.CancelJobReply(status=snapshot.status, state=snapshot.state)
        except BusinessError as error:
            return pb.CancelJobReply(status=error.status())

    @log_stream
    async def WatchJob(self, request, context):
        subscription = None
        try:
            try:
                initial, subscription = await self.manager.subscribe(request.job_id)
            except BusinessError as error:
                yield pb.WatchJobEvent(
                    event_type=pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT,
                    snapshot=pb.GetJobReply(status=error.status(), job_id=request.job_id),
                )
                return
            loop = asyncio.get_running_loop()
            last_sent = loop.time()
            last_snapshot = initial
            yield pb.WatchJobEvent(event_type=pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT, snapshot=initial)
            if initial.state in TERMINAL_STATES:
                return
            while True:
                subscription.changed.clear()
                now = loop.time()
                latest = subscription.latest
                changed = latest.revision > last_snapshot.revision
                urgent = (latest.state != last_snapshot.state
                          or latest.initial_result != last_snapshot.initial_result
                          or len(latest.leaps) != len(last_snapshot.leaps))
                event_type = pb.WATCH_JOB_EVENT_TYPE_UPDATE
                snapshot = None
                if changed and (urgent or now - last_sent >= self.progress_interval):
                    snapshot = latest
                elif now - last_sent >= self.heartbeat_interval:
                    snapshot = latest
                    event_type = pb.WATCH_JOB_EVENT_TYPE_HEARTBEAT
                if snapshot is not None:
                    last_sent = now
                    last_snapshot = snapshot
                    yield pb.WatchJobEvent(event_type=event_type, snapshot=snapshot)
                    if snapshot.state in TERMINAL_STATES:
                        return
                    continue
                wake_at = last_sent + self.heartbeat_interval
                if changed:
                    wake_at = min(wake_at, last_sent + self.progress_interval)
                try:
                    await asyncio.wait_for(subscription.changed.wait(), max(0.001, wake_at - loop.time()))
                except asyncio.TimeoutError:
                    pass
        finally:
            await self.manager.unsubscribe(subscription)


def create_server(cert_dir, data_dir, host="127.0.0.1", port=50051, step_delay=0.4,
                  heartbeat_interval=10, progress_interval=0.5, max_watchers=32,
                  service_factory=LaserService, tls=True):
    for value in (step_delay, heartbeat_interval, progress_interval):
        if not math.isfinite(value) or value <= 0:
            raise ValueError("模拟间隔、心跳及进度窗口必须为有限正数。")
    if heartbeat_interval < progress_interval:
        raise ValueError("心跳间隔不能小于进度窗口。")
    credentials = None
    if tls:
        cert_dir = Path(cert_dir)
        credentials = grpc.ssl_server_credentials(
            [(load_pem(cert_dir / "server.key"), load_pem(cert_dir / "server.crt"))],
            root_certificates=load_pem(cert_dir / "ca.crt"), require_client_auth=True,
        )
    manager = JobManager(data_dir, step_delay, max_watchers)
    server = grpc.aio.server(options=SERVER_OPTIONS)
    rpc.add_LaserProcessServicer_to_server(service_factory(manager, heartbeat_interval, progress_interval), server)
    address = "[{}]:{}".format(host, port) if ":" in host else "{}:{}".format(host, port)
    bound_port = server.add_secure_port(address, credentials) if tls else server.add_insecure_port(address)
    if not bound_port:
        raise ValueError("无法绑定监听地址：" + address)
    return server, manager, bound_port


async def serve(args):
    server, manager, port = create_server(
        args.cert_dir, args.data_dir, args.host, args.port, args.step_delay, tls=args.tls
    )
    try:
        await server.start()
        LOGGER.info("%s %s:%s；协议 1.2；累计全量推送；仅保留当前一条作业记录。",
                    "mTLS" if args.tls else "明文 gRPC", args.host, port)
        if not args.tls:
            LOGGER.warning("TLS 已关闭：通信不加密、不验证客户端身份，仅用于本机调试；cert-dir 被忽略。")
        LOGGER.info("仅模拟：不连接 PLC、不控制激光。Ctrl+C 停止服务。")
        await server.wait_for_termination()
    finally:
        await server.stop(grace=1)
        await manager.shutdown()


def parse_tls(value):
    normalized = value.lower()
    if normalized in ("true", "1", "on"):
        return True
    if normalized in ("false", "0", "off"):
        return False
    raise argparse.ArgumentTypeError("tls 必须为 true/false、1/0 或 on/off。")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", choices=("127.0.0.1", "::1"), default="127.0.0.1")
    parser.add_argument("--port", type=int, default=50051)
    parser.add_argument("--tls", type=parse_tls, nargs="?", const=True, default=True,
                        metavar="true|false", help="是否启用 mTLS，默认 true；false 为明文 gRPC，仅供本机调试")
    parser.add_argument("--cert-dir", type=Path, default=BASE_DIR / "certs",
                        help="mTLS 证书目录；--tls false 时不读取")
    parser.add_argument("--data-dir", type=Path, default=BASE_DIR / "server_files")
    parser.add_argument("--step-delay", type=float, default=12, help="每阶段模拟等待秒数；设为 12 可观察 10 秒心跳")
    args = parser.parse_args()
    if not 1 <= args.port <= 65535 or not math.isfinite(args.step_delay) or not 0 < args.step_delay <= 60:
        parser.error("port 必须在 1～65535，step-delay 必须在 (0, 60] 秒。")
    if not args.data_dir.is_dir():
        parser.error("固定文件目录不存在。")
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
    try:
        asyncio.run(serve(args))
    except KeyboardInterrupt:
        return 0
    except (OSError, ValueError, RuntimeError) as error:
        LOGGER.error("服务失败：%s", error)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
