"""TLS 启动开关测试；明文使用回环端口，不需要证书。"""
import argparse
from pathlib import Path
import sys
import unittest
from unittest.mock import AsyncMock, patch

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from demo_common import BASE_DIR, grpc, pb, rpc
from server import create_server, main, parse_tls


class TlsArgumentTests(unittest.TestCase):
    def test_boolean_values(self):
        for value in ("true", "True", "1", "on", "ON"):
            self.assertIs(parse_tls(value), True)
        for value in ("false", "False", "0", "off", "OFF"):
            self.assertIs(parse_tls(value), False)
        for value in ("yes", "no", "invalid", ""):
            with self.assertRaises(argparse.ArgumentTypeError):
                parse_tls(value)

    def test_cli_default_and_explicit_values_reach_serve(self):
        for arguments, expected in (([], True), (["--tls"], True),
                                    (["--tls", "true"], True), (["--tls", "false"], False)):
            with self.subTest(arguments=arguments):
                serve = AsyncMock()
                with patch("sys.argv", ["server.py"] + arguments), patch("server.serve", serve):
                    self.assertEqual(main(), 0)
                self.assertIs(serve.call_args.args[0].tls, expected)

    def test_invalid_cli_value_is_rejected(self):
        with patch("sys.argv", ["server.py", "--tls", "invalid"]), patch("sys.stderr"), patch("server.serve") as serve:
            with self.assertRaises(SystemExit) as caught:
                main()
        self.assertEqual(caught.exception.code, 2)
        serve.assert_not_called()


class PlaintextServerTests(unittest.IsolatedAsyncioTestCase):
    async def test_plaintext_without_certificate_directory(self):
        # None 证明关闭 TLS 后连证书路径都不会访问。
        server, manager, port = create_server(None, BASE_DIR / "server_files", port=0, tls=False)
        try:
            await server.start()
            async with grpc.aio.insecure_channel("127.0.0.1:{}".format(port)) as channel:
                stub = rpc.LaserProcessStub(channel)
                info = await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=2)
                self.assertEqual(info.api_version, "1.2")
                current = await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=2)
                self.assertEqual(current.status.code, pb.ERROR_CODE_JOB_NOT_FOUND)
        finally:
            await server.stop(0)
            await manager.shutdown()


if __name__ == "__main__":
    unittest.main()
