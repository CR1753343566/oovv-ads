package com.example.laserdemo;

import com.example.laser.v1.*;
import java.nio.file.Paths;
import java.util.concurrent.TimeUnit;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import static org.junit.jupiter.api.Assertions.*;

class JobManagerTest {
    private JobManager manager;

    @BeforeEach
    void create() { manager = new JobManager(Paths.get("server_files"), 30); }

    @AfterEach
    void close() { manager.close(); }

    private GetJobReply terminal(String id) throws Exception {
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3);
        while (System.nanoTime() < deadline) {
            GetJobReply snapshot = manager.get(id);
            if (Validation.terminal(snapshot.getState())) { return snapshot; }
            Thread.sleep(10);
        }
        fail("等待终态超时");
        return null;
    }

    @Test
    void completesWithArtificialResult() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        assertEquals(JobState.JOB_STATE_QUEUED, manager.submit(request).getState());
        GetJobReply result = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_SUCCEEDED, result.getState());
        assertEquals(12000, result.getResult().getTotalColumns());
        assertEquals(25.4 / 1200, result.getResult().getAdvanceMm(), 1e-12);
    }

    @Test
    void idempotencyBeforeBusyAndConflict() {
        manager.close();
        manager = new JobManager(Paths.get("server_files"), 1000);
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        assertEquals(request.getJobId(), manager.submit(request).getJobId());
        BusinessException busy = assertThrows(BusinessException.class, () -> manager.submit(TestRequests.request()));
        assertEquals(ErrorCode.ERROR_CODE_SERVER_BUSY, busy.toStatus().getCode());
        SubmitJobRequest changed = request.toBuilder().setParams(request.getParams().toBuilder().setSpeedRpm(301)).build();
        BusinessException conflict = assertThrows(BusinessException.class, () -> manager.submit(changed));
        assertEquals(ErrorCode.ERROR_CODE_JOB_ID_CONFLICT, conflict.toStatus().getCode());
    }

    @Test
    void acceptsCancelButOnlyTerminalConfirmsIt() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        manager.cancel(request.getJobId());
        assertEquals(JobState.JOB_STATE_CANCELED, terminal(request.getJobId()).getState());
        assertEquals(ErrorCode.ERROR_CODE_JOB_ALREADY_FINISHED,
            assertThrows(BusinessException.class, () -> manager.cancel(request.getJobId())).toStatus().getCode());
    }

    @Test
    void queryDoesNotChangeVersion() {
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        synchronized (manager) {
            assertEquals(manager.get(request.getJobId()).getRevision(), manager.get(request.getJobId()).getRevision());
        }
    }

    @Test
    void validatesOptionalPresenceAndZero() {
        JobParams params = TestRequests.request().getParams();
        assertDoesNotThrow(() -> Validation.params(params));
        assertEquals(ErrorCode.ERROR_CODE_MISSING_FIELD,
            assertThrows(BusinessException.class, () -> Validation.params(params.toBuilder().clearLeapEnabled().build()))
                .toStatus().getCode());
    }

    @Test
    void validatesCurveAndNonFiniteNumbers() {
        JobParams params = TestRequests.request().getParams();
        assertEquals(ErrorCode.ERROR_CODE_CURVE_INVALID,
            assertThrows(BusinessException.class, () -> Validation.params(params.toBuilder()
                .setCurve(params.getCurve().toBuilder().setSha256("bad")).build())).toStatus().getCode());
        assertThrows(BusinessException.class, () -> Validation.params(params.toBuilder().setSpeedRpm(Double.NaN).build()));
    }

    @Test
    void testsRequireOddCountsAndDualLaser() {
        JobParams params = TestRequests.request().getParams().toBuilder().setEngraveMode(EngraveMode.ENGRAVE_MODE_DEBUG)
            .setFocusTest(FocusTest.newBuilder().setCount(2).setArrange(ArrangeMode.ARRANGE_MODE_HORIZONTAL)).build();
        assertThrows(BusinessException.class, () -> Validation.params(params));
        JobParams offset = params.toBuilder().clearFocusTest().setOffsetTest(OffsetTest.newBuilder().setCount(5)
            .setArrange(ArrangeMode.ARRANGE_MODE_HORIZONTAL)).build();
        assertThrows(BusinessException.class, () -> Validation.params(offset));
        assertDoesNotThrow(() -> Validation.params(offset.toBuilder().setLaserSelect(LaserSelect.LASER_SELECT_DUAL).build()));
    }

    @Test
    void fileNotFoundIsAsyncJobFailure() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        request = request.toBuilder().setParams(request.getParams().toBuilder().setImageName("missing.mock.json")).build();
        manager.submit(request);
        GetJobReply result = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_FAILED, result.getState());
        assertEquals(ErrorCode.ERROR_CODE_IMAGE_NOT_FOUND, result.getJobError().getCode());
    }

    @Test
    void rejectsTraversalAndUnknownEnum() {
        assertThrows(BusinessException.class, () -> Validation.filename("../secret"));
        assertThrows(BusinessException.class, () -> Validation.filename("C:\\secret"));
        JobParams params = TestRequests.request().getParams().toBuilder().setLaserSelectValue(999).build();
        assertThrows(BusinessException.class, () -> Validation.params(params));
    }

    @Test
    void fullRegistryStillAcceptsExistingId() throws Exception {
        manager.close();
        manager = new JobManager(Paths.get("server_files"), 10, 1, 1);
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_SUCCEEDED, manager.submit(request).getState());
        assertThrows(BusinessException.class, () -> manager.submit(TestRequests.request()));
    }
}
