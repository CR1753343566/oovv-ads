package com.example.laserdemo;

import io.grpc.Server;
import io.grpc.netty.shaded.io.grpc.netty.GrpcSslContexts;
import io.grpc.netty.shaded.io.grpc.netty.NettyServerBuilder;
import io.grpc.netty.shaded.io.netty.handler.ssl.ClientAuth;
import io.grpc.netty.shaded.io.netty.handler.ssl.SslProvider;
import io.grpc.netty.shaded.io.netty.handler.ssl.SslContextBuilder;
import java.net.InetSocketAddress;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;

/** 独立 Java 8+ mTLS 服务端入口，默认仅绑定回环地址。 */
public final class ServerMain {
    private ServerMain() { }

    public static final class Running implements AutoCloseable {
        final Server server;
        final JobManager jobs;
        private final ExecutorService rpcExecutor;
        private final ScheduledThreadPoolExecutor scheduler;
        private final AtomicBoolean closed = new AtomicBoolean();

        Running(Server server, JobManager jobs, ExecutorService rpcExecutor, ScheduledThreadPoolExecutor scheduler) {
            this.server = server;
            this.jobs = jobs;
            this.rpcExecutor = rpcExecutor;
            this.scheduler = scheduler;
        }

        public int port() { return server.getPort(); }

        @Override
        public void close() {
            if (!closed.compareAndSet(false, true)) { return; }
            server.shutdown();
            try {
                if (!server.awaitTermination(3, TimeUnit.SECONDS)) {
                    server.shutdownNow();
                    server.awaitTermination(3, TimeUnit.SECONDS);
                }
            } catch (InterruptedException error) {
                Thread.currentThread().interrupt();
                server.shutdownNow();
            } finally {
                jobs.close();
                scheduler.shutdownNow();
                rpcExecutor.shutdownNow();
            }
        }
    }

    public static Running start(String host, int port, Path certs, Path files, long stepMillis,
                                long heartbeatMillis, long progressMillis) throws Exception {
        if (!"127.0.0.1".equals(host) && !"::1".equals(host)) {
            throw new IllegalArgumentException("本 Demo 仅允许回环监听。");
        }
        if (port < 0 || port > 65535 || !Files.isDirectory(files)) {
            throw new IllegalArgumentException("端口或固定文件目录无效。");
        }
        JobManager jobs = new JobManager(files, stepMillis);
        ScheduledThreadPoolExecutor scheduler = new ScheduledThreadPoolExecutor(2);
        scheduler.setRemoveOnCancelPolicy(true);
        ExecutorService rpcExecutor = Executors.newFixedThreadPool(8);
        Server server = null;
        try {
            server = NettyServerBuilder.forAddress(new InetSocketAddress(host, port))
                .sslContext(GrpcSslContexts.configure(
                    SslContextBuilder.forServer(certs.resolve("server.crt").toFile(), certs.resolve("server.key").toFile()),
                    SslProvider.JDK).protocols("TLSv1.2")
                    .trustManager(certs.resolve("ca.crt").toFile()).clientAuth(ClientAuth.REQUIRE).build())
                .executor(rpcExecutor).maxInboundMessageSize(Validation.MAX_MESSAGE_BYTES)
                .keepAliveTime(60, TimeUnit.SECONDS).keepAliveTimeout(20, TimeUnit.SECONDS)
                .permitKeepAliveTime(60, TimeUnit.SECONDS).permitKeepAliveWithoutCalls(false)
                .addService(new LaserService(jobs, scheduler, heartbeatMillis, progressMillis)).build();
            server.start();
            return new Running(server, jobs, rpcExecutor, scheduler);
        } catch (Exception error) {
            if (server != null) { server.shutdownNow(); }
            jobs.close();
            scheduler.shutdownNow();
            rpcExecutor.shutdownNow();
            throw error;
        }
    }

    private static Map<String, String> options(String[] args) {
        Set<String> allowed = new HashSet<>(Arrays.asList("--host", "--port", "--cert-dir", "--data-dir", "--step-delay"));
        Map<String, String> result = new HashMap<>();
        if ((args.length & 1) != 0) { throw new IllegalArgumentException("参数须为 --名称 值 成对提供。"); }
        for (int index = 0; index < args.length; index += 2) {
            if (!allowed.contains(args[index]) || result.put(args[index], args[index + 1]) != null) {
                throw new IllegalArgumentException("未知或重复参数：" + args[index]);
            }
        }
        return result;
    }

    public static void main(String[] args) {
        try {
            if (args.length == 1 && "--help".equals(args[0])) {
                System.out.println("--host 127.0.0.1 --port 50052 --cert-dir certs --data-dir server_files --step-delay 0.4");
                System.out.println("生成专用测试身份：--generate-certs <全新目录>");
                return;
            }
            if (args.length == 2 && "--generate-certs".equals(args[0])) {
                TestCertificates.generate(Paths.get(args[1]), "localhost");
                System.out.println("已生成测试证书，仅限 Demo，私钥未加密；请限制 Windows 目录 ACL。");
                return;
            }
            Map<String, String> options = options(args);
            int port = Integer.parseInt(options.getOrDefault("--port", "50052"));
            double seconds = Double.parseDouble(options.getOrDefault("--step-delay", "0.4"));
            if (port < 1 || port > 65535 || !Double.isFinite(seconds) || seconds < 0.001 || seconds > 60) {
                throw new IllegalArgumentException("端口须为 1～65535，阶段间隔须为 0.001～60 秒。");
            }
            Running running = start(options.getOrDefault("--host", "127.0.0.1"), port,
                Paths.get(options.getOrDefault("--cert-dir", "certs")),
                Paths.get(options.getOrDefault("--data-dir", "server_files")), Math.round(seconds * 1000), 10_000, 500);
            Runtime.getRuntime().addShutdownHook(new Thread(running::close, "laser-demo-shutdown"));
            System.out.println("Java mTLS 服务已启动，端口 " + running.port() + "；协议 1.2；累计全量快照；仅模拟，无真实设备。");
            System.out.println("速度仍按当前协议 speed_rpm；Ctrl+C 停止服务，仅保留当前一条记录，重启不保留。");
            try { running.server.awaitTermination(); }
            finally { running.close(); }
        } catch (Exception error) {
            System.err.println("启动/证书生成失败：" + error.getMessage());
            System.exit(1);
        }
    }
}
