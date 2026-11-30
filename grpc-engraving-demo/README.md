# Python gRPC + mTLS 作业解析 Demo

Python 客户端模拟 WPF，异步 Python 服务端模拟 Linux 解析程序。**已切换到 [laser_process.proto](proto/laser_process.proto)：SubmitJob → WatchJob 为主，GetJob 兜底。**

仅演示通信与人工模拟结果，不连接 PLC，不执行激光、运动或安全控制。所有变更位于仓库根目录的 `grpc-engraving-demo/`，不依赖 WPF 项目。

## 1. 首次准备

在仓库根目录打开 PowerShell，以下命令由你手动执行，程序不会自动安装依赖：

```powershell
cd .\grpc-engraving-demo
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe generate_proto.py
.\.venv\Scripts\python.exe generate_certs.py
```

- 默认 Python 3.8.9，依赖保持兼容该版本的 Demo 基线。生产部署应改用仍维护的 Python 并重新评估依赖。
- 新版生成 `laser_process_pb2.py`、`laser_process_pb2_grpc.py`。只存在旧版 `engraving_pb2*.py` 时不需要删除，重新运行生成脚本即可，它们不再被加载。
- 新版生成代码已存在时，明确允许重建再运行 `generate_proto.py --overwrite`。
- 原有有效 `certs/` 可继续使用，不要重新生成覆盖。证书生成工具只接受不存在的目录，可用 `--output-dir certs-next` 新建并让双方使用 `--cert-dir certs-next`。
- 测试叶证书有效期 30 天，CA 有效期 365 天；CA 私钥不保存。测试私钥未加密，POSIX 限制文件权限，Windows 请限制目录 ACL，不提交证书目录。
- 不需要激活虚拟环境或安装 OpenSSL 命令行。Linux 使用 `python3 -m venv .venv`，并将命令中的解释器替换为 `.venv/bin/python`。

## 2. 两端运行

终端 A，在本目录启动服务端：

```powershell
.\.venv\Scripts\python.exe server.py
```

终端 B，在本目录提交并自动订阅：

```powershell
.\.venv\Scripts\python.exe client.py
```

客户端先输出 `job_id`，随后显示初始快照、状态/进度更新，终态推送并正常关流后输出结果。进度可能被合并，因此不承诺看到每一个内部阶段。

```text
job_id=<本次UUID>；保留该 ID 可在其他终端查询/订阅/取消。
已确认作业存在，开始 WatchJob。
[WATCH_JOB_EVENT_TYPE_SNAPSHOT] JOB_STATE_RUNNING ...
[WATCH_JOB_EVENT_TYPE_UPDATE] JOB_STATE_RUNNING ...
[WATCH_JOB_EVENT_TYPE_UPDATE] JOB_STATE_SUCCEEDED 100% ...
=== Demo 人工模拟结果，不可用于真实 PLC / 激光控制 ===
```

以上是预期格式，不是本次已经实测的终端记录。默认任务约数秒结束，不一定出现 10 秒心跳。观察心跳可重启服务时使用：

```powershell
.\.venv\Scripts\python.exe server.py --step-delay 12
```

### 各种任务

```powershell
.\.venv\Scripts\python.exe client.py --mode production --laser both
.\.venv\Scripts\python.exe client.py --laser 2
.\.venv\Scripts\python.exe client.py --mode focus
.\.venv\Scripts\python.exe client.py --mode offset
.\.venv\Scripts\python.exe client.py --mode delay
.\.venv\Scripts\python.exe client.py --mode smear
```

`ghosting` 仍作为 CLI 的拖影别名，协议字段实际为 `smear_test`。OFFSET/延迟快捷模式自动使用双光，显式 `--laser 1` 会触发校验失败。

### 查询、订阅、取消与服务信息

把 `<job_id>` 替换成客户端输出的 UUID，保持服务端进程不重启：

```powershell
.\.venv\Scripts\python.exe client.py --action info
.\.venv\Scripts\python.exe client.py --action get --job-id <job_id>
.\.venv\Scripts\python.exe client.py --action watch --job-id <job_id>
.\.venv\Scripts\python.exe client.py --action cancel --job-id <job_id>
```

- Ctrl+C 关闭客户端只取消订阅，服务端作业继续。可以重新 watch 或 get。
- CancelJob 成功表示接受了取消请求；随后 WatchJob/GetJob 看到 CANCELED，才确认模拟作业已经停止。
- 成功/失败/取消的作业再次订阅，只发送一条终态初始快照后结束。
- 所有持有本测试 CA 合法客户端证书的客户端共享作业命名空间；没有实现用户/设备级授权。

## 3. 输入参数与幂等

`examples/request.json` 已改为新版 SubmitJobRequest 结构，主要字段在 `params` 中：

```powershell
.\.venv\Scripts\python.exe client.py --request examples/request.json
```

- `--mode`、`--laser`、`--file`、`--test-count` 可覆盖请求 JSON 中对应部分。未指定 mode 时保留 JSON 的测试选择。
- job_id 必须是小写、带连字符的 UUID。默认从 JSON 读取，未提供则新生成；`--job-id` 可显式指定。
- 同一个 ID、同一参数返回原作业，包括已经结束的作业；同 ID、不同参数返回 JOB_ID_CONFLICT。同 ID 的命中优先于服务忙检查。
- Demo 按 `params` 的确定性 Protobuf 序列化字节计算 SHA-256，包含显式字段存在性和曲线内容；它不是跨版本语义等价判定算法。
- 文件内容不包含在幂等摘要中。即使同名服务器文件变了，旧 ID 也不会重新解析；应使用新 ID 发起新作业。
- 同时只允许一个作业执行，不排队；QUEUED 是接收后尚未开始的短暂状态。
- 最多保留 128 条内存作业，不自动淘汰，满后拒绝新作业，旧 ID 仍可查询和幂等命中。服务重启丢失记录，不支持持久化恢复。

验证幂等可显式使用固定 ID；重复执行同一条命令即可：

```powershell
.\.venv\Scripts\python.exe client.py --job-id 11111111-1111-4111-8111-111111111111
```

## 4. 与原业务需求尚未统一的字段

本次按当前新版协议实现，没有悄悄变更单位或字段：

- 当前输入是 `speed_rpm`，与此前确认的 m/s 输入不一致。样例使用 300 rpm；服务端按直径换算 `line_speed_mps`。正式协议仍需统一。
- 双光共用一个文件。若设置 `image_name_laser2`，Demo 只接受空值或与主文件相同，拒绝另一文件。
- 曲线是 `CurveData.content`（Protobuf JSON 中为 Base64）与 SHA-256；样例是明确标注的占位字节。只检查内容非空和哈希，不实现真实曲线格式或映射算法。
- `Point2D` 和部分测试标量没有 optional，无法区分未填与 0；不伪造其缺失检测。分辨率、尺寸、rpm 等正值检查是 Demo 输入约定，不是已确认工艺规范。
- 延迟字段仍名为 `start_mm/step_mm`，只传递数字，不解释其真实单位。
- `JobResult` 没有 `is_simulated`，也不能完整表达未知结果。服务端版本带 `simulation-only`，客户端始终显示模拟警示。不能据此直接对接真实 PLC。
- `noise_seed`、加噪、配置、OFFSET、测试初始/步进等随作业保存，尚不执行真实算法或数据持久化。`keep_parsed_data=true` 也不会生成解析文件或 CSV。

服务端从固定目录 `server_files/` 读取 `laser-process-mock-v1` JSON 人工样例，不上传雕刻文件。列数、像素尺寸、OFFSET 折算列数、蛙跳区间均来自样例，不是解析图像后算出的结果；仅 Advance 与线速度演示已写入协议的公式。

样例区间临时按 0 起始、含端点、升序不重叠编写。这不是正式工艺规则的求证结果。文件名按协议限制为 ASCII 直接文件名，拒绝绝对路径、子目录、目录穿越及越出固定目录的符号链接。

## 5. 流、恢复、限频与保活

详见 [WatchJob 协议说明](WatchJob协议说明.md)。实现要点：

- `grpc.aio` 服务端，作业任务独立于 RPC 生命周期。文件读取移出事件循环，避免心跳/查询被同步文件读取阻塞。
- 原子注册订阅并读取快照，共享同一作业状态源；revision 从 1 开始，变化时递增，查询和心跳不递增。
- 状态更新/终态不受限频影响；仅进度变化至少 1%，间隔至少 500 ms，中间进度合并，最后待发值由定时器补发。
- 每个订阅只有有界状态通知及一个最新待发进度，最多 32 个活跃订阅，不用长期阻塞线程处理流。
- 无更新约 10 秒推完整心跳；终态后结束流并解绑，不再补进度或发心跳。
- 客户端不给 WatchJob 设置短总 deadline。默认每次读取等待 30 秒作为静默检测，超时取消旧订阅、GetJob 兜底、必要时退避重订阅。
- 默认最多额外恢复 5 次；`--reconnect-attempts` 可调整，退避有抖动且有上限。不会自动重新 SubmitJob。提交响应丢失时也只按原 ID 查询。
- `--timeout` 默认 5 秒，仅用于普通 RPC；`--idle-timeout` 默认 30 秒，不是整次作业的时限。
- 任何传输异常都不表示作业失败。终态消息后流又异常，也通过 GetJob 确认，不直接输出成功。
- 两端 HTTP/2 keepalive 为 60 秒 / ACK 超时 20 秒，只在有 RPC 时启用；服务端最小接收 PING 间隔也配置为 60 秒。业务心跳与 keepalive 分别检测应用/传输活跃情况。

## 6. 失败与证书负例

```powershell
.\.venv\Scripts\python.exe client.py --file missing.mock.json
.\.venv\Scripts\python.exe client.py --mode focus --test-count 4
.\.venv\Scripts\python.exe client.py --mode offset --laser 1
.\.venv\Scripts\python.exe client.py --file ../request.json
.\.venv\Scripts\python.exe client.py --action info --without-client-certificate
```

文件不存在是在作业执行阶段 FAILED，其余参数错误在 SubmitJob 同步返回。TLS/网络异常通过 gRPC 状态返回，不伪装成业务失败。

不受信任的客户端身份：

```powershell
.\.venv\Scripts\python.exe generate_certs.py --output-dir certs-other
.\.venv\Scripts\python.exe client.py --action info --cert-dir certs-other --ca-cert certs/ca.crt
```

这里客户端信任原服务器，但出示另一 CA 签发的客户端证书，因此应被服务端拒绝。两端均未关闭证书/主机名校验，也没有明文降级选项。

退出码：0 正常操作/成功；1 输入或配置错误；2 业务/作业失败；3 通信失败、状态未知；4 协议异常；5 作业取消；130 用户中断。get 正常查询仍在执行的作业返回 0，不代表雕刻完成。

## 7. 测试与验证状态

安装依赖并生成新版协议后运行：

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s tests -v
```

测试会在独立临时目录生成测试证书，使用回环临时端口，不覆盖已有 certs，不连接外部服务。覆盖提交/幂等/忙碌、四种调试、取消、订阅退出不停止任务、多订阅、心跳、限频定时补发、终态绕过限频、GetJob 恢复、快照校验及 mTLS 负例。

**本次默认环境仍缺少 grpcio、grpcio-tools、cryptography，且未安装新依赖。当前仅做静态检查，尚未执行 protoc 编译、mTLS 联调及上述自动化测试。测试代码存在不表示已经测试通过。**

## 8. 文件说明

- `proto/laser_process.proto`：当前运行契约；`proto/engraving.proto` 保留为旧版参考，不再加载。
- `generate_proto.py`、`generate_certs.py`：生成消息/stub 和测试身份。
- `demo_common.py`：加载协议、参数/曲线校验、模拟结果、TLS/keepalive 配置。
- `job_manager.py`：内存作业、状态版本、执行、幂等、协作取消、订阅注册。
- `server.py`、`client.py`：异步 gRPC 两端及状态恢复。
- `examples/request.json`、`server_files/demo.mock.json`：新版请求和人工模拟数据。
- `tests/test_demo.py`：新版单元/集成测试。
- [待确认事项](待确认事项.md)：业务问题尚需求证。

服务端命令行仅允许回环监听；跨 Windows/Linux 真正联网部署时需另行确认监听地址、证书 SAN、网络访问和任务授权策略，不直接开放到所有网卡。
