using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using TwinCAT.Ads;
using oovv_ads_control.Ads;
using TwinCAT;

namespace oovv_ads_control.Services
{
    /// <summary>
    /// 系统级 PLC 变量订阅服务：在 AdsConnectionManager 之上维护一份"订阅登记表"。
    /// 单靠 AddDeviceNotification 一次性注册是不够的——断线重连后旧的通知句柄会失效，
    /// PLC 端也不会再推送，如果不重新注册，订阅者会在完全无感知的情况下"哑火"。
    /// 这里的做法：Subscribe 时把订阅信息登记下来（不仅仅是拿到一个句柄），
    /// 每次连接变为 Connected 时，把登记表里所有订阅重新 AddDeviceNotification 一遍；
    /// 连接一旦不是 Connected，就把缓存的句柄清空，避免拿着已经失效的句柄去 Delete。
    /// </summary>
    public sealed class PlcNotificationService : IDisposable
    {
        private static readonly ILogger Logger = Log.ForContext<PlcNotificationService>();

        private sealed class Subscription
        {
            public required string VariableName { get; init; }
            public required int Size { get; init; }
            public required NotificationSettings Settings { get; init; }
            public required Action<ReadOnlyMemory<byte>> OnValueChanged { get; init; }
            public uint? Handle { get; set; }
        }

        private readonly AdsConnectionManager _connectionManager;
        private readonly object _gate = new();
        private readonly Dictionary<Guid, Subscription> _subscriptions = new();
        private readonly Dictionary<uint, Guid> _handleToSubscriptionId = new();
        private AdsConnection? _attachedConnection;

        public PlcNotificationService(AdsConnectionManager connectionManager)
        {
            _connectionManager = connectionManager;

            // Connected/Disconnected 是 AdsConnectionManager 主动、可靠触发的信号，用来做"连上了就重新注册一遍"；
            // ConnectionStateChanged 只用来处理断线自动重连（同一个 Connection 实例的 Lost -> Connected），
            // 它订阅的时间点在第一次连接成功之后，天然会错过"第一次连接成功"这个事件，不能只靠它。
            _connectionManager.Connected += OnConnected;
            _connectionManager.Disconnected += OnDisconnected;
            _connectionManager.ConnectionStateChanged += OnConnectionStateChanged;

            if (_connectionManager.IsConnected)
                AttachToCurrentConnection();
        }

        /// <summary>
        /// 订阅一个 PLC 变量的变化通知（原始字节，marshal 方式和 BaseSamples 的 EventReading 一致）。
        /// 回调在 ADS 内部线程触发，不在 UI 线程——需要更新界面的话调用方自己 Dispatcher.Invoke。
        /// 当前没连接也可以先订阅，登记表会在连接建立后自动补注册。
        /// 返回的 IDisposable 用于取消订阅，Dispose 时会调用 DeleteDeviceNotification 释放 PLC 端资源。
        /// </summary>
        public IDisposable Subscribe(string variableName, int size, NotificationSettings settings, Action<ReadOnlyMemory<byte>> onValueChanged)
        {
            var id = Guid.NewGuid();
            var subscription = new Subscription
            {
                VariableName = variableName,
                Size = size,
                Settings = settings,
                OnValueChanged = onValueChanged,
            };

            lock (_gate)
            {
                _subscriptions[id] = subscription;
            }

            Logger.Debug("Subscribe 登记 {VariableName}（size={Size}），当前 IsConnected={IsConnected}",
                variableName, size, _connectionManager.IsConnected);

            if (_connectionManager.IsConnected)
                _ = RegisterAsync(id, subscription);

            return new Unsubscriber(this, id);
        }

        /// <summary>
        /// 单个订阅注册失败后的重试节奏：从 2 秒开始翻倍，封顶 20 秒。真实场景是"路由器/PLC 运行时
        /// 重启后，ADS 路由先恢复、PLC 应用程序的符号表还没重新发布完"——ReadStateAsync 能成功、
        /// 连接看起来正常，但这一刻去 AddDeviceNotificationAsync 会报 DeviceSymbolNotFound，
        /// 过几秒符号表就绪后重试就能成功，不是永久性错误，所以要重试而不是放弃。
        /// </summary>
        private static readonly TimeSpan RegisterRetryInitialDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan RegisterRetryMaxDelay = TimeSpan.FromSeconds(20);

        private async Task RegisterAsync(Guid id, Subscription subscription)
        {
            if (await TryRegisterOnceAsync(id, subscription))
                return;

            _ = RetryRegisterLoopAsync(id, subscription);
        }

        /// <summary>
        /// 单个订阅注册一直失败时的后台重试循环。每次醒来先确认订阅还在登记表里、句柄还是空的、
        /// 且连接仍然是 Connected 才会真的去重试——连接如果又断了，这里主动退出，
        /// 交给下一次 HandleConnected -> ReregisterAllAsync 整体重来，不要跟那边的重连撞在一起。
        /// </summary>
        private async Task RetryRegisterLoopAsync(Guid id, Subscription subscription)
        {
            var delay = RegisterRetryInitialDelay;

            while (true)
            {
                await Task.Delay(delay);

                bool stillPending;
                lock (_gate)
                {
                    stillPending = _subscriptions.ContainsKey(id) && subscription.Handle == null;
                }

                if (!stillPending || !_connectionManager.IsConnected)
                    return;

                Logger.Information("重试注册订阅 {VariableName}", subscription.VariableName);

                if (await TryRegisterOnceAsync(id, subscription))
                    return;

                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, RegisterRetryMaxDelay.TotalSeconds));
            }
        }

        /// <summary>真正发起一次 AddDeviceNotificationAsync。成功返回 true 并更新句柄表；失败/异常都只记日志，不抛出，交给调用方决定要不要重试。</summary>
        private async Task<bool> TryRegisterOnceAsync(Guid id, Subscription subscription)
        {
            var connection = _connectionManager.Connection;
            if (connection == null)
            {
                Logger.Debug("RegisterAsync 跳过 {VariableName}：Connection 为 null", subscription.VariableName);
                return false;
            }

            try
            {
                var result = await connection.AddDeviceNotificationAsync(
                    subscription.VariableName, subscription.Size, subscription.Settings, null, CancellationToken.None);

                if (!result.Succeeded)
                {
                    Logger.Warning("AddDeviceNotificationAsync 失败：{VariableName} -> {ErrorCode}（符号路径大概率不对/类型或 size 对不上，也可能是 PLC 刚重启、符号表还没就绪，稍后会自动重试）",
                        subscription.VariableName, result.ErrorCode);
                    return false;
                }

                lock (_gate)
                {
                    // 等注册结果的这段时间里订阅可能已经被取消了，这里要再确认一次还在不在登记表里
                    if (!_subscriptions.ContainsKey(id))
                    {
                        _ = connection.DeleteDeviceNotificationAsync(result.Handle, CancellationToken.None);
                        return true;
                    }

                    subscription.Handle = result.Handle;
                    _handleToSubscriptionId[result.Handle] = id;
                }

                Logger.Information("AddDeviceNotificationAsync 成功：{VariableName} -> handle={Handle}",
                    subscription.VariableName, result.Handle);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "RegisterAsync 抛异常：{VariableName}", subscription.VariableName);
                return false;
            }
        }

        private void Unsubscribe(Guid id)
        {
            Subscription? subscription;

            lock (_gate)
            {
                if (!_subscriptions.Remove(id, out subscription))
                    return;

                if (subscription.Handle.HasValue)
                    _handleToSubscriptionId.Remove(subscription.Handle.Value);
            }

            if (subscription.Handle.HasValue && _connectionManager.Connection is { } connection)
                _ = connection.DeleteDeviceNotificationAsync(subscription.Handle.Value, CancellationToken.None);
        }

        private void OnConnected(object? sender, EventArgs e) => HandleConnected();

        private void OnDisconnected(object? sender, EventArgs e) => HandleDisconnected();

        private void OnConnectionStateChanged(object? sender, ConnectionStateChangedEventArgs e)
        {
            // 断线自动重连（同一个 Connection 实例）走这里；第一次连接成功走上面的 Connected 事件。
            if (e.NewState == ConnectionState.Connected)
                HandleConnected();
            else
                HandleDisconnected();
        }

        private void HandleConnected()
        {
            Logger.Information("连接已确认可用，重新注册所有订阅");
            AttachToCurrentConnection();
            _ = ReregisterAllSafeAsync();
        }

        private void HandleDisconnected()
        {
            // 连接不再可用：旧句柄大概率已经失效，清空缓存，避免之后拿过期句柄去 Delete。
            // 同时立刻从旧 Connection 上解绑 AdsNotification 并清空 _attachedConnection——
            // 不等到下次 AttachToCurrentConnection 再顺带处理，让"当前是否挂着事件"这件事
            // 任何时候都能从 _attachedConnection 是否为 null 直接看出来，排查重连问题时更直观。
            Logger.Information("连接已断开，清空句柄缓存并解绑旧连接的 AdsNotification");
            lock (_gate)
            {
                _handleToSubscriptionId.Clear();
                foreach (var subscription in _subscriptions.Values)
                    subscription.Handle = null;
            }

            if (_attachedConnection != null)
            {
                _attachedConnection.AdsNotification -= OnAdsNotification;
                _attachedConnection = null;
            }
        }

        /// <summary>
        /// AdsConnection 在断线自动重连（Resurrect）时是同一个实例，但手动断开重连会创建新实例——
        /// 用引用比较确保 AdsNotification 事件订阅始终挂在"当前真正在用"的那个 Connection 上。
        /// HandleDisconnected 已经会在断线时把 _attachedConnection 清成 null，这里理论上只会碰到
        /// "从 null 到某个 Connection"或"从某个 Connection 到另一个不同的 Connection"这两种情况。
        /// </summary>
        private void AttachToCurrentConnection()
        {
            var connection = _connectionManager.Connection;
            if (ReferenceEquals(connection, _attachedConnection))
                return;

            if (_attachedConnection != null)
                _attachedConnection.AdsNotification -= OnAdsNotification;

            if (connection != null)
                connection.AdsNotification += OnAdsNotification;

            _attachedConnection = connection;
            Logger.Debug("AdsNotification 事件已挂到{Target}", connection == null ? "（无连接）" : "当前 Connection 上");
        }

        /// <summary>
        /// 包一层日志 + 兜底 try/catch 再调 ReregisterAllAsync——它本身是 fire-and-forget
        /// （HandleConnected 不等它），如果内部真出现 RegisterAsync 自己的 try/catch 之外的异常
        /// （比如 _gate 相关的意外情况），至少要能在日志里看到，而不是变成一个没人观察的 Task 静默消失。
        /// 排查"重连后订阅没反应"时，先看有没有"开始重新注册"和"重新注册完成"这两条日志——
        /// 没有就说明 Connected 事件根本没触发 HandleConnected；有开始没完成，就是这里真的抛了异常。
        /// </summary>
        private async Task ReregisterAllSafeAsync()
        {
            try
            {
                await ReregisterAllAsync();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "ReregisterAllAsync 出现未预期的异常，重连后的订阅可能没有全部恢复");
            }
        }

        private async Task ReregisterAllAsync()
        {
            List<(Guid Id, Subscription Subscription)> snapshot;
            lock (_gate)
            {
                snapshot = new List<(Guid, Subscription)>(_subscriptions.Count);
                foreach (var kv in _subscriptions)
                    snapshot.Add((kv.Key, kv.Value));
            }

            Logger.Information("开始重新注册 {Count} 个订阅", snapshot.Count);

            foreach (var (id, subscription) in snapshot)
                await RegisterAsync(id, subscription);

            Logger.Information("重新注册完成，共 {Count} 个订阅", snapshot.Count);
        }

        private void OnAdsNotification(object? sender, AdsNotificationEventArgs e)
        {
            Action<ReadOnlyMemory<byte>>? callback = null;

            lock (_gate)
            {
                if (_handleToSubscriptionId.TryGetValue(e.Handle, out var id) &&
                    _subscriptions.TryGetValue(id, out var subscription))
                {
                    callback = subscription.OnValueChanged;
                }
            }

            // Logger.Debug("收到 AdsNotification：handle={Handle}，{Bytes} 字节，{Matched}",
            //     e.Handle, e.Data.Length, callback == null ? "找不到对应订阅（handle 没对上）" : "匹配到订阅，回调中");

            callback?.Invoke(e.Data);
        }

        public void Dispose()
        {
            _connectionManager.Connected -= OnConnected;
            _connectionManager.Disconnected -= OnDisconnected;
            _connectionManager.ConnectionStateChanged -= OnConnectionStateChanged;

            if (_attachedConnection != null)
                _attachedConnection.AdsNotification -= OnAdsNotification;

            List<Guid> ids;
            lock (_gate)
            {
                ids = new List<Guid>(_subscriptions.Keys);
            }

            foreach (var id in ids)
                Unsubscribe(id);
        }

        private sealed class Unsubscriber : IDisposable
        {
            private readonly PlcNotificationService _service;
            private readonly Guid _id;
            private bool _disposed;

            public Unsubscriber(PlcNotificationService service, Guid id)
            {
                _service = service;
                _id = id;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _service.Unsubscribe(_id);
            }
        }
    }
}
