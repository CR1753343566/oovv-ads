"""从 proto/laser_process_v1.2.proto 生成 Python 消息与 gRPC stub。"""

import argparse
from pathlib import Path
import sys
import tempfile

BASE_DIR = Path(__file__).resolve().parent


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--overwrite", action="store_true", help="允许覆盖现有生成代码")
    parser.add_argument("--sync-java", action="store_true", help="同时同步 Java 工程的协议副本")
    args = parser.parse_args()
    outputs = [BASE_DIR / "laser_process_pb2.py", BASE_DIR / "laser_process_pb2_grpc.py"]
    if not args.overwrite and any(path.exists() for path in outputs):
        parser.error("生成代码已存在；重新生成时使用 --overwrite。")
    try:
        from grpc_tools import protoc
    except ImportError:
        print("缺少 grpcio-tools，请先按 README 安装 requirements.txt。", file=sys.stderr)
        return 1
    # 固定生成模块名，避免版本文件名中的点号进入 Python import。
    with tempfile.TemporaryDirectory(prefix="laser-proto-") as temporary:
        source = Path(temporary) / "laser_process.proto"
        source.write_bytes((BASE_DIR / "proto" / "laser_process_v1.2.proto").read_bytes())
        result = protoc.main([
            "grpc_tools.protoc", "--proto_path={}".format(temporary),
            "--python_out={}".format(BASE_DIR), "--grpc_python_out={}".format(BASE_DIR),
            str(source),
        ])
    if result:
        print("protoc 退出码：{}".format(result), file=sys.stderr)
        return result
    if args.sync_java:
        target = BASE_DIR.parent / "grpc-laser-java-server/src/main/proto/laser_process.proto"
        text = (BASE_DIR / "proto/laser_process_v1.2.proto").read_text(encoding="utf-8")
        options = ('option csharp_namespace = "Laser.V1";\n'
                   'option java_package = "com.example.laser.v1";\n'
                   'option java_multiple_files = true;\n'
                   'option java_outer_classname = "LaserProcessProto";')
        target.write_text(text.replace('option csharp_namespace = "Laser.V1";', options), encoding="utf-8")
        print("已同步 Java 协议副本（仅增加 Java 生成选项）。")
    print("已按 v1.2 生成 laser_process_pb2.py 和 laser_process_pb2_grpc.py。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
