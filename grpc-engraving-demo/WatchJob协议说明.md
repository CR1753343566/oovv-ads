# WatchJob 协议说明（v1.2）

对应 [laser_process_v1.2.proto](proto/laser_process_v1.2.proto)。完整字段与错误码以 [处理接口说明V1.2](proto/处理接口说明V1.2.md) 为准。本文说明 Python/Java Demo 的订阅与恢复实现，不定义真实 PLC 控制逻辑。

## 1. 正常流程

```text
GetServerInfo → 确认 api_version="1.2"
GetCurrentJob → 找回当前记录，必要时保存旧终态
SubmitJob(job_id, params) → 接受一次完整参数
WatchJob(WatchJobRequest{job_id})
  ← SNAPSHOT：订阅时完整状态
  ← UPDATE：READY + initial_result
  ← UPDATE：leaps=[A]
  ← UPDATE：leaps=[A,B]
  ← HEARTBEAT：约 10 秒无其他发送时的完整状态
  ← UPDATE：SUCCEEDED / FAILED / CANCELED，最后一条
  → gRPC OK 结束
```

- 所有事件都携带完整 `GetJobReply`，并非增量消息；中间版本可以合并，无历史消息补发接口。
- 晚订阅已终态作业：只返回一条终态 SNAPSHOT 后关流。
- ID 非法/不存在：返回一条带业务错误 status 的 SNAPSHOT，不伪造有效 state/revision，然后关流。TLS/传输错误可能在首条之前发生。
- 一条订阅只针对一个 ID。新作业替换当前记录后，已有旧订阅仍只处理原作业，不切换到新作业。
- 取消订阅不取消解析作业；解析完成不代表 PLC 雕刻完成。

## 2. 快照不变量

| 字段 | 规则 |
|---|---|
| status | 必须显式存在；非 OK 表示本次查询/订阅失败 |
| job_id/state/revision | ID 匹配、状态合法、版本大于 0 |
| progress_percent | 可省略；若提供，在 0～100 内，不以 100% 代替终态 |
| initial_result | READY/SUCCEEDED 必须有；发布后不变；READY 后失败/取消仍保留 |
| leaps | 累计全量，旧前缀不变，长度不缩短，只末尾追加 |
| 区间 | 0 起始、闭区间、作业绝对列号；升序、不重叠、在总列数内 |
| parsed_through_col | 可省略；提供后不倒退、不撤回；若提供，所有蛙跳 end_col 不超过它；已确认范围内不补插蛙跳 |
| job_error | 仅 FAILED 存在，且错误码非 OK |
| 终态 | 不可逆，内容不再变化 |

成功时进度/解析列号仍是可选字段，客户端不得强制要求它们存在。空列表在解析未结束时只表示“尚无已确认蛙跳”；只有成功且列表空才能判定最终没有蛙跳。禁用蛙跳时始终为空，但不能据此提前宣称全部列已解析。

失败/取消保留的数据仅供核实和记录，不表示允许继续雕刻。

## 3. 推送、合并和背压

1. 原子完成“取得初始快照 + 注册订阅”，先发 SNAPSHOT，避免订阅竞争丢失终态。
2. 状态、启动参数或累计列表长度变化及时发送 UPDATE，不等待进度窗口。
3. 仅进度/解析位置等变化，按 Demo 默认 500 ms 窗口合并为最新完整快照，由定时器补发，不依赖下一次解析回调。
4. 每个订阅只保留最新完整快照（Java 另保留待发初始快照）。不维护无限历史队列；Java 的额外唤醒任务也有界。
5. “及时”不代表网络硬实时保证。慢订阅可能直接从 `[A]` 跳到 `[A,B,C]`，甚至从 RUNNING 直接收到终态；完整启动参数和累计前缀仍必须齐全。
6. Java 使用 gRPC `isReady/onReady` 处理传输背压；Python 使用异步流发送。两种 Demo 最多接受 32 个活跃订阅。
7. 终态一旦发出，解绑订阅并结束流，不再补进度或心跳。

READY 与终态之间可能被慢客户端合并，不能要求客户端必须单独见到每个中间状态才能处理最终完整快照。

## 4. 心跳与 revision

从本订阅最后一次实际发送开始计时，约 10 秒无其他消息则发送 HEARTBEAT：

- 携带当前完整快照，不制造进度，不增加 revision。
- 已有需要立即发送的状态/终态时，先发送 UPDATE。
- 终态之后不再发心跳。

`revision` 是完整作业快照的版本，不是蛙跳编号、PLC 接收位置或补发游标。创建时为 1，公开内容变化时原子递增；GetJob/GetCurrentJob、订阅和心跳本身不改变版本。

版本可以跳号。同版本内容必须一致，版本不得倒退。重复快照可以幂等处理，但仍要更新连接活跃时间、检查终态及流结束状态。

## 5. 断流恢复

客户端正常时以 WatchJob 为主，不同时开启高频 GetJob 轮询。

```text
WatchJob 断流 / 静默超时 / 无终态关流 / 终态后传输异常
  → 标记“当前状态待确认”
  → 取消旧订阅
  → GetJob(原 job_id，独立有限超时)
      仍活动 → 校验完整快照，退避后重新 WatchJob
      已终态 → 校验并保存完整终态
      3001   → 原记录不存在，不猜测执行结果，不自动重提
      传输失败 → 有上限地退避重连
```

- Demo 普通 RPC 默认 5 秒超时，流静默检测默认 30 秒，最多额外恢复 5 次。
- WatchJob 不设短总 deadline；30 秒是连续没有任何业务事件的检测窗口，不是作业总时限。
- 正常结束必须收到有效终态且流以 gRPC OK 结束。若终态后传输异常，也要通过 GetJob 核实。
- 提交响应不确定时，只按原 ID 查询，不自动再次 SubmitJob。
- GetCurrentJob 可帮助找回服务端记录，但不能自动把原作业替换成另一个当前 ID，更不能恢复 PLC 执行位置。

## 6. 单记录、持久化与 PLC 边界

服务端只保留当前作业或最近一个终态；新 ID 被接受后替换旧终态，校验失败不替换。同当前 ID 的提交忽略本次参数并返回原作业；没有旧 ID 历史防重。服务重启不保留记录。

Python CLI 将成功/失败/取消的完整快照保存到 `client_results/<job_id>.json`，提交新 ID 前也会查询和保存上一条终态，避免正常单客户端流程覆盖掉唯一服务端记录。多客户端并发替换需另行协调。

**收到 gRPC 消息、保存 JSON、ADS 写入成功、PLC 接收和 PLC 执行是不同的确认边界。** 真正对接 PLC 时，必须以作业标识和 PLC 接收确认下发新增后缀，不能每次收到 `[A,B]` 都重新执行 A、B。实时控制、安全联锁及数据不足时的受控处理留在 PLC。

## 7. 容量与 mTLS

Demo 消息和模拟文件上限为 1 MiB。非终态快照预留 4096 字节错误空间；容量不足时明确 FAILED/9000，保留此前完整列表，不截断或悄悄丢条目。协议没有专用容量错误码或最大蛙跳条数字段。

只使用 mTLS：校验 CA、服务端主机名和客户端证书，不提供明文降级。业务 HEARTBEAT 与 HTTP/2 PING 不互相替代：

- HEARTBEAT 表示应用仍能取得并发送作业状态，不代表解析正在前进。
- HTTP/2 keepalive 检测传输栈响应，不保证业务线程健康。
- 两种 Demo 的 keepalive 为 60 秒、ACK 超时 20 秒，仅在活跃 RPC 时启用；不应只改客户端频率而忽略服务端允许值。

## 8. 验证入口

- Python：在本 Demo 目录运行 `.\.venv\Scripts\python.exe -m unittest discover -s tests -v`。
- Java：在 Java 工程目录运行 `mvn -o test`。
- 跨语言：先 Maven package，再按 Java README 运行 `tests/java_interop.py`。

测试覆盖完整快照、累计前缀、单记录替换、终态、限频定时补发、背压、断流兜底与真实 mTLS 负例。具体测试结果见两端 README。
