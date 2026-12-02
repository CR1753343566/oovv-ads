package com.example.laserdemo;

import com.example.laser.v1.*;
import com.google.gson.JsonArray;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CopyOnWriteArraySet;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.function.Consumer;
import java.util.logging.Level;
import java.util.logging.Logger;

/** 单作业记录；执行生命周期独立于 RPC 和订阅。 */
public final class JobManager implements AutoCloseable {
    private static final Logger LOG = Logger.getLogger(JobManager.class.getName());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final AtomicInteger watchers = new AtomicInteger();
    private final MockParser parser;
    private final long stepMillis;
    private final int maxWatchers;
    private final int maxSnapshotBytes;
    private Job current;
    private boolean closing;

    public static final class Registration implements AutoCloseable {
        private final JobManager manager;
        private final Job job;
        private final Consumer<GetJobReply> listener;
        private boolean closed;
        public final GetJobReply initial;

        private Registration(JobManager manager, Job job, Consumer<GetJobReply> listener, GetJobReply initial) {
            this.manager = manager;
            this.job = job;
            this.listener = listener;
            this.initial = initial;
        }

        @Override
        public synchronized void close() {
            if (!closed) {
                closed = true;
                // 当前记录可能已替换，必须解绑原作业。
                if (job != null && job.listeners.remove(listener)) { manager.watchers.decrementAndGet(); }
            }
        }
    }

    private static final class Job {
        final JobParams params;
        final CountDownLatch cancel = new CountDownLatch(1);
        final CopyOnWriteArraySet<Consumer<GetJobReply>> listeners = new CopyOnWriteArraySet<>();
        GetJobReply snapshot;

        Job(SubmitJobRequest request) {
            params = request.getParams();
            snapshot = GetJobReply.newBuilder().setStatus(Validation.ok()).setJobId(request.getJobId())
                .setState(JobState.JOB_STATE_QUEUED).setRevision(1).build();
        }
    }

    public JobManager(Path directory, long stepMillis) {
        this(directory, stepMillis, 32, Validation.MAX_MESSAGE_BYTES - 4096);
    }

    JobManager(Path directory, long stepMillis, int maxWatchers, int maxSnapshotBytes) {
        if (stepMillis < 1 || maxWatchers < 1 || maxSnapshotBytes < 1
                || maxSnapshotBytes > Validation.MAX_MESSAGE_BYTES - 4096) {
            throw new IllegalArgumentException("容量及间隔无效");
        }
        parser = new MockParser(directory);
        this.stepMillis = stepMillis;
        this.maxWatchers = maxWatchers;
        this.maxSnapshotBytes = maxSnapshotBytes;
    }

    public synchronized GetJobReply submit(SubmitJobRequest request) {
        Validation.jobId(request.getJobId());
        if (current != null && request.getJobId().equals(current.snapshot.getJobId())) {
            return current.snapshot;
        }
        if (!request.hasParams()) {
            throw new BusinessException(ErrorCode.ERROR_CODE_MISSING_FIELD, "缺少 params。", "params");
        }
        Validation.params(request.getParams());
        if (closing || (current != null && !Validation.terminal(current.snapshot.getState()))) {
            throw new BusinessException(ErrorCode.ERROR_CODE_SERVER_BUSY, "已有未结束的解析作业。");
        }
        Job job = new Job(request);
        current = job;
        worker.execute(() -> run(job));
        return job.snapshot;
    }

    private Job find(String id) {
        Validation.jobId(id);
        if (current == null || !id.equals(current.snapshot.getJobId())) {
            throw new BusinessException(ErrorCode.ERROR_CODE_JOB_NOT_FOUND,
                "没有该作业，可能已被替换或服务已重启。", "job_id");
        }
        return current;
    }

    public synchronized GetJobReply get(String id) { return find(id).snapshot; }

    public synchronized GetJobReply getCurrent() {
        if (current == null) {
            throw new BusinessException(ErrorCode.ERROR_CODE_JOB_NOT_FOUND, "当前没有作业记录。");
        }
        return current.snapshot;
    }

    public synchronized GetJobReply cancel(String id) {
        Job job = find(id);
        if (Validation.terminal(job.snapshot.getState())) {
            throw new BusinessException(ErrorCode.ERROR_CODE_JOB_ALREADY_FINISHED, "作业已经结束。");
        }
        job.cancel.countDown();
        return job.snapshot;
    }

    public synchronized Registration subscribe(String id, Consumer<GetJobReply> listener,
                                                 Consumer<GetJobReply> initialize) {
        Job job = find(id);
        if (!Validation.terminal(job.snapshot.getState()) && watchers.get() >= maxWatchers) {
            throw new BusinessException(ErrorCode.ERROR_CODE_SERVER_BUSY, "订阅数量达到上限。");
        }
        initialize.accept(job.snapshot);
        if (Validation.terminal(job.snapshot.getState())) {
            return new Registration(this, null, listener, job.snapshot);
        }
        job.listeners.add(listener);
        watchers.incrementAndGet();
        return new Registration(this, job, listener, job.snapshot);
    }

    public int watcherCount() { return watchers.get(); }

    private void update(Job job, Consumer<GetJobReply.Builder> mutation) {
        GetJobReply next;
        List<Consumer<GetJobReply>> listeners;
        synchronized (this) {
            GetJobReply previous = job.snapshot;
            if (Validation.terminal(previous.getState())) { return; }
            GetJobReply.Builder builder = previous.toBuilder();
            if (job.cancel.getCount() == 0) {
                builder.setState(JobState.JOB_STATE_CANCELED);
            } else {
                mutation.accept(builder);
            }
            if (builder.build().equals(previous)) { return; }
            next = builder.setRevision(previous.getRevision() + 1).build();
            int limit = Validation.terminal(next.getState()) ? Validation.MAX_MESSAGE_BYTES - 16 : maxSnapshotBytes;
            if (next.getSerializedSize() > limit) {
                throw new BusinessException(ErrorCode.ERROR_CODE_INTERNAL,
                    "累计快照超过 Demo 容量上限；保留此前列表。");
            }
            job.snapshot = next;
            listeners = new ArrayList<>(job.listeners);
        }
        // 不持有作业锁调用订阅者，避免慢观察者阻塞查询与取消。
        for (Consumer<GetJobReply> listener : listeners) {
            try { listener.accept(next); }
            catch (RuntimeException error) { LOG.log(Level.WARNING, "订阅通知异常", error); }
        }
    }

    private boolean pause(Job job) throws InterruptedException {
        if (job.cancel.await(stepMillis, TimeUnit.MILLISECONDS)) {
            update(job, b -> b.setState(JobState.JOB_STATE_CANCELED));
            return false;
        }
        return true;
    }

    private void run(Job job) {
        try {
            update(job, b -> b.setState(JobState.JOB_STATE_RUNNING).setProgressPercent(0));
            if (!pause(job)) { return; }
            MockParser.ParsedFile file = parser.prepare(job.params);
            update(job, b -> b.setState(JobState.JOB_STATE_READY).setProgressPercent(10).setInitialResult(file.initial));
            if (!pause(job)) { return; }
            JsonArray items = job.params.getLeapEnabled() ? file.leapItems() : new JsonArray();
            long lastEnd = -1;
            long total = Integer.toUnsignedLong(file.initial.getTotalColumns());
            for (int index = 0; index < items.size(); index++) {
                LeapRange leap = parser.leap(items.get(index), lastEnd, total);
                int progress = 10 + (int) ((index + 1L) * 70 / items.size());
                update(job, b -> b.addLeaps(leap).setParsedThroughCol(leap.getEndCol()).setProgressPercent(progress));
                lastEnd = Integer.toUnsignedLong(leap.getEndCol());
                if (!pause(job)) { return; }
            }
            if (items.size() == 0) {
                update(job, b -> b.setProgressPercent(80));
                if (!pause(job)) { return; }
            }
            update(job, b -> b.setState(JobState.JOB_STATE_SUCCEEDED)
                .setProgressPercent(100).setParsedThroughCol((int) (total - 1)));
        } catch (BusinessException error) {
            update(job, b -> b.setState(JobState.JOB_STATE_FAILED).setJobError(error.toStatus()));
        } catch (InterruptedException error) {
            Thread.currentThread().interrupt();
            update(job, b -> b.setState(JobState.JOB_STATE_CANCELED));
        } catch (RuntimeException error) {
            LOG.log(Level.SEVERE, "模拟处理内部异常", error);
            update(job, b -> b.setState(JobState.JOB_STATE_FAILED).setJobError(Status.newBuilder()
                .setCode(ErrorCode.ERROR_CODE_INTERNAL).setMessage("内部异常，请查看服务端日志。")));
        }
    }

    @Override
    public void close() {
        synchronized (this) {
            closing = true;
            if (current != null) { current.cancel.countDown(); }
            worker.shutdownNow();
        }
        try { worker.awaitTermination(5, TimeUnit.SECONDS); }
        catch (InterruptedException error) { Thread.currentThread().interrupt(); }
    }
}
