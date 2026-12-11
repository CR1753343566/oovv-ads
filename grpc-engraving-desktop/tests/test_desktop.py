"""只使用临时目录和回环端口，不读取现有私钥，不连接真实设备。"""
import asyncio
from dataclasses import replace
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import tkinter as tk
import unittest
from unittest.mock import patch
import uuid

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from backend import Archive, ConnectionSettings, DesktopBackend, Mailbox, NetworkWorker, ensure_output_path
from demo_bridge import DEMO_DIR, BusinessError, MAX_MESSAGE_BYTES, clone, grpc, message_json, pb, rpc
from request_model import default_request, form_values, from_form, load_curve, parse_request, UNSET
from generate_certs import create_certificates
from server import LaserService, create_server


class RequestTests(unittest.TestCase):
    def test_all_fields_round_trip(self):
        for test in (None, "focus_test", "offset_test", "delay_test", "smear_test"):
            with self.subTest(test=test):
                request = default_request()
                request.params.laser_select = pb.LASER_SELECT_DUAL
                request.params.offset_mm = 0
                request.params.seamless = False
                request.params.leap_enabled = False
                request.params.config.noise_threshold = 0
                request.params.config.noise_enabled = False
                request.params.config.keep_parsed_data = False
                if test:
                    request.params.engrave_mode = pb.ENGRAVE_MODE_DEBUG
                    child = getattr(request.params, test)
                    child.SetInParent()
                    if test != "smear_test":
                        child.start_mm = -1.5
                        child.step_mm = 0.1
                        child.count = 5
                        child.file_gap_mm = 2
                        child.arrange = pb.ARRANGE_MODE_VERTICAL
                result = from_form(request, form_values(request), request.job_id)
                self.assertEqual(request, result)
                self.assertEqual(parse_request(message_json(result)), request)

    def test_optional_absent_and_explicit_zero(self):
        request = default_request()
        request.params.ClearField("leap_enabled")
        request.params.config.ClearField("noise_threshold")
        values = form_values(request)
        self.assertEqual(values["leap_enabled"], UNSET)
        self.assertEqual(values["config.noise_threshold"], "")
        result = from_form(request, values, request.job_id)
        self.assertFalse(result.params.HasField("leap_enabled"))
        self.assertFalse(result.params.config.HasField("noise_threshold"))
        values["leap_enabled"] = "false"
        values["config.noise_threshold"] = "0"
        result = from_form(request, values, request.job_id)
        self.assertTrue(result.params.HasField("leap_enabled"))
        self.assertTrue(result.params.config.HasField("noise_threshold"))

    def test_invalid_values_and_negative_mode(self):
        request = default_request()
        request.params.dpi_x = 0
        with self.assertRaises(BusinessError):
            parse_request(message_json(request))
        self.assertEqual(parse_request(message_json(request), validate=False), request)
        values = form_values(default_request())
        values["dpi_x"] = str(2 ** 32)
        with self.assertRaises(ValueError):
            from_form(request, values, request.job_id)
        request.params.speed_rpm = float("nan")
        with self.assertRaises(BusinessError):
            parse_request(message_json(request))
        with self.assertRaises(Exception):
            parse_request('{"job_id":"not-a-uuid"}', validate=False)

    def test_curve_hash_and_capacity(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "curve.bin"
            path.write_bytes(b"actual test curve bytes\x00\xff")
            original = default_request()
            result = load_curve(original, path)
            self.assertEqual(result.params.curve.content, path.read_bytes())
            self.assertEqual(result.params.curve.sha256, hashlib.sha256(path.read_bytes()).hexdigest())
            self.assertNotEqual(original.params.curve, result.params.curve)
            path.write_bytes(b"x" * MAX_MESSAGE_BYTES)
            with self.assertRaises(ValueError):
                load_curve(original, path)

    def test_do_not_write_into_original_demo(self):
        with self.assertRaises(ValueError):
            ensure_output_path(DEMO_DIR / "client_results" / "test.json")

    def test_archive_pending_and_same_id_parameters(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Archive(ConnectionSettings(result_dir=directory))
            request = default_request()
            archive.prepare(request)
            archive.prepare(request)
            changed = clone(request)
            changed.params.speed_rpm += 1
            with self.assertRaises(ValueError):
                archive.prepare(changed)
            with self.assertRaises(ValueError):
                archive.prepare(default_request())
            archive.resolve(request.job_id)
            archive.prepare(default_request())

    def test_worker_thread_reports_errors_and_shuts_down(self):
        with tempfile.TemporaryDirectory() as directory:
            worker = NetworkWorker()
            try:
                settings = ConnectionSettings(ca_cert=str(Path(directory) / "missing.crt"), result_dir=directory)
                worker.dispatch("info", settings).result(timeout=3)
                events, _ = worker.mailbox.drain()
                self.assertEqual([event["kind"] for event in events], ["error", "operation_done"])
            finally:
                worker.close()
                worker.thread.join(timeout=3)
            self.assertFalse(worker.thread.is_alive())

    def test_mailbox_coalesces_only_snapshots(self):
        mailbox = Mailbox()
        for index in range(1200):
            mailbox.emit("snapshot", target="localhost", job_id="one", json=str(index))
            mailbox.emit("log", message=str(index))
        mailbox.emit("operation_done", action="get")
        events, dropped = mailbox.drain()
        self.assertEqual(dropped, 200)
        self.assertEqual(len([event for event in events if event["kind"] == "snapshot"]), 1)
        self.assertEqual(events[-1]["kind"], "operation_done")
        self.assertEqual(len(events), 1002)


class FaultService(LaserService):
    submit_count = 0
    get_count = 0
    interrupt_watch = False
    lose_submit_reply = False

    async def SubmitJob(self, request, context):
        type(self).submit_count += 1
        result = await super().SubmitJob(request, context)
        if type(self).lose_submit_reply:
            type(self).lose_submit_reply = False
            await context.abort(grpc.StatusCode.UNAVAILABLE, "test lost reply after acceptance")
        return result

    async def GetJob(self, request, context):
        type(self).get_count += 1
        return await super().GetJob(request, context)

    async def WatchJob(self, request, context):
        if type(self).interrupt_watch:
            type(self).interrupt_watch = False
            yield pb.WatchJobEvent(event_type=pb.WATCH_JOB_EVENT_TYPE_SNAPSHOT,
                                   snapshot=await self.manager.get(request.job_id))
            await context.abort(grpc.StatusCode.UNAVAILABLE, "test interrupted stream")
        else:
            async for event in super().WatchJob(request, context):
                yield event


class BackendTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory(prefix="grpc-desktop-tests-")
        cls.addClassCleanup(cls.temp.cleanup)
        cls.root = Path(cls.temp.name)
        cls.certs = cls.root / "certs"
        create_certificates(cls.certs)
        cls.files = cls.root / "files"
        cls.files.mkdir()
        (cls.files / "demo.mock.json").write_bytes((DEMO_DIR / "server_files" / "demo.mock.json").read_bytes())

    async def asyncSetUp(self):
        FaultService.submit_count = FaultService.get_count = 0
        FaultService.interrupt_watch = FaultService.lose_submit_reply = False
        self.server, self.manager, port = create_server(self.certs, self.files, port=0,
            step_delay=0.04, progress_interval=0.02, heartbeat_interval=0.1, service_factory=FaultService)
        await self.server.start()
        self.settings = ConnectionSettings(target="127.0.0.1:{}".format(port),
            ca_cert=str(self.certs / "ca.crt"), client_cert=str(self.certs / "client.crt"),
            client_key=str(self.certs / "client.key"), timeout=1, idle_timeout=1, reconnect_attempts=2,
            result_dir=str(self.root / str(uuid.uuid4())))
        self.events = []
        self.backend = DesktopBackend(lambda kind, **data: self.events.append(dict(data, kind=kind)))

    async def asyncTearDown(self):
        await self.backend.stop_monitor()
        await self.server.stop(0)
        await self.manager.shutdown()

    async def finish(self):
        await asyncio.wait_for(self.backend.monitor_task, timeout=5)
        errors = [event for event in self.events if event["kind"] == "error"]
        self.assertEqual(errors, [])

    async def test_plaintext_all_rpc_without_certificate_files(self):
        server, manager, port = create_server(None, self.files, port=0, tls=False,
            step_delay=0.04, progress_interval=0.02, heartbeat_interval=0.1)
        settings = replace(self.settings, target="127.0.0.1:{}".format(port), tls=False,
                           ca_cert="missing-ca.crt", client_cert="missing-client.crt", client_key="missing.key")
        try:
            await server.start()
            await self.backend.execute("info", settings)
            request = default_request()
            await self.backend.execute("submit", settings, request=request, auto_watch=True)
            await self.finish()
            await self.backend.execute("get", settings, job_id=request.job_id)
            await self.backend.execute("current", settings)
            self.assertEqual((await manager.get_current()).state, pb.JOB_STATE_SUCCEEDED)
            second = default_request()
            await self.backend.execute("submit", settings, request=second)
            await self.backend.execute("cancel", settings, job_id=second.job_id)
            self.assertEqual((await manager.get_current()).state, pb.JOB_STATE_CANCELED)
            self.assertTrue(Archive(settings).pending()["resolved"])
            with self.assertRaises(ValueError):
                replace(settings, without_client_certificate=True).validate()
        finally:
            await self.backend.stop_monitor()
            await server.stop(0)
            await manager.shutdown()

    async def test_info_submit_watch_get_current_and_archive(self):
        await self.backend.execute("info", self.settings)
        request = default_request()
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await self.finish()
        await self.backend.execute("get", self.settings, job_id=request.job_id)
        await self.backend.execute("current", self.settings)
        archive = Archive(self.settings)
        self.assertTrue(archive.pending()["resolved"])
        snapshot = json.loads((archive.root / (request.job_id + ".snapshot.json")).read_text(encoding="utf-8"))["snapshot"]
        self.assertEqual(snapshot["state"], "JOB_STATE_SUCCEEDED")
        self.assertEqual(len(snapshot["leaps"]), 2)
        self.assertEqual(FaultService.submit_count, 1)
        next_request = default_request()
        await self.backend.execute("submit", self.settings, request=next_request, auto_watch=True)
        await self.finish()
        self.assertTrue((archive.root / (request.job_id + ".snapshot.json")).exists())

    async def test_cancel_while_subscribed(self):
        request = default_request()
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await self.backend.execute("cancel", self.settings, job_id=request.job_id)
        await self.finish()
        snapshot = await self.manager.get(request.job_id)
        self.assertEqual(snapshot.state, pb.JOB_STATE_CANCELED)
        self.assertTrue(Archive(self.settings).pending()["resolved"])

    async def test_stop_before_monitor_enters_coroutine(self):
        self.backend.start_monitor(self.settings, str(uuid.uuid4()))
        await self.backend.stop_monitor()
        self.assertTrue(any(event["kind"] == "monitor_done" for event in self.events))
        self.assertEqual(FaultService.submit_count, 0)

    async def test_stop_watch_does_not_cancel_job(self):
        request = default_request()
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await asyncio.sleep(0.02)
        await self.backend.stop_monitor()
        snapshot = await self.manager.get(request.job_id)
        self.assertNotEqual(snapshot.state, pb.JOB_STATE_CANCELED)
        await self.backend.execute("watch", self.settings, job_id=request.job_id)
        await self.finish()
        self.assertEqual((await self.manager.get(request.job_id)).state, pb.JOB_STATE_SUCCEEDED)

    async def test_stream_disconnect_falls_back_without_resubmit(self):
        FaultService.interrupt_watch = True
        request = default_request()
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await self.finish()
        self.assertGreaterEqual(FaultService.get_count, 1)
        self.assertEqual(FaultService.submit_count, 1)
        self.assertTrue(any(event["kind"] == "uncertain" for event in self.events))

    async def test_unknown_submit_reply_uses_original_id(self):
        FaultService.lose_submit_reply = True
        request = default_request()
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await self.finish()
        self.assertEqual(FaultService.submit_count, 1)
        self.assertGreaterEqual(FaultService.get_count, 1)
        self.assertEqual((await self.manager.get_current()).job_id, request.job_id)

    async def test_business_error_and_mtls_negative(self):
        request = default_request()
        request.params.dpi_x = 0
        with self.assertRaises(BusinessError):
            await self.backend.execute("submit", self.settings, request=request, validate=False)
        self.assertTrue(Archive(self.settings).pending()["resolved"])
        with self.assertRaises(grpc.aio.AioRpcError):
            await self.backend.execute("info", replace(self.settings, without_client_certificate=True))

    async def test_failed_parsing_saves_complete_terminal(self):
        request = default_request()
        request.params.image_name = "not-present.mock.json"
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await self.finish()
        archive = Archive(self.settings)
        document = json.loads((archive.root / (request.job_id + ".snapshot.json")).read_text(encoding="utf-8"))
        self.assertEqual(document["snapshot"]["state"], "JOB_STATE_FAILED")
        self.assertIn("job_error", document["snapshot"])
        self.assertTrue(archive.pending()["resolved"])

    async def test_idle_timeout_falls_back(self):
        request = default_request()
        await self.backend.execute("submit", replace(self.settings, idle_timeout=0.005),
                                   request=request, auto_watch=True)
        await self.finish()
        self.assertGreaterEqual(FaultService.get_count, 1)
        self.assertEqual(FaultService.submit_count, 1)

    async def test_old_terminal_save_failure_prevents_replacement(self):
        request = default_request()
        await self.backend.execute("submit", self.settings, request=request, auto_watch=True)
        await self.finish()
        with patch("backend.Archive.save_terminal", side_effect=OSError("test full disk")):
            with self.assertRaises(OSError):
                await self.backend.execute("submit", self.settings, request=default_request())
        self.assertEqual(FaultService.submit_count, 1)
        self.assertEqual((await self.manager.get_current()).job_id, request.job_id)

    async def test_archive_failure_prevents_remote_submit(self):
        with patch("backend.atomic_json", side_effect=OSError("test disk write failure")):
            with self.assertRaises(OSError):
                await self.backend.execute("submit", self.settings, request=default_request())
        self.assertEqual(FaultService.submit_count, 0)


class FakeWorker:
    def __init__(self):
        self.mailbox = Mailbox()
        self.calls = []

    def dispatch(self, *args, **kwargs):
        self.calls.append((args, kwargs))

    def close(self):
        pass


class WindowTests(unittest.TestCase):
    def test_hidden_window_form_json_history_and_event_bridge(self):
        from app import DesktopApp
        with tempfile.TemporaryDirectory() as directory:
            root = tk.Tk()
            root.withdraw()
            worker = FakeWorker()
            app = None
            try:
                app = DesktopApp(root, worker=worker, config_path=Path(directory) / "preferences.json")
                app.connection_vars["result_dir"].set(directory)
                request = app._request()
                self.assertEqual(request, app.base_request)
                app.source.set("json")
                app.job_id.set(str(uuid.uuid4()))
                self.assertEqual(app._request().job_id, app.job_id.get())
                self.assertTrue(app._settings().tls)
                app.connection_vars["tls"].set(False)
                self.assertFalse(app._settings().tls)
                app._save_preferences()
                self.assertTrue((Path(directory) / "preferences.json").exists())
                app.connection_vars["tls"].set(True)
                app._load_preferences()
                self.assertFalse(app._settings().tls)
                snapshot = pb.GetJobReply(status=pb.Status(code=pb.ERROR_CODE_OK),
                    job_id=request.job_id, state=pb.JOB_STATE_RUNNING, revision=1, progress_percent=0)
                worker.mailbox.emit("snapshot", target="localhost:50051", job_id=request.job_id,
                                    event_type="test", json=message_json(snapshot))
                worker.mailbox.emit("operation_done", action="get")
                app._poll()
                self.assertIn("0%", app.result_summary.get())
                worker.mailbox.emit("uncertain", message="test disconnected")
                app._poll()
                self.assertIn("未知", app.result_summary.get())
                app._action("info")
                self.assertEqual(worker.calls[-1][0][0], "info")
                self.assertEqual(str(app.buttons["submit"]["state"]), "disabled")
                root.update_idletasks()
            finally:
                if app:
                    app.closing = True
                root.destroy()


if __name__ == "__main__":
    unittest.main()
