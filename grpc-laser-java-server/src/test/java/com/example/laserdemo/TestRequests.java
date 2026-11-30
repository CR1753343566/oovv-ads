package com.example.laserdemo;

import com.example.laser.v1.*;
import com.google.protobuf.ByteString;
import java.nio.charset.StandardCharsets;
import java.util.UUID;

final class TestRequests {
    private TestRequests() { }

    static SubmitJobRequest request() {
        byte[] curve = "DEMO curve placeholder - not a real curve".getBytes(StandardCharsets.UTF_8);
        return SubmitJobRequest.newBuilder().setJobId(UUID.randomUUID().toString())
            .setParams(JobParams.newBuilder().setEngraveType(EngraveType.ENGRAVE_TYPE_DIRECT)
                .setEngraveMode(EngraveMode.ENGRAVE_MODE_PRODUCTION).setImageName("demo.mock.json")
                .setDpiX(1200).setDpiY(1200).setRollerDiameterMm(150).setRollerFaceLengthMm(1000)
                .setLaserSelect(LaserSelect.LASER_SELECT_1).setStart(Point2D.newBuilder().setXMm(0).setYMm(0))
                .setLeapEnabled(true).setSeamless(false).setScanMode(ScanMode.SCAN_MODE_STEP).setSpeedRpm(300)
                .setCurve(CurveData.newBuilder().setName("demo-only").setContent(ByteString.copyFrom(curve))
                    .setSha256(Validation.hex(Validation.sha256(curve))))
                .setConfig(SystemConfig.newBuilder().setNoiseEnabled(false).setNoiseThreshold(0)
                    .setEncoderLines(9000).setPreCouplingTurns(3).setLeapMinColumns(5).setKeepParsedData(false)))
            .build();
    }
}
