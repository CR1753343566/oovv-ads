package com.example.laserdemo;

import com.example.laser.v1.*;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CopyOnWriteArraySet;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.function.Consumer;
import java.util.logging.Level;
import java.util.logging.Logger;

/** 有界的内存作业注册表；作业执行不依赖任何 RPC 是否仍在连接。 */
public final class JobManager implements AutoCloseable {
    private static final Logger LOG = Logger.getLogger(JobManager.class.getName());
    private final Map<String, Job> jobs = new LinkedHashMap<>();
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final AtomicInteger watchers = new AtomicInteger();
    private final MockParser parser;
    private final long stepMillis;
    private final int maxJobs;
    private final int maxWatchers;
    private String activeId;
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
                if (job != null && job.listeners.remove(listener)) { manager.watchers.decrementAndGet(); }
            }
        }
    }

    private static final class Job {
        final JobParams params;
        final byte[] digest;
        final CountDownLatch cancel = new CountDownLatch(1);
        final CopyOnWriteArraySet<Consumer<GetJobReply>> listeners = new CopyOnWriteArraySet<>();
        GetJobReply snapshot;

        Job(SubmitJobRequest request) {
            params = request.getParams();
            digest = Validation.sha256(params.toByteArray());
            snapshot = GetJobReply.newBuilder().setStatus(Validation.ok()).setJobId(request.getJobId())
                .setState(JobState.JOB_STATE_QUEUED).setRevision(1).build();
        }
    }

    public JobManager(Path directory, long stepMillis) {
        this(directory, stepMillis, 128, 32);
    }

    public JobManager(Path directory, long stepMillis, int maxJobs, int maxWatchers) {
        if (stepMillis < 1 || maxJobs < 1 || maxWatchers < 1) { throw new IllegalArgumentException("容量及间隔必须为正数"); }
        parser = new MockParser(directory);
        this.stepMillis = stepMillis;
        this.maxJobs = maxJobs;
        this.maxWatchers = maxWatchers;
    }

    public synchronized GetJobReply submit(SubmitJobRequest request) {
        Validation.jobId(request.getJobId());
        if (!request.hasParams()) {
            throw new BusinessException(ErrorCode.ERROR_CODE_MISSING_FIELD, "缺少 params。", "params");
        }
        Job existing = jobs.get(request.getJobId());
        if (existing != null) {
            if (!MessageDigest.isEqual(existing.digest, Validation.sha256(request.getParams().toByteArray()))) {
                throw new BusinessException(ErrorCode.ERROR_CODE_JOB_ID_CONFLICT, "该 ID 已用于不同参数。", "job_id");
            }
            return existing.snapshot;
        }
        Validation.params(request.getParams());
        if (closing || activeId != null || jobs.size() >= maxJobs) {
            throw new BusinessException(ErrorCode.ERROR_CODE_SERVER_BUSY, "已有作业运行或内存记录已满。");
        }
        Job job = new Job(request);
        jobs.put(request.getJobId(), job);
        activeId = request.getJobId();
        worker.execute(() -> run(job));
        return job.snapshot;
    }

    private Job find(String id) {
        Validation.jobId(id);
        Job job = jobs.get(id);
        if (job == null) {
            throw new BusinessException(ErrorCode.ERROR_CODE_JOB_NOT_FOUND, "没有该作业；服务重启不保留记录。", "job_id");
        }
        return job;
    }

    public synchronized GetJobReply get(String id) { return find(id).snapshot; }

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
        initialize.accept(job.snapshot);
        if (Validation.terminal(job.snapshot.getState())) {
            return new Registration(this, null, listener, job.snapshot);
        }
        if (watchers.get() >= maxWatchers) {
            throw new BusinessException(ErrorCode.ERROR_CODE_SERVER_BUSY, "订阅数量达到上限。");
        }
        job.listeners.add(listener);
        watchers.incrementAndGet();
        return new Registration(this, job, listener, job.snapshot);
    }

    public int watcherCount() { return watchers.get(); }

    private void update(Job job, JobState state, Integer progress, JobResult result, Status error) {
        GetJobReply next;
        List<Consumer<GetJobReply>> listeners;
        synchronized (this) {
            GetJobReply current = job.snapshot;
            if (Validation.terminal(current.getState())) { return; }
            JobState target = state == null ? current.getState() : state;
            if (job.cancel.getCount() == 0) {
                target = JobState.JOB_STATE_CANCELED;
                result = null;
                error = null;
            }
            int percent = progress == null ? current.getProgressPercent() : progress;
            if (target == current.getState() && percent == current.getProgressPercent()) { return; }
            GetJobReply.Builder builder = GetJobReply.newBuilder().setStatus(Validation.ok())
                .setJobId(current.getJobId()).setState(target).setProgressPercent(percent)
                .setRevision(current.getRevision() + 1);
            if (result != null) { builder.setResult(result); }
            if (error != null) { builder.setJobError(error); }
            next = builder.build();
            job.snapshot = next;
            listeners = new ArrayList<>(job.listeners);
            if (Validation.terminal(target) && current.getJobId().equals(activeId)) { activeId = null; }
        }
        // 不持有注册表锁调用订阅者，避免慢观察者阻塞 GetJob/CancelJob。
        for (Consumer<GetJobReply> listener : listeners) {
            try { listener.accept(next); }
            catch (RuntimeException errorInListener) { LOG.log(Level.WARNING, "订阅通知异常", errorInListener); }
        }
    }

    private boolean pause(Job job) throws InterruptedException {
        return !job.cancel.await(stepMillis, TimeUnit.MILLISECONDS);
    }

    private void run(Job job) {
        try {
            update(job, JobState.JOB_STATE_RUNNING, null, null, null);
            if (!pause(job)) { update(job, JobState.JOB_STATE_CANCELED, null, null, null); return; }
            JobResult result = parser.parse(job.params);
            for (int progress : new int[] {10, 30, 55, 80, 100}) {
                if (job.cancel.getCount() == 0) { break; }
                update(job, null, progress, null, null);
                if (!pause(job)) { break; }
            }
            update(job, JobState.JOB_STATE_SUCCEEDED, null, result, null);
        } catch (BusinessException error) {
            update(job, JobState.JOB_STATE_FAILED, null, null, error.toStatus());
        } catch (InterruptedException error) {
            Thread.currentThread().interrupt();
            update(job, JobState.JOB_STATE_CANCELED, null, null, null);
        } catch (RuntimeException error) {
            LOG.log(Level.SEVERE, "模拟处理内部异常", error);
            update(job, JobState.JOB_STATE_FAILED, null, null,
                Status.newBuilder().setCode(ErrorCode.ERROR_CODE_INTERNAL).setMessage("内部异常，请查看服务端日志。").build());
        }
    }

    @Override
    public void close() {
        synchronized (this) {
            closing = true;
            for (Job job : jobs.values()) { job.cancel.countDown(); }
            worker.shutdownNow();
        }
        try { worker.awaitTermination(5, TimeUnit.SECONDS); }
        catch (InterruptedException error) { Thread.currentThread().interrupt(); }
    }
}
