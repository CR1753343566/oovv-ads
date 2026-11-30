package com.example.laserdemo;

import com.example.laser.v1.*;
import io.grpc.stub.ServerCallStreamObserver;
import java.util.ArrayDeque;
import java.util.Deque;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.TimeUnit;

/** 非阻塞订阅：一个最新进度和有界状态队列，不占用长期等待线程。 */
final class WatchSubscription {
    private final ServerCallStreamObserver<WatchJobEvent> observer;
    private final ScheduledExecutorService scheduler;
    private final long heartbeatNanos;
    private final long progressNanos;
    private final Deque<GetJobReply> states = new ArrayDeque<>();
    private GetJobReply initial;
    private GetJobReply latest;
    private GetJobReply progress;
    private JobManager.Registration registration;
    private ScheduledFuture<?> timer;
    private boolean started;
    private boolean closed;
    private boolean first = true;
    private int lastProgress;
    private long lastSent;
    private long lastProgressTime;

    WatchSubscription(ServerCallStreamObserver<WatchJobEvent> observer,
                      ScheduledExecutorService scheduler, long heartbeatMillis, long progressMillis) {
        this.observer = observer;
        this.scheduler = scheduler;
        heartbeatNanos = TimeUnit.MILLISECONDS.toNanos(heartbeatMillis);
        progressNanos = TimeUnit.MILLISECONDS.toNanos(progressMillis);
        observer.setOnCancelHandler(this::cancel);
        observer.setOnReadyHandler(this::drain);
    }

    synchronized void initialize(GetJobReply snapshot) {
        initial = latest = snapshot;
    }

    synchronized void start(JobManager.Registration registered) {
        registration = registered;
        if (closed || observer.isCancelled()) {
            cancel();
            registered.close();
            return;
        }
        started = true;
        timer = scheduler.scheduleWithFixedDelay(this::drain, 50, 50, TimeUnit.MILLISECONDS);
        drain();
    }

    synchronized void publish(GetJobReply snapshot) {
        if (closed || Long.compareUnsigned(snapshot.getRevision(), latest.getRevision()) <= 0) { return; }
        boolean stateChanged = snapshot.getState() != latest.getState();
        latest = snapshot;
        if (stateChanged) {
            progress = null;
            if (states.size() >= 3) {
                fail(io.grpc.Status.RESOURCE_EXHAUSTED.withDescription("状态通知缓冲已满，请用 GetJob 恢复。"));
                return;
            }
            states.addLast(snapshot);
        } else {
            progress = snapshot;
        }
        // 状态立即唤醒；进度由同一个 drain 按窗口决定是否发送。
        if (started) {
            try { scheduler.execute(this::drain); }
            catch (java.util.concurrent.RejectedExecutionException stopped) { cancel(); }
        }
    }

    synchronized void drain() {
        if (closed || !started) { return; }
        if (observer.isCancelled()) { cancel(); return; }
        try {
            while (!closed && observer.isReady()) {
                long now = System.nanoTime();
                GetJobReply next = null;
                WatchJobEventType type = WatchJobEventType.WATCH_JOB_EVENT_TYPE_UPDATE;
                if (first) {
                    next = initial;
                    type = WatchJobEventType.WATCH_JOB_EVENT_TYPE_SNAPSHOT;
                } else if (!states.isEmpty()) {
                    next = states.removeFirst();
                } else if (progress != null) {
                    if (progress.getProgressPercent() <= lastProgress) {
                        progress = null;
                    } else if (now - lastProgressTime >= progressNanos) {
                        next = progress;
                        progress = null;
                    }
                }
                if (next == null && now - lastSent >= heartbeatNanos) {
                    next = latest;
                    type = WatchJobEventType.WATCH_JOB_EVENT_TYPE_HEARTBEAT;
                }
                if (next == null) { return; }
                observer.onNext(WatchJobEvent.newBuilder().setEventType(type).setSnapshot(next).build());
                if (first || lastProgress != next.getProgressPercent()) {
                    lastProgress = next.getProgressPercent();
                    lastProgressTime = now;
                }
                first = false;
                lastSent = now;
                if (Validation.terminal(next.getState())) {
                    cancel();
                    observer.onCompleted();
                    return;
                }
            }
        } catch (RuntimeException error) {
            fail(io.grpc.Status.INTERNAL.withDescription("订阅发送异常，请用 GetJob 确认状态。"));
        }
    }

    private void fail(io.grpc.Status status) {
        boolean notify = !closed && !observer.isCancelled();
        cancel();
        if (notify) {
            try { observer.onError(status.asRuntimeException()); }
            catch (RuntimeException ignored) { /* 传输已经关闭，不改变作业状态。 */ }
        }
    }

    synchronized void cancel() {
        if (closed) { return; }
        closed = true;
        if (timer != null) { timer.cancel(false); }
        if (registration != null) { registration.close(); }
        states.clear();
        progress = null;
    }
}
