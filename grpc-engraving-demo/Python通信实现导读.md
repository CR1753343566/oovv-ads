# Python 服务端与客户端实现导读

> 分析范围：本目录 Python Demo；对应协议 v1.2。整理日期：2026-12-02。

## 一、整体认识

客户端模拟未来的 WPF 上位机，服务端模拟未来的 Linux 激光处理程序。当前实现的是通信流程，不是真实图像解析，更没有 PLC 或激光控制。

```text
客户端：准备参数 → 提交一次 → 持续接收 → 校验/显示 → 保存终态
                         gRPC + mTLS
服务端：接收/校验 → 独立解析任务 → 启动参数 → 累计蛙跳 → 终态
```

客户端发起一次 WatchJob 长期订阅，服务端在同一个流中持续返回消息，不需要不停询问有没有新蛙跳。每条消息也不是一次新提交。

## 二、核心文件与职责

| 文件 | 作用 |
|---|---|
| [client.py](client.py) | main/run 入口；组装请求、调用 RPC、校验快照、显示、恢复连接、保存终态 |
| [server.py](server.py) | main/serve 入口；配置 mTLS、注册 LaserService，将六种 RPC 交给作业管理器 |
| [job_manager.py](job_manager.py) | JobManager：唯一作业记录、独立异步任务、快照更新、订阅通知和取消 |
| [demo_common.py](demo_common.py) | 参数/文件校验、模拟启动参数和蛙跳构造、Protobuf 工具及传输配置 |
| [examples/request.json](examples/request.json) | 客户端的完整作业参数样例，不是雕刻图像 |
| [server_files/demo.mock.json](server_files/demo.mock.json) | 服务端人工数据：尺寸、列数和两个模拟蛙跳 |
| [generate_proto.py](generate_proto.py) | 从唯一 v1.2 proto 生成消息与 RPC 代码，可同步 Java 协议副本 |
| laser_process_pb2.py | 自动生成的消息/枚举，例如 SubmitJobRequest、InitialResult、LeapRange |
| laser_process_pb2_grpc.py | 自动生成的客户端 Stub、服务端基类和注册函数 |
| [generate_certs.py](generate_certs.py) | 独立准备测试 CA 与两端身份，不参与每个作业的处理 |

技术栈为 Python、grpc.aio、Protobuf 和 cryptography，版本见 requirements.txt。Protobuf 负责结构与序列化，gRPC 负责远程调用和流，mTLS 负责双方身份验证和传输加密。

## 三、一次默认提交怎样运行

### 1. 建立通信

服务端调用链：server.main → serve → create_server。

create_server 读取 server.crt/server.key 与 ca.crt，要求客户端提供受信任证书；创建共享 JobManager，注册 LaserService，默认监听回环端口 50051。

客户端 open_channel 使用 ca.crt 验证服务端，同时出示 client.crt/client.key。Stub 则把 Python 方法调用转换成对应 RPC，不需要业务代码手写网络分包。

### 2. 一次提交完整参数

客户端调用链：client.main → run → make_request。

make_request 读取 request.json，转换为 SubmitJobRequest，生成/检查 UUID，再按 CLI 选项覆盖模式、激光选择、文件名等。主要业务参数校验仍由服务端 validate_params 完成，客户端不是完整工艺预校验器。

run 先确认 GetServerInfo.api_version 为 1.2，再查询当前记录。如果新 ID 将替换上一条终态，preserve_previous_terminal 会先保存旧终态，然后才 SubmitJob。

雕刻图像不随请求上传，只传 image_name，让服务端从固定目录读取。曲线不同，CurveData.content 本身随参数传输。

### 3. 接收成功就返回，不等待完整解析

服务端调用链：LaserService.SubmitJob → JobManager.submit。

submit 在 asyncio.Lock 内处理：

1. 检查 UUID；同当前 ID 直接返回原作业，忽略本次参数。
2. 对新 ID 校验参数、枚举、有限数字、必需子消息、曲线 SHA-256 和调试约束。
3. 当前有非终态作业则拒绝，返回 3003。
4. 创建 Job，复制参数，生成 QUEUED/revision=1 的快照，替换旧终态记录。
5. asyncio.create_task(_run(job))，启动独立于 RPC 生命周期的异步任务，然后返回接收结果。

SubmitJob 成功只是接收成功，不是解析成功。create_task 是同一事件循环上的异步任务，不等于新建线程。文件读取通过 executor 移出事件循环，避免阻塞心跳和查询。

### 4. 先返回启动参数

_run 进入 RUNNING，模拟等待，读取服务端 JSON，再通过 build_initial_result 构造启动参数，发布 READY + initial_result。

默认样例：图像宽 12000、高 6000、单光总列数 12000；Advance = 25.4 / 1200；线速度 = π × 150 × 300 / 60000 m/s。双光总列数和 OFFSET 列数来自人工样例，不是实际工艺计算。

启动参数发布后不再改变。真实上位机可将这些参数交给 PLC，但 Demo 仅显示。READY 不是 PLC 启动许可，服务端也不等待客户端或 PLC 确认才继续解析。

```mermaid
stateDiagram-v2
    QUEUED --> RUNNING
    RUNNING --> READY
    READY --> SUCCEEDED
    QUEUED --> FAILED
    RUNNING --> FAILED
    READY --> FAILED
    QUEUED --> CANCELED
    RUNNING --> CANCELED
    READY --> CANCELED
```

这些是解析状态，不是设备状态。

### 5. 陆续确认蛙跳，推送累计全量

启用蛙跳时，_run 逐项取人工数组；build_mock_leap 校验升序、不重叠、不越界，再调用 _update 追加。

| 内部阶段 | 状态 | 累计列表 | Demo 提供的解析列号 |
|---|---|---|---|
| 参数就绪 | READY | [] | 未提供 |
| 第一次确认 | READY | [(100,140)] | 140 |
| 第二次确认 | READY | [(100,140),(800,920)] | 920 |
| 解析结束 | SUCCEEDED | [(100,140),(800,920)] | 11999 |

解析列号表示已确认解析到哪里，不是 PLC 的当前位置。协议允许进度/解析列号省略，包括成功时；本 Demo 选择在成功时提供末列。

_update 的工作不是直接发网络消息，而是：复制旧快照 → 应用变化 → 检查取消/容量 → revision 加一 → 原子替换快照 → 通知订阅者。复制旧快照使此前启动参数和列表得以保留。

Subscription.latest 保存最新完整快照，changed 事件唤醒 WatchJob。WatchJob 先发当前 SNAPSHOT；参数、列表或状态变化及时 UPDATE；其他变化按默认 500 ms 窗口合并，约 10 秒无发送则发完整 HEARTBEAT。

每个订阅只保留最新完整快照，所以慢客户端可跳过中间版本，不承诺单独看到表中每一行；最终完整列表仍包含全部已发布前缀。心跳不增加 revision，也不证明解析正在前进。

### 6. 客户端接收、校验、显示

调用链：run → monitor_job → watch_once → SnapshotTracker.accept → display_snapshot。

watch_once 持续 await call.read()，不设置短总 deadline。每条消息检查事件类型，并由 SnapshotTracker 校验 ID、状态、版本、启动参数、区间、旧前缀、解析位置和终态一致性。

例如此前收到 [(100,140)]，下一条把第一项改成 (101,140)，客户端会报协议错误，而非照单全收。

display_snapshot 只打印数据，不做 ADS 写入，也没有实现 PLC 确认后的后缀下发。

### 7. 终态后保存

服务端发出 SUCCEEDED/FAILED/CANCELED 完整快照后结束流。客户端正常结束订阅需要有效终态和干净 EOF；终态后再发生传输异常，也会通过 GetJob 核实。

finish → save_terminal 将完整终态保存为 client_results/<job_id>.json，使用临时文件再替换。当前不是每次收到蛙跳都落盘，也没有提交前请求日志；SnapshotTracker 的前一快照仅在进程内存中。

## 四、异常和记录规则

| 情况 | 实现行为 |
|---|---|
| 参数错误 | SubmitJob 同步拒绝，不创建作业，不清除旧记录 |
| 文件不存在/读取失败 | 已接受作业进入 FAILED，job_error 说明原因 |
| READY 后某蛙跳错误 | FAILED，保留已发布启动参数和列表 |
| 累计快照超限 | FAILED/9000，保留旧前缀；正常快照预留错误空间，不截断 |
| 停止订阅 | 解绑该订阅，解析继续 |
| CancelJob | 设置取消事件，任务协作进入 CANCELED，保留已发布数据 |
| 断流或默认 30 秒静默 | monitor_job 取消旧流，用 GetJob 查询原 ID，必要时退避重订阅 |
| 恢复时已终态 | 保存终态，不必重新订阅 |
| 原 ID 返回 3001 | 记录不存在，不自动重交，不猜测设备执行结果 |
| 新 ID 被接受 | 替换旧终态，旧 ID 不再可查询 |
| 服务重启 | 内存记录丢失 |

GetCurrentJob 可找回当前记录；monitor_job 恢复原作业仍坚持原 ID，不会自动跟随另一个当前作业。同 ID 幂等只针对当前记录，没有历史 ID 防重。

## 五、需求怎样落地

| 需求 | 实现位置 |
|---|---|
| 雕刻前只提交一次全部参数 | make_request + SubmitJob，后续订阅/查询 |
| 提前返回必要启动参数 | _run 提前发布 READY + initial_result |
| 蛙跳有多次时陆续返回 | _run 逐项确认 + _update 追加 + WatchJob |
| 没蛙跳也能完成 | 空数组/禁用蛙跳时最终 SUCCEEDED + 空列表 |
| 不维护历史消息补发 | 每条完整快照，重连获取当前全量 |
| 断线不重复启动/误判成功 | monitor_job 核实，不自动 SubmitJob |
| 双方认证与加密 | open_channel/create_server 的 mTLS 配置 |
| 后续换成 WPF/真实解析 | 沿用 proto 契约，替换语言或解析实现 |

设计依据均可从代码及 tests/test_demo.py 找到：解析独立于订阅、完整快照可合并、校验失败不替换旧记录、前缀不可变检查、失败/取消保留数据。

## 六、适用性与边界

- JSON 一次读取，再按阶段模拟确认结果，不是真实图像分块解析。
- 不执行真实曲线映射、噪点、测试步进、OFFSET 算法或解析数据文件输出。
- 不连接 PLC，不实现接收确认、运动、激光或安全联锁。
- 没有生产级作业持久化、历史记录、多客户端所有权和设备授权。
- JSON 终态文件不是 PLC ACK；READY 不是启动许可；SUCCEEDED 不是雕刻完成。

未来对接 PLC 时必须核对作业标识，以 PLC 可恢复的接收确认为下发位置，只发送未确认的后缀。不能每次收到累计列表就全部重发执行。当前客户端只提供经过检查的数据，不代表 PLC 下发已实现。

## 七、建议阅读顺序

1. client.run：客户端整条业务主线。
2. JobManager._run：服务端如何分阶段产生数据。
3. JobManager._update：完整快照如何保持一致。
4. LaserService.WatchJob：快照如何变成网络推送。
5. SnapshotTracker.accept / monitor_job：客户端如何防止错误数据与断线误判。

不必先读自动生成的 pb2 源码，也不用一开始遍历全部 CLI 分支。先看通一次默认提交，再看取消、查询和恢复。
