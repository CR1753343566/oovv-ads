"""新版 mTLS 客户端：提交、订阅、兜底查询及协作取消。"""

import argparse
import asyncio
import math
from pathlib import Path
import random
import os
import tempfile
import sys
import uuid

from demo_common import (
    BASE_DIR, GRPC_OPTIONS, MAX_MESSAGE_BYTES, BusinessError, TERMINAL_STATES,
    clone, grpc, json_format, load_pem, message_json, pb, rpc, validate_job_id,
)


class ProtocolError(ValueError):
    pass


class StreamInterrupted(Exception):
    pass


def make_request(path=None, mode=None, laser=None, file_reference=None, test_count=None, job_id=None):
    path = Path(path) if path is not None else BASE_DIR / "examples" / "request.json"
    with path.open("rb") as stream:
        raw = stream.read(MAX_MESSAGE_BYTES + 1)
    if len(raw) > MAX_MESSAGE_BYTES:
        raise ValueError("请求 JSON 超过 1 MiB。")
    request = json_format.Parse(raw.decode("utf-8"), pb.SubmitJobRequest())
    request.job_id = job_id or request.job_id or str(uuid.uuid4())
    validate_job_id(request.job_id)
    params = request.params
    if mode is not None:
        for name in ("focus_test", "offset_test", "delay_test", "smear_test"):
            params.ClearField(name)
        params.engrave_mode = pb.ENGRAVE_MODE_PRODUCTION if mode == "production" else pb.ENGRAVE_MODE_DEBUG
        if mode in ("focus", "offset", "delay"):
            test_type = {"focus": pb.FocusTest, "offset": pb.OffsetTest, "delay": pb.DelayTest}[mode]
            test = test_type(start_mm=0, step_mm=0.1, count=5, file_gap_mm=2, arrange=pb.ARRANGE_MODE_HORIZONTAL)
            getattr(params, mode + "_test").CopyFrom(test)
        elif mode in ("smear", "ghosting"):
            params.smear_test.SetInParent()
        if mode in ("offset", "delay"):
            params.laser_select = pb.LASER_SELECT_DUAL
    if laser is not None:
        params.laser_select = {"1": pb.LASER_SELECT_1, "2": pb.LASER_SELECT_2, "both": pb.LASER_SELECT_DUAL}[laser]
    if params.laser_select == pb.LASER_SELECT_DUAL and not params.HasField("offset_mm"):
        params.offset_mm = 0  # 仅为 CLI 双光样例提供明确的演示值，不推导真实工艺 OFFSET。
    if file_reference is not None:
        params.image_name = file_reference
    if test_count is not None:
        selected = params.WhichOneof("debug_test")
        if selected not in ("focus_test", "offset_test", "delay_test"):
            raise ValueError("--test-count 只能用于焦距、OFFSET 或延迟测试。")
        getattr(params, selected).count = test_count
    return request


def require_ok(reply):
    if not reply.HasField("status"):
        raise ProtocolError("响应缺少显式 status，不能将默认值当成成功。")
    if reply.status.code != pb.ERROR_CODE_OK:
        raise BusinessError(reply.status.code, reply.status.message, reply.status.field)


class SnapshotTracker:
    def __init__(self, job_id):
        self.job_id = job_id
        self.previous = None

    def accept(self, snapshot):
        require_ok(snapshot)
        if snapshot.job_id != self.job_id:
            raise ProtocolError("响应 job_id 不匹配。")
        if snapshot.state not in pb.JobState.values() or snapshot.state == pb.JOB_STATE_UNSPECIFIED:
            raise ProtocolError("无效的作业状态。")
        if (snapshot.HasField("progress_percent") and snapshot.progress_percent > 100) or snapshot.revision == 0:
            raise ProtocolError("进度或快照版本无效。")
        if (snapshot.state == pb.JOB_STATE_FAILED) != snapshot.HasField("job_error"):
            raise ProtocolError("job_error 与状态不匹配。")
        if snapshot.HasField("job_error") and snapshot.job_error.code == pb.ERROR_CODE_OK:
            raise ProtocolError("失败作业携带了 OK 错误码。")
        has_initial = snapshot.HasField("initial_result")
        if snapshot.state in (pb.JOB_STATE_READY, pb.JOB_STATE_SUCCEEDED) and not has_initial:
            raise ProtocolError("就绪或成功状态缺少启动参数。")
        if snapshot.state in (pb.JOB_STATE_QUEUED, pb.JOB_STATE_RUNNING) and has_initial:
            raise ProtocolError("启动参数与初始解析状态不一致。")
        if has_initial:
            initial = snapshot.initial_result
            if not initial.total_columns or not math.isfinite(initial.advance_mm) or initial.advance_mm <= 0:
                raise ProtocolError("启动参数的总列数或 Advance 无效。")
            if not math.isfinite(initial.line_speed_mps) or initial.line_speed_mps < 0:
                raise ProtocolError("启动参数线速度无效。")
        if (snapshot.leaps or snapshot.HasField("parsed_through_col")) and not has_initial:
            raise ProtocolError("蛙跳/解析位置缺少对应启动参数。")
        if snapshot.HasField("parsed_through_col") and snapshot.parsed_through_col >= snapshot.initial_result.total_columns:
            raise ProtocolError("已解析列号超出总列数。")
        last_end = -1
        for leap in snapshot.leaps:
            if leap.start_col > leap.end_col or leap.start_col <= last_end or leap.end_col >= snapshot.initial_result.total_columns:
                raise ProtocolError("累计蛙跳未升序、重叠或越界。")
            if snapshot.HasField("parsed_through_col") and leap.end_col > snapshot.parsed_through_col:
                raise ProtocolError("蛙跳超过已确认解析位置。")
            last_end = leap.end_col
        previous = self.previous
        if previous is not None:
            if snapshot.revision < previous.revision:
                raise ProtocolError("快照版本倒退。")
            if snapshot.revision == previous.revision and snapshot != previous:
                raise ProtocolError("同一版本的快照内容发生变化。")
            if previous.state in TERMINAL_STATES and snapshot != previous:
                raise ProtocolError("终态内容发生变化。")
            ranks = {pb.JOB_STATE_QUEUED: 0, pb.JOB_STATE_RUNNING: 1, pb.JOB_STATE_READY: 2}
            if snapshot.state in ranks and previous.state in ranks and ranks[snapshot.state] < ranks[previous.state]:
                raise ProtocolError("作业状态倒退。")
            if previous.HasField("initial_result") and (not has_initial or snapshot.initial_result != previous.initial_result):
                raise ProtocolError("已发布的启动参数发生变化。")
            if len(snapshot.leaps) < len(previous.leaps) or list(snapshot.leaps[:len(previous.leaps)]) != list(previous.leaps):
                raise ProtocolError("累计蛙跳旧前缀被修改或删除。")
            if previous.HasField("parsed_through_col"):
                if not snapshot.HasField("parsed_through_col") or snapshot.parsed_through_col < previous.parsed_through_col:
                    raise ProtocolError("已确认解析位置被撤回或倒退。")
                if any(leap.start_col <= previous.parsed_through_col for leap in snapshot.leaps[len(previous.leaps):]):
                    raise ProtocolError("在已确认解析范围内补插了蛙跳。")
        self.previous = clone(snapshot)
        return snapshot


def open_channel(cert_dir, target, ca_cert=None, without_client_certificate=False):
    cert_dir = Path(cert_dir)
    roots = load_pem(ca_cert if ca_cert is not None else cert_dir / "ca.crt")
    credentials = grpc.ssl_channel_credentials(
        root_certificates=roots,
        private_key=None if without_client_certificate else load_pem(cert_dir / "client.key"),
        certificate_chain=None if without_client_certificate else load_pem(cert_dir / "client.crt"),
    )
    return grpc.aio.secure_channel(target, credentials, options=GRPC_OPTIONS)


def display_snapshot(kind, snapshot):
    progress = "{}%".format(snapshot.progress_percent) if snapshot.HasField("progress_percent") else "未提供"
    through = str(snapshot.parsed_through_col) if snapshot.HasField("parsed_through_col") else "未提供"
    print("[{}] {}  进度={}  revision={}  已解析列={}".format(
        kind, pb.JobState.Name(snapshot.state), progress, snapshot.revision, through
    ), flush=True)
    if snapshot.HasField("initial_result"):
        print("启动参数：{}".format(message_json(snapshot.initial_result)), flush=True)
    print("蛙跳累计全量：{}".format([(item.start_col, item.end_col) for item in snapshot.leaps]), flush=True)


async def watch_once(stub, job_id, tracker, idle_timeout=30, notify=display_snapshot):
    # 没有总 deadline；每次 read 的超时只是“没有任何业务消息”的静默检测。
    call = stub.WatchJob(pb.WatchJobRequest(job_id=job_id))
    first = True
    terminal = None
    try:
        while True:
            event = await asyncio.wait_for(call.read(), timeout=idle_timeout)
            if event is grpc.aio.EOF:
                if terminal is None:
                    raise StreamInterrupted("流正常结束，但没有终态。")
                return terminal
            if terminal is not None:
                raise ProtocolError("终态之后仍收到事件。")
            allowed = (pb.WATCH_JOB_EVENT_TYPE_UPDATE, pb.WATCH_JOB_EVENT_TYPE_HEARTBEAT)
            if first:
                if event.event_type != pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT:
                    raise ProtocolError("订阅第一条消息不是 SNAPSHOT。")
            elif event.event_type not in allowed:
                raise ProtocolError("后续事件类型无效。")
            if not event.HasField("snapshot"):
                raise ProtocolError("事件缺少完整快照。")
            snapshot = tracker.accept(event.snapshot)
            notify(pb.WatchJobEventType.Name(event.event_type), snapshot)
            if snapshot.state in TERMINAL_STATES:
                terminal = clone(snapshot)
            first = False
    finally:
        call.cancel()


async def monitor_job(stub, job_id, unary_timeout=5, idle_timeout=30, reconnect_attempts=5,
                      notify=display_snapshot, report=print):
    tracker = SnapshotTracker(job_id)
    for attempt in range(reconnect_attempts + 1):
        try:
            return await watch_once(stub, job_id, tracker, idle_timeout, notify)
        except (grpc.aio.AioRpcError, asyncio.TimeoutError, StreamInterrupted) as error:
            report("WatchJob 异常/静默超时；当前状态待确认，使用 GetJob 兜底：{}".format(error))
        try:
            snapshot = await stub.GetJob(pb.GetJobRequest(job_id=job_id), timeout=unary_timeout)
            tracker.accept(snapshot)
            notify("GetJob 兜底", snapshot)
            if snapshot.state in TERMINAL_STATES:
                return snapshot
        except grpc.aio.AioRpcError as error:
            report("GetJob 也失败；状态未知，不重新提交：{}".format(error.code().name))
        if attempt == reconnect_attempts:
            raise StreamInterrupted("恢复次数已用尽；保留 job_id，稍后使用 get/watch 查询。")
        delay = min(0.5 * 2 ** min(attempt, 4), 8) * random.uniform(0.8, 1.2)
        await asyncio.sleep(delay)
    raise StreamInterrupted("无法恢复订阅。")


def show_terminal(snapshot):
    if snapshot.state == pb.JOB_STATE_SUCCEEDED:
        print("\n=== Demo 人工模拟结果，不可用于真实 PLC / 激光控制 ===")
        print(message_json(snapshot))
        return 0
    if snapshot.state == pb.JOB_STATE_FAILED:
        print("作业失败：{}".format(message_json(snapshot.job_error)), file=sys.stderr)
        return 2
    if snapshot.state == pb.JOB_STATE_CANCELED:
        print("作业已进入 CANCELED 终态（仅模拟处理）。")
        return 5
    return 0


def save_terminal(snapshot, directory):
    validate_job_id(snapshot.job_id)
    directory = Path(directory)
    directory.mkdir(parents=True, exist_ok=True)
    target = directory / (snapshot.job_id + ".json")
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=str(directory), delete=False) as output:
            temporary = output.name
            output.write(message_json(snapshot) + "\n")
        os.replace(temporary, str(target))
    finally:
        if temporary is not None and os.path.exists(temporary):
            os.unlink(temporary)
    print("终态完整快照已保存：{}；这不是 PLC 接收确认。".format(target), flush=True)


async def preserve_previous_terminal(stub, new_job_id, result_dir, timeout):
    previous = await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=timeout)
    try:
        require_ok(previous)
    except BusinessError as error:
        if error.code == pb.ERROR_CODE_JOB_NOT_FOUND:
            return
        raise
    validate_job_id(previous.job_id)
    SnapshotTracker(previous.job_id).accept(previous)
    if previous.job_id != new_job_id and previous.state in TERMINAL_STATES:
        save_terminal(previous, result_dir)


async def run(args):
    print("协议 1.2；仅限通信 Demo，不连接 PLC、不控制真实设备。速度单位 r/min。")

    def finish(snapshot):
        if snapshot.state in TERMINAL_STATES:
            save_terminal(snapshot, args.result_dir)
        return show_terminal(snapshot)

    async with open_channel(args.cert_dir, args.target, args.ca_cert, args.without_client_certificate) as channel:
        stub = rpc.LaserProcessStub(channel)
        info = await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=args.timeout)
        if info.api_version != "1.2":
            raise ProtocolError("服务端接口版本为 {!r}，客户端要求 '1.2'。".format(info.api_version))
        if args.action == "info":
            print(message_json(info))
            return 0
        if args.action == "current":
            snapshot = await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=args.timeout)
            require_ok(snapshot)
            validate_job_id(snapshot.job_id)
            SnapshotTracker(snapshot.job_id).accept(snapshot)
            print(message_json(snapshot))
            print("仅找回当前记录；继续下发前须核对本地记录及 PLC 接收位置。")
            return finish(snapshot)
        if args.action == "submit":
            request = make_request(args.request, args.mode, args.laser, args.file_reference, args.test_count, args.job_id)
            job_id = request.job_id
            await preserve_previous_terminal(stub, job_id, args.result_dir, args.timeout)
            print("job_id={}；保留该 ID 可在其他终端查询/订阅/取消。".format(job_id), flush=True)
            try:
                reply = await stub.SubmitJob(request, timeout=args.timeout)
                require_ok(reply)
                if reply.job_id != job_id or reply.state not in pb.JobState.values() or reply.state == 0:
                    raise ProtocolError("SubmitJob 返回了无效 ID 或状态。")
            except grpc.aio.AioRpcError:
                print("提交响应未确认；只按原 ID 查询，不自动重交。", flush=True)
                snapshot = await stub.GetJob(pb.GetJobRequest(job_id=job_id), timeout=args.timeout)
                SnapshotTracker(job_id).accept(snapshot)
                if snapshot.state in TERMINAL_STATES:
                    return finish(snapshot)
            print("已确认作业存在，开始 WatchJob。", flush=True)
        else:
            job_id = args.job_id
            validate_job_id(job_id)
        if args.action == "get":
            snapshot = await stub.GetJob(pb.GetJobRequest(job_id=job_id), timeout=args.timeout)
            SnapshotTracker(job_id).accept(snapshot)
            print(message_json(snapshot))
            return finish(snapshot)
        if args.action == "cancel":
            reply = await stub.CancelJob(pb.CancelJobRequest(job_id=job_id), timeout=args.timeout)
            require_ok(reply)
            print("取消请求已接受，当前状态：{}；请用 watch/get 确认 CANCELED 终态。".format(pb.JobState.Name(reply.state)))
            return 0
        snapshot = await monitor_job(
            stub, job_id, args.timeout, args.idle_timeout, args.reconnect_attempts
        )
        return finish(snapshot)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--action", choices=("submit", "watch", "get", "current", "cancel", "info"), default="submit")
    parser.add_argument("--result-dir", type=Path, default=BASE_DIR / "client_results", help="终态完整快照保存目录")
    parser.add_argument("--job-id", help="watch/get/cancel 必填；submit 可指定以验证幂等")
    parser.add_argument("--target", default="localhost:50051")
    parser.add_argument("--cert-dir", type=Path, default=BASE_DIR / "certs")
    parser.add_argument("--ca-cert", type=Path)
    parser.add_argument("--without-client-certificate", action="store_true", help="仅用于 TLS 负例")
    parser.add_argument("--request", type=Path, default=BASE_DIR / "examples" / "request.json")
    parser.add_argument("--mode", choices=("production", "focus", "offset", "delay", "smear", "ghosting"))
    parser.add_argument("--laser", choices=("1", "2", "both"))
    parser.add_argument("--file", dest="file_reference")
    parser.add_argument("--test-count", type=int)
    parser.add_argument("--timeout", type=float, default=5, help="普通 RPC 超时，不应用于 WatchJob")
    parser.add_argument("--idle-timeout", type=float, default=30, help="WatchJob 连续无消息的容忍秒数")
    parser.add_argument("--reconnect-attempts", type=int, default=5)
    args = parser.parse_args()
    if args.action in ("watch", "get", "cancel") and not args.job_id:
        parser.error("该操作需要 --job-id。")
    if any(not math.isfinite(v) or v <= 0 for v in (args.timeout, args.idle_timeout)):
        parser.error("timeout 和 idle-timeout 必须为有限正数。")
    if not 0 <= args.reconnect_attempts <= 20:
        parser.error("reconnect-attempts 必须在 0～20。")
    try:
        return asyncio.run(run(args))
    except BusinessError as error:
        print("业务错误：code={} field={} {}".format(error.code, error.field, error), file=sys.stderr)
        return 2
    except (grpc.aio.AioRpcError, StreamInterrupted) as error:
        print("通信失败，当前状态未知，不自动提交：{}".format(error), file=sys.stderr)
        return 3
    except ProtocolError as error:
        print("协议错误，本次结果无效：{}".format(error), file=sys.stderr)
        return 4
    except (OSError, ValueError, json_format.ParseError) as error:
        print("输入/证书配置错误：{}".format(error), file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        print("\n停止客户端订阅，不取消服务端作业。", file=sys.stderr)
        return 130


if __name__ == "__main__":
    sys.exit(main())
