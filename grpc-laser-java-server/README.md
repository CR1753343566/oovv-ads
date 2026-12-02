# Java Maven 激光解析服务端 Demo（v1.2）

独立的 Java 8+ Maven 工程，使用 gRPC Java、Protobuf、Netty mTLS，与 Python 客户端使用相同的 v1.2 线协议。**只演示通信，不连接 PLC，不执行激光、运动或安全控制。** 默认回环端口为 **50052**，Python 服务端默认使用 50051。

## 1. 构建与 IDE 调试

在本目录执行：

```powershell
mvn -o test
mvn -o package
```

`-o` 使用本机缓存，不下载依赖。缓存不全时会明确失败；需要联网下载时由你决定是否去掉 `-o`。本次未增加依赖或修改 Maven 配置。工程使用 Java 8 编译，需要支持 ALPN 的较新 JDK 8（本机 8u392 符合），也可选受维护的较新 JDK。

Maven 自动从 `src/main/proto/laser_process.proto` 生成消息及 `LaserProcessGrpc`，源码位于 `target/generated-sources/protobuf/java` 和 `target/generated-sources/protobuf/grpc-java`，不手改、不提交。

产物保持原 Maven 版本号，**JAR 名字中的 0.2.0 不代表接口版本**；`GetServerInfo.api_version` 为 `1.2`：

```text
target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar
```

IDEA 中直接打开本目录的 `pom.xml`，重新加载 Maven，执行一次 `compile` 后运行或调试 `com.example.laserdemo.ServerMain.main` 即可，**不必先打包，也不依赖 Spring Boot**。工作目录设置为本工程目录；断点可放在 `LaserService.submitJob`、`JobManager.run`、`MockParser.prepare/leap`。

## 2. 协议源与同步

唯一业务契约在 [Python Demo 的 v1.2 协议](../grpc-engraving-demo/proto/laser_process_v1.2.proto)，语义见 [处理接口说明V1.2](../grpc-engraving-demo/proto/处理接口说明V1.2.md)。Java 副本只增加 `java_package/java_multiple_files/java_outer_classname` 三项生成选项。

从仓库根目录同步后重新编译：

```powershell
.\grpc-engraving-demo\.venv\Scripts\python.exe .\grpc-engraving-demo\generate_proto.py --overwrite --sync-java
mvn -o -f .\grpc-laser-java-server\pom.xml compile
```

## 3. 准备 mTLS 身份

方式 A：仅用 JDK，在本目录执行：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar --generate-certs certs
```

工具调用当前 JDK 的 keytool，无需 Python/OpenSSL，生成 `ca.crt/server.crt/server.key/client.crt/client.key`。

- 只接受全新目录，不覆盖已有身份。
- CA 有效期 365 天，叶证书 30 天；服务端 SAN 含 localhost、127.0.0.1、::1，双方分别具备 serverAuth/clientAuth 用途。
- PKCS#8 测试私钥未加密，Windows 应限制目录 ACL；不得提交或用于生产。
- CA 私钥只存在于临时密钥库中，不支持原 CA 原地续签；更新时生成全新目录并让两端一起切换。
- 生成失败可能留下不完整目录，排查后使用另一个新目录，不直接覆盖。

方式 B：复用已有有效的 Python Demo 证书：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar --cert-dir ../grpc-engraving-demo/certs
```

不能混用不同 CA 的身份与信任根。

## 4. 启动与 Python 客户端

本目录启动 Java 服务端：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar --host 127.0.0.1 --port 50052 --cert-dir certs --data-dir server_files --step-delay 0.4
```

仅允许回环监听，无明文模式，不关闭主机名或证书校验。`step-delay` 为每阶段模拟等待秒数，范围 0.001～60；使用 12 可观察默认约 10 秒的业务心跳。Ctrl+C 关闭服务，内存记录丢失。

另开终端，在 Python Demo 目录执行：

```powershell
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action info
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action current
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --mode offset
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action watch --job-id <job_id>
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action cancel --job-id <job_id>
```

Java 复用 Python 的证书时，省略 `--cert-dir`。其他客户端操作、默认策略及终态文件见 [Python README](../grpc-engraving-demo/README.md)。

## 5. v1.2 实现行为

- 六个 RPC：`GetServerInfo/SubmitJob/WatchJob/GetJob/GetCurrentJob/CancelJob`；版本为 `java-demo/1.2-simulation-only` 和 API `1.2`。
- 只保留当前作业或最近一个终态记录。相同当前 ID 忽略本次参数，直接返回原作业，即使 params 未传或无效。
- 新 ID 先校验再检查忙碌，非终态期间拒绝新作业 `3003`；仅接受新作业后替换旧终态。旧 ID 无历史防重，查询不到返回 `3001`。
- `QUEUED → RUNNING → READY → SUCCEEDED`。READY 先发布不可变的 `initial_result`，之后逐次发布 `[A] → [A,B]` 累计全量蛙跳。
- 列号为 0 起始、闭区间、作业绝对列号。范围完整、升序、不重叠、不越界，只在末尾追加。失败或取消保留此前已发布的数据。
- 进度、解析列号均可省略；若提供解析位置，不再在该范围内补插蛙跳。Demo 成功时提供末列位置，但客户端不将该可选字段强制化。
- 订阅首条为原子取得的完整 SNAPSHOT，后续状态/启动参数/列表变化及时发送；其他更新按默认 500 ms 窗口合并，定时补发。
- 每个订阅仅保留初始和最新完整快照，使用 `isReady/onReady` 背压，唤醒任务有界；慢订阅允许跳过中间版本，不丢累计前缀和最终状态。
- 约 10 秒无其他发送则发完整 HEARTBEAT，不递增 revision。终态发送后结束流；晚订阅只发一个终态 SNAPSHOT。
- 最多 32 个活跃订阅；RPC、解析、订阅调度使用独立执行器。不在作业锁内通知观察者。
- 取消订阅不取消解析。CancelJob 只接受取消请求，最终以 CANCELED 为准，不代表设备停机。
- 消息及模拟文件上限 1 MiB；非终态快照预留 4096 字节错误空间。超限 `FAILED/9000`，保留此前完整前缀，不截断。
- HTTP/2 keepalive 为 60 秒 / ACK 超时 20 秒，不允许无 RPC 的持续 PING。
- 两端信任 CA，服务端强制客户端证书。共享作业命名空间，未实现用户/设备级授权。

## 6. 模拟边界

两种 Demo 的缺省策略一致：未提供的可选布尔值按 false，噪点阈值按 0。双光必须明确提供 `offset_mm`，Python CLI 快捷样例补 0 仅是演示值。DPI、尺寸、rpm、编码器线数的正值校验也是 Demo 策略，不冒充已确认工艺范围。

`server_files/demo.mock.json` 是人工数据：一次读取 JSON，再分阶段发布启动参数和确认蛙跳，不是真实图像分块解析。双光共用一个文件，总列数和 OFFSET 列数来自样例，仅 Advance 和线速度使用协议公式。支持 Unicode 直接文件名，拒绝路径、目录穿越及越界链接。

曲线只校验非空和小写 SHA-256；噪点、测试步进、真实 OFFSET、曲线映射及数据保存不执行。速度按协议使用 r/min；延迟物理单位仍待工艺确认。解析成功不等于 PLC 已雕刻完成，也不是启动许可。

## 7. 测试

```powershell
mvn -o test
```

覆盖单记录替换、幂等优先级、GetCurrentJob、READY/累计列表、失败与取消保留前缀、容量、参数与曲线、背压合并、限频定时补发、心跳、真实 mTLS 与证书负例。测试的流 deadline 仅防止测试挂起，不代表正式 WatchJob 应设置短总 deadline。

跨语言联调脚本（在 Python Demo 目录，先完成 Maven package）：

```powershell
$env:PYTHONPATH = (Get-Location).Path
.\.venv\Scripts\python.exe tests/java_interop.py
```

脚本用临时身份和回环端口启动 Java JAR，实际运行 Python 客户端，检查累计快照、终态保存、同 ID 无参数、记录替换、重订阅和取消。结束时关闭自己启动的 Java 进程，不触及已有服务。

2026-12-02 实际验证：离线 `mvn -o -B -f grpc-laser-java-server/pom.xml package` 完成，**26 项测试全部通过（14 项作业管理、4 项订阅调度、8 项真实 mTLS 集成）**，`BUILD SUCCESS`，最新 JAR 已打包。Python 客户端到 Java 服务端的真实 mTLS 联调也通过。Shade 打包仍有模块描述及重复资源警告，不是零警告构建；跨语言脚本曾出现 gRPC 退出清理超时日志，业务断言通过且退出码为 0，尚未单独定位该日志。未新增或在线安装依赖。

JDK TLS 配置保持 `GrpcSslContexts.configure(SslContextBuilder..., SslProvider.JDK)`，同时设置 provider 与 ALPN，避免残留 JDK 不支持的 NPN_AND_ALPN 配置。

## 8. 源码入口

- `ServerMain`：TLS、监听、保活、启动和关闭。
- `LaserService`：六个 RPC。
- `JobManager`：单记录、幂等、解析推进、取消与版本。
- `WatchSubscription`：完整快照合并、限频、心跳与背压。
- `MockParser`：有界文件读取、启动参数、逐项蛙跳确认。
- `Validation/BusinessException`：结构校验与业务状态。
- `TestCertificates`：仅依赖 JDK 的测试身份工具。

跨机器部署需另行确认监听地址、SAN、网络访问、证书生命周期与任务授权，不直接开放所有网卡。
