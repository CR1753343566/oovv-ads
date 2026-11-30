package com.example.laserdemo;

import com.example.laser.v1.*;
import com.google.protobuf.Descriptors;
import com.google.protobuf.Message;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Map;
import java.util.UUID;

/** 与 Python Demo 相同的结构校验；不实现待确认的工艺算法。 */
public final class Validation {
    public static final int MAX_MESSAGE_BYTES = 1024 * 1024;

    private Validation() { }

    public static Status ok() {
        return Status.newBuilder().setCode(ErrorCode.ERROR_CODE_OK).setMessage("OK").build();
    }

    public static boolean terminal(JobState state) {
        return state == JobState.JOB_STATE_SUCCEEDED || state == JobState.JOB_STATE_FAILED
            || state == JobState.JOB_STATE_CANCELED;
    }

    public static void jobId(String id) {
        try {
            if (UUID.fromString(id).toString().equals(id)) {
                return;
            }
        } catch (IllegalArgumentException ignored) {
            // Java 8 的解析器还接受简写，仍须核对规范化后的完整字符串。
        }
        throw new BusinessException(ErrorCode.ERROR_CODE_INVALID_PARAMETER,
            "job_id 必须是小写、带连字符的 UUID。", "job_id");
    }

    public static void filename(String name) {
        boolean invalid = name.trim().isEmpty() || name.contains("..")
            || name.endsWith(".") || name.endsWith(" ");
        for (char c : name.toCharArray()) {
            invalid |= c < 32 || c >= 128 || "/\\:\"<>|?*".indexOf(c) >= 0;
        }
        if (invalid) {
            throw new BusinessException(ErrorCode.ERROR_CODE_PATH_ILLEGAL,
                "仅接受固定目录下的 ASCII 直接文件名。", "params.image_name");
        }
    }

    public static byte[] sha256(byte[] value) {
        try {
            return MessageDigest.getInstance("SHA-256").digest(value);
        } catch (NoSuchAlgorithmException impossible) {
            throw new IllegalStateException("JDK 必须支持 SHA-256", impossible);
        }
    }

    public static String hex(byte[] bytes) {
        StringBuilder result = new StringBuilder(bytes.length * 2);
        for (byte value : bytes) {
            result.append(String.format(java.util.Locale.ROOT, "%02x", value & 0xff));
        }
        return result.toString();
    }

    private static void require(boolean present, String field) {
        if (!present) {
            throw new BusinessException(ErrorCode.ERROR_CODE_MISSING_FIELD, "字段未填写。", field);
        }
    }

    private static void positive(double value, String field) {
        if (!Double.isFinite(value) || value <= 0) {
            throw new BusinessException(ErrorCode.ERROR_CODE_INVALID_PARAMETER,
                "Demo 要求该字段为有限正数。", field);
        }
    }

    private static void scalarValues(Message message, String prefix) {
        for (Descriptors.FieldDescriptor field : message.getDescriptorForType().getFields()) {
            if (field.getJavaType() == Descriptors.FieldDescriptor.JavaType.ENUM) {
                int number = ((Descriptors.EnumValueDescriptor) message.getField(field)).getNumber();
                if (number == 0 || field.getEnumType().findValueByNumber(number) == null) {
                    throw new BusinessException(ErrorCode.ERROR_CODE_UNSPECIFIED_ENUM,
                        "枚举必须是已定义且非 UNSPECIFIED 的值。", prefix + "." + field.getName());
                }
            }
        }
        for (Map.Entry<Descriptors.FieldDescriptor, Object> entry : message.getAllFields().entrySet()) {
            Object value = entry.getValue();
            String path = prefix + "." + entry.getKey().getName();
            if (value instanceof Message) {
                scalarValues((Message) value, path);
            } else if ((value instanceof Double && !Double.isFinite((Double) value))
                    || (value instanceof Float && !Float.isFinite((Float) value))) {
                throw new BusinessException(ErrorCode.ERROR_CODE_INVALID_PARAMETER,
                    "必须是有限数字。", path);
            }
        }
    }

    public static void params(JobParams params) {
        scalarValues(params, "params");
        require(params.hasStart(), "params.start");
        require(params.hasCurve(), "params.curve");
        require(params.hasConfig(), "params.config");
        require(params.hasLeapEnabled(), "params.leap_enabled");
        require(params.hasSeamless(), "params.seamless");
        require(params.getConfig().hasNoiseEnabled(), "params.config.noise_enabled");
        require(params.getConfig().hasNoiseThreshold(), "params.config.noise_threshold");
        require(params.getConfig().hasKeepParsedData(), "params.config.keep_parsed_data");
        filename(params.getImageName());
        if (params.hasImageNameLaser2() && !params.getImageNameLaser2().isEmpty()
                && !params.getImageNameLaser2().equals(params.getImageName())) {
            throw new BusinessException(ErrorCode.ERROR_CODE_PARAMETER_CONFLICT,
                "双光共用一个文件。", "params.image_name_laser2");
        }
        positive(Integer.toUnsignedLong(params.getDpiX()), "params.dpi_x");
        positive(Integer.toUnsignedLong(params.getDpiY()), "params.dpi_y");
        positive(params.getRollerDiameterMm(), "params.roller_diameter_mm");
        positive(params.getRollerFaceLengthMm(), "params.roller_face_length_mm");
        positive(params.getSpeedRpm(), "params.speed_rpm");
        positive(Integer.toUnsignedLong(params.getConfig().getEncoderLines()), "params.config.encoder_lines");
        CurveData curve = params.getCurve();
        if (curve.getContent().isEmpty()
                || !hex(sha256(curve.getContent().toByteArray())).equals(curve.getSha256())) {
            throw new BusinessException(ErrorCode.ERROR_CODE_CURVE_INVALID,
                "曲线不能为空，且小写 SHA-256 必须匹配。", "params.curve");
        }
        JobParams.DebugTestCase test = params.getDebugTestCase();
        boolean noTest = test == JobParams.DebugTestCase.DEBUGTEST_NOT_SET;
        if (params.getEngraveMode() == EngraveMode.ENGRAVE_MODE_PRODUCTION && !noTest) {
            throw new BusinessException(ErrorCode.ERROR_CODE_PARAMETER_CONFLICT,
                "正式雕刻不能带测试参数。", "params.debug_test");
        }
        if (params.getEngraveMode() == EngraveMode.ENGRAVE_MODE_DEBUG && noTest) {
            throw new BusinessException(ErrorCode.ERROR_CODE_MISSING_FIELD,
                "调试雕刻必须选择测试。", "params.debug_test");
        }
        int count = 1;
        if (test == JobParams.DebugTestCase.FOCUS_TEST) { count = params.getFocusTest().getCount(); }
        if (test == JobParams.DebugTestCase.OFFSET_TEST) { count = params.getOffsetTest().getCount(); }
        if (test == JobParams.DebugTestCase.DELAY_TEST) { count = params.getDelayTest().getCount(); }
        if (count == 0 || (count & 1) == 0) {
            throw new BusinessException(ErrorCode.ERROR_CODE_INVALID_PARAMETER,
                "测试数量必须是正奇数。", "params.debug_test.count");
        }
        if ((test == JobParams.DebugTestCase.OFFSET_TEST || test == JobParams.DebugTestCase.DELAY_TEST)
                && params.getLaserSelect() != LaserSelect.LASER_SELECT_DUAL) {
            throw new BusinessException(ErrorCode.ERROR_CODE_PARAMETER_CONFLICT,
                "OFFSET/延迟测试必须双光。", "params.laser_select");
        }
    }
}
