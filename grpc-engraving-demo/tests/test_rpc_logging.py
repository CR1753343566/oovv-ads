"""RPC 日志覆盖方法、业务错误、流生命周期；不连接真实设备。"""
import asyncio
import hashlib
import logging
from pathlib import Path
import sys
import unittest
from unittest.mock import AsyncMock
import uuid

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from client import make_request
from demo_common import BASE_DIR, grpc, pb, rpc
from job_manager import JobManager
from server import LaserService, create_server


LOGGER_NAME = "laser-demo.server"


class RpcLoggingTests(unittest.IsolatedAsyncioTestCase):
    async def test_real_rpc_calls_and_complete_stream_are_logged_without_request_body(self):
        server, manager, port = create_server(None, BASE_DIR / "server_files", port=0,
            tls=False, step_delay=0.01, heartbeat_interval=0.05, progress_interval=0.01)
        release = asyncio.Event()

        async def pause_until_subscribed(job):
            await release.wait()
            return not job.cancel.is_set()

        manager._pause = pause_until_subscribed
        try:
            await server.start()
            async with grpc.aio.insecure_channel("127.0.0.1:{}".format(port)) as channel:
                stub = rpc.LaserProcessStub(channel)
                request = make_request()
                secret = b"curve-content-must-not-appear-in-logs"
                request.params.curve.content = secret
                request.params.curve.sha256 = hashlib.sha256(secret).hexdigest()
                with self.assertLogs(LOGGER_NAME, level="INFO") as captured:
                    await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=2)
                    await stub.SubmitJob(request, timeout=2)
                    await stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=2)
                    await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=2)
                    stream = stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id), timeout=3).__aiter__()
                    events = [await stream.__anext__()]
                    release.set()
                    events.extend([event async for event in stream])
                    reply = await stub.CancelJob(pb.CancelJobRequest(job_id=request.job_id), timeout=2)
                self.assertEqual(events[-1].snapshot.state, pb.JOB_STATE_SUCCEEDED)
                self.assertEqual(reply.status.code, pb.ERROR_CODE_JOB_ALREADY_FINISHED)
                lines = [record.getMessage() for record in captured.records]
                for method in ("GetServerInfo", "SubmitJob", "GetJob", "GetCurrentJob", "WatchJob", "CancelJob"):
                    self.assertTrue(any("method={} phase=request".format(method) in line for line in lines), method)
                    phase = "end" if method == "WatchJob" else "response"
                    self.assertTrue(any("method={} phase={}".format(method, phase) in line for line in lines), method)
                text = "\n".join(lines)
                self.assertIn("event=WATCH_JOB_EVENT_TYPE_SNAPSHOT", text)
                self.assertIn("event=WATCH_JOB_EVENT_TYPE_UPDATE", text)
                self.assertIn("state=JOB_STATE_SUCCEEDED", text)
                self.assertIn("leaps_count=2", text)
                self.assertIn("reason=terminal", text)
                self.assertIn("peer='ipv4:", text)
                self.assertIn("elapsed_ms=", text)
                self.assertNotIn(secret.decode(), text)
                self.assertNotIn(request.params.curve.sha256, text)
                self.assertTrue(any(record.levelno == logging.WARNING and "3004" in record.getMessage()
                                    for record in captured.records))
                watch_lines = [line for line in lines if "method=WatchJob " in line]
                self.assertEqual(len({line.split("method=")[0] for line in watch_lines}), 1)
        finally:
            await server.stop(0)
            await manager.shutdown()

    async def test_business_error_summary_and_escaped_client_input(self):
        manager = JobManager(BASE_DIR / "server_files")
        service = LaserService(manager)
        try:
            with self.assertLogs(LOGGER_NAME, level="INFO") as captured:
                reply = await service.GetJob(pb.GetJobRequest(job_id="bad\nforged-log"), None)
                events = [event async for event in service.WatchJob(pb.WatchJobRequest(job_id=str(uuid.uuid4())), None)]
            self.assertNotEqual(reply.status.code, pb.ERROR_CODE_OK)
            self.assertEqual(events[0].snapshot.status.code, pb.ERROR_CODE_JOB_NOT_FOUND)
            text = "\n".join(record.getMessage() for record in captured.records)
            self.assertIn("bad\\nforged-log", text)
            self.assertNotIn("bad\nforged-log", text)
            self.assertIn("error_field=", text)
            self.assertIn("message=", text)
            self.assertIn("reason=business_error", text)
        finally:
            await manager.shutdown()

    async def test_heartbeat_and_stream_close_release_subscription(self):
        manager = JobManager(BASE_DIR / "server_files", step_delay=0.5)
        service = LaserService(manager, heartbeat_interval=0.02, progress_interval=0.01)
        stream = None
        try:
            request = make_request()
            await manager.submit(request)
            with self.assertLogs(LOGGER_NAME, level="INFO") as captured:
                stream = service.WatchJob(pb.WatchJobRequest(job_id=request.job_id), None)
                await stream.__anext__()
                for _ in range(5):
                    event = await asyncio.wait_for(stream.__anext__(), timeout=1)
                    if event.event_type == pb.WATCH_JOB_EVENT_TYPE_HEARTBEAT:
                        break
                else:
                    self.fail("没有收到心跳")
                self.assertEqual(manager.watcher_count, 1)
                await stream.aclose()
                self.assertEqual(manager.watcher_count, 0)
            text = "\n".join(record.getMessage() for record in captured.records)
            self.assertIn("event=WATCH_JOB_EVENT_TYPE_HEARTBEAT", text)
            self.assertIn("reason=cancelled_or_closed", text)
        finally:
            if stream:
                await stream.aclose()
            await manager.shutdown()

    async def test_unary_unexpected_error_is_logged_and_propagated(self):
        manager = AsyncMock()
        manager.get.side_effect = RuntimeError("synthetic failure")
        with self.assertLogs(LOGGER_NAME, level="INFO") as captured:
            with self.assertRaisesRegex(RuntimeError, "synthetic failure"):
                await LaserService(manager).GetJob(pb.GetJobRequest(job_id=str(uuid.uuid4())), None)
        self.assertTrue(any(record.exc_info and record.levelno == logging.ERROR for record in captured.records))
        self.assertIn("reason=server_error", captured.output[-1])

    async def test_unary_cancellation_is_not_swallowed(self):
        manager = AsyncMock()
        manager.get.side_effect = asyncio.CancelledError()
        with self.assertLogs(LOGGER_NAME, level="INFO") as captured:
            with self.assertRaises(asyncio.CancelledError):
                await LaserService(manager).GetJob(pb.GetJobRequest(job_id=str(uuid.uuid4())), None)
        self.assertIn("reason=cancelled_or_deadline", captured.output[-1])

    async def test_stream_unexpected_error_is_logged_and_propagated(self):
        manager = AsyncMock()
        manager.subscribe.side_effect = RuntimeError("synthetic stream failure")
        with self.assertLogs(LOGGER_NAME, level="INFO") as captured:
            with self.assertRaisesRegex(RuntimeError, "synthetic stream failure"):
                async for _ in LaserService(manager).WatchJob(pb.WatchJobRequest(job_id=str(uuid.uuid4())), None):
                    pass
        self.assertTrue(any(record.exc_info and record.levelno == logging.ERROR for record in captured.records))
        self.assertIn("reason=server_error", captured.output[-1])
        manager.unsubscribe.assert_awaited_once_with(None)


if __name__ == "__main__":
    unittest.main()
