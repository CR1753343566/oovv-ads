package com.example.laserdemo;

import com.example.laser.v1.*;
import io.grpc.stub.ServerCallStreamObserver;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.RejectedExecutionException;

/** 初始快照加一份最新完整快照；慢订阅不积压历史消息。 */
final class WatchSubscription {
    private final ServerCallStreamObserver<WatchJobEvent> observer;
    private final ScheduledExecutorService scheduler;
    private final long heartbeatNanos;
    private final long progressNanos;
    private GetJobReply initial;
    private GetJobReply latest;
    private GetJobReply lastSnapshot;
    private JobManager.Registration registration;
    private ScheduledFuture<?> timer;
    private boolean started;
    private boolean closed;
    private boolean drainQueued;
    private long lastSent;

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
            registered.close();
            cancel();
            return;
        }
        started = true;
        timer = scheduler.scheduleWithFixedDelay(this::drain, 50, 50, TimeUnit.MILLISECONDS);
        drain();
    }

    synchronized void publish(GetJobReply snapshot) {
        if (closed || Long.compareUnsigned(snapshot.getRevision(), latest.getRevision()) <= 0) { return; }
        latest = snapshot;
        // 最多保留一个额外唤醒任务，避免高频解析淹没调度器。
        if (started && !drainQueued) {
            drainQueued = true;
            try {
                scheduler.execute(() -> {
                    synchronized (WatchSubscription.this) {
                        drainQueued = false;
                        drain();
                    }
                });
            } catch (RejectedExecutionException stopped) { cancel(); }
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
                if (lastSnapshot == null) {
                    next = initial;
                    type = WatchJobEventType.WATCH_JOB_EVENT_TYPE_SNAPSHOT;
                } else {
                    boolean changed = Long.compareUnsigned(latest.getRevision(), lastSnapshot.getRevision()) > 0;
                    boolean urgent = latest.getState() != lastSnapshot.getState()
                        || !latest.getInitialResult().equals(lastSnapshot.getInitialResult())
                        || latest.getLeapsCount() != lastSnapshot.getLeapsCount();
                    if (changed && (urgent || now - lastSent >= progressNanos)) {
                        next = latest;
                    } else if (now - lastSent >= heartbeatNanos) {
                        next = latest;
                        type = WatchJobEventType.WATCH_JOB_EVENT_TYPE_HEARTBEAT;
                    }
                }
                if (next == null) { return; }
                observer.onNext(WatchJobEvent.newBuilder().setEventType(type).setSnapshot(next).build());
                lastSnapshot = next;
                lastSent = now;
                if (Validation.terminal(next.getState())) {
                    cancel();
                    observer.onCompleted();
                    return;
                }
            }
        } catch (RuntimeException error) {
            boolean notify = !closed && !observer.isCancelled();
            cancel();
            if (notify) {
                try {
                    observer.onError(io.grpc.Status.INTERNAL
                        .withDescription("订阅发送异常，请用 GetJob 确认状态。").asRuntimeException());
                } catch (RuntimeException ignored) { /* 通道已关闭，不改变作业。 */ }
            }
        }
    }

    synchronized void cancel() {
        if (closed) { return; }
        closed = true;
        if (timer != null) { timer.cancel(false); }
        if (registration != null) { registration.close(); }
        initial = latest = lastSnapshot = null;
    }
}
