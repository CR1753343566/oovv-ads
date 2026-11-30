package com.example.laserdemo;

import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardOpenOption;
import java.nio.file.attribute.PosixFilePermissions;
import java.security.KeyStore;
import java.security.PrivateKey;
import java.security.cert.Certificate;
import java.security.cert.CertificateFactory;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Base64;
import java.util.Comparator;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.TimeUnit;
import java.util.stream.Stream;

/** 仅依赖 JDK/keytool 的测试证书生成器；不覆盖目录，不保存 CA 私钥。 */
public final class TestCertificates {
    private TestCertificates() { }

    private static Path keytool() throws IOException {
        String executable = System.getProperty("os.name").toLowerCase(java.util.Locale.ROOT).contains("win")
            ? "keytool.exe" : "keytool";
        Path home = Paths.get(System.getProperty("java.home"));
        Path candidate = home.resolve("bin").resolve(executable);
        if (!Files.isRegularFile(candidate) && home.getParent() != null) {
            candidate = home.getParent().resolve("bin").resolve(executable);
        }
        if (!Files.isRegularFile(candidate)) { throw new IOException("需要含 keytool 的完整 JDK。"); }
        return candidate;
    }

    private static void command(Path directory, Path store, String password, String... arguments) throws Exception {
        List<String> command = new ArrayList<>();
        command.add(keytool().toString());
        command.addAll(Arrays.asList(arguments));
        command.addAll(Arrays.asList("-keystore", store.toString(), "-storetype", "PKCS12",
            "-storepass", password, "-keypass", password));
        Path log = directory.resolve("keytool.log");
        Process process = new ProcessBuilder(command).redirectErrorStream(true).redirectOutput(log.toFile()).start();
        if (!process.waitFor(60, TimeUnit.SECONDS)) {
            process.destroyForcibly();
            process.waitFor(10, TimeUnit.SECONDS);
            throw new IOException("keytool 超时。");
        }
        if (process.exitValue() != 0) {
            // 不打印命令行，避免将临时密钥库口令带进应用日志。
            throw new IOException("keytool 失败：" + new String(Files.readAllBytes(log), java.nio.charset.Charset.defaultCharset()));
        }
    }

    private static void pem(Path path, String label, byte[] value, boolean privateKey) throws IOException {
        if (privateKey && Files.getFileStore(path.getParent()).supportsFileAttributeView("posix")) {
            Files.createFile(path, PosixFilePermissions.asFileAttribute(PosixFilePermissions.fromString("rw-------")));
        } else {
            Files.createFile(path);
        }
        String encoded = Base64.getMimeEncoder(64, new byte[] {'\n'}).encodeToString(value);
        String text = "-----BEGIN " + label + "-----\n" + encoded + "\n-----END " + label + "-----\n";
        Files.write(path, text.getBytes(StandardCharsets.US_ASCII), StandardOpenOption.WRITE);
    }

    public static void generate(Path output, String serverName) throws Exception {
        // 明确使用独占目录，不支持原地重签发或覆盖旧身份。
        Files.createDirectory(output);
        Path work = Files.createTempDirectory("laser-demo-keytool-");
        String password = UUID.randomUUID().toString();
        try {
            Path store = work.resolve("identities.p12");
            command(work, store, password, "-genkeypair", "-alias", "ca", "-dname", "CN=Laser Demo Test CA",
                "-keyalg", "RSA", "-keysize", "2048", "-sigalg", "SHA256withRSA", "-validity", "365",
                "-ext", "BC:critical=ca:true,pathlen:0", "-ext", "KU:critical=keyCertSign,cRLSign", "-noprompt");
            for (String alias : new String[] {"server", "client"}) {
                String name = alias.equals("server") ? serverName : "laser-demo-client";
                command(work, store, password, "-genkeypair", "-alias", alias, "-dname", "CN=" + name,
                    "-keyalg", "RSA", "-keysize", "2048", "-sigalg", "SHA256withRSA", "-validity", "30", "-noprompt");
                Path csr = work.resolve(alias + ".csr");
                Path signed = work.resolve(alias + ".der");
                command(work, store, password, "-certreq", "-alias", alias, "-file", csr.toString());
                List<String> signing = new ArrayList<>(Arrays.asList("-gencert", "-alias", "ca",
                    "-infile", csr.toString(), "-outfile", signed.toString(), "-validity", "30",
                    "-sigalg", "SHA256withRSA", "-ext", "BC:critical=ca:false",
                    "-ext", "KU:critical=digitalSignature,keyEncipherment",
                    "-ext", "EKU=" + (alias.equals("server") ? "serverAuth" : "clientAuth")));
                if (alias.equals("server")) {
                    signing.add("-ext");
                    signing.add("SAN=dns:" + serverName + (serverName.equals("localhost") ? ",ip:127.0.0.1,ip:::1" : ""));
                }
                command(work, store, password, signing.toArray(new String[0]));
                KeyStore keys = KeyStore.getInstance("PKCS12");
                try (InputStream stream = Files.newInputStream(store)) { keys.load(stream, password.toCharArray()); }
                PrivateKey key = (PrivateKey) keys.getKey(alias, password.toCharArray());
                Certificate certificate;
                try (InputStream stream = Files.newInputStream(signed)) {
                    certificate = CertificateFactory.getInstance("X.509").generateCertificate(stream);
                }
                pem(output.resolve(alias + ".key"), "PRIVATE KEY", key.getEncoded(), true);
                pem(output.resolve(alias + ".crt"), "CERTIFICATE", certificate.getEncoded(), false);
                if (alias.equals("server")) {
                    pem(output.resolve("ca.crt"), "CERTIFICATE", keys.getCertificate("ca").getEncoded(), false);
                }
            }
        } finally {
            // 仅清理本工具自己创建的临时目录，绝不递归删除输出目录或用户数据。
            try (Stream<Path> paths = Files.walk(work)) {
                Path[] ordered = paths.sorted(Comparator.reverseOrder()).toArray(Path[]::new);
                for (Path path : ordered) { Files.deleteIfExists(path); }
            }
        }
    }

    public static void main(String[] args) throws Exception {
        if (args.length != 1) { throw new IllegalArgumentException("用法：TestCertificates <全新输出目录>"); }
        generate(Paths.get(args[0]), "localhost");
    }
}
