"""新版 RPC、真实 mTLS、订阅定时器、断流恢复和客户端快照校验测试。"""

import asyncio
import json
from pathlib import Path
import tempfile
import unittest
import uuid

from client import ProtocolError, SnapshotTracker, StreamInterrupted, make_request, monitor_job, open_channel, watch_once, save_terminal, run, preserve_previous_terminal
from demo_common import BASE_DIR, BusinessError, TERMINAL_STATES, clone, grpc, ok_status, pb, rpc, build_initial_result, read_mock_document
from generate_certs import create_certificates
from job_manager import JobManager, Job
from server import LaserService, create_server


def silent(*args):
    pass


class FaultService(LaserService):
    get_calls = 0
    submit_calls = 0

    async def SubmitJob(self, request, context):
        type(self).submit_calls += 1
        return await super().SubmitJob(request, context)

    async def GetJob(self, request, context):
        type(self).get_calls += 1
        return await super().GetJob(request, context)

    async def WatchJob(self, request, context):
        if not getattr(self, "broken_once", False):
            self.broken_once = True
            yield pb.WatchJobEvent(
                event_type=pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT,
                snapshot=await self.manager.get(request.job_id),
            )
            await context.abort(grpc.StatusCode.UNAVAILABLE, "intentional test disconnect")
        else:
            async for event in super().WatchJob(request, context):
                yield event


class IntegrationTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory(prefix="laser-grpc-test-")
        cls.addClassCleanup(cls.temp.cleanup)
        cls.root = Path(cls.temp.name)
        cls.certs = cls.root / "certs"
        cls.rogue = cls.root / "rogue"
        cls.wrong_name = cls.root / "wrong-name"
        create_certificates(cls.certs)
        create_certificates(cls.rogue)
        create_certificates(cls.wrong_name, "not-localhost.invalid")
        cls.files = cls.root / "files"
        cls.files.mkdir()
        (cls.files / "demo.mock.json").write_bytes((BASE_DIR / "server_files" / "demo.mock.json").read_bytes())
        (cls.files / "broken.mock.json").write_text("not-json", encoding="utf-8")

    async def asyncSetUp(self):
        self.servers = []
        self.channels = []
        self.server, self.manager, self.target = await self.start_server()
        self.channel = self.channel_for(self.target)
        self.stub = rpc.LaserProcessStub(self.channel)

    async def start_server(self, certs=None, **kwargs):
        options = dict(step_delay=0.025, heartbeat_interval=0.1, progress_interval=0.03)
        options.update(kwargs)
        server, manager, port = create_server(certs or self.certs, self.files, port=0, **options)
        await server.start()
        self.servers.append((server, manager))
        return server, manager, "127.0.0.1:{}".format(port)

    def channel_for(self, target, certs=None, ca_cert=None, without_cert=False):
        channel = open_channel(certs or self.certs, target, ca_cert, without_cert)
        self.channels.append(channel)
        return channel

    async def asyncTearDown(self):
        for channel in self.channels:
            await channel.close()
        for server, manager in self.servers:
            await server.stop(0)
            await manager.shutdown()

    async def submit(self, request=None, stub=None):
        request = request or make_request()
        reply = await (stub or self.stub).SubmitJob(request, timeout=2)
        self.assertEqual(reply.status.code, pb.ERROR_CODE_OK, reply.status.message)
        return request

    async def finish(self, request, stub=None):
        return await asyncio.wait_for(monitor_job(
            stub or self.stub, request.job_id, unary_timeout=1, idle_timeout=1,
            notify=silent, report=silent,
        ), 5)

    async def poll_terminal(self, request):
        async def poll():
            while True:
                reply = await self.stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=1)
                if reply.state in TERMINAL_STATES:
                    return reply
                await asyncio.sleep(0.01)
        return await asyncio.wait_for(poll(), 3)

    async def test_info(self):
        info = await self.stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=2)
        self.assertIn("simulation-only", info.server_version)
        self.assertEqual(info.api_version, "1.2")

    async def test_submit_watch_result(self):
        self.manager.step_delay = 0.25
        request = await self.submit()
        events = [event async for event in self.stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id), timeout=3)]
        self.assertEqual(events[0].event_type, pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT)
        self.assertEqual(events[-1].snapshot.state, pb.JOB_STATE_SUCCEEDED)
        versions = [event.snapshot.revision for event in events]
        self.assertEqual(versions, sorted(versions))
        result = events[-1].snapshot.initial_result
        self.assertAlmostEqual(result.advance_mm, 25.4 / 1200)
        self.assertEqual(result.total_columns, 12000)
        self.assertEqual(len(events[-1].snapshot.leaps), 2)
        ready = [event.snapshot for event in events if event.snapshot.state == pb.JOB_STATE_READY]
        self.assertTrue(ready)
        self.assertTrue(any(len(item.leaps) == 1 for item in ready))
        self.assertTrue(any(len(item.leaps) == 2 for item in ready))
        tracker = SnapshotTracker(request.job_id)
        for event in events:
            tracker.accept(event.snapshot)
        self.assertTrue(all(item.initial_result == result for item in ready))

    async def test_debug_modes_and_dual(self):
        for mode in ("focus", "offset", "delay", "smear"):
            with self.subTest(mode=mode):
                request = await self.submit(make_request(mode=mode))
                result = (await self.finish(request)).initial_result
                self.assertEqual(result.total_columns, 12320 if mode in ("offset", "delay") else 12000)

    async def test_false_and_zero(self):
        request = make_request()
        request.params.leap_enabled = False
        request.params.config.noise_threshold = 0
        await self.submit(request)
        result = await self.finish(request)
        self.assertEqual(len(result.leaps), 0)

    async def test_idempotency_before_busy(self):
        self.manager.step_delay = 0.25
        request = await self.submit()
        duplicate = await self.stub.SubmitJob(request, timeout=1)
        self.assertEqual(duplicate.status.code, pb.ERROR_CODE_OK)
        other = await self.stub.SubmitJob(make_request(), timeout=1)
        self.assertEqual(other.status.code, pb.ERROR_CODE_SERVER_BUSY)
        changed = make_request(job_id=request.job_id, laser="2")
        conflict = await self.stub.SubmitJob(changed, timeout=1)
        self.assertEqual(conflict.status.code, pb.ERROR_CODE_OK)
        empty = await self.stub.SubmitJob(pb.SubmitJobRequest(job_id=request.job_id), timeout=1)
        self.assertEqual(empty.status.code, pb.ERROR_CODE_OK)
        await self.finish(request)
        self.assertEqual((await self.manager.get_current()).job_id, request.job_id)
        duplicate = await self.stub.SubmitJob(request, timeout=1)
        self.assertEqual(duplicate.state, pb.JOB_STATE_SUCCEEDED)

    async def test_missing_and_invalid_inputs(self):
        mutations = [
            (lambda p: p.ClearField("config"), pb.ERROR_CODE_MISSING_FIELD),
            (lambda p: p.ClearField("start"), pb.ERROR_CODE_MISSING_FIELD),
            (lambda p: setattr(p, "laser_select", 999), pb.ERROR_CODE_UNSPECIFIED_ENUM),
            (lambda p: setattr(p, "speed_rpm", float("nan")), pb.ERROR_CODE_INVALID_PARAMETER),
            (lambda p: setattr(p, "image_name", "../private"), pb.ERROR_CODE_PATH_ILLEGAL),
            (lambda p: setattr(p.curve, "sha256", "bad"), pb.ERROR_CODE_CURVE_INVALID),
        ]
        for mutation, code in mutations:
            with self.subTest(code=code):
                request = make_request()
                mutation(request.params)
                reply = await self.stub.SubmitJob(request, timeout=1)
                self.assertEqual(reply.status.code, code)
        self.assertIsNone(self.manager.current)

    async def test_test_count_and_laser_constraints(self):
        for request in (make_request(mode="focus", test_count=2), make_request(mode="offset", laser="1")):
            reply = await self.stub.SubmitJob(request, timeout=1)
            self.assertNotEqual(reply.status.code, pb.ERROR_CODE_OK)

    async def test_async_file_failures(self):
        for name, code in (("missing.mock.json", pb.ERROR_CODE_IMAGE_NOT_FOUND), ("broken.mock.json", pb.ERROR_CODE_IMAGE_READ_FAILED)):
            with self.subTest(name=name):
                request = await self.submit(make_request(file_reference=name))
                reply = await self.finish(request)
                self.assertEqual(reply.state, pb.JOB_STATE_FAILED)
                self.assertEqual(reply.job_error.code, code)

    async def test_watch_finished_job_single_snapshot(self):
        request = await self.submit()
        await self.finish(request)
        events = [event async for event in self.stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id), timeout=2)]
        self.assertEqual(len(events), 1)
        self.assertEqual(events[0].event_type, pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT)
        self.assertEqual(events[0].snapshot.state, pb.JOB_STATE_SUCCEEDED)

    async def test_missing_job_watch_snapshot_then_eof(self):
        events = [event async for event in self.stub.WatchJob(pb.WatchJobRequest(job_id=str(uuid.uuid4())), timeout=2)]
        self.assertEqual(len(events), 1)
        self.assertEqual(events[0].snapshot.status.code, pb.ERROR_CODE_JOB_NOT_FOUND)
        self.assertEqual(events[0].snapshot.revision, 0)

    async def test_cancel_watch_does_not_cancel_job(self):
        request = await self.submit()
        call = self.stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id))
        await call.read()
        call.cancel()
        self.assertEqual((await self.poll_terminal(request)).state, pb.JOB_STATE_SUCCEEDED)

    async def test_cancel_job_terminal_and_already_finished(self):
        request = await self.submit()
        reply = await self.stub.CancelJob(pb.CancelJobRequest(job_id=request.job_id), timeout=1)
        self.assertEqual(reply.status.code, pb.ERROR_CODE_OK)
        self.assertEqual((await self.finish(request)).state, pb.JOB_STATE_CANCELED)
        reply = await self.stub.CancelJob(pb.CancelJobRequest(job_id=request.job_id), timeout=1)
        self.assertEqual(reply.status.code, pb.ERROR_CODE_JOB_ALREADY_FINISHED)

    async def test_multiple_subscribers_and_unary_not_starved(self):
        request = await self.submit()
        calls = [self.stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id)) for _ in range(6)]
        for call in calls:
            await call.read()
        reply = await self.stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=1)
        self.assertEqual(reply.status.code, pb.ERROR_CODE_OK)
        for call in calls:
            call.cancel()
        await self.poll_terminal(request)

    async def test_heartbeat(self):
        _, _, target = await self.start_server(step_delay=0.25)
        stub = rpc.LaserProcessStub(self.channel_for(target))
        request = await self.submit(stub=stub)
        call = stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id))
        try:
            for _ in range(5):
                event = await asyncio.wait_for(call.read(), 1)
                if event.event_type == pb.WATCH_JOB_EVENT_TYPE_HEARTBEAT:
                    self.assertTrue(event.HasField("snapshot"))
                    self.assertEqual(event.snapshot.job_id, request.job_id)
                    break
            else:
                self.fail("没有收到心跳")
        finally:
            call.cancel()

    async def test_disconnect_getjob_and_resubscribe(self):
        FaultService.get_calls = FaultService.submit_calls = 0
        _, manager, target = await self.start_server(service_factory=FaultService)
        stub = rpc.LaserProcessStub(self.channel_for(target))
        request = await self.submit(stub=stub)
        result = await self.finish(request, stub)
        self.assertEqual(result.state, pb.JOB_STATE_SUCCEEDED)
        self.assertGreaterEqual(FaultService.get_calls, 1)
        self.assertEqual(FaultService.submit_calls, 1)
        self.assertEqual((await manager.get_current()).job_id, request.job_id)

    async def test_idle_timeout_uses_getjob(self):
        _, _, target = await self.start_server(step_delay=0.04, heartbeat_interval=0.2)
        stub = rpc.LaserProcessStub(self.channel_for(target))
        request = await self.submit(stub=stub)
        messages = []
        result = await asyncio.wait_for(monitor_job(
            stub, request.job_id, unary_timeout=1, idle_timeout=0.005,
            reconnect_attempts=3, notify=silent, report=messages.append,
        ), 5)
        self.assertEqual(result.state, pb.JOB_STATE_SUCCEEDED)
        self.assertTrue(any("GetJob" in message for message in messages))

    async def test_mtls_rejections(self):
        for certs, ca, without, target in (
            (self.certs, None, True, self.target),
            (self.rogue, self.certs / "ca.crt", False, self.target),
            (self.certs, self.rogue / "ca.crt", False, self.target),
        ):
            with self.subTest(certs=certs, ca=ca, without=without):
                stub = rpc.LaserProcessStub(self.channel_for(target, certs, ca, without))
                with self.assertRaises(grpc.aio.AioRpcError):
                    await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=1)
        _, _, target = await self.start_server(certs=self.wrong_name)
        stub = rpc.LaserProcessStub(self.channel_for(target, self.wrong_name))
        with self.assertRaises(grpc.aio.AioRpcError):
            await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=1)

    async def test_current_and_record_replacement(self):
        empty = await self.stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=1)
        self.assertEqual(empty.status.code, pb.ERROR_CODE_JOB_NOT_FOUND)
        request = await self.submit()
        current = await self.stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=1)
        self.assertEqual(current.job_id, request.job_id)
        await self.finish(request)
        invalid = make_request()
        invalid.params.ClearField("curve")
        reply = await self.stub.SubmitJob(invalid, timeout=1)
        self.assertEqual(reply.status.code, pb.ERROR_CODE_MISSING_FIELD)
        self.assertEqual((await self.manager.get_current()).job_id, request.job_id)
        newer = await self.submit()
        old = await self.stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=1)
        self.assertEqual(old.status.code, pb.ERROR_CODE_JOB_NOT_FOUND)
        self.assertEqual((await self.manager.get_current()).job_id, newer.job_id)

    async def test_optional_defaults_and_dual_offset_presence(self):
        request = make_request()
        request.params.ClearField("leap_enabled")
        request.params.ClearField("seamless")
        for name in ("noise_enabled", "noise_threshold", "keep_parsed_data"):
            request.params.config.ClearField(name)
        await self.submit(request)
        self.assertEqual(len((await self.finish(request)).leaps), 0)
        request = make_request(laser="both")
        request.params.ClearField("offset_mm")
        reply = await self.stub.SubmitJob(request, timeout=1)
        self.assertEqual(reply.status.code, pb.ERROR_CODE_MISSING_FIELD)

    async def test_ready_then_failure_preserves_prefix(self):
        document = json.loads((self.files / "demo.mock.json").read_text(encoding="utf-8"))
        document["leaps"][1]["start_col"] = 100
        name = "bad-prefix-" + str(uuid.uuid4()) + ".json"
        (self.files / name).write_text(json.dumps(document), encoding="utf-8")
        request = await self.submit(make_request(file_reference=name))
        final = await self.finish(request)
        self.assertEqual(final.state, pb.JOB_STATE_FAILED)
        self.assertTrue(final.HasField("initial_result"))
        self.assertEqual(len(final.leaps), 1)
        self.assertEqual(final.leaps[0].end_col, 140)

    async def test_cancel_after_first_leap_preserves_prefix(self):
        self.manager.step_delay = 0.25
        request = await self.submit()
        call = self.stub.WatchJob(pb.WatchJobRequest(job_id=request.job_id))
        try:
            async for event in call:
                if event.snapshot.leaps:
                    before = clone(event.snapshot)
                    await self.stub.CancelJob(pb.CancelJobRequest(job_id=request.job_id), timeout=1)
                    break
        finally:
            call.cancel()
        final = await self.finish(request)
        self.assertEqual(final.state, pb.JOB_STATE_CANCELED)
        self.assertEqual(final.initial_result, before.initial_result)
        self.assertEqual(list(final.leaps[:len(before.leaps)]), list(before.leaps))

    async def test_unicode_filename(self):
        name = "雕刻样例-" + str(uuid.uuid4()) + ".json"
        (self.files / name).write_bytes((self.files / "demo.mock.json").read_bytes())
        request = await self.submit(make_request(file_reference=name))
        self.assertEqual((await self.finish(request)).state, pb.JOB_STATE_SUCCEEDED)

    async def test_previous_terminal_saved_before_new_submission(self):
        with tempfile.TemporaryDirectory() as directory:
            await preserve_previous_terminal(self.stub, str(uuid.uuid4()), directory, 1)
            self.assertEqual(list(Path(directory).iterdir()), [])
            request = await self.submit()
            final = await self.finish(request)
            await preserve_previous_terminal(self.stub, str(uuid.uuid4()), directory, 1)
            saved = json.loads((Path(directory) / (request.job_id + ".json")).read_text(encoding="utf-8"))
            self.assertEqual(len(saved["leaps"]), len(final.leaps))

    async def test_version_mismatch_refuses_client_submit(self):
        class WrongVersion(LaserService):
            submits = 0

            async def GetServerInfo(self, request, context):
                return pb.GetServerInfoReply(api_version="old")

            async def SubmitJob(self, request, context):
                type(self).submits += 1
                return await super().SubmitJob(request, context)

        from argparse import Namespace
        _, _, target = await self.start_server(service_factory=WrongVersion)
        args = Namespace(cert_dir=self.certs, target=target, ca_cert=None,
                         without_client_certificate=False, timeout=1, action="submit")
        with self.assertRaises(ProtocolError):
            await run(args)
        self.assertEqual(WrongVersion.submits, 0)


class SchedulingTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.manager = JobManager(BASE_DIR / "server_files")
        self.request = make_request()
        # 不启动后台解析，手动推进快照以隔离定时器测试。
        self.job = Job(self.request)
        self.manager.current = self.job
        await self.manager._update(self.job, state=pb.JOB_STATE_RUNNING, progress=20)
        self.service = LaserService(self.manager, heartbeat_interval=1, progress_interval=0.08)
        self.stream = self.service.WatchJob(pb.WatchJobRequest(job_id=self.request.job_id), None)
        await self.stream.__anext__()

    async def asyncTearDown(self):
        await self.stream.aclose()
        await self.manager.shutdown()

    async def test_pending_progress_timer_flushes_without_new_callback(self):
        start = asyncio.get_running_loop().time()
        await self.manager._update(self.job, progress=21)
        event = await asyncio.wait_for(self.stream.__anext__(), 0.5)
        self.assertEqual(event.snapshot.progress_percent, 21)
        self.assertGreaterEqual(asyncio.get_running_loop().time() - start, 0.06)

    async def test_latest_progress_coalesced(self):
        await self.manager._update(self.job, progress=21)
        await self.manager._update(self.job, progress=30)
        self.assertEqual(self.manager.watcher_count, 1)
        event = await asyncio.wait_for(self.stream.__anext__(), 0.5)
        self.assertEqual(event.snapshot.progress_percent, 30)

    async def test_terminal_bypasses_throttle(self):
        await self.manager._update(self.job, progress=21)
        await self.manager._update(self.job, state=pb.JOB_STATE_CANCELED)
        event = await asyncio.wait_for(self.stream.__anext__(), 0.05)
        self.assertEqual(event.snapshot.state, pb.JOB_STATE_CANCELED)
        with self.assertRaises(StopAsyncIteration):
            await self.stream.__anext__()
        self.assertEqual(self.manager.watcher_count, 0)

    async def test_get_does_not_increment_revision(self):
        before = await self.manager.get(self.request.job_id)
        after = await self.manager.get(self.request.job_id)
        self.assertEqual(before.revision, after.revision)

    async def test_terminal_record_replaced_and_old_subscription_released(self):
        await self.manager._update(self.job, state=pb.JOB_STATE_CANCELED)
        replacement = make_request()
        await self.manager.submit(replacement)
        event = await asyncio.wait_for(self.stream.__anext__(), 0.05)
        self.assertEqual(event.snapshot.job_id, self.request.job_id)
        self.assertEqual(event.snapshot.state, pb.JOB_STATE_CANCELED)
        with self.assertRaises(StopAsyncIteration):
            await self.stream.__anext__()
        self.assertEqual(self.manager.watcher_count, 0)
        with self.assertRaises(BusinessError):
            await self.manager.get(self.request.job_id)

    async def test_latest_full_snapshot_keeps_prefix_and_terminal(self):
        initial = build_initial_result(self.request.params, read_mock_document(
            BASE_DIR / "server_files", "demo.mock.json"))
        await self.manager._update(self.job, state=pb.JOB_STATE_READY, initial=initial)
        await self.manager._update(self.job, leap=pb.LeapRange(start_col=100, end_col=140), through=140)
        await self.manager._update(self.job, leap=pb.LeapRange(start_col=800, end_col=920), through=920)
        await self.manager._update(self.job, state=pb.JOB_STATE_SUCCEEDED, through=11999)
        event = await asyncio.wait_for(self.stream.__anext__(), 0.05)
        self.assertEqual(event.snapshot.state, pb.JOB_STATE_SUCCEEDED)
        self.assertEqual(len(event.snapshot.leaps), 2)

    async def test_snapshot_capacity_preserves_last_published_prefix(self):
        initial = build_initial_result(self.request.params, read_mock_document(
            BASE_DIR / "server_files", "demo.mock.json"))
        await self.manager._update(self.job, state=pb.JOB_STATE_READY, initial=initial)
        await self.manager._update(self.job, leap=pb.LeapRange(start_col=100, end_col=140), through=140)
        before = await self.manager.get(self.request.job_id)
        self.manager.max_snapshot_bytes = before.ByteSize()
        with self.assertRaises(BusinessError) as caught:
            await self.manager._update(self.job, leap=pb.LeapRange(start_col=800, end_col=920), through=920)
        await self.manager._update(self.job, state=pb.JOB_STATE_FAILED, error=caught.exception.status())
        after = await self.manager.get(self.request.job_id)
        self.assertEqual(after.job_error.code, pb.ERROR_CODE_INTERNAL)
        self.assertEqual(list(after.leaps), list(before.leaps))
        self.assertEqual(after.initial_result, before.initial_result)
        self.assertEqual(after.parsed_through_col, before.parsed_through_col)

    async def test_cancel_wins_success_race(self):
        await self.manager.cancel_job(self.request.job_id)
        await self.manager._update(self.job, state=pb.JOB_STATE_SUCCEEDED, progress=100)
        self.assertEqual((await self.manager.get_current()).state, pb.JOB_STATE_CANCELED)


class SnapshotValidationTests(unittest.TestCase):
    def setUp(self):
        self.job_id = str(uuid.uuid4())
        self.tracker = SnapshotTracker(self.job_id)

    def snapshot(self, **kwargs):
        values = dict(status=ok_status(), job_id=self.job_id, state=pb.JOB_STATE_RUNNING, revision=1)
        values.update(kwargs)
        return pb.GetJobReply(**values)

    def test_duplicate_version_allowed(self):
        snapshot = self.snapshot()
        self.tracker.accept(snapshot)
        self.tracker.accept(snapshot)

    def test_missing_status(self):
        snapshot = self.snapshot()
        snapshot.ClearField("status")
        with self.assertRaises(ProtocolError):
            self.tracker.accept(snapshot)

    def test_wrong_job_and_unknown_state(self):
        for values in ({"job_id": str(uuid.uuid4())}, {"state": 999}, {"revision": 0}, {"progress_percent": 101}):
            with self.subTest(values=values), self.assertRaises(ProtocolError):
                self.tracker.accept(self.snapshot(**values))

    def test_revision_regression(self):
        self.tracker.accept(self.snapshot(revision=3, progress_percent=50))
        with self.assertRaises(ProtocolError):
            self.tracker.accept(self.snapshot(revision=2, progress_percent=50))

    def test_optional_progress_and_watermark_may_be_absent_even_on_success(self):
        snapshot = self.ready(state=pb.JOB_STATE_SUCCEEDED)
        self.tracker.accept(snapshot)

    def ready(self, **kwargs):
        values = dict(state=pb.JOB_STATE_READY, initial_result=pb.InitialResult(
            advance_mm=0.1, total_columns=1000, image_width_px=1000, image_height_px=500,
            line_speed_mps=1), leaps=[pb.LeapRange(start_col=10, end_col=20)])
        values.update(kwargs)
        return self.snapshot(**values)

    def test_prefix_initial_and_watermark_are_immutable(self):
        first = self.ready(parsed_through_col=30)
        self.tracker.accept(first)
        for mutate in (
            lambda s: s.ClearField("leaps"),
            lambda s: setattr(s.leaps[0], "start_col", 11),
            lambda s: setattr(s.initial_result, "total_columns", 1001),
            lambda s: s.ClearField("parsed_through_col"),
            lambda s: setattr(s, "parsed_through_col", 29),
            lambda s: s.leaps.add(start_col=25, end_col=28),
        ):
            bad = clone(first)
            bad.revision = 2
            mutate(bad)
            with self.assertRaises(ProtocolError):
                self.tracker.accept(bad)

    def test_overlapping_out_of_range_or_unready_leaps_rejected(self):
        for value in (
            self.ready(leaps=[pb.LeapRange(start_col=10, end_col=1000)]),
            self.ready(leaps=[pb.LeapRange(start_col=10, end_col=20), pb.LeapRange(start_col=20, end_col=30)]),
            self.ready(parsed_through_col=19),
            self.snapshot(leaps=[pb.LeapRange(start_col=10, end_col=20)]),
        ):
            with self.assertRaises(ProtocolError):
                self.tracker.accept(value)

    def test_terminal_saved_as_full_snapshot(self):
        snapshot = self.ready(state=pb.JOB_STATE_SUCCEEDED)
        with tempfile.TemporaryDirectory() as directory:
            save_terminal(snapshot, directory)
            saved = json.loads((Path(directory) / (self.job_id + ".json")).read_text(encoding="utf-8"))
            self.assertEqual(saved["job_id"], self.job_id)
            self.assertEqual(len(saved["leaps"]), 1)

    def test_same_version_different_content(self):
        self.tracker.accept(self.snapshot())
        with self.assertRaises(ProtocolError):
            self.tracker.accept(self.snapshot(progress_percent=1))

    def test_result_and_error_presence(self):
        for values in ({"state": pb.JOB_STATE_SUCCEEDED}, {"state": pb.JOB_STATE_FAILED}, {"job_error": pb.Status(code=2001)}):
            with self.subTest(values=values), self.assertRaises(ProtocolError):
                self.tracker.accept(self.snapshot(**values))

    def test_hundred_percent_is_not_terminal(self):
        snapshot = self.tracker.accept(self.snapshot(progress_percent=100))
        self.assertNotIn(snapshot.state, TERMINAL_STATES)


class ClientStreamTests(unittest.IsolatedAsyncioTestCase):
    class Call:
        def __init__(self, events):
            self.events = iter(events)
            self.cancelled = False

        async def read(self):
            item = next(self.events, grpc.aio.EOF)
            if isinstance(item, Exception):
                raise item
            return item

        def cancel(self):
            self.cancelled = True

    class Stub:
        def __init__(self, call, fallback=None):
            self.call = call
            self.fallback = fallback
            self.get_calls = 0

        def WatchJob(self, request):
            return self.call

        async def GetJob(self, request, timeout=None):
            self.get_calls += 1
            return self.fallback

    def event(self, terminal=False, event_type=pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT):
        snapshot = pb.GetJobReply(
            status=ok_status(), job_id=self.job_id, revision=1,
            state=pb.JOB_STATE_CANCELED if terminal else pb.JOB_STATE_RUNNING,
        )
        return pb.WatchJobEvent(event_type=event_type, snapshot=snapshot)

    async def asyncSetUp(self):
        self.job_id = str(uuid.uuid4())

    async def consume(self, events):
        call = self.Call(events)
        result = await watch_once(self.Stub(call), self.job_id, SnapshotTracker(self.job_id), notify=silent)
        self.assertTrue(call.cancelled)
        return result

    async def test_terminal_snapshot_and_clean_eof(self):
        self.assertEqual((await self.consume([self.event(terminal=True)])).state, pb.JOB_STATE_CANCELED)

    async def test_missing_terminal(self):
        with self.assertRaises(StreamInterrupted):
            await self.consume([self.event()])

    async def test_first_event_must_be_snapshot(self):
        with self.assertRaises(ProtocolError):
            await self.consume([self.event(event_type=pb.WATCH_JOB_EVENT_TYPE_UPDATE)])

    async def test_event_after_terminal(self):
        with self.assertRaises(ProtocolError):
            await self.consume([self.event(terminal=True), self.event(terminal=True)])

    async def test_event_requires_snapshot(self):
        with self.assertRaises(ProtocolError):
            await self.consume([pb.WatchJobEvent(event_type=pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT)])

    async def test_transport_error_after_terminal_needs_getjob(self):
        event = self.event(terminal=True)
        call = self.Call([event, StreamInterrupted("simulated final transport error")])
        stub = self.Stub(call, event.snapshot)
        result = await monitor_job(stub, self.job_id, notify=silent, report=silent)
        self.assertEqual(result.state, pb.JOB_STATE_CANCELED)
        self.assertEqual(stub.get_calls, 1)
        self.assertTrue(call.cancelled)


if __name__ == "__main__":
    unittest.main(verbosity=2)
