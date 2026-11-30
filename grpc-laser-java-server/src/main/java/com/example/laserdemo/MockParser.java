package com.example.laserdemo;

import com.example.laser.v1.*;
import com.google.gson.*;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.math.BigInteger;
import java.nio.ByteBuffer;
import java.nio.charset.CodingErrorAction;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;

/** 只读取人工 JSON 数据；不解析真实激光图像。 */
public final class MockParser {
    private final Path directory;
    private static final Gson JSON = new GsonBuilder().setStrictness(Strictness.STRICT).create();

    public MockParser(Path directory) {
        this.directory = directory;
    }

    private JsonObject read(String name) {
        Validation.filename(name);
        try {
            Path root = directory.toRealPath();
            Path candidate = root.resolve(name);
            if (!Files.exists(candidate)) {
                throw new BusinessException(ErrorCode.ERROR_CODE_IMAGE_NOT_FOUND, "服务端文件不存在：" + name);
            }
            Path actual = candidate.toRealPath();
            if (!root.equals(actual.getParent())) {
                throw new BusinessException(ErrorCode.ERROR_CODE_PATH_ILLEGAL, "链接不能越出固定文件目录。");
            }
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            try (InputStream input = Files.newInputStream(actual)) {
                byte[] buffer = new byte[4096];
                int count;
                while ((count = input.read(buffer)) != -1) {
                    if (bytes.size() + count > Validation.MAX_MESSAGE_BYTES) {
                        throw new BusinessException(ErrorCode.ERROR_CODE_IMAGE_TOO_LARGE, "模拟文件超过 1 MiB。");
                    }
                    bytes.write(buffer, 0, count);
                }
            }
            String text = StandardCharsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT)
                .onUnmappableCharacter(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(bytes.toByteArray())).toString();
            JsonElement value = JSON.fromJson(text, JsonElement.class);
            if (value == null || !value.isJsonObject()) {
                throw new BusinessException(ErrorCode.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED, "模拟文件须为 JSON 对象。");
            }
            JsonObject document = value.getAsJsonObject();
            JsonElement format = document.get("demo_format");
            if (format == null || !format.isJsonPrimitive() || !format.getAsJsonPrimitive().isString()
                    || !"laser-process-mock-v1".equals(format.getAsString())) {
                throw new BusinessException(ErrorCode.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED, "仅支持人工模拟格式。");
            }
            return document;
        } catch (BusinessException error) {
            throw error;
        } catch (IOException | JsonParseException | IllegalStateException error) {
            throw new BusinessException(ErrorCode.ERROR_CODE_IMAGE_READ_FAILED, "模拟文件读取失败：" + error.getMessage());
        }
    }

    private static long uint32(JsonObject object, String field) {
        JsonElement value = object.get(field);
        if (value == null || !value.isJsonPrimitive() || !value.getAsJsonPrimitive().isNumber()) {
            throw new IllegalArgumentException(field + " 必须是 uint32 数字");
        }
        BigInteger integer = value.getAsBigDecimal().toBigIntegerExact();
        if (integer.signum() < 0 || integer.bitLength() > 32) {
            throw new IllegalArgumentException(field + " 超出 uint32 范围");
        }
        return integer.longValue();
    }

    public JobResult parse(JobParams params) {
        JsonObject document = read(params.getImageName());
        try {
            boolean dual = params.getLaserSelect() == LaserSelect.LASER_SELECT_DUAL;
            long total = uint32(document, dual ? "dual_total_columns" : "single_total_columns");
            double speed = Math.PI * params.getRollerDiameterMm() * params.getSpeedRpm() / 60 / 1000;
            if (!Double.isFinite(speed)) {
                throw new IllegalArgumentException("线速度超出可表达范围");
            }
            JobResult.Builder result = JobResult.newBuilder()
                .setAdvanceMm(25.4 / Integer.toUnsignedLong(params.getDpiX()))
                .setImageWidthPx((int) uint32(document, "image_width_px"))
                .setImageHeightPx((int) uint32(document, "image_height_px"))
                .setTotalColumns((int) total).setLineSpeedMps(speed);
            if (dual) {
                result.setColumnsLaser1((int) uint32(document, "columns_laser1"))
                    .setOffsetColumns((int) uint32(document, "offset_columns"));
            }
            if (params.getLeapEnabled()) {
                JsonArray ranges = document.getAsJsonArray("leaps");
                if (ranges == null) { throw new IllegalArgumentException("缺少 leaps"); }
                long last = -1;
                for (JsonElement element : ranges) {
                    JsonObject range = element.getAsJsonObject();
                    long start = uint32(range, "start_col");
                    long end = uint32(range, "end_col");
                    if (start > end || start <= last || end >= total) {
                        throw new IllegalArgumentException("Demo 区间须 0 起始含端点、升序不重叠且不越界");
                    }
                    result.addLeaps(LeapRange.newBuilder().setStartCol((int) start).setEndCol((int) end));
                    last = end;
                }
            }
            JobResult built = result.build();
            if (built.getSerializedSize() > Validation.MAX_MESSAGE_BYTES - 1024) {
                throw new IllegalArgumentException("模拟结果超过消息大小限制");
            }
            return built;
        } catch (IllegalArgumentException | IllegalStateException | ArithmeticException | ClassCastException error) {
            throw new BusinessException(ErrorCode.ERROR_CODE_IMAGE_FORMAT_UNSUPPORTED,
                "模拟结果构造失败：" + error.getMessage());
        }
    }
}
