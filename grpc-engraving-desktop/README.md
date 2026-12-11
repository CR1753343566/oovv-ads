# 雕刻解析 gRPC 桌面客户端

独立的 Python / Tkinter 桌面程序，覆盖 `laser_process_v1.2.proto` 的六个 RPC。仅发送解析请求、监控解析结果，**不写 ADS、不启动 PLC、不控制激光**。

代码和运行数据都放在本目录。原 `grpc-engraving-demo/client.py`、`client_B.py` 和协议文件保持不变；服务端支持 `--tls true/false`，桌面端提供对应连接开关。

## 启动

在 Windows 中双击 **`launch.cmd`**，或在仓库根目录运行：

```powershell
.\grpc-engraving-demo\.venv\Scripts\python.exe -B .\grpc-engraving-desktop\main.py
```

程序复用原 Demo 的虚拟环境和生成的协议模块，**不需要额外的 UI 依赖，不会自动安装任何依赖**。需要保持以下相邻目录关系：

```text
仓库根目录/
├─ grpc-engraving-demo/       # 原 Demo，只读复用
│  ├─ .venv/
│  ├─ client.py
│  ├─ demo_common.py
│  ├─ laser_process_pb2.py
│  ├─ laser_process_pb2_grpc.py
│  └─ examples/request.json
└─ grpc-engraving-desktop/
   ├─ launch.cmd
   ├─ main.py
   ├─ app.py
   ├─ backend.py
   ├─ request_model.py
   ├─ demo_bridge.py
   └─ tests/test_desktop.py
```

替代解释器应提供 Tkinter，以及原 Demo 已有的 `grpcio==1.70.0`、`protobuf==5.29.5`。生成协议和集成测试另外依赖原 Demo 的开发依赖。系统 Python 如果缺少 grpc，不要用它直接启动；优先使用上述虚拟环境。

桌面程序**不自动启动服务端、不生成或覆盖证书**。按原 Demo README 启动服务端，已有证书配置可用时，在另一个终端从仓库根目录执行：

```powershell
.\grpc-engraving-demo\.venv\Scripts\python.exe -B .\grpc-engraving-demo\server.py
```

无需证书的本机明文调试：

```powershell
.\grpc-engraving-demo\.venv\Scripts\python.exe -B .\grpc-engraving-demo\server.py --tls false
```

桌面端“连接设置”**取消勾选“启用 TLS”**后才能连接该明文服务端，证书路径会被忽略。默认勾选，使用 mTLS。两端模式必须一致，不会自动降级；明文不加密、不验证身份，仅用于调试。选择“不携带客户端证书”的负例时必须启用 TLS。

## 第一次使用

1. 打开“连接设置”，确认 `host:port`、CA 证书、客户端证书、客户端私钥和本机归档目录。
2. 点击“服务器信息”，验证 mTLS 和 API 版本 `1.2`。
3. “请求参数”默认载入原 Demo 示例，可编辑基础参数、系统配置、调试测试和曲线。
4. 选择实际提交来源：**表单**或**原始 JSON**。
5. 点击“校验 / 预览”，检查请求；点击“提交并订阅”，再次确认冻结内容后提交。
6. 在“结果 / 日志”查看状态、初始参数、累计蛙跳、完整快照、提交/取消响应及日志。

默认 `image_name=demo.mock.json`，文件必须已经位于**服务端**配置的数据目录中。这个字段不上传本机图像；本机文件选择器只用于曲线、证书和请求 JSON 等。

## 六个 RPC 的界面入口

| 界面按钮 | RPC | 行为 |
| --- | --- | --- |
| 服务器信息 | GetServerInfo | 检查 mTLS、版本、消息容量和格式能力 |
| 仅提交 | SubmitJob | 提交一次，不启动订阅 |
| 提交并订阅 | SubmitJob + WatchJob | 提交一次后持续接收完整快照 |
| 查询 ID | GetJob | 获取指定 ID 的一次完整快照 |
| 当前记录 | GetCurrentJob | 找回服务端当前保留的作业 ID 和快照 |
| 订阅 ID | WatchJob | 订阅已有作业，不重新提交 |
| 取消作业 | CancelJob + GetJob | 请求取消后查询确认；不是 PLC 停机 |
| 停止订阅 | 无新的业务 RPC | 只关闭本机订阅，不取消远端作业 |

取消请求被接受不保证当时已经进入 `CANCELED`，也可能任务已经正常结束。以之后查询/订阅返回的完整终态为准。退出客户端同样不会自动取消远端作业。

## client / server 的参数从哪里来

### 客户端输入

原命令行客户端读取 `grpc-engraving-demo/examples/request.json`，再按 CLI 参数覆盖模式、激光、文件名、测试数量等。没有指定 `job_id` 时生成 UUID。

桌面端使用同一份文件作为**初始草稿**，之后由你通过表单或 JSON 修改，不回写示例文件：

- 雕刻类型、正式/调试模式、文件名、DPI、直径、面长、激光选择。
- 起点 X/Y、双光 OFFSET、蛙跳、无缝接、扫描方式、转速。
- 曲线名称、原始内容、SHA-256。
- 加噪点、阈值、编码器线数、预耦合圈数、最小蛙跳列数、保留解析数据。
- 焦距 / OFFSET / DELAY / 拖影四种 `oneof` 调试测试。

默认曲线是占位文本，并非真实工艺曲线。导入曲线后传输文件原始字节，并计算 SHA-256；客户端不验证其工艺语义。

### 服务端计算与人工样例

原 Python Demo 当前仅按以下公式计算两个启动参数：

```text
advance_mm    = 25.4 / dpi_x
line_speed_mps = π × roller_diameter_mm × speed_rpm / 60000
```

以下值来自 `grpc-engraving-demo/server_files/demo.mock.json` 人工样例：

- 图像宽高：12000 × 6000。
- 单光总列数：12000；双光总列数：12320。
- 双光 `columns_laser1=12000`、`offset_columns=320`。
- 蛙跳闭区间：`[100, 140]`、`[800, 920]`，列号从 0 开始。

**Demo 不做真实图像解析，`offset_columns` 也不是由输入 `offset_mm` 实际计算出的。** 进度、READY、SUCCEEDED 反映的是模拟解析流程，而非实际设备运动进度。

## 请求编辑规则

- **顶部作业 ID 是实际发送 ID**，提交时覆盖 JSON 中的 `job_id`。导入完整请求时会将其中的 ID 同步到顶部。
- 表单与 JSON 不自动互相覆盖，使用“表单 → JSON”“JSON → 表单”明确同步。切换单选框只改变提交来源。
- 曲线导入只更新表单；若选择 JSON 提交，需要再同步表单到 JSON。
- `optional bool` 有“未设置 / true / false”三态。可选数值留空表示不传，输入 `0` 表示显式零。
- 正式模式不能带调试测试；调试模式必须选择测试。OFFSET / DELAY 需要双光；双光必须显式给出 `offset_mm`。
- 三种带参数测试的数量必须为正奇数；拖影测试无参数。
- DELAY 保留协议现有的 `start_mm`、`step_mm` 字段名；其真实延迟单位仍需与工艺端确认。
- UUID、protobuf 容量上限和 JSON 结构始终校验。可关闭提交前业务校验，用于观察服务端业务错误；这不代表绕过生产安全检查。
- 不自动把正式模式改为调试模式，或把单光改成双光；冲突直接提示，由操作者明确修改。
- 最大 protobuf 消息为 1 MiB，请求 JSON 最多 2 MiB。曲线会占用消息容量，不能只按文件大小恰好填满 1 MiB。

## 断线、恢复与本机记录

### 不重新提交

复用原 `client.monitor_job` 和 `SnapshotTracker`：首条 SNAPSHOT、后续 UPDATE/HEARTBEAT 都是完整快照；检查 revision、状态、启动参数、水位及累计蛙跳前缀不倒退、不改写。

WatchJob 没有短的全程 deadline。每次读流采用可配置静默超时；断流后 GetJob 兜底，再按原 ID 有限次数指数退避重订阅。连接失效时显示“未知”，旧 JSON 仅供排查。

SubmitJob 响应丢失时只按原 ID 查询，**不自动再次提交，不换新 UUID**。

### 先保存，再提交

默认运行数据位于本目录：

```text
data/
├─ preferences.json
└─ results/<服务端地址哈希>/
   ├─ <job-id>.request.json
   ├─ <job-id>.snapshot.json
   └─ pending.json
```

- 原子保存完整请求、服务端地址与原 ID 后，才发出 SubmitJob。
- 请求与终态包含实际参数和曲线内容，应按项目数据管理要求保护；它们已在本目录 `.gitignore` 中排除。
- 终态自动保存；本机历史可重新打开请求或查看终态，打开本身不通信。
- 重启后点击“恢复本机上次 ID”，再查询/订阅。
- 未确认作业会阻止换 ID 提交新任务；同 ID 修改参数再提交会被本机拒绝，因为服务端的幂等语义会忽略同 ID 新参数。
- 服务端接受新任务会替换旧记录，所以提交新任务前必须先保存上一条终态；保存失败则不提交。
- 如果服务端重启丢失作业，`JOB_NOT_FOUND` 不能证明旧任务从未执行。本工具不会自动解除未确认记录；须由操作者核对实际情况后处理该归档目录的 `pending.json`。不要通过改目录或删记录掩盖未确认任务。
- 地址按输入的 `host:port` 隔离；同一服务端的不同 DNS/IP 别名不会自动合并记录。
- 不允许把导出文件或归档目录指向原 `grpc-engraving-demo/`，避免修改旧实现和原运行数据。

偏好文件仅保存路径和超时，不保存证书/私钥内容。负例“不携带客户端证书”开关重启后自动关闭。没有关闭服务端证书校验或绕过主机名验证的选项。

## 线程与显示边界

Tk 主线程负责控件，后台线程运行 `grpc.aio`。WatchJob 期间仍可独立发送取消请求。

界面每 80ms 消费消息；同一作业的快照合并为最新完整快照，蛙跳每页显示 200 条，**完整快照及导出不截断**。日志有界，本机历史列表显示最近 300 份。查询一次得到的结果和本机历史都明确标记为非持续实时状态。

## 测试

在仓库根目录执行：

```powershell
.\grpc-engraving-demo\.venv\Scripts\python.exe -B -m unittest discover -s .\grpc-engraving-desktop\tests -v
```

测试仅使用临时证书、临时目录和回环随机端口，不连接实际设备，不读取现有私钥。覆盖完整字段转换、optional presence、曲线哈希/容量、全部 RPC、取消、停止订阅、断流恢复、提交响应丢失、mTLS 负例、保存失败和隐藏窗口控件/消息桥。

测试中的 `PEER_DID_NOT_RETURN_A_CERTIFICATE` 是故意省略客户端证书后的预期拒绝，不是正常连接成功的日志。
