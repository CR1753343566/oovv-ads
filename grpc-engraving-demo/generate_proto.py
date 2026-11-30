"""从 laser_process.proto 生成 Python 消息与 gRPC stub，不安装依赖。"""

import argparse
from pathlib import Path
import sys

BASE_DIR = Path(__file__).resolve().parent


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--overwrite", action="store_true", help="明确允许覆盖新版协议生成代码")
    args = parser.parse_args()
    outputs = [BASE_DIR / "laser_process_pb2.py", BASE_DIR / "laser_process_pb2_grpc.py"]
    if not args.overwrite and any(path.exists() for path in outputs):
        parser.error("新版生成代码已存在；确认重新生成时使用 --overwrite。")
    try:
        from grpc_tools import protoc
    except ImportError:
        print("缺少 grpcio-tools，请先按 README 安装 requirements.txt。", file=sys.stderr)
        return 1
    result = protoc.main([
        "grpc_tools.protoc", "--proto_path={}".format(BASE_DIR / "proto"),
        "--python_out={}".format(BASE_DIR), "--grpc_python_out={}".format(BASE_DIR),
        str(BASE_DIR / "proto" / "laser_process.proto"),
    ])
    if result:
        print("protoc 退出码：{}".format(result), file=sys.stderr)
        return result
    print("已生成 laser_process_pb2.py 和 laser_process_pb2_grpc.py。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
