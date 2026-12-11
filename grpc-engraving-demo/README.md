# Python gRPC + mTLS 解析 Demo（v1.2）

Python 客户端模拟上位机，Python 服务端模拟激光解析程序。唯一运行契约为 [laser_process_v1.2.proto](proto/laser_process_v1.2.proto)，接口语义见 [处理接口说明V1.2](proto/处理接口说明V1.2.md)。

**仅演示通信，不连接 PLC，不执行激光、运动或安全控制，不输出 CSV。**

## 1. 准备与代码生成

在本目录的 PowerShell 中执行。已有虚拟环境、依赖和有效证书时，跳过相应准备步骤；程序不会自动安装依赖。

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
.\.venv\Scripts\python.exe generate_proto.py
.\.venv\Scripts\python.exe generate_certs.py
```

重新生成并同步 Java 协议副本：

```powershell
.\.venv\Scripts\python.exe generate_proto.py --overwrite --sync-java
```

- 生成器临时使用 `laser_process.proto` 作为输入名，因此输出仍为 `laser_process_pb2.py`、`laser_process_pb2_grpc.py`，避免版本文件名中的点号影响导入。
- Java 副本只增加三个 Java 生成选项，业务消息、编号、package 与 RPC 不变。同步后需要重新执行 Maven 编译。
- 不编译旧协议；生成代码不手改、不提交。
- 依赖基线兼容 Python 3.8；正式部署应使用仍受维护的运行时并重新评估依赖。
- 证书工具只接受全新目录，不覆盖已有证书。可用 `generate_certs.py --output-dir certs-next`，随后两端同时指定 `--cert-dir certs-next`。
- CA 有效期 365 天，叶证书 30 天；CA 私钥不保存。测试私钥未加密，Windows 应限制目录 ACL，证书目录不得提交或用于生产。
- Linux 使用 `.venv/bin/python` 替代上述解释器路径，无需 OpenSSL CLI。

## 2. 启动两端

终端 A，在本目录启动 Python 服务端，默认 `127.0.0.1:50051`：

```powershell
.\.venv\Scripts\python.exe server.py
```

终端 B，提交一次完整参数并自动订阅：

```powershell
.\.venv\Scripts\python.exe client.py
```

预期流程（中间快照允许合并，不是历史事件回放）：

```text
GetServerInfo → 确认 api_version = "1.2"
GetCurrentJob → 新作业替换旧终态前，先保存旧终态
SubmitJob → QUEUED
WatchJob  → SNAPSHOT（当前状态）
          → READY + initial_result
          → READY + leaps=[A]
          → READY + leaps=[A,B]
          → SUCCEEDED + 最终完整快照 → gRPC OK 结束
```

启动参数发布后不变。`SUCCEEDED` 只表示解析完成，不表示 PLC 已完成雕刻。速度输入按当前协议使用 `speed_rpm`（r/min），线速度输出为 m/s。

观察默认约 10 秒的心跳，可重启服务端并使用：

```powershell
.\.venv\Scripts\python.exe server.py --step-delay 12
```

### 服务端调用日志

直接启动 `server.py` 时默认以 INFO 输出全部六个 RPC 的访问日志，无需额外参数：

- `method`：客户端调用的 RPC 名称。
- `rpc_id`：本次服务进程内的调用编号，用于关联同一次请求、响应和流推送；不是作业 ID，重启后重新计数。
- `phase=request/response/push/end`：收到调用、生成响应、生成流消息、流结束；异常另有 `phase=error`。
- `peer`、`job_id`、`elapsed_ms`：对端地址、请求作业 ID、从本次调用开始计算的耗时。`GetCurrentJob` 等无 ID 请求在响应摘要中显示 `reply_job_id`。
- 查询/订阅摘要：业务状态码及名称、作业状态、revision、可选进度、是否发布初始参数、累计蛙跳条数和解析水位。业务错误输出字段与说明；解析失败另输出 `job_error`。
- `WatchJob`：记录每次 `SNAPSHOT / UPDATE / HEARTBEAT`，结束时输出 `reason` 与消息数。`terminal` 表示生成了终态消息，`business_error` 表示业务拒绝，`cancelled_or_closed` 表示取消/关闭，`server_error` 表示异常。这些日志不表示客户端或 PLC 已接收确认。

正常调用使用 INFO；业务错误/失败快照使用 WARNING；未处理异常使用 ERROR 并保留堆栈。客户端提供的文本使用转义形式并限制长度，不输出完整请求、曲线内容、证书、私钥或认证 metadata。TLS 握手未通过时请求尚未进入 RPC 方法，此时查看 gRPC 自身的握手错误日志。

## 3. 客户端操作

```powershell
.\.venv\Scripts\python.exe client.py --action info
.\.venv\Scripts\python.exe client.py --action current
.\.venv\Scripts\python.exe client.py --action get --job-id <job_id>
.\.venv\Scripts\python.exe client.py --action watch --job-id <job_id>
.\.venv\Scripts\python.exe client.py --action cancel --job-id <job_id>
.\.venv\Scripts\python.exe client.py --mode production --laser both
.\.venv\Scripts\python.exe client.py --mode focus
.\.venv\Scripts\python.exe client.py --mode offset
.\.venv\Scripts\python.exe client.py --mode delay
.\.venv\Scripts\python.exe client.py --mode smear
```

- `current` 无需 ID，只找回当前记录，不恢复 PLC 已接收/执行位置。
- `get/watch/cancel` 必须提供 ID；`submit` 默认生成 UUID，也可用 `--job-id` 固定 ID。
- `--request examples/request.json` 指定请求；`--mode/--laser/--file/--test-count` 可覆盖样例字段。`ghosting` 是 CLI 的拖影别名，协议字段为 `smear_test`。
- OFFSET/延迟快捷模式自动选择双光；显式 `--laser 1` 会触发校验失败。
- 双光必须明确提供 `offset_mm`。CLI 快捷样例缺失时补入 **0，仅是演示值，不是工艺计算结果**；直接调用 RPC 的请求不会自动补值。
- 客户端拒绝非 `1.2` 服务端。普通 RPC 默认超时 5 秒；`WatchJob` 没有短总 deadline，默认静默检测为 30 秒。
- Ctrl+C 只取消客户端订阅，服务端解析继续。`CancelJob` 返回成功仅代表接受取消请求，以后续 `CANCELED` 为准，不代表设备停机。

终态完整快照默认保存到 `client_results/<job_id>.json`，可通过 `--result-dir` 修改。使用临时文件再替换，保存失败会报错；**文件不是 PLC 接收确认，也不是生产级持久化保证**。提交新 ID 前，CLI 会查询并保存服务端上一条终态记录，但多客户端并发替换仍需外部协调。

## 4. 单记录、幂等与默认策略

- 服务端只保留当前作业或最近一个终态记录，无历史记录、无计时过期；重启丢失。
- 同当前记录 ID：忽略本次参数，直接返回原作业，即使参数变化、无效或未传，也不会重新解析。
- 新 ID：先校验参数，再检查忙碌。当前非终态返回 `3003`；接受新作业才替换旧终态，校验失败不会清除旧记录。
- 已被替换的 ID 查询返回 `3001`。没有旧 ID 历史防重；再次提交该 ID 按新提交规则处理，客户端不自动重提。
- 未提供的 `leap_enabled/seamless/noise_enabled/keep_parsed_data` 按 false，`noise_threshold` 按 0。**这是两种 Demo 的一致缺省策略，不是新增协议要求。**
- `start/curve/config` 必须存在；双光 `offset_mm` 必须存在；普通非 optional 标量未填与 0 无法区分。
- Demo 要求 DPI、辊径、面长、rpm、编码器线数为正，所有浮点值有限；曲线非空且小写 SHA-256 匹配；测试数量为正奇数，OFFSET/延迟仅双光。

## 5. 累计快照、容量与恢复

详见 [WatchJob协议说明](WatchJob协议说明.md)。

- `GetJob/GetCurrentJob/WatchJob` 使用同一完整快照。`revision` 从 1 开始，仅内容变化递增，查询/心跳不递增。
- `READY` 后保留 `initial_result`；蛙跳按 0 起始、闭区间、作业绝对列号，升序、不重叠，只在末尾追加。
- `progress_percent/parsed_through_col` 可省略，客户端显示“未提供”，不会当作 0。若提供解析位置，则不倒退，不再在已确认范围补插蛙跳。
- 状态、启动参数或列表长度变化及时推送；仅进度/水位等变化按默认 500 ms 窗口合并，定时补发。每个订阅只保留最新完整快照，不维护历史状态队列。
- 最多 32 个活跃订阅。约 10 秒无其他发送则推完整心跳；终态发送后结束流。慢客户端可能跳过中间状态，但最终列表包含全部已发布前缀。
- 消息和模拟文件上限均为 1 MiB。正常快照预留 4096 字节错误空间；超限明确 `FAILED/9000`，保留此前列表，不静默截断。
- 失败或取消保留已发布启动参数和列表，不代表可以继续执行。
- 断流、静默超时、无终态关流，或终态后传输异常：取消旧订阅，以 `GetJob` 核实，必要时退避重订阅；不自动 `SubmitJob`，不自动跟随另一个当前作业。
- 提交响应不确定时只按原 ID 查询。`3001` 不代表原作业一定没有执行。
- 重连后收到全量列表，真实上位机只能依据 PLC 的作业标识和接收确认下发新增后缀，**不能每次重发全列表执行**。本 Demo 不写 PLC。

## 6. mTLS 与负例

默认启用 mTLS，与现有客户端兼容。可通过启动参数显式控制：

```powershell
# 启用 mTLS（默认行为；单独 --tls 也表示启用）
.\.venv\Scripts\python.exe server.py --tls true --cert-dir certs

# 关闭 TLS：明文 gRPC，不读取 cert-dir，不需要证书
.\.venv\Scripts\python.exe server.py --tls false
```

`--tls` 接受 `true/false`、`1/0`、`on/off`，忽略大小写。服务端仍只监听回环地址；明文模式没有加密和客户端身份验证，仅用于本机调试，不会因证书错误自动降级为明文。

**两端模式必须一致。** 原 `client.py` / `client_B.py` 保持不变，仍仅支持 mTLS；连接明文服务端请使用 `grpc-engraving-desktop`，在“连接设置”取消勾选“启用 TLS”，或使用其他明文 gRPC 客户端。TLS 模式不提供跳过证书/主机名校验的选项。

两端 HTTP/2 keepalive 为 60 秒、ACK 超时 20 秒，仅有活跃 RPC 时启用；与应用心跳不是同一机制。

```powershell
.\.venv\Scripts\python.exe client.py --file missing.mock.json
.\.venv\Scripts\python.exe client.py --mode focus --test-count 4
.\.venv\Scripts\python.exe client.py --mode offset --laser 1
.\.venv\Scripts\python.exe client.py --file ../request.json
.\.venv\Scripts\python.exe client.py --action info --without-client-certificate
```

其他 CA 签发的客户端身份负例：

```powershell
.\.venv\Scripts\python.exe generate_certs.py --output-dir certs-other
.\.venv\Scripts\python.exe client.py --action info --cert-dir certs-other --ca-cert certs/ca.crt
```

退出码：0 正常操作/解析成功；1 输入或配置错误；2 业务/解析失败；3 通信失败、状态未知；4 协议异常；5 解析取消；130 用户中断。查询活动作业返回 0 不代表雕刻完成。

## 7. 模拟边界

`server_files/demo.mock.json` 是人工 JSON，不是真实雕刻图像。Demo 一次读取 JSON，先发布启动参数，再按阶段确认和追加蛙跳，**不是真实图像的分块解析**。像素尺寸、总列数和 OFFSET 列数来自样例，仅 Advance 与线速度使用协议公式。

双光共用一个文件；支持 Unicode 直接文件名，拒绝路径、目录穿越及越出固定目录的符号链接。真实图像、曲线映射、噪点、调试步进、OFFSET 算法和延迟物理单位不在本次实现范围。`keep_parsed_data` 不生成解析文件。

## 8. 测试

在本目录运行：

```powershell
.\.venv\Scripts\python.exe -m unittest discover -s tests -v
```

测试使用临时证书和回环临时端口，不覆盖已有证书，不访问真实设备。覆盖单记录替换、同 ID 忽略参数、`GetCurrentJob`、READY/累计列表、失败与取消保留前缀、可选字段、容量、慢订阅合并、定时补发、断流恢复、版本拒绝及真实 mTLS 负例。

2026-12-02 实际验证：**49 项 Python 测试全部通过**；Python 客户端连接 Java JAR 的真实 mTLS 联调通过。未安装新依赖，未修改或构建 WPF。跨语言脚本退出时曾输出 `grpc_wait_for_shutdown_with_timeout() timed out` 日志，退出码为 0，业务断言全部通过；该日志尚未单独定位，不作为零警告验证。

`proto/开发说明.md` 是另一个开发草稿，目前仍有已删除字段/错误码和旧策略；本次未重写它，运行契约应以本 README 链接的 v1.2 proto 与接口说明为准。
