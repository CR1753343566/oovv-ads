package com.example.laserdemo;

import com.example.laser.v1.*;
import io.grpc.stub.ServerCallStreamObserver;
import io.grpc.stub.StreamObserver;
import java.util.concurrent.ScheduledExecutorService;
import java.util.function.Supplier;
import java.util.logging.Level;
import java.util.logging.Logger;

/** 六个 RPC 共享同一个作业注册表；流本身不启动或停止作业。 */
public final class LaserService extends LaserProcessGrpc.LaserProcessImplBase {
    private static final Logger LOG = Logger.getLogger(LaserService.class.getName());
    private final JobManager jobs;
    private final ScheduledExecutorService scheduler;
    private final long heartbeatMillis;
    private final long progressMillis;

    public LaserService(JobManager jobs, ScheduledExecutorService scheduler) {
        this(jobs, scheduler, 10_000, 500);
    }

    public LaserService(JobManager jobs, ScheduledExecutorService scheduler, long heartbeatMillis, long progressMillis) {
        if (progressMillis < 1 || heartbeatMillis < progressMillis) {
            throw new IllegalArgumentException("心跳间隔必须不小于正的进度窗口");
        }
        this.jobs = jobs;
        this.scheduler = scheduler;
        this.heartbeatMillis = heartbeatMillis;
        this.progressMillis = progressMillis;
    }

    private static <T> void respond(StreamObserver<T> observer, Supplier<T> action) {
        try {
            observer.onNext(action.get());
            observer.onCompleted();
        } catch (RuntimeException error) {
            LOG.log(Level.WARNING, "RPC 内部异常", error);
            observer.onError(io.grpc.Status.INTERNAL.withDescription("服务内部异常，请查看服务端日志。").asRuntimeException());
        }
    }

    @Override
    public void getServerInfo(GetServerInfoRequest request, StreamObserver<GetServerInfoReply> observer) {
        respond(observer, () -> GetServerInfoReply.newBuilder().setServerVersion("java-demo/1.2-simulation-only")
            .setApiVersion("1.2").setMaxMessageBytes(Validation.MAX_MESSAGE_BYTES)
            .addSupportedImageFormats("laser-process-mock-v1 (NOT a real image format)").build());
    }

    @Override
    public void submitJob(SubmitJobRequest request, StreamObserver<SubmitJobReply> observer) {
        respond(observer, () -> {
            try {
                GetJobReply job = jobs.submit(request);
                return SubmitJobReply.newBuilder().setStatus(job.getStatus()).setJobId(job.getJobId())
                    .setState(job.getState()).build();
            } catch (BusinessException error) {
                return SubmitJobReply.newBuilder().setStatus(error.toStatus()).setJobId(request.getJobId()).build();
            }
        });
    }

    @Override
    public void getJob(GetJobRequest request, StreamObserver<GetJobReply> observer) {
        respond(observer, () -> {
            try { return jobs.get(request.getJobId()); }
            catch (BusinessException error) {
                return GetJobReply.newBuilder().setStatus(error.toStatus()).setJobId(request.getJobId()).build();
            }
        });
    }

    @Override
    public void getCurrentJob(GetCurrentJobRequest request, StreamObserver<GetJobReply> observer) {
        respond(observer, () -> {
            try { return jobs.getCurrent(); }
            catch (BusinessException error) {
                return GetJobReply.newBuilder().setStatus(error.toStatus()).build();
            }
        });
    }

    @Override
    public void cancelJob(CancelJobRequest request, StreamObserver<CancelJobReply> observer) {
        respond(observer, () -> {
            try {
                GetJobReply job = jobs.cancel(request.getJobId());
                return CancelJobReply.newBuilder().setStatus(Validation.ok()).setState(job.getState()).build();
            } catch (BusinessException error) {
                return CancelJobReply.newBuilder().setStatus(error.toStatus()).build();
            }
        });
    }

    @Override
    public void watchJob(WatchJobRequest request, StreamObserver<WatchJobEvent> response) {
        ServerCallStreamObserver<WatchJobEvent> observer = (ServerCallStreamObserver<WatchJobEvent>) response;
        WatchSubscription subscription = new WatchSubscription(observer, scheduler, heartbeatMillis, progressMillis);
        try {
            JobManager.Registration registered = jobs.subscribe(request.getJobId(), subscription::publish, subscription::initialize);
            subscription.start(registered);
        } catch (BusinessException error) {
            subscription.cancel();
            respond(observer, () -> WatchJobEvent.newBuilder()
                .setEventType(WatchJobEventType.WATCH_JOB_EVENT_TYPE_SNAPSHOT)
                .setSnapshot(GetJobReply.newBuilder().setJobId(request.getJobId()).setStatus(error.toStatus()))
                .build());
        } catch (RuntimeException error) {
            subscription.cancel();
            LOG.log(Level.WARNING, "订阅创建异常", error);
            observer.onError(io.grpc.Status.INTERNAL.withDescription("无法创建订阅。").asRuntimeException());
        }
    }
}
