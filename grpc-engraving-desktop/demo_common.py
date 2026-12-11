"""新版协议加载、参数校验、模拟文件处理及传输配置。"""

import hashlib
import json
import math
from pathlib import Path
import uuid

try:
    import grpc
    import grpc.aio
    from google.protobuf import json_format
    from google.protobuf.descriptor import FieldDescriptor
    import laser_process_pb2 as pb
    import laser_process_pb2_grpc as rpc
except ImportError as error:
    raise SystemExit(
        "缺少依赖或新版生成代码。请按 README 安装依赖并运行 generate_proto.py：{}".format(error)
    )


BASE_DIR = Path(__file__).resolve().parent
MAX_MESSAGE_BYTES = 1024 * 1024
GRPC_OPTIONS = (
    ("grpc.max_receive_message_length", MAX_MESSAGE_BYTES),
    ("grpc.max_send_message_length", MAX_MESSAGE_BYTES),
    ("grpc.enable_retries", 0),
    ("grpc.keepalive_time_ms", 60_000),
    ("grpc.keepalive_timeout_ms", 20_000),
    ("grpc.keepalive_permit_without_calls", 0),
)
SERVER_OPTIONS = GRPC_OPTIONS + (
    ("grpc.http2.min_ping_interval_without_data_ms", 60_000),
)
TERMINAL_STATES = frozenset((pb.JOB_STATE_SUCCEEDED, pb.JOB_STATE_FAILED, pb.JOB_STATE_CANCELED))


class BusinessError(Exception):
    def __init__(self, code, message, field=""):
        super().__init__(message)
        self.code = code
        self.field = field

    def status(self):
        return pb.Status(code=self.code, message=str(self)[:512], field=self.field[:128])


def ok_status():
    return pb.Status(code=pb.ERROR_CODE_OK, message="OK")


def clone(message):
    result = type(message)()
    result.CopyFrom(message)
    return result


def message_json(message):
    return json_format.MessageToJson(
        message, preserving_proto_field_name=True, ensure_ascii=False, indent=2
    )


def validate_job_id(job_id):
    try:
        valid = str(uuid.UUID(job_id)) == job_id
    except (ValueError, AttributeError):
        valid = False
    if not valid:
        raise BusinessError(pb.ERROR_CODE_INVALID_PARAMETER, "job_id 必须是小写、带连字符的 UUID。", "job_id")


def validate_reference(reference):
    if (
        not reference.strip() or reference in (".", "..")
        or any(c in reference for c in ('/', '\\', ':', '\x00', '<', '>', '"', '|', '?', '*'))
        or reference.endswith((".", " ")) or any(ord(c) < 32 for c in reference)
    ):
        raise BusinessError(pb.ERROR_CODE_PATH_ILLEGAL, "只接受固定目录内的直接文件名。", "params.image_name")


def _check_values(message, prefix):
    for field in message.DESCRIPTOR.fields:
        if field.type == FieldDescriptor.TYPE_ENUM:
            value = getattr(message, field.name)
            if value == 0 or value not in field.enum_type.values_by_number:
                raise BusinessError(pb.ERROR_CODE_UNSPECIFIED_ENUM, "必须选择已定义的非零枚举。", prefix + "." + field.name)
    for field, value in message.ListFields():
        name = prefix + "." + field.name
        if field.type == FieldDescriptor.TYPE_MESSAGE:
            _check_values(value, name)
        elif field.type in (FieldDescriptor.TYPE_FLOAT, FieldDescriptor.TYPE_DOUBLE):
            if not math.isfinite(value):
                raise BusinessError(pb.ERROR_CODE_INVALID_PARAMETER, "必须是有限数字。", name)


def _require(message, names, prefix):
    for name in names:
        if not message.HasField(name):
            raise BusinessError(pb.ERROR_CODE_MISSING_FIELD, "字段未填写。", prefix + "." + name)


def validate_params(params):
    _check_values(params, "params")
    _require(params, ("start", "curve", "config"), "params")
    if params.laser_select == pb.LASER_SELECT_DUAL:
        _require(params, ("offset_mm",), "params")
    validate_reference(params.image_name)
    for name in ("dpi_x", "dpi_y", "roller_diameter_mm", "roller_face_length_mm", "speed_rpm"):
        if getattr(params, name) <= 0:
            raise BusinessError(pb.ERROR_CODE_INVALID_PARAMETER, "本 Demo 要求该值大于 0。", "params." + name)
    if params.config.encoder_lines == 0:
        raise BusinessError(pb.ERROR_CODE_INVALID_PARAMETER, "encoder_lines 必须大于 0。", "params.config.encoder_lines")
    curve = params.curve
    digest = hashlib.sha256(curve.content).hexdigest()
    if not curve.content or curve.sha256 != digest:
        raise BusinessError(pb.ERROR_CODE_CURVE_INVALID, "曲线不能为空，且 SHA-256 必须匹配小写十六进制。", "params.curve")
    test_name = params.WhichOneof("debug_test")
    if params.engrave_mode == pb.ENGRAVE_MODE_PRODUCTION and test_name is not None:
        raise BusinessError(pb.ERROR_CODE_PARAMETER_CONFLICT, "正式雕刻不能带调试测试。", "params.debug_test")
    if params.engrave_mode == pb.ENGRAVE_MODE_DEBUG and test_name is None:
        raise BusinessError(pb.ERROR_CODE_MISSING_FIELD, "调试雕刻必须选择一种测试。", "params.debug_test")
    if test_name and test_name != "smear_test":
        test = getattr(params, test_name)
        if test.count == 0 or test.count % 2 == 0:
            raise BusinessError(pb.ERROR_CODE_INVALID_PARAMETER, "测试数量必须是正奇数。", "params." + test_name + ".count")
    if test_name in ("offset_test", "delay_test") and params.laser_select != pb.LASER_SELECT_DUAL:
        raise BusinessError(pb.ERROR_CODE_PARAMETER_CONFLICT, "OFFSET 和延迟测试必须双光。", "params.laser_select")


def read_mock_document(data_dir, reference):
    validate_reference(reference)
    try:
        root = Path(data_dir).resolve()
        path = (root / reference).resolve()
        if path.parent != root:
            raise BusinessError(pb.ERROR_CODE_PATH_ILLEGAL, "不允许通过链接离开固定目录。", "params.image_name")
        if not path.is_file():
            raise BusinessError(pb.ERROR_CODE_IMAGE_NOT_FOUND, "服务端文件不存在：" + reference)
        with path.open("rb") as stream:
            raw = stream.read(MAX_MESSAGE_BYTES + 1)
        if len(raw) > MAX_MESSAGE_BYTES:
            raise BusinessError(pb.ERROR_CODE_IMAGE_TOO_LARGE, "模拟文件超过 1 MiB。")
        document = json.loads(raw.decode("utf-8"))
        if not isinstance(document, dict) or document.get("demo_format") != "laser-process-mock-v1":
            raise BusinessError(pb.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED, "只支持 laser-process-mock-v1 人工样例。")
        return document
    except BusinessError:
        raise
    except (OSError, ValueError, UnicodeError) as error:
        raise BusinessError(pb.ERROR_CODE_IMAGE_READ_FAILED, "模拟文件读取失败：{}".format(error)) from error


def _uint32(value, name):
    if type(value) is not int or not 0 <= value < 2 ** 32:
        raise ValueError(name + " 必须是 uint32")
    return value


def build_initial_result(params, document):
    try:
        dual = params.laser_select == pb.LASER_SELECT_DUAL
        result = pb.InitialResult(
            advance_mm=25.4 / params.dpi_x,
            image_width_px=_uint32(document["image_width_px"], "image_width_px"),
            image_height_px=_uint32(document["image_height_px"], "image_height_px"),
            total_columns=_uint32(document["dual_total_columns" if dual else "single_total_columns"], "total_columns"),
            line_speed_mps=math.pi * params.roller_diameter_mm * params.speed_rpm / 60000,
        )
        if not result.total_columns or not result.image_width_px or not result.image_height_px:
            raise ValueError("图像尺寸和总列数必须大于 0")
        if not math.isfinite(result.line_speed_mps):
            raise ValueError("换算后的线速度超出范围")
        if dual:
            result.columns_laser1 = _uint32(document["columns_laser1"], "columns_laser1")
            result.offset_columns = _uint32(document["offset_columns"], "offset_columns")
            if result.columns_laser1 != result.image_width_px:
                raise ValueError("共用文件时 columns_laser1 必须等于 image_width_px")
        return result
    except (KeyError, TypeError, ValueError, OverflowError) as error:
        raise BusinessError(pb.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED, "启动参数构造失败：{}".format(error)) from error


def mock_leap_items(document):
    ranges = document.get("leaps")
    if not isinstance(ranges, list):
        raise BusinessError(pb.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED, "leaps 必须是数组。")
    return ranges


def build_mock_leap(item, last_end, total_columns):
    try:
        start = _uint32(item["start_col"], "start_col")
        end = _uint32(item["end_col"], "end_col")
        if start > end or start <= last_end or end >= total_columns:
            raise ValueError("蛙跳须按 0 起始含端点列号升序、不重叠且不越界")
        return pb.LeapRange(start_col=start, end_col=end)
    except (KeyError, TypeError, ValueError) as error:
        raise BusinessError(pb.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED, "蛙跳数据无效：{}".format(error)) from error


def load_pem(path):
    try:
        content = Path(path).read_bytes()
    except OSError as error:
        raise ValueError("无法读取证书/私钥 {}：{}".format(path, error)) from error
    if not content:
        raise ValueError("证书/私钥文件为空：{}".format(path))
    return content
