"""完整 v1.2 请求表单与 protobuf JSON 之间的无损转换。"""
import base64
import hashlib
import json
from dataclasses import dataclass
from pathlib import Path
import uuid

from demo_bridge import (
    DEMO_DIR, MAX_MESSAGE_BYTES, clone, json_format, message_json, pb,
    validate_job_id, validate_params,
)

UNSET = "未设置（省略字段）"
TRUE = "true"
FALSE = "false"
TESTS = ("无", "focus_test", "offset_test", "delay_test", "smear_test")


@dataclass(frozen=True)
class Field:
    path: str
    label: str
    kind: str = "float"
    choices: tuple = ()


BASIC_FIELDS = (
    Field("engrave_type", "雕刻类型", "enum", tuple(pb.EngraveType.keys())[1:]),
    Field("engrave_mode", "正式 / 调试", "enum", tuple(pb.EngraveMode.keys())[1:]),
    Field("image_name", "服务端文件名（不是本机路径）", "text"),
    Field("laser_select", "激光选择", "enum", tuple(pb.LaserSelect.keys())[1:]),
    Field("dpi_x", "X 分辨率 / dpi", "uint"),
    Field("dpi_y", "Y 分辨率 / dpi", "uint"),
    Field("roller_diameter_mm", "版辊直径 / mm"),
    Field("roller_face_length_mm", "版辊面长 / mm"),
    Field("speed_rpm", "转速 / r/min"),
    Field("scan_mode", "扫描方式", "enum", tuple(pb.ScanMode.keys())[1:]),
    Field("start.x_mm", "起始 X / mm"),
    Field("start.y_mm", "起始 Y / mm"),
    Field("offset_mm", "双光 OFFSET / mm（留空=不传）", "optional_float"),
    Field("leap_enabled", "蛙跳", "optional_bool"),
    Field("seamless", "无缝接雕刻", "optional_bool"),
)
CONFIG_FIELDS = (
    Field("config.noise_enabled", "加噪点", "optional_bool"),
    Field("config.noise_threshold", "噪点阈值（留空=不传，0=显式零）", "optional_uint"),
    Field("config.encoder_lines", "编码器线数", "uint"),
    Field("config.pre_coupling_turns", "轴耦合前旋转圈数", "uint"),
    Field("config.leap_min_columns", "蛙跳最小列数", "uint"),
    Field("config.keep_parsed_data", "服务端保留解析数据", "optional_bool"),
)
TEST_FIELDS = (
    Field("test.start_mm", "初始值 start_mm"),
    Field("test.step_mm", "步进值 step_mm"),
    Field("test.count", "数量（正奇数）", "uint"),
    Field("test.file_gap_mm", "测试文件间距 / mm"),
    Field("test.arrange", "排列方式", "enum", tuple(pb.ArrangeMode.keys())[1:]),
)
ALL_FIELDS = BASIC_FIELDS + CONFIG_FIELDS + TEST_FIELDS


def read_text(path):
    with Path(path).open("rb") as stream:
        raw = stream.read(MAX_MESSAGE_BYTES * 2 + 1)
    if len(raw) > MAX_MESSAGE_BYTES * 2:
        raise ValueError("请求 JSON 超过 2 MiB。")
    return raw.decode("utf-8-sig")


def parse_request(text, validate=True):
    if len(text.encode("utf-8")) > MAX_MESSAGE_BYTES * 2:
        raise ValueError("请求 JSON 超过 2 MiB。")
    request = json_format.Parse(text, pb.SubmitJobRequest())
    if not request.job_id:
        request.job_id = str(uuid.uuid4())
    validate_job_id(request.job_id)
    if request.ByteSize() > MAX_MESSAGE_BYTES:
        raise ValueError("编码后的请求超过协议 1 MiB 上限。")
    if validate:
        if not request.HasField("params"):
            raise ValueError("请求缺少 params。")
        validate_params(request.params)
    return request


def default_request():
    return parse_request(read_text(DEMO_DIR / "examples" / "request.json"))


def _get(document, path):
    current = document
    for name in path.split("."):
        if not isinstance(current, dict) or name not in current:
            return None
        current = current[name]
    return current


def form_values(request):
    document = json_format.MessageToDict(request.params, preserving_proto_field_name=True,
                                         always_print_fields_with_no_presence=True)
    selected = request.params.WhichOneof("debug_test")
    document["test"] = document.get(selected, {}) if selected else {}
    result = {"debug_test": selected or "无"}
    for field in ALL_FIELDS:
        value = _get(document, field.path)
        if field.kind == "optional_bool":
            result[field.path] = UNSET if value is None else TRUE if value else FALSE
        elif value is None:
            # 非激活的调试草稿可预置，但不把它提交到正式任务中。
            defaults = {"test.start_mm": "0", "test.step_mm": "0.1", "test.count": "5",
                        "test.file_gap_mm": "2", "test.arrange": "ARRANGE_MODE_HORIZONTAL"}
            result[field.path] = defaults.get(field.path, "")
        else:
            result[field.path] = str(value)
    return result


def from_form(base_request, values, job_id):
    request = clone(base_request)
    request.job_id = job_id.strip()
    if not request.job_id:
        raise ValueError("请填写 job_id 或点击『新 UUID』。")
    params = request.params
    test_name = values["debug_test"]
    if test_name not in TESTS:
        raise ValueError("未知调试测试类型。")
    for name in TESTS[1:]:
        params.ClearField(name)
    if test_name != "无":
        getattr(params, test_name).SetInParent()
    params.start.SetInParent()
    params.config.SetInParent()
    for field in ALL_FIELDS:
        if field.path.startswith("test."):
            if test_name in ("无", "smear_test"):
                continue
            path = field.path.replace("test.", test_name + ".", 1)
        else:
            path = field.path
        parts = path.split(".")
        parent = params
        for part in parts[:-1]:
            parent = getattr(parent, part)
        name = parts[-1]
        text = values[field.path].strip()
        if (field.kind == "optional_bool" and text == UNSET) or (field.kind.startswith("optional_") and not text):
            parent.ClearField(name)
            continue
        try:
            if field.kind == "text":
                value = text
            elif field.kind == "enum":
                value = parent.DESCRIPTOR.fields_by_name[name].enum_type.values_by_name[text].number
                if value == 0:
                    raise ValueError("不可选择 UNSPECIFIED")
            elif field.kind == "optional_bool":
                if text not in (TRUE, FALSE):
                    raise ValueError("须选择 true、false 或未设置")
                value = text == TRUE
            elif field.kind in ("uint", "optional_uint"):
                value = int(text)
                if not 0 <= value < 2 ** 32:
                    raise ValueError("须在 uint32 范围内")
            else:
                value = float(text)
            setattr(parent, name, value)
        except (ValueError, KeyError, TypeError, OverflowError) as error:
            raise ValueError("{}：{}".format(field.label, error)) from error
    return request


def load_curve(request, path):
    with Path(path).open("rb") as stream:
        content = stream.read(MAX_MESSAGE_BYTES + 1)
    if not content or len(content) > MAX_MESSAGE_BYTES:
        raise ValueError("曲线文件不能为空，且必须小于协议消息容量。")
    result = clone(request)
    result.params.curve.name = Path(path).name
    result.params.curve.content = content
    result.params.curve.sha256 = hashlib.sha256(content).hexdigest()
    if result.ByteSize() > MAX_MESSAGE_BYTES:
        raise ValueError("加入曲线后请求超过 1 MiB；请使用更小的曲线文件。")
    return result


def curve_summary(request):
    curve = request.params.curve
    return "名称：{}\n内容：{} bytes\nSHA-256：{}\n校验：{}".format(
        curve.name or "（空）", len(curve.content), curve.sha256 or "（空）",
        "匹配" if curve.content and curve.sha256 == hashlib.sha256(curve.content).hexdigest() else "不匹配 / 无内容")
