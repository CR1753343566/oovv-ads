"""只读复用相邻 Demo 的协议与客户端逻辑，不复制或修改原实现。"""
from pathlib import Path
import sys
from google.protobuf import json_format

PROJECT_DIR = Path(__file__).resolve().parent
DEMO_DIR = PROJECT_DIR.parent / "grpc-engraving-demo"
# 导入原模块也不向旧目录写 __pycache__。
sys.dont_write_bytecode = True
if not (DEMO_DIR / "client.py").is_file():
    raise RuntimeError("请将本目录与 grpc-engraving-demo 放在同一个父目录下。")
sys.path.insert(0, str(DEMO_DIR))

from demo_common import (  # noqa: E402
    BusinessError, GRPC_OPTIONS, MAX_MESSAGE_BYTES, TERMINAL_STATES,
    clone, grpc, json_format, load_pem, message_json, pb, rpc,
    validate_job_id, validate_params,
)
from client import (  # noqa: E402
    ProtocolError, SnapshotTracker, StreamInterrupted, monitor_job, require_ok,
)
