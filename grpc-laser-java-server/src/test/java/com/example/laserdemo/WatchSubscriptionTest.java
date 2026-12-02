package com.example.laserdemo;

import com.example.laser.v1.*;
import io.grpc.stub.ServerCallStreamObserver;
import java.nio.file.Paths;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;
import static org.junit.jupiter.api.Assertions.*;

class WatchSubscriptionTest {
    private final ScheduledThreadPoolExecutor scheduler = new ScheduledThreadPoolExecutor(1);
    private final JobManager manager = new JobManager(Paths.get("server_files"), 10000);
    private final Observer observer = new Observer();
    private WatchSubscription subscription;

    private static final class Observer extends ServerCallStreamObserver<WatchJobEvent> {
        final LinkedBlockingQueue<WatchJobEvent> events = new LinkedBlockingQueue<>();
        volatile boolean ready;
        volatile boolean completed;
        volatile Throwable error;
        Runnable onReady;
        public boolean isCancelled() { return false; }
        public void setOnCancelHandler(Runnable handler) { }
        public void setCompression(String compression) { }
        public boolean isReady() { return ready; }
        public void setOnReadyHandler(Runnable handler) { onReady = handler; }
        public void disableAutoInboundFlowControl() { }
        public void request(int count) { }
        public void setMessageCompression(boolean enabled) { }
        public void onNext(WatchJobEvent event) { events.add(event); }
        public void onError(Throwable failure) { error = failure; }
        public void onCompleted() { completed = true; }
    }

    private GetJobReply start(long heartbeat, long progress) {
        SubmitJobRequest request = TestRequests.request();
        GetJobReply initial = manager.submit(request);
        subscription = new WatchSubscription(observer, scheduler, heartbeat, progress);
        subscription.initialize(initial);
        subscription.start(manager.subscribe(request.getJobId(), s -> { }, s -> { }));
        return initial;
    }

    private WatchJobEvent next() throws Exception {
        WatchJobEvent event = observer.events.poll(2, TimeUnit.SECONDS);
        assertNotNull(event);
        return event;
    }

    @AfterEach
    void close() {
        if (subscription != null) { subscription.cancel(); }
        scheduler.shutdownNow();
        manager.close();
    }

    @Test
    void slowObserverGetsLatestFullTerminalWithoutHistoricalQueue() throws Exception {
        GetJobReply initial = start(10000, 500);
        InitialResult result = InitialResult.newBuilder().setTotalColumns(1000).setAdvanceMm(0.1).build();
        GetJobReply first = initial.toBuilder().setRevision(3).setState(JobState.JOB_STATE_READY)
            .setInitialResult(result).addLeaps(LeapRange.newBuilder().setStartCol(10).setEndCol(20)).build();
        subscription.publish(first);
        GetJobReply last = first.toBuilder().setRevision(5).setState(JobState.JOB_STATE_SUCCEEDED)
            .addLeaps(LeapRange.newBuilder().setStartCol(100).setEndCol(120)).build();
        subscription.publish(last);
        assertTrue(observer.events.isEmpty());
        observer.ready = true;
        observer.onReady.run();
        assertEquals(WatchJobEventType.WATCH_JOB_EVENT_TYPE_SNAPSHOT, next().getEventType());
        assertEquals(last, next().getSnapshot());
        assertTrue(observer.completed);
        assertNull(observer.error);
        assertEquals(0, manager.watcherCount());
    }

    @Test
    void timerFlushesCoalescedProgressWithoutAnotherCallback() throws Exception {
        observer.ready = true;
        GetJobReply initial = start(1000, 120);
        next();
        subscription.publish(initial.toBuilder().setRevision(3).setProgressPercent(20).build());
        GetJobReply latest = initial.toBuilder().setRevision(4).setProgressPercent(30).build();
        subscription.publish(latest);
        assertEquals(latest, next().getSnapshot());
    }

    @Test
    void leapAndTerminalBypassProgressWindow() throws Exception {
        observer.ready = true;
        GetJobReply initial = start(10000, 5000);
        next();
        GetJobReply ready = initial.toBuilder().setRevision(3).setState(JobState.JOB_STATE_READY)
            .setInitialResult(InitialResult.newBuilder().setTotalColumns(1000).setAdvanceMm(0.1)).build();
        subscription.publish(ready);
        assertEquals(ready, next().getSnapshot());
        GetJobReply leap = ready.toBuilder().setRevision(4)
            .addLeaps(LeapRange.newBuilder().setStartCol(10).setEndCol(20)).build();
        subscription.publish(leap);
        assertEquals(leap, next().getSnapshot());
        GetJobReply terminal = leap.toBuilder().setRevision(5).setState(JobState.JOB_STATE_CANCELED).build();
        subscription.publish(terminal);
        assertEquals(terminal, next().getSnapshot());
    }

    @Test
    void heartbeatDoesNotChangeRevision() throws Exception {
        observer.ready = true;
        GetJobReply initial = start(80, 30);
        next();
        WatchJobEvent heartbeat = next();
        assertEquals(WatchJobEventType.WATCH_JOB_EVENT_TYPE_HEARTBEAT, heartbeat.getEventType());
        assertEquals(initial, heartbeat.getSnapshot());
    }
}
