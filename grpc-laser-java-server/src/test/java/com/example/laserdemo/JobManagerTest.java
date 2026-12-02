package com.example.laserdemo;

import com.example.laser.v1.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.List;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.TimeUnit;
import java.util.function.Predicate;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.io.TempDir;
import static org.junit.jupiter.api.Assertions.*;

class JobManagerTest {
    private JobManager manager;
    @TempDir Path temporary;

    @BeforeEach
    void create() { manager = new JobManager(Paths.get("server_files"), 30); }

    @AfterEach
    void close() { manager.close(); }

    private GetJobReply until(String id, Predicate<GetJobReply> condition) throws Exception {
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(3);
        while (System.nanoTime() < deadline) {
            GetJobReply snapshot = manager.get(id);
            if (condition.test(snapshot)) { return snapshot; }
            Thread.sleep(2);
        }
        throw new AssertionError("等待快照超时");
    }

    private GetJobReply terminal(String id) throws Exception {
        return until(id, s -> Validation.terminal(s.getState()));
    }

    @Test
    void readyBeforeCompletionAndCumulativeLeaps() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        List<GetJobReply> snapshots = new CopyOnWriteArrayList<>();
        try (JobManager.Registration ignored = manager.subscribe(request.getJobId(), snapshots::add, snapshots::add)) {
            GetJobReply result = terminal(request.getJobId());
            assertEquals(JobState.JOB_STATE_SUCCEEDED, result.getState());
            assertEquals(12000, result.getInitialResult().getTotalColumns());
            assertEquals(25.4 / 1200, result.getInitialResult().getAdvanceMm(), 1e-12);
            assertEquals(2, result.getLeapsCount());
            assertTrue(snapshots.stream().anyMatch(s -> s.getState() == JobState.JOB_STATE_READY && s.getLeapsCount() == 0));
            assertTrue(snapshots.stream().anyMatch(s -> s.getLeapsCount() == 1));
            List<LeapRange> prefix = java.util.Collections.emptyList();
            for (GetJobReply snapshot : snapshots) {
                assertEquals(prefix, snapshot.getLeapsList().subList(0, prefix.size()));
                if (snapshot.hasInitialResult()) { assertEquals(result.getInitialResult(), snapshot.getInitialResult()); }
                prefix = snapshot.getLeapsList();
            }
        }
        assertEquals(0, manager.watcherCount());
    }

    @Test
    void sameIdIgnoresParametersEvenWhenMissingAndBeforeBusy() {
        manager.close();
        manager = new JobManager(Paths.get("server_files"), 1000);
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        assertEquals(request.getJobId(), manager.submit(request).getJobId());
        assertEquals(ErrorCode.ERROR_CODE_SERVER_BUSY,
            assertThrows(BusinessException.class, () -> manager.submit(TestRequests.request())).toStatus().getCode());
        assertDoesNotThrow(() -> manager.submit(request.toBuilder().clearParams().build()));
        assertDoesNotThrow(() -> manager.submit(request.toBuilder()
            .setParams(request.getParams().toBuilder().setSpeedRpm(Double.NaN)).build()));
        SubmitJobRequest invalidNew = TestRequests.request().toBuilder().clearParams().build();
        assertEquals(ErrorCode.ERROR_CODE_MISSING_FIELD,
            assertThrows(BusinessException.class, () -> manager.submit(invalidNew)).toStatus().getCode());
    }

    @Test
    void cancelConfirmedOnlyByTerminal() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        manager.cancel(request.getJobId());
        assertEquals(JobState.JOB_STATE_CANCELED, terminal(request.getJobId()).getState());
        assertEquals(ErrorCode.ERROR_CODE_JOB_ALREADY_FINISHED,
            assertThrows(BusinessException.class, () -> manager.cancel(request.getJobId())).toStatus().getCode());
    }

    @Test
    void cancellationPreservesPublishedData() throws Exception {
        manager.close();
        manager = new JobManager(Paths.get("server_files"), 100);
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        GetJobReply before = until(request.getJobId(), s -> s.getLeapsCount() == 1);
        manager.cancel(request.getJobId());
        GetJobReply after = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_CANCELED, after.getState());
        assertEquals(before.getLeapsList(), after.getLeapsList());
        assertEquals(before.getInitialResult(), after.getInitialResult());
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
    void optionalDefaultsAndExplicitDualOffset() {
        JobParams params = TestRequests.request().getParams();
        assertDoesNotThrow(() -> Validation.params(params.toBuilder().clearLeapEnabled().clearSeamless()
            .setConfig(params.getConfig().toBuilder().clearNoiseEnabled().clearNoiseThreshold().clearKeepParsedData()).build()));
        JobParams dual = params.toBuilder().setLaserSelect(LaserSelect.LASER_SELECT_DUAL).build();
        assertEquals(ErrorCode.ERROR_CODE_MISSING_FIELD,
            assertThrows(BusinessException.class, () -> Validation.params(dual)).toStatus().getCode());
        assertDoesNotThrow(() -> Validation.params(dual.toBuilder().setOffsetMm(0).build()));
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
        assertDoesNotThrow(() -> Validation.params(offset.toBuilder().setLaserSelect(LaserSelect.LASER_SELECT_DUAL)
            .setOffsetMm(0).build()));
    }

    @Test
    void fileNotFoundIsAsyncFailure() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        request = request.toBuilder().setParams(request.getParams().toBuilder().setImageName("missing.mock.json")).build();
        manager.submit(request);
        GetJobReply result = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_FAILED, result.getState());
        assertEquals(ErrorCode.ERROR_CODE_IMAGE_NOT_FOUND, result.getJobError().getCode());
    }

    @Test
    void rejectsTraversalAndUnknownEnumButAcceptsUnicode() {
        assertThrows(BusinessException.class, () -> Validation.filename("../secret"));
        assertThrows(BusinessException.class, () -> Validation.filename("C:\\secret"));
        assertDoesNotThrow(() -> Validation.filename("雕刻图像.mock.json"));
        JobParams params = TestRequests.request().getParams().toBuilder().setLaserSelectValue(999).build();
        assertThrows(BusinessException.class, () -> Validation.params(params));
    }

    @Test
    void currentAndReplacementAndOldSubscriptionCleanup() throws Exception {
        assertEquals(ErrorCode.ERROR_CODE_JOB_NOT_FOUND,
            assertThrows(BusinessException.class, () -> manager.getCurrent()).toStatus().getCode());
        SubmitJobRequest request = TestRequests.request();
        manager.submit(request);
        JobManager.Registration registration = manager.subscribe(request.getJobId(), s -> { }, s -> { });
        terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_SUCCEEDED, manager.submit(request.toBuilder().clearParams().build()).getState());
        SubmitJobRequest bad = TestRequests.request().toBuilder().clearParams().build();
        assertThrows(BusinessException.class, () -> manager.submit(bad));
        assertEquals(request.getJobId(), manager.getCurrent().getJobId());
        SubmitJobRequest next = TestRequests.request();
        manager.submit(next);
        assertEquals(next.getJobId(), manager.getCurrent().getJobId());
        assertEquals(ErrorCode.ERROR_CODE_JOB_NOT_FOUND,
            assertThrows(BusinessException.class, () -> manager.get(request.getJobId())).toStatus().getCode());
        registration.close();
        registration.close();
        assertEquals(0, manager.watcherCount());
    }

    @Test
    void invalidLaterLeapKeepsPublishedPrefix() throws Exception {
        String document = new String(Files.readAllBytes(Paths.get("server_files/demo.mock.json")), StandardCharsets.UTF_8);
        Files.write(temporary.resolve("bad.json"), document.replace("800", "100").getBytes(StandardCharsets.UTF_8));
        manager.close();
        manager = new JobManager(temporary, 20);
        SubmitJobRequest request = TestRequests.request();
        request = request.toBuilder().setParams(request.getParams().toBuilder().setImageName("bad.json")).build();
        manager.submit(request);
        GetJobReply result = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_FAILED, result.getState());
        assertEquals(1, result.getLeapsCount());
        assertTrue(result.hasInitialResult());
        assertEquals(140, result.getParsedThroughCol());
    }

    @Test
    void capacityFailureDoesNotTruncatePrefix() throws Exception {
        manager.close();
        SubmitJobRequest request = TestRequests.request();
        InitialResult initial = new MockParser(Paths.get("server_files")).prepare(request.getParams()).initial;
        GetJobReply one = GetJobReply.newBuilder().setStatus(Validation.ok()).setJobId(request.getJobId())
            .setState(JobState.JOB_STATE_READY).setRevision(4).setInitialResult(initial).setProgressPercent(45)
            .setParsedThroughCol(140).addLeaps(LeapRange.newBuilder().setStartCol(100).setEndCol(140)).build();
        manager = new JobManager(Paths.get("server_files"), 20, 32, one.getSerializedSize());
        manager.submit(request);
        GetJobReply result = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_FAILED, result.getState());
        assertEquals(ErrorCode.ERROR_CODE_INTERNAL, result.getJobError().getCode());
        assertEquals(one.getLeapsList(), result.getLeapsList());
        assertEquals(one.getInitialResult(), result.getInitialResult());
    }

    @Test
    void disabledLeapsRemainEmptyAndDualUsesSharedFile() throws Exception {
        SubmitJobRequest request = TestRequests.request();
        request = request.toBuilder().setParams(request.getParams().toBuilder().setLeapEnabled(false)
            .setLaserSelect(LaserSelect.LASER_SELECT_DUAL).setOffsetMm(0)).build();
        manager.submit(request);
        GetJobReply result = terminal(request.getJobId());
        assertEquals(JobState.JOB_STATE_SUCCEEDED, result.getState());
        assertEquals(0, result.getLeapsCount());
        assertEquals(12320, result.getInitialResult().getTotalColumns());
        assertEquals(12000, result.getInitialResult().getColumnsLaser1());
    }
}
