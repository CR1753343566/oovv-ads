"""手动运行的 Python → Java v1.2 mTLS 联调；要求先完成 Maven package。"""

import argparse
import asyncio
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import socket
import subprocess
import tempfile
from types import SimpleNamespace

from client import make_request, monitor_job, open_channel, run
from demo_common import BASE_DIR, pb, rpc
from generate_certs import create_certificates


async def verify(jar):
    with tempfile.TemporaryDirectory(prefix="laser-java-interop-") as directory:
        root = Path(directory)
        certs = root / "certs"
        create_certificates(certs)
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
        target = "localhost:{}".format(port)
        with (root / "java.log").open("w+b") as log:
            process = subprocess.Popen([
                "java", "-jar", str(jar), "--cert-dir", str(certs),
                "--data-dir", str(BASE_DIR / "server_files"),
                "--port", str(port), "--step-delay", "0.25",
            ], stdout=log, stderr=subprocess.STDOUT)
            try:
                async with open_channel(certs, target) as channel:
                    try:
                        await asyncio.wait_for(channel.channel_ready(), 15)
                    except asyncio.TimeoutError:
                        log.seek(0)
                        raise AssertionError("Java 启动失败：" + log.read().decode("utf-8", errors="replace"))
                    stub = rpc.LaserProcessStub(channel)
                    assert (await stub.GetServerInfo(pb.GetServerInfoRequest(), timeout=3)).api_version == "1.2"
                    assert (await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=3)).status.code == pb.ERROR_CODE_JOB_NOT_FOUND
                    results = root / "results"
                    request = make_request()
                    args = SimpleNamespace(
                        cert_dir=certs, target=target, ca_cert=None, without_client_certificate=False,
                        timeout=3, idle_timeout=3, reconnect_attempts=2, result_dir=results,
                        action="submit", request=BASE_DIR / "examples/request.json", mode=None,
                        laser=None, file_reference=None, test_count=None, job_id=request.job_id,
                    )
                    output = io.StringIO()
                    with redirect_stdout(output):
                        assert await run(args) == 0
                    assert "JOB_STATE_READY" in output.getvalue()
                    final = await stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=3)
                    assert final.state == pb.JOB_STATE_SUCCEEDED and len(final.leaps) == 2
                    saved = json.loads((results / (request.job_id + ".json")).read_text(encoding="utf-8"))
                    assert len(saved["leaps"]) == 2
                    same = await stub.SubmitJob(pb.SubmitJobRequest(job_id=request.job_id), timeout=3)
                    assert same.status.code == pb.ERROR_CODE_OK and same.state == pb.JOB_STATE_SUCCEEDED
                    dual = make_request(mode="offset")
                    assert (await stub.SubmitJob(dual, timeout=3)).status.code == pb.ERROR_CODE_OK
                    assert (await stub.GetCurrentJob(pb.GetCurrentJobRequest(), timeout=3)).job_id == dual.job_id
                    assert (await stub.GetJob(pb.GetJobRequest(job_id=request.job_id), timeout=3)).status.code == pb.ERROR_CODE_JOB_NOT_FOUND
                    call = stub.WatchJob(pb.WatchJobRequest(job_id=dual.job_id))
                    try:
                        while True:
                            event = await asyncio.wait_for(call.read(), 3)
                            if event.snapshot.leaps:
                                before = event.snapshot
                                break
                    finally:
                        call.cancel()
                    # 断订阅不取消作业；新订阅取当前全量，而非请求历史消息。
                    cancelled = await stub.CancelJob(pb.CancelJobRequest(job_id=dual.job_id), timeout=3)
                    assert cancelled.status.code == pb.ERROR_CODE_OK
                    after = await monitor_job(stub, dual.job_id, unary_timeout=3, idle_timeout=3,
                                              notify=lambda *a: None, report=lambda *a: None)
                    assert after.state == pb.JOB_STATE_CANCELED
                    assert after.initial_result.total_columns == 12320
                    assert list(after.leaps[:len(before.leaps)]) == list(before.leaps)
                    assert after.initial_result == before.initial_result
                print("PASS: Python 客户端 → Java 服务端，v1.2 + mTLS")
                print("已验证：CLI 提交/订阅/终态保存、READY、累计蛙跳、同 ID 无参数幂等、当前作业、替换、重订阅与取消保留前缀。")
            finally:
                process.terminate()
                try:
                    process.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=3)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--jar", type=Path, default=BASE_DIR.parent / "grpc-laser-java-server/target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar")
    args = parser.parse_args()
    if not args.jar.is_file():
        parser.error("JAR 不存在，请先执行 Maven package。")
    asyncio.run(verify(args.jar.resolve()))


if __name__ == "__main__":
    main()
