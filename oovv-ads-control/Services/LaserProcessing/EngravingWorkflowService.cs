using System.IO;
using Google.Protobuf;
using Grpc.Core;
using Laser.V1;
using oovv_ads_control.Config;
using oovv_ads_control.Models.Engraving;
using Serilog;

namespace oovv_ads_control.Services.LaserProcessing
{
    /// <summary>页面显示快照；Snapshot 只是已接收数据，不是 PLC 接收确认。</summary>
    public sealed record LaserWorkflowStatus(bool IsMonitoring, string Message, string JobId, GetJobReply? Snapshot);

    /// <summary>一次提交、全量订阅、原 ID 恢复；与 PLC 运动控制完全分离。</summary>
    public sealed class EngravingWorkflowService : IDisposable
    {
        private readonly LaserJobStore _store = new();
        private readonly CancellationTokenSource _lifetime = new();
        private readonly object _statusGate = new();
        private LaserWorkflowStatus _current = new(false, "未开始解析；未下发 PLC", string.Empty, null);
        private int _running;
        private int _disposed;
        private LaserClientOptions? _activeOptions;

        public event EventHandler<LaserWorkflowStatus>? StatusChanged;
        public LaserWorkflowStatus Current
        {
            get
            {
                lock (_statusGate)
                    return _current with { Snapshot = _current.Snapshot?.Clone() };
            }
        }

        /// <summary>只提交冻结的当前单元，不执行整表队列。</summary>
        public Task StartAsync(EngravingUnit unit) => RunExclusiveAsync(async cancellationToken =>
        {
            var previous = await _store.LoadCurrentAsync(cancellationToken).ConfigureAwait(false);
            if (previous != null && !previous.Rejected && !previous.ConfirmedTerminal)
                throw new InvalidOperationException($"本机保留未确认作业 {previous.JobId}，请先『恢复查询』；不会自动重提。");
            var options = await LaserClientOptions.LoadAsync(cancellationToken).ConfigureAwait(false);
            var request = await EngravingRequestBuilder.BuildAsync(unit, options, cancellationToken).ConfigureAwait(false);
            using var client = new LaserGrpcClient(options);
            await CheckServerAsync(client, request.CalculateSize(), cancellationToken).ConfigureAwait(false);
            await PreserveServerTerminalAsync(client, cancellationToken).ConfigureAwait(false);
            var record = new LaserJobRecord
            {
                Endpoint = options.Endpoint,
                JobId = request.JobId,
                Unit = unit,
                RequestJson = JsonFormatter.Default.Format(request)
            };
            // 在网络提交之前落盘，即使响应丢失，也只能用这个 ID 查询，而不是再次创建作业。
            await _store.SaveAsync(record, true, cancellationToken).ConfigureAwait(false);
            _activeOptions = options;
            Publish(true, "正在提交解析请求（未下发 PLC）", record.JobId, null);
            var uncertain = false;
            try
            {
                var reply = await client.Stub.SubmitJobAsync(request, deadline: client.UnaryDeadline,
                    cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
                if (reply.Status != null && reply.Status.Code != ErrorCode.Ok)
                {
                    record.Rejected = true;
                    await _store.SaveAsync(record, true, cancellationToken).ConfigureAwait(false);
                }
                LaserSnapshotTracker.RequireOk(reply.Status);
                if (reply.JobId != request.JobId || !Enum.IsDefined(reply.State) || reply.State == JobState.Unspecified)
                    throw new InvalidOperationException("提交响应 ID 或状态无效；请按原 ID 恢复查询。");
            }
            catch (Exception ex) when (IsTransportFailure(ex) && !cancellationToken.IsCancellationRequested)
            {
                uncertain = true;
                Publish(true, "提交响应未确认，正在查询原 ID；不会重复提交", record.JobId, null);
            }
            var tracker = new LaserSnapshotTracker(record.JobId, request.Params.LeapEnabled, request.Params);
            await MonitorAsync(client, record, tracker, uncertain, cancellationToken).ConfigureAwait(false);
        });

        /// <summary>仅恢复本地保存的 ID；不会自动接管服务端的其他作业。</summary>
        public Task ResumeAsync() => RunExclusiveAsync(async cancellationToken =>
        {
            var record = await _store.LoadCurrentAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("本机没有可恢复的作业记录。");
            var parameters = record.RequestJson == null ? null : SubmitJobRequest.Parser.ParseJson(record.RequestJson).Params;
            var tracker = new LaserSnapshotTracker(record.JobId, parameters?.LeapEnabled, parameters);
            GetJobReply? saved = null;
            if (record.SnapshotJson != null)
                saved = tracker.Accept(GetJobReply.Parser.ParseJson(record.SnapshotJson));
            Publish(true, "正在按原 ID 核实；本地结果仅供追溯，未下发 PLC", record.JobId, saved);
            if (record.Rejected || record.ConfirmedTerminal)
            {
                Publish(true, record.Rejected ? "该请求已被明确拒绝，无需恢复解析" : "已读取本地已确认终态；未下发 PLC", record.JobId, saved);
                return;
            }
            var options = await LaserClientOptions.LoadAsync(cancellationToken).ConfigureAwait(false);
            if (!Uri.Equals(new Uri(record.Endpoint), new Uri(options.Endpoint)))
                throw new InvalidOperationException("配置的服务端与作业日志不一致，请恢复原 Endpoint 后查询。");
            using var client = new LaserGrpcClient(options);
            await CheckServerAsync(client, 0, cancellationToken).ConfigureAwait(false);
            _activeOptions = options;
            await MonitorAsync(client, record, tracker, true, cancellationToken).ConfigureAwait(false);
        });

        /// <summary>接受取消不等于 CANCELED，更不等于设备已停机。</summary>
        public Task CancelAsync() => Task.Run(async () =>
        {
            var status = Current;
            var options = _activeOptions;
            if (!status.IsMonitoring || string.IsNullOrEmpty(status.JobId) || options == null)
                throw new InvalidOperationException("请先恢复原任务的跟踪，再取消解析。");
            // 独立通道只用于短 RPC，避免主订阅结束释放通道时影响取消请求。
            using var client = new LaserGrpcClient(options);
            var reply = await client.Stub.CancelJobAsync(new CancelJobRequest { JobId = status.JobId },
                deadline: client.UnaryDeadline, cancellationToken: _lifetime.Token).ResponseAsync.ConfigureAwait(false);
            if (reply.Status?.Code != ErrorCode.JobAlreadyFinished)
                LaserSnapshotTracker.RequireOk(reply.Status);
            Log.Information("解析取消请求 JobId={JobId} Code={Code}，等待终态确认", status.JobId, reply.Status?.Code);
        }, _lifetime.Token);

        private async Task RunExclusiveAsync(Func<CancellationToken, Task> action)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
                throw new InvalidOperationException("已有解析操作正在跟踪。");
            Publish(true, "正在准备解析通信；未下发 PLC", string.Empty, null);
            try
            {
                // 证书导入和文件处理也不占用 UI 线程。
                await Task.Run(() => action(_lifetime.Token), _lifetime.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var current = Current;
                Publish(true, "操作未完成 / 状态需核实：" + ex.Message, current.JobId, current.Snapshot);
                Log.Warning(ex, "解析通信中止 JobId={JobId}，未执行 PLC 写入", current.JobId);
                throw;
            }
            finally
            {
                _activeOptions = null;
                var current = Current;
                Interlocked.Exchange(ref _running, 0);
                Publish(false, current.Message, current.JobId, current.Snapshot);
            }
        }

        private static async Task CheckServerAsync(LaserGrpcClient client, int requestBytes, CancellationToken cancellationToken)
        {
            var info = await client.Stub.GetServerInfoAsync(new GetServerInfoRequest(), deadline: client.UnaryDeadline,
                cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
            if (info.ApiVersion != "1.2")
                throw new InvalidOperationException($"服务端 API 为 {info.ApiVersion}，客户端要求 1.2。");
            if (info.MaxMessageBytes == 0 || requestBytes > info.MaxMessageBytes)
                throw new InvalidOperationException("服务端消息容量无效或不足以接收完整请求。");
        }

        private async Task PreserveServerTerminalAsync(LaserGrpcClient client, CancellationToken cancellationToken)
        {
            var snapshot = await client.Stub.GetCurrentJobAsync(new GetCurrentJobRequest(), deadline: client.UnaryDeadline,
                cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
            if (snapshot.Status?.Code == ErrorCode.JobNotFound)
                return;
            LaserSnapshotTracker.RequireOk(snapshot.Status);
            new LaserSnapshotTracker(snapshot.JobId).Accept(snapshot);
            if (!LaserSnapshotTracker.IsTerminal(snapshot.State))
                throw new InvalidOperationException($"服务端已有未结束作业 {snapshot.JobId}，不会接管或覆盖。");
            await _store.SaveAsync(new LaserJobRecord
            {
                Endpoint = client.Options.Endpoint,
                JobId = snapshot.JobId,
                SnapshotJson = JsonFormatter.Default.Format(snapshot),
                ConfirmedTerminal = true
            }, false, cancellationToken).ConfigureAwait(false);
        }

        private async Task MonitorAsync(LaserGrpcClient client, LaserJobRecord record, LaserSnapshotTracker tracker,
            bool queryFirst, CancellationToken cancellationToken)
        {
            var failures = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (queryFirst && await QueryAsync(client, record, tracker, cancellationToken).ConfigureAwait(false))
                        return;
                    await WatchOnceAsync(client, record, tracker, cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (Exception ex) when (IsTransportFailure(ex) && !cancellationToken.IsCancellationRequested)
                {
                    Publish(true, "通信中断 / 当前状态未知，正在查询原 ID（未下发 PLC）", record.JobId, Current.Snapshot);
                    // 即使配置不重试，也做一次 GetJob 核实，包括收到终态却未正常 EOF 的情况。
                    try
                    {
                        if (await QueryAsync(client, record, tracker, cancellationToken).ConfigureAwait(false))
                            return;
                    }
                    catch (Exception queryError) when (IsTransportFailure(queryError) && !cancellationToken.IsCancellationRequested)
                    {
                        Log.Warning(queryError, "原 ID 查询暂不可用 JobId={JobId}", record.JobId);
                    }
                    if (failures++ >= client.Options.ReconnectAttempts)
                        throw new IOException("通信恢复次数耗尽；任务状态未确认，请稍后按原 ID 恢复查询。", ex);
                    queryFirst = true;
                    Publish(true, "等待恢复通信 / 当前状态未知（未下发 PLC）", record.JobId, Current.Snapshot);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(1 << Math.Min(failures - 1, 4), 15)), cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        private async Task<bool> QueryAsync(LaserGrpcClient client, LaserJobRecord record, LaserSnapshotTracker tracker,
            CancellationToken cancellationToken)
        {
            var snapshot = await client.Stub.GetJobAsync(new GetJobRequest { JobId = record.JobId },
                deadline: client.UnaryDeadline, cancellationToken: cancellationToken).ResponseAsync.ConfigureAwait(false);
            await AcceptAsync(record, tracker, snapshot, cancellationToken).ConfigureAwait(false);
            if (!LaserSnapshotTracker.IsTerminal(snapshot.State))
                return false;
            await ConfirmTerminalAsync(record, snapshot, cancellationToken).ConfigureAwait(false);
            return true;
        }

        private async Task WatchOnceAsync(LaserGrpcClient client, LaserJobRecord record, LaserSnapshotTracker tracker,
            CancellationToken cancellationToken)
        {
            using var call = client.Stub.WatchJob(new WatchJobRequest { JobId = record.JobId }, cancellationToken: cancellationToken);
            var first = true;
            GetJobReply? last = null;
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                idle.CancelAfter(TimeSpan.FromSeconds(client.Options.StreamIdleTimeoutSeconds));
                if (!await call.ResponseStream.MoveNext(idle.Token).ConfigureAwait(false))
                    break;
                var message = call.ResponseStream.Current;
                if (message.Snapshot == null)
                    throw new InvalidOperationException("协议错误：订阅事件缺少快照。");
                LaserSnapshotTracker.RequireOk(message.Snapshot.Status);
                if (first ? message.EventType != WatchJobEventType.Snapshot
                    : message.EventType is not (WatchJobEventType.Update or WatchJobEventType.Heartbeat))
                    throw new InvalidOperationException("协议错误：订阅事件顺序或类型无效。");
                if (last != null && LaserSnapshotTracker.IsTerminal(last.State))
                    throw new InvalidOperationException("协议错误：终态之后仍有事件。");
                first = false;
                last = message.Snapshot;
                await AcceptAsync(record, tracker, last, cancellationToken).ConfigureAwait(false);
            }
            if (last == null || !LaserSnapshotTracker.IsTerminal(last.State))
                throw new IOException("订阅在非终态提前结束。");
            await ConfirmTerminalAsync(record, last, cancellationToken).ConfigureAwait(false);
        }

        private async Task AcceptAsync(LaserJobRecord record, LaserSnapshotTracker tracker, GetJobReply snapshot,
            CancellationToken cancellationToken)
        {
            tracker.Accept(snapshot);
            var json = JsonFormatter.Default.Format(snapshot);
            if (record.SnapshotJson != json)
            {
                record.SnapshotJson = json;
                await _store.SaveAsync(record, true, cancellationToken).ConfigureAwait(false);
                Log.Information("解析快照已保存 JobId={JobId} State={State} Revision={Revision} Leaps={Leaps}",
                    snapshot.JobId, snapshot.State, snapshot.Revision, snapshot.Leaps.Count);
            }
            Publish(true, Describe(snapshot) + "；未下发 PLC", record.JobId, snapshot);
        }

        private async Task ConfirmTerminalAsync(LaserJobRecord record, GetJobReply snapshot, CancellationToken cancellationToken)
        {
            record.ConfirmedTerminal = true;
            await _store.SaveAsync(record, true, cancellationToken).ConfigureAwait(false);
            Publish(true, Describe(snapshot) + "，终态已保存；未下发 PLC", record.JobId, snapshot);
        }

        private static string Describe(GetJobReply snapshot) => snapshot.State switch
        {
            JobState.Queued => "排队等待解析",
            JobState.Running => "初始解析中",
            JobState.Ready => "启动参数已就绪，继续解析",
            JobState.Succeeded => "解析成功（不等于雕刻完成）",
            JobState.Failed => $"解析失败：{snapshot.JobError?.Message}",
            JobState.Canceled => "解析已取消（不代表设备已停机）",
            _ => "解析状态未知"
        };

        private static bool IsTransportFailure(Exception exception) => exception is IOException or OperationCanceledException
            || exception is RpcException rpc && rpc.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded
                or StatusCode.Cancelled or StatusCode.Internal or StatusCode.Unknown;

        private void Publish(bool monitoring, string message, string jobId, GetJobReply? snapshot)
        {
            var status = new LaserWorkflowStatus(monitoring, message, jobId, snapshot?.Clone());
            lock (_statusGate)
                _current = status;
            if (Volatile.Read(ref _disposed) == 0)
                StatusChanged?.Invoke(this, status);
        }

        /// <summary>退出只停止本机跟踪，不发送取消作业或 PLC 停机指令。</summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _lifetime.Cancel();
            // RPC 仍可能读取 Token，不在任务退出前释放 CTS。
        }
    }
}
