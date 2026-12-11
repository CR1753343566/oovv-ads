"""RPC 访问日志只记录摘要，不记录请求正文、曲线内容或认证材料。"""
import asyncio
from functools import wraps
import itertools
import logging
import time

from demo_common import pb, TERMINAL_STATES


LOGGER = logging.getLogger("laser-demo.server")
_CALL_IDS = itertools.count(1)


def _enum_name(enum_type, value):
    try:
        return enum_type.Name(value)
    except ValueError:
        return "UNKNOWN({})".format(value)


def _summary(reply):
    if isinstance(reply, pb.GetServerInfoReply):
        return "api_version={!r} server_version={!r} max_message_bytes={}".format(
            reply.api_version[:128], reply.server_version[:128], reply.max_message_bytes)
    fields = ["status={}({})".format(reply.status.code, _enum_name(pb.ErrorCode, reply.status.code))]
    if reply.status.code != pb.ERROR_CODE_OK:
        fields.append("error_field={!r} message={!r}".format(reply.status.field[:128], reply.status.message[:512]))
    if hasattr(reply, "job_id"):
        fields.append("reply_job_id={!r}".format(reply.job_id[:128]))
    fields.append("state=" + _enum_name(pb.JobState, reply.state))
    if isinstance(reply, pb.GetJobReply):
        fields.extend(("revision={}".format(reply.revision),
                       "progress={}".format(reply.progress_percent if reply.HasField("progress_percent") else "未提供"),
                       "initial_result={}".format(reply.HasField("initial_result")),
                       "leaps_count={}".format(len(reply.leaps)),
                       "parsed_through_col={}".format(reply.parsed_through_col if reply.HasField("parsed_through_col") else "未提供")))
        if reply.HasField("job_error"):
            fields.append("job_error={}({}) job_message={!r}".format(
                reply.job_error.code, _enum_name(pb.ErrorCode, reply.job_error.code), reply.job_error.message[:512]))
    return " ".join(fields)


def _reply_level(reply):
    failed = hasattr(reply, "status") and reply.status.code != pb.ERROR_CODE_OK
    failed_job = isinstance(reply, pb.GetJobReply) and reply.HasField("job_error")
    return logging.WARNING if failed or failed_job else logging.INFO


class _RpcLog:
    def __init__(self, method, request, context):
        self.call_id = next(_CALL_IDS)
        self.method = method
        self.peer = context.peer() if context is not None else "unknown"
        self.job_id = getattr(request, "job_id", "")[:128]
        self.started = time.perf_counter()
        self.write(logging.INFO, "request", "request_bytes={}".format(request.ByteSize()))

    def write(self, level, phase, detail="", exc_info=False):
        LOGGER.log(level, "rpc_id=%s method=%s phase=%s peer=%r job_id=%r elapsed_ms=%.2f %s",
                   self.call_id, self.method, phase, self.peer, self.job_id,
                   (time.perf_counter() - self.started) * 1000, detail, exc_info=exc_info)


def log_unary(method):
    @wraps(method)
    async def wrapped(self, request, context):
        log = _RpcLog(method.__name__, request, context)
        try:
            reply = await method(self, request, context)
        except asyncio.CancelledError:
            log.write(logging.INFO, "end", "reason=cancelled_or_deadline")
            raise
        except Exception:
            log.write(logging.ERROR, "end", "reason=server_error", exc_info=True)
            raise
        log.write(_reply_level(reply), "response", _summary(reply))
        return reply
    return wrapped


def log_stream(method):
    @wraps(method)
    async def wrapped(self, request, context):
        log = _RpcLog(method.__name__, request, context)
        stream = method(self, request, context)
        reason = "closed_without_terminal"
        sent = 0
        try:
            async for event in stream:
                snapshot = event.snapshot
                sent += 1
                log.write(_reply_level(snapshot), "push", "event={} {}".format(
                    _enum_name(pb.WatchJobEventType, event.event_type), _summary(snapshot)))
                if snapshot.status.code != pb.ERROR_CODE_OK:
                    reason = "business_error"
                elif snapshot.state in TERMINAL_STATES:
                    reason = "terminal"
                yield event
        except (asyncio.CancelledError, GeneratorExit):
            reason = "cancelled_or_closed"
            raise
        except Exception:
            reason = "server_error"
            log.write(logging.ERROR, "error", "reason=server_error", exc_info=True)
            raise
        finally:
            try:
                await stream.aclose()
            finally:
                log.write(logging.INFO, "end", "reason={} events={}".format(reason, sent))
    return wrapped
