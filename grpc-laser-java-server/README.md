# Java Maven 激光解析服务端 Demo

独立 Maven 工程，使用 Java 8+、gRPC Java、Protobuf 和 Netty mTLS，实现与现有 Python 客户端兼容的模拟服务端。

**仅用于通信演示；不连接 PLC，不执行。** 默认回环端口为 **50052**，避免与 Python 服务端默认的 50051 冲突。

## 1. 构建

本机检查到 OpenJDK 8u392、Maven 3.6.3。工程按 Java 8 编译，依赖锁定为 Demo 基线，不代表生产维护版本建议。需要支持 ALPN 的较新 JDK 8（本机版本符合这一版本条件），也可使用较新的受维护 JDK。传输使用 JDK TLS 提供器，固定 TLS 1.2，不依赖 OpenSSL 安装或 native tcnative。

在仓库根目录的 PowerShell 中：

```powershell
cd .\grpc-laser-java-server
mvn test
mvn package
```

**首次在线执行 Maven 会下载构建插件和依赖，请在你允许下载时手动运行。** 本次没有在线构建、安装依赖或修改你的 Maven 配置；会沿用你已有的 Maven 仓库/镜像设置。

Maven 自动执行：

```text
src/main/proto/laser_process.proto
    → protoc 生成消息/枚举 Java 类
    → protoc-gen-grpc-java 生成 LaserProcessGrpc.java
    → 编译源码与生成代码
    → JUnit 测试
    → 打包可运行的依赖合并 JAR
```

产物：

```text
target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar
```

生成类位于 `target/generated-sources/protobuf/`，不手改、不提交。运行目录默认为本工程目录；数据及证书路径是相对于当前工作目录，而不是 JAR 所在目录。

## 2. 准备 mTLS 测试身份

可选择以下一种方式，不要混用不同 CA 签发的身份与信任根。

### 方式 A：独立使用 JDK 生成

构建完成后：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar --generate-certs certs
```

不依赖 Python、cryptography 或 OpenSSL CLI。工具调用当前 JDK 的 keytool，在临时目录中创建 CA 与两端身份，然后导出：

```text
certs/ca.crt
certs/server.crt
certs/server.key
certs/client.crt
certs/client.key
```

- 只接受全新的输出目录，不覆盖已有文件，也不递归删除输出目录。
- CA 有效期 365 天，叶证书 30 天；服务端 SAN 包含 localhost、127.0.0.1 和 ::1，分别有 serverAuth/clientAuth 用途。
- 私钥为未加密 PKCS#8 测试密钥。POSIX 创建时限制为 0600；Windows 请限制目录 ACL。
- CA 私钥仅在临时密钥库中使用，工具结束时清理；不支持使用原 CA 原地续签。换身份请新建目录，并让两端同时切换。
- 生成失败可能留下不完整输出目录；不要直接覆盖，排查后使用另一个全新目录。
- 测试身份不得用于生产或提交到 Git。

### 方式 B：沿用已有 Python Demo 测试证书

如果 `../grpc-engraving-demo/certs/` 已经有有效证书：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar --cert-dir ../grpc-engraving-demo/certs
```

此时 Python 客户端继续使用其默认 certs 即可，无需重签证书。

## 3. 启动 Java 服务端

使用本工程证书时：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar
```

参数示例：

```powershell
java -jar target/grpc-laser-java-server-0.2.0-SNAPSHOT.jar --host 127.0.0.1 --port 50052 --cert-dir certs --data-dir server_files --step-delay 0.4
```

- 仅允许 127.0.0.1 / ::1 回环监听，无明文模式，不关闭主机名或证书校验。
- `step-delay` 是模拟阶段等待秒数，范围 0.001～60；改成 12 可观察默认 10 秒心跳。
- Ctrl+C 停止服务，内存作业丢失。
- 如果改成 IPv6 监听，客户端使用 `--target "[::1]:50052"`。

## 4. 用现有 Python 客户端联调

另开终端，从仓库根目录切换到 Python Demo。先按该项目 README 安装 Python 依赖并生成新版消息代码；Java 新增的生成选项不影响 Python 的线格式，不需要改客户端源码。

Java 使用本工程 `certs/` 时：

```powershell
cd .\grpc-engraving-demo
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action info
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --mode offset
```

使用输出的 job_id 查询或重新订阅：

```powershell
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action get --job-id <job_id>
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action watch --job-id <job_id>
.\.venv\Scripts\python.exe client.py --target localhost:50052 --cert-dir ../grpc-laser-java-server/certs --action cancel --job-id <job_id>
```

如果 Java 复用 Python 的 certs，以上命令省略 `--cert-dir`。

## 5. 已实现的协议行为

- GetServerInfo：返回 `java-demo/0.2-simulation-only`、API、消息限制与模拟格式能力。
- SubmitJob：同步校验；同 ID 同参数返回原作业，同 ID 不同参数返回冲突；先检查已有 ID，再检查忙碌。
- 同时只执行一个作业，不排队。QUEUED 是接收至工作线程开始之间的短暂状态。
- 最多 128 条内存记录，不淘汰；满后拒绝新 ID，但原 ID 仍可查询/幂等命中。不支持服务重启恢复。
- GetJob：与推送共用作业快照；查询不增加 revision。
- WatchJob：原子注册订阅及读取初始快照；状态变化及时发送；仅进度变化至少 1%、间隔至少 500 ms，合并最新进度，并由定时器补发。
- 约 10 秒无其他推送时发完整快照心跳，不递增 revision。成功/失败/取消推送终态后结束流，晚订阅仅发一个终态初始快照。
- 取消订阅仅解绑观察者，作业继续；CancelJob 接受取消后由工作线程确认 CANCELED，不能将接受响应当作已经停止真实设备。
- 至多 32 个活跃非终态订阅，状态队列有界、进度仅存最新值，使用 gRPC isReady/onReady 处理背压。长订阅不占用长期等待线程；RPC、作业和订阅调度分别使用独立执行器。
- 两端信任 CA，服务端强制客户端证书。所有受信任客户端共享作业 ID 命名空间，没有设备/用户级授权。
- 服务端 keepalive 为 60 秒 / ACK 超时 20 秒，允许的客户端最小间隔 60 秒，不允许无 RPC 的持续 PING。应用心跳不代替 HTTP/2 保活。
- 业务错误通过 Status 返回，未处理内部异常使用 gRPC INTERNAL；订阅断开不把作业改为失败。
- 原始消息及模拟文件大小限制 1 MiB；结果也有大小检查。

幂等摘要是当前 Java Protobuf 参数序列化字节的 SHA-256，包含曲线与 optional 存在性，不包含服务端文件实际内容；不承诺跨协议版本的语义等价判断。同名文件改变后要发新 ID，不用旧 ID 强制重跑。

## 6. 模拟与待确认边界

- Java 协议来自 Python Demo，**只增加 java_package / java_multiple_files / java_outer_classname 生成选项**。消息字段、编号、package 和 RPC 类型不变。
- 当前协议仍是 `speed_rpm`，与此前 m/s 输入要求尚未统一；Java 跟随协议，不悄悄换单位。
- 双光只用一个文件。第二文件字段仅允许空或与主文件相同。
- 真实 DPI、尺寸、坐标边界、OFFSET 及延迟单位、列数取整、曲线格式等不在本轮求证。部分普通标量缺失与 0 无法区分。
- 曲线只校验非空与 SHA-256，不做真实映射；加噪、noise_seed、测试步进、本地存储等参数随作业记录，不执行真实工艺或输出 CSV。
- `server_files/demo.mock.json` 为人工样例，不是真实图像。像素尺寸、总列数、OFFSET 列数、区间均从样例读取；只演示 Advance 和线速度公式。
- 区间暂按 0 起始含端点编写并检查升序、不重叠、不越界，不代表正式工艺语义已确认。
- JobResult 尚无模拟标志/完整未知值表达；服务端版本及 Python 客户端警示明确其为模拟，不能直接下发 PLC。

## 7. 测试与本次验证状态

运行 `mvn test`：测试使用临时目录证书和本机临时端口，覆盖作业/幂等/忙碌/取消、输入与曲线校验、流与终态、心跳、订阅中断后继续作业、无证书/其他 CA/不可信服务端/名称不匹配等。测试内部对流设置有限 deadline 以防挂起，这不代表生产 WatchJob 应设置短总 deadline。

最近一次验证（2026-11-30）：

- 在仓库根目录执行 `mvn -o -B -f grpc-laser-java-server/pom.xml test`，使用本机已缓存依赖，未在线下载或增加依赖。
- Maven 协议生成、主源码与测试源码编译均通过。
- **18 个 JUnit 测试全部通过：Failures: 0，Errors: 0，Skipped: 0，BUILD SUCCESS。** 其中 GrpcIntegrationTest 为 8 个真实本机 mTLS 集成测试，JobManagerTest 为 10 个作业管理测试。
- 仅依赖 JDK 的 TestCertificates 已真实编译并运行成功，生成的两端证书已检查签名、有效期、EKU 与私钥/证书匹配。
- POM、模拟 JSON、协议线格式一致性与文档链接已做静态检查。
- 已修复 TLS 初始化顺序：通过 `GrpcSslContexts.configure(SslContextBuilder..., SslProvider.JDK)` 同时配置 JDK provider 与 ALPN，避免先采用默认 provider 的协商配置、随后仅切换 provider 而残留 JDK 不支持的 `NPN_AND_ALPN`。测试清理也增加了服务启动失败时的空值保护。
- **Java/Python 跨语言联调尚未实际执行；本轮未重新执行 `mvn package`，不代表最新可运行 JAR 已打包验证。** 需要运行 JAR 时请先执行 `mvn package`。

## 8. 源码结构

```text
src/main/proto/laser_process.proto       协议及 Java 生成选项
src/main/java/com/example/laserdemo/
  ServerMain.java                       TLS、监听、保活与受控关闭
  LaserService.java                     五个 RPC
  JobManager.java                       内存作业、幂等、执行、取消和 revision
  WatchSubscription.java                非阻塞推送、限频、心跳和背压
  MockParser.java                       有界文件读取与人工结果构造
  Validation.java                       参数、曲线哈希与文件名校验
  BusinessException.java                业务状态
  TestCertificates.java                 仅依赖 JDK 的测试身份工具
src/test/java/com/example/laserdemo/     JUnit 作业及真实 TLS 测试
server_files/demo.mock.json             模拟数据
```

跨机器部署不在当前回环 Demo 范围内，需另行确认监听地址、SAN、网络访问、证书生命周期及任务授权策略。
