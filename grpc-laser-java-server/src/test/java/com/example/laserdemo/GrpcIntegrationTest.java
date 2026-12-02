package com.example.laserdemo;

import com.example.laser.v1.*;
import io.grpc.Context;
import io.grpc.ManagedChannel;
import io.grpc.StatusRuntimeException;
import io.grpc.netty.shaded.io.grpc.netty.GrpcSslContexts;
import io.grpc.netty.shaded.io.grpc.netty.NettyChannelBuilder;
import io.grpc.netty.shaded.io.netty.handler.ssl.SslProvider;
import io.grpc.stub.StreamObserver;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.Iterator;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.TimeUnit;
import org.junit.jupiter.api.*;
import org.junit.jupiter.api.io.TempDir;
import static org.junit.jupiter.api.Assertions.*;

class GrpcIntegrationTest {
    @TempDir static Path temporary;
    private static Path certs;
    private static Path other;
    private static Path wrongName;
    private ServerMain.Running running;
    private final List<ManagedChannel> channels = new ArrayList<>();
    private LaserProcessGrpc.LaserProcessBlockingStub stub;

    @BeforeAll
    static void certificates() throws Exception {
        certs = temporary.resolve("certs");
        other = temporary.resolve("other");
        wrongName = temporary.resolve("wrong-name");
        TestCertificates.generate(certs, "localhost");
        TestCertificates.generate(other, "localhost");
        TestCertificates.generate(wrongName, "not-localhost.invalid");
    }

    @BeforeEach
    void start() throws Exception {
        running = ServerMain.start("127.0.0.1", 0, certs, Paths.get("server_files"), 50, 100, 30);
        stub = LaserProcessGrpc.newBlockingStub(channel(running.port(), certs, certs, true))
            .withDeadlineAfter(5, TimeUnit.SECONDS);
    }

    @AfterEach
    void close() throws Exception {
        for (ManagedChannel channel : channels) {
            channel.shutdownNow();
            channel.awaitTermination(3, TimeUnit.SECONDS);
        }
        if (running != null) { running.close(); }
    }

    private ManagedChannel channel(int port, Path identity, Path trust, boolean clientCert) throws Exception {
        io.grpc.netty.shaded.io.netty.handler.ssl.SslContextBuilder tls = GrpcSslContexts.configure(
            io.grpc.netty.shaded.io.netty.handler.ssl.SslContextBuilder.forClient(), SslProvider.JDK)
            .protocols("TLSv1.2").trustManager(trust.resolve("ca.crt").toFile());
        if (clientCert) {
            tls.keyManager(identity.resolve("client.crt").toFile(), identity.resolve("client.key").toFile());
        }
        ManagedChannel channel = NettyChannelBuilder.forAddress("127.0.0.1", port).sslContext(tls.build()).build();
        channels.add(channel);
        return channel;
    }

    private List<WatchJobEvent> watch(String id) {
        List<WatchJobEvent> result = new ArrayList<>();
        Iterator<WatchJobEvent> events = stub.withDeadlineAfter(5, TimeUnit.SECONDS)
            .watchJob(WatchJobRequest.newBuilder().setJobId(id).build());
        events.forEachRemaining(result::add);
        return result;
    }

    @Test
    void realMtlsSubmitWatchAndResult() {
        assertTrue(stub.getServerInfo(GetServerInfoRequest.getDefaultInstance()).getServerVersion().contains("simulation-only"));
        SubmitJobRequest request = TestRequests.request();
        assertEquals(ErrorCode.ERROR_CODE_OK, stub.submitJob(request).getStatus().getCode());
        List<WatchJobEvent> events = watch(request.getJobId());
        assertEquals(WatchJobEventType.WATCH_JOB_EVENT_TYPE_SNAPSHOT, events.get(0).getEventType());
        GetJobReply last = events.get(events.size() - 1).getSnapshot();
        assertEquals(JobState.JOB_STATE_SUCCEEDED, last.getState());
        assertEquals(12000, last.getInitialResult().getTotalColumns());
        assertEquals(2, last.getLeapsCount());
        assertTrue(events.stream().anyMatch(e -> e.getSnapshot().getState() == JobState.JOB_STATE_READY));
        assertTrue(events.stream().anyMatch(e -> e.getSnapshot().getLeapsCount() == 1));
        assertEquals("1.2", stub.getServerInfo(GetServerInfoRequest.getDefaultInstance()).getApiVersion());
        assertEquals(request.getJobId(), stub.getCurrentJob(GetCurrentJobRequest.getDefaultInstance()).getJobId());
        long version = 0;
        for (WatchJobEvent event : events) {
            assertTrue(event.getSnapshot().getRevision() >= version);
            version = event.getSnapshot().getRevision();
        }
        assertEquals(1, watch(request.getJobId()).size());
    }

    @Test
    void missingJobReturnsOneErrorSnapshot() {
        List<WatchJobEvent> events = watch(UUID.randomUUID().toString());
        assertEquals(1, events.size());
        assertEquals(ErrorCode.ERROR_CODE_JOB_NOT_FOUND, events.get(0).getSnapshot().getStatus().getCode());
    }

    @Test
    void heartbeatAndCancel() throws Exception {
        if (running != null) { running.close(); }
        running = ServerMain.start("127.0.0.1", 0, certs, Paths.get("server_files"), 500, 100, 30);
        ManagedChannel connection = channel(running.port(), certs, certs, true);
        stub = LaserProcessGrpc.newBlockingStub(connection).withDeadlineAfter(5, TimeUnit.SECONDS);
        SubmitJobRequest request = TestRequests.request();
        stub.submitJob(request);
        LinkedBlockingQueue<WatchJobEvent> events = new LinkedBlockingQueue<>();
        CountDownLatch done = new CountDownLatch(1);
        List<Throwable> errors = new java.util.concurrent.CopyOnWriteArrayList<>();
        LaserProcessGrpc.newStub(connection).watchJob(WatchJobRequest.newBuilder().setJobId(request.getJobId()).build(),
            new StreamObserver<WatchJobEvent>() {
                public void onNext(WatchJobEvent value) { events.add(value); }
                public void onError(Throwable error) { errors.add(error); done.countDown(); }
                public void onCompleted() { done.countDown(); }
            });
        boolean heartbeat = false;
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(2);
        while (System.nanoTime() < deadline && !heartbeat) {
            WatchJobEvent event = events.poll(1, TimeUnit.SECONDS);
            assertNotNull(event);
            heartbeat = event.getEventType() == WatchJobEventType.WATCH_JOB_EVENT_TYPE_HEARTBEAT;
        }
        assertTrue(heartbeat);
        assertEquals(ErrorCode.ERROR_CODE_OK, stub.cancelJob(CancelJobRequest.newBuilder().setJobId(request.getJobId()).build())
            .getStatus().getCode());
        assertTrue(done.await(3, TimeUnit.SECONDS));
        assertTrue(errors.isEmpty());
        assertEquals(JobState.JOB_STATE_CANCELED,
            stub.getJob(GetJobRequest.newBuilder().setJobId(request.getJobId()).build()).getState());
    }

    @Test
    void disconnectOnlyCancelsSubscription() throws Exception {
        ManagedChannel connection = channel(running.port(), certs, certs, true);
        SubmitJobRequest request = TestRequests.request();
        stub.submitJob(request);
        CountDownLatch first = new CountDownLatch(1);
        Context.CancellableContext context = Context.current().withCancellation();
        try {
            context.run(() -> LaserProcessGrpc.newStub(connection).watchJob(
                WatchJobRequest.newBuilder().setJobId(request.getJobId()).build(), new StreamObserver<WatchJobEvent>() {
                    public void onNext(WatchJobEvent value) { first.countDown(); }
                    public void onError(Throwable error) { }
                    public void onCompleted() { }
                }));
            assertTrue(first.await(2, TimeUnit.SECONDS));
        } finally {
            context.cancel(null);
        }
        List<WatchJobEvent> resumed = watch(request.getJobId());
        assertEquals(JobState.JOB_STATE_SUCCEEDED, resumed.get(resumed.size() - 1).getSnapshot().getState());
    }

    @Test
    void noClientCertificateRejected() throws Exception {
        LaserProcessGrpc.LaserProcessBlockingStub invalid = LaserProcessGrpc.newBlockingStub(
            channel(running.port(), certs, certs, false)).withDeadlineAfter(2, TimeUnit.SECONDS);
        assertThrows(StatusRuntimeException.class, () -> invalid.getServerInfo(GetServerInfoRequest.getDefaultInstance()));
    }

    @Test
    void foreignClientAndUntrustedServerRejected() throws Exception {
        LaserProcessGrpc.LaserProcessBlockingStub foreign = LaserProcessGrpc.newBlockingStub(
            channel(running.port(), other, certs, true)).withDeadlineAfter(2, TimeUnit.SECONDS);
        assertThrows(StatusRuntimeException.class, () -> foreign.getServerInfo(GetServerInfoRequest.getDefaultInstance()));
        LaserProcessGrpc.LaserProcessBlockingStub untrusted = LaserProcessGrpc.newBlockingStub(
            channel(running.port(), certs, other, true)).withDeadlineAfter(2, TimeUnit.SECONDS);
        assertThrows(StatusRuntimeException.class, () -> untrusted.getServerInfo(GetServerInfoRequest.getDefaultInstance()));
    }

    @Test
    void hostnameMismatchRejected() throws Exception {
        try (ServerMain.Running bad = ServerMain.start("127.0.0.1", 0, wrongName, Paths.get("server_files"), 50, 100, 30)) {
            LaserProcessGrpc.LaserProcessBlockingStub invalid = LaserProcessGrpc.newBlockingStub(
                channel(bad.port(), wrongName, wrongName, true)).withDeadlineAfter(2, TimeUnit.SECONDS);
            assertThrows(StatusRuntimeException.class, () -> invalid.getServerInfo(GetServerInfoRequest.getDefaultInstance()));
        }
    }

    @Test
    void refusesCertificateOverwrite() throws Exception {
        byte[] original = Files.readAllBytes(certs.resolve("ca.crt"));
        assertThrows(java.nio.file.FileAlreadyExistsException.class, () -> TestCertificates.generate(certs, "localhost"));
        assertArrayEquals(original, Files.readAllBytes(certs.resolve("ca.crt")));
    }
}
