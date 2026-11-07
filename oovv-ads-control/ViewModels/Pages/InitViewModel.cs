using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Serilog;
using TwinCAT.Ads;
using oovv_ads_control.Ads;
using oovv_ads_control.Config;
using oovv_ads_control.Models;
using oovv_ads_control.Models.AdsData;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 初始化页：对接《初始化页_变量映射需求 V1.0》，符号全部在 PlcVariables.AdsData.MotionInit* 里登记。
    ///
    /// 命令语义（需求 0 节 + 用户确认）：
    /// - InitCommandAxisX/Y/Z、ZeroCommandAllAxis 只管写 1，PLC 侧自己负责在动作完成后把命令位复位为 0，
    ///   HMI 不主动清 0——当前值仍随 MotionInitStatus 整包一起推回来，界面看到的是 PLC 复位后的结果。
    /// - X/Y 轴初始化不再要求"必须先初始化 Z"（旧原型演示逻辑已删除）：这类顺序联锁按项目规范
    ///   （见 wpf-ads-hmi 技能）应该留在 PLC 侧，由 Ready/MoveEnable*/InitStatus* 这些位自然驱动 UI，
    ///   HMI 不重复判断。
    /// - 解锁其它页面的信号只用 ZeroStatusAllAxis（不叠加三轴 InitStatus）。
    /// - 门禁按位分开，不做"整页按 Ready 置灰"：Ready（可执行初始化）在三轴初始化完成后会被 PLC
    ///   置回 0，当整页门禁会把"三轴回零位"和速度设置在最该用的时候禁掉。现在初始化按钮看 Ready、
    ///   点动按钮看 MoveEnable*、回零位按钮看 ZeroReady、手动速度设置不设门禁（配置量）。
    /// - 点动 6 个方向走 Views/Behaviors/JogButtonBehavior 的按下=1/松开=0，不走普通 Command 点击语义，
    ///   所以没有接 Button.Command，只接了直接的 IsEnabled 绑定（见 InitView.xaml）。
    ///
    /// 变量表 V1.1 变更：HomeReady/HomeCommandAllAxis/HomeStatusAllAxis 改名为 ZeroReady/
    /// ZeroCommandAllAxis/ZeroStatusAllAxis；小车速度/角速度/Z轴速度（SpeedXAxis/RotateSpeedYAxis/
    /// SpeedZAxis）改成读写 PlcVariables.GPersistentVar.Motion.ManualSpeedAxisX/Y/Z——这三个是 GVL
    /// 程序里跟 ADSData 平级的另一个成员，不随 MotionInitStatus 整包推送，靠 OnConnected 时 ReadAsync
    /// 一次 + 每次写入后重新 ReadAsync 确认（见 EditSpeedAsync/CacheManualSpeed）。
    /// LineSpeedYAxis（线速度）原型本来就有，变量表里暂时没有对应符号，接的是占位符号
    /// ManualLineSpeedAxisY，读写预期会失败（符号不存在），这是等变量表补充前的正常现象。
    ///
    /// MotionInitStatus 推送按 wpf-ads-hmi 规范的"生产者-消费者缓冲"处理：真实轴数据哪怕没在动，
    /// 编码器噪声也会让 ActualSpeed*/ActualPosition* 持续微小抖动，OnChange 模式几乎每个周期都推送——
    /// OnStatusChanged（ADS 回调线程）只负责把最新一份存进 _pendingStatus，不做任何 UI/Dispatcher
    /// 操作；_statusRefreshTimer 按固定节奏（200ms）在 UI 线程上取数据刷新界面（见 FlushPendingStatus/
    /// ApplyStatus），跟 ADS 实际推送频率解耦，避免高频通知反压 UI 线程。
    /// </summary>
    public sealed class InitViewModel : PageViewModelBase
    {
        private static readonly ILogger Logger = Log.ForContext<InitViewModel>();

        private readonly AdsConnectionManager _connectionManager;
        private readonly PlcVariableService _variableService;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Dictionary<RollField, PlcVariable<float>> _speedFieldVariables = new();
        private IDisposable? _statusSubscription;

        // 生产者-消费者缓冲（wpf-ads-hmi 规范）：真实轴数据哪怕没在动，编码器噪声也会让
        // ActualSpeed*/ActualPosition* 持续微小抖动，OnChange 模式下几乎每个周期都会触发一次通知。
        // ADS 回调线程（OnStatusChanged）只负责把最新一份存进 _pendingStatus，不碰 UI、不切线程；
        // UI 刷新交给 _statusRefreshTimer 按固定节奏从缓冲区取——跟 ADS 推送频率解耦，不会被
        // 高频通知反压。
        private readonly object _statusGate = new();
        private readonly DispatcherTimer _statusRefreshTimer;
        private MotionInitStatusStruct? _pendingStatus;

        private bool _isOnline;
        private bool _ready;
        private bool _initStatusAxisX;
        private bool _initStatusAxisY;
        private bool _initStatusAxisZ;
        private bool _zeroReady;
        private bool _zeroStatusAllAxis;
        private bool _moveEnableXAxis;
        private bool _moveEnableYAxis;
        private bool _moveEnableZAxis;

        private string _actualSpeedXAxisText = "-- m/min";
        private string _actualPositionXAxisText = "-- mm";
        private string _actualLineSpeedYAxisText = "-- m/s";
        private string _actualRotateSpeedYAxisText = "-- rpm";
        private string _actualPositionZAxisText = "-- mm";

        public InitViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            _connectionManager = connectionManager;
            _variableService = variableService;

            // X/Y/Z 三轴手动设置速度：对应 GVL.gPersistentVar.Motion.ManualSpeedAxisX/Y/Z（变量表 V1.1
            // 新增，跟 MotionInit 不是同一个成员，没有整包推送）——写走单个 PlcVariable<float>，
            // 当前值靠连接建立时的一次性 ReadAsync（见 OnConnected）+ 写入后重新 ReadAsync 回显确认。
            // LineSpeedYAxis（线速度）是原型本来就有的手动设置框，变量表里暂时没有对应符号，
            // 先接一个占位符号 ManualLineSpeedAxisY（见 PlcVariables 对应注释），该读/写失败就失败，
            // 不影响同批里 X/角速度/Z 这三个已确认符号的读写（见下面 OnConnected/ReadManualSpeedAsync）。
            SpeedXAxis = new RollField("小车速度", "m/min", isManual: true, minimum: 0, maximum: 100);
            RotateSpeedYAxis = new RollField("角速度", "rpm", isManual: true, minimum: 0, maximum: 2000);
            LineSpeedYAxis = new RollField("线速度", "m/s", isManual: true, minimum: 0, maximum: 50);
            SpeedZAxis = new RollField("Z轴速度", "mm/s", isManual: true, minimum: 0, maximum: 200);

            _speedFieldVariables[SpeedXAxis] = PlcVariables.GPersistentVar.Motion.ManualSpeedAxisX;
            _speedFieldVariables[RotateSpeedYAxis] = PlcVariables.GPersistentVar.Motion.ManualSpeedAxisY;
            _speedFieldVariables[LineSpeedYAxis] = PlcVariables.GPersistentVar.Motion.ManualLineSpeedAxisY;
            _speedFieldVariables[SpeedZAxis] = PlcVariables.GPersistentVar.Motion.ManualSpeedAxisZ;

            // 还没连上 PLC 之前，先拿本地记的"上次确认过的值"垫一下，避免空白；一旦连上，
            // OnConnected 会用真实 ReadAsync 的结果覆盖掉，不会一直停留在本地缓存上（同 RollViewModel 的做法）。
            var lastKnownInit = AppStateService.Current.Init;
            SpeedXAxis.Value = lastKnownInit.ManualSpeedAxisX;
            RotateSpeedYAxis.Value = lastKnownInit.ManualSpeedAxisY;
            LineSpeedYAxis.Value = lastKnownInit.ManualLineSpeedAxisY;
            SpeedZAxis.Value = lastKnownInit.ManualSpeedAxisZ;

            _connectionManager.Connected += OnConnected;
            _connectionManager.Disconnected += OnDisconnected;

            _statusSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.MotionInitStatus.Path,
                Marshal.SizeOf<MotionInitStatusStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 500, 0),
                OnStatusChanged);

            // 5Hz 刷新界面，跟 ADS 推送频率（最快 100ms 一次，噪声情况下几乎每次都推）解耦；
            // DispatcherTimer 本身就是在创建它的线程（这里是 UI 线程）上触发 Tick，不需要再切线程。
            _statusRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(200),
            };
            _statusRefreshTimer.Tick += (_, _) => FlushPendingStatus();
            _statusRefreshTimer.Start();

            InitAxisCommand = new RelayCommand(axis => _ = InitAxisAsync((string)axis!), _ => Ready);
            HomeCommand = new RelayCommand(_ => _ = HomeAsync(), _ => ZeroReady);

            JogMoveLeftXCommand = new RelayCommand(pressed => _ = JogAsync(PlcVariables.AdsData.MotionInit.MoveLeftXAxis, (bool)pressed!, "X 左移"));
            JogMoveRightXCommand = new RelayCommand(pressed => _ = JogAsync(PlcVariables.AdsData.MotionInit.MoveRightXAxis, (bool)pressed!, "X 右移"));
            JogMoveClockwiseYCommand = new RelayCommand(pressed => _ = JogAsync(PlcVariables.AdsData.MotionInit.MoveClockwiseYAxis, (bool)pressed!, "Y 顺时针"));
            JogMoveAnticlockwiseYCommand = new RelayCommand(pressed => _ = JogAsync(PlcVariables.AdsData.MotionInit.MoveAnticlockwiseYAxis, (bool)pressed!, "Y 逆时针"));
            JogMoveBackwardZCommand = new RelayCommand(pressed => _ = JogAsync(PlcVariables.AdsData.MotionInit.MoveBackwardZAxis, (bool)pressed!, "Z 后退"));
            JogMoveForwardZCommand = new RelayCommand(pressed => _ = JogAsync(PlcVariables.AdsData.MotionInit.MoveForwardZAxis, (bool)pressed!, "Z 前进"));

            // 手动速度设定值存在 gPersistentVar 里，属于"配置量"，跟 PLC 允不允许执行初始化是两回事；
            // 而且 Ready 在三轴初始化完成后就会回到 0，用它当门禁会导致初始化做完反而改不了速度——
            // 所以这里不加 CanExecute 门禁。
            EditSpeedCommand = new RelayCommand(field => _ = EditSpeedAsync((RollField)field!));
        }

        public override string Title => "初始化";

        /// <summary>是否已经收到过至少一次真实推送；断线后置 false，配合下面各值一起回到"未知"状态。</summary>
        public bool IsOnline
        {
            get => _isOnline;
            private set => SetField(ref _isOnline, value);
        }

        /// <summary>可执行初始化：0 时本页所有命令按钮置灰（见 InitView.xaml 的 Grid/StackPanel IsEnabled）。</summary>
        public bool Ready
        {
            get => _ready;
            private set => SetField(ref _ready, value);
        }

        /// <summary>
        /// 页头徽标：跟"初始化"标题同一行显示 Ready 状态（照 RollViewModel 的写法）。只反映
        /// "现在能不能执行初始化"这一件事——三轴初始化完成后 PLC 会把 Ready 置回 0，这时徽标显示
        /// 不可执行是正常的，回零位/点动/速度设置不受它影响（各自看自己的位，见类注释）。
        /// </summary>
        public override bool HasHeaderBadge => true;

        public override string HeaderBadgeText => Ready ? "🔓 可执行初始化" : "🔒 不可执行初始化";

        public override bool HeaderBadgeIsPositive => Ready;

        public bool InitStatusAxisX
        {
            get => _initStatusAxisX;
            private set => SetField(ref _initStatusAxisX, value);
        }

        public bool InitStatusAxisY
        {
            get => _initStatusAxisY;
            private set => SetField(ref _initStatusAxisY, value);
        }

        public bool InitStatusAxisZ
        {
            get => _initStatusAxisZ;
            private set => SetField(ref _initStatusAxisZ, value);
        }

        public bool ZeroReady
        {
            get => _zeroReady;
            private set => SetField(ref _zeroReady, value);
        }

        public bool ZeroStatusAllAxis
        {
            get => _zeroStatusAllAxis;
            private set => SetField(ref _zeroStatusAllAxis, value);
        }

        public bool MoveEnableXAxis
        {
            get => _moveEnableXAxis;
            private set => SetField(ref _moveEnableXAxis, value);
        }

        public bool MoveEnableYAxis
        {
            get => _moveEnableYAxis;
            private set => SetField(ref _moveEnableYAxis, value);
        }

        public bool MoveEnableZAxis
        {
            get => _moveEnableZAxis;
            private set => SetField(ref _moveEnableZAxis, value);
        }

        public string ActualSpeedXAxisText
        {
            get => _actualSpeedXAxisText;
            private set => SetField(ref _actualSpeedXAxisText, value);
        }

        public string ActualPositionXAxisText
        {
            get => _actualPositionXAxisText;
            private set => SetField(ref _actualPositionXAxisText, value);
        }

        public string ActualLineSpeedYAxisText
        {
            get => _actualLineSpeedYAxisText;
            private set => SetField(ref _actualLineSpeedYAxisText, value);
        }

        public string ActualRotateSpeedYAxisText
        {
            get => _actualRotateSpeedYAxisText;
            private set => SetField(ref _actualRotateSpeedYAxisText, value);
        }

        public string ActualPositionZAxisText
        {
            get => _actualPositionZAxisText;
            private set => SetField(ref _actualPositionZAxisText, value);
        }

        public RollField SpeedXAxis { get; }
        public RollField RotateSpeedYAxis { get; }
        public RollField LineSpeedYAxis { get; }
        public RollField SpeedZAxis { get; }

        /// <summary>其它功能页解锁信号，只看 ZeroStatusAllAxis（用户已确认，不叠加三轴 InitStatus）。</summary>
        public bool IsUnlocked => IsOnline && ZeroStatusAllAxis;

        public string UnlockStatusText => IsUnlocked ? "● 已解锁" : "● 未解锁";

        /// <summary>CommandParameter 传 "X"/"Y"/"Z"。</summary>
        public ICommand InitAxisCommand { get; }

        public ICommand HomeCommand { get; }

        public ICommand JogMoveLeftXCommand { get; }
        public ICommand JogMoveRightXCommand { get; }
        public ICommand JogMoveClockwiseYCommand { get; }
        public ICommand JogMoveAnticlockwiseYCommand { get; }
        public ICommand JogMoveBackwardZCommand { get; }
        public ICommand JogMoveForwardZCommand { get; }

        /// <summary>CommandParameter 传对应的 RollField 实例（SpeedXAxis/RotateSpeedYAxis/LineSpeedYAxis/SpeedZAxis）。</summary>
        public ICommand EditSpeedCommand { get; }

        private async Task InitAxisAsync(string axis)
        {
            var variable = axis switch
            {
                "X" => PlcVariables.AdsData.MotionInit.InitCommandAxisX,
                "Y" => PlcVariables.AdsData.MotionInit.InitCommandAxisY,
                "Z" => PlcVariables.AdsData.MotionInit.InitCommandAxisZ,
                _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, null),
            };

            Logger.Information("初始化页：下发 {Axis} 轴初始化命令 -> {Variable}=True", axis, variable.Path);

            try
            {
                await _variableService.WriteAsync(variable, true);
                Logger.Information("初始化页：{Axis} 轴初始化命令写入成功", axis);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "初始化页：{Axis} 轴初始化命令写入失败", axis);
                ShowToast($"{axis} 轴初始化下发失败：{ex.Message}");
            }
        }

        private async Task HomeAsync()
        {
            Logger.Information("初始化页：下发三轴回零位命令 -> {Variable}=True", PlcVariables.AdsData.MotionInit.ZeroCommandAllAxis.Path);

            try
            {
                await _variableService.WriteAsync(PlcVariables.AdsData.MotionInit.ZeroCommandAllAxis, true);
                Logger.Information("初始化页：三轴回零位命令写入成功");
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "初始化页：三轴回零位命令写入失败");
                ShowToast($"回零下发失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 点动按下/松开各写一次。松开写失败尤其危险——命令位可能卡在 1 让机构持续运动，
        /// 这里先如实提示，真正的兜底（比如失败后重试写 0，或本地看门狗超时强制停止）等联调时
        /// 看真实故障率再决定要不要加。
        /// </summary>
        private async Task JogAsync(PlcVariable<bool> variable, bool pressed, string label)
        {
            var state = pressed ? "按下" : "松开";
            Logger.Information("初始化页：{Label}（{State}）-> {Variable}={Pressed}", label, state, variable.Path, pressed);

            try
            {
                await _variableService.WriteAsync(variable, pressed);
                Logger.Information("初始化页：{Label}（{State}）写入成功", label, state);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "初始化页：{Label}（{State}）写入失败", label, state);
                ShowToast($"{label}（{state}）写入失败：{ex.Message}");
            }
        }

        private async Task EditSpeedAsync(RollField field)
        {
            // 原来这里查不到就静默 return——不弹窗、不提示、不记日志，现场只会看到"点了没反应"。
            if (!_speedFieldVariables.TryGetValue(field, out var variable))
            {
                Logger.Warning("初始化页：{Label} 没有登记对应的 PLC 符号，无法编辑", field.Label);
                ShowToast($"{field.Label} 没有对应的 PLC 变量，无法编辑");
                return;
            }

            Logger.Information("初始化页：打开 {Label} 输入键盘（当前值 {Current}{Unit}）", field.Label, field.Value, field.Unit);

            var current = field.Value ?? 0;
            var newValue = NumericInputDialog.ShowDialog(
                Application.Current.MainWindow,
                parameterName: field.Label,
                unit: field.Unit,
                actualValue: current,
                currentSetpoint: current,
                minimum: field.Minimum,
                maximum: field.Maximum);

            if (!newValue.HasValue)
                return;

            Logger.Information("初始化页：写入 {Label} = {Value}{Unit} -> {Variable}", field.Label, newValue.Value, field.Unit, variable.Path);

            try
            {
                await _variableService.WriteAsync(variable, (float)newValue.Value);

                // 这三个字段不在 MotionInitStatus 整包推送里，没有后续推送能确认 PLC 真的采纳了这个值
                // （写入成功只代表报文送达，可能被钳位/校验拒绝）——写完立刻重新 ReadAsync 一次权威值，
                // 确认过的值才落盘缓存，跟 CylinderEdit/MotionInit 那套"等推送确认再存"是同一个原则，
                // 只是这里没有推送、改用主动重读来扮演"确认"这一步。
                var confirmed = await _variableService.ReadAsync(variable);
                field.Value = confirmed;
                CacheManualSpeed(field, confirmed);
                Logger.Information("初始化页：{Label} 写入确认，当前值 {Value}{Unit}", field.Label, confirmed, field.Unit);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "初始化页：{Label} 写入失败", field.Label);
                ShowToast($"{field.Label} 写入失败：{ex.Message}");
            }
        }

        /// <summary>把确认过的手动速度值存到 AppStateService，供下次启动时垫场；按字段引用分派到 InitState 对应属性。</summary>
        private void CacheManualSpeed(RollField field, float value)
        {
            if (field == SpeedXAxis)
                AppStateService.Update(s => s with { Init = s.Init with { ManualSpeedAxisX = value } });
            else if (field == RotateSpeedYAxis)
                AppStateService.Update(s => s with { Init = s.Init with { ManualSpeedAxisY = value } });
            else if (field == LineSpeedYAxis)
                AppStateService.Update(s => s with { Init = s.Init with { ManualLineSpeedAxisY = value } });
            else if (field == SpeedZAxis)
                AppStateService.Update(s => s with { Init = s.Init with { ManualSpeedAxisZ = value } });
        }

        /// <summary>
        /// 通知回调在 ADS 内部线程触发。真实轴数据哪怕没在动，编码器噪声也会让 ActualSpeed*/
        /// ActualPosition* 持续微小抖动，OnChange 模式下几乎每个周期（100ms）都会触发一次通知——
        /// 这里只负责把最新一份存进 _pendingStatus，不碰 UI、不做 Dispatcher 调用，几乎零耗时，
        /// 不会被 UI 线程的处理速度反压。真正的 UI 刷新交给 _statusRefreshTimer 按固定节奏去取
        /// （见 FlushPendingStatus），跟 ADS 推送频率解耦——这是 wpf-ads-hmi 规范里"高频数据走
        /// 生产者-消费者缓冲"的做法，不是每次通知都直接刷界面。
        /// </summary>
        private void OnStatusChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<MotionInitStatusStruct>(data.Span);

            lock (_statusGate)
            {
                _pendingStatus = value;
            }
        }

        /// <summary>
        /// _statusRefreshTimer 的 Tick 处理，固定节奏（200ms）从缓冲区取最新一份数据刷新界面；
        /// DispatcherTimer 的 Tick 本身就在创建它的 UI 线程上触发，不需要再 Dispatcher.Invoke。
        /// 缓冲区空（这一轮没有新数据）就什么都不做，不会凭空刷新。
        /// </summary>
        private void FlushPendingStatus()
        {
            MotionInitStatusStruct? value;
            lock (_statusGate)
            {
                value = _pendingStatus;
                _pendingStatus = null;
            }

            if (value == null)
                return;

            ApplyStatus(value.Value);
        }

        private void ApplyStatus(MotionInitStatusStruct value)
        {
            IsOnline = true;
            Ready = value.Ready;
            InitStatusAxisX = value.InitStatusAxisX;
            InitStatusAxisY = value.InitStatusAxisY;
            InitStatusAxisZ = value.InitStatusAxisZ;
            ZeroReady = value.ZeroReady;
            ZeroStatusAllAxis = value.ZeroStatusAllAxis;
            MoveEnableXAxis = value.MoveEnableXAxis;
            MoveEnableYAxis = value.MoveEnableYAxis;
            MoveEnableZAxis = value.MoveEnableZAxis;

            ActualSpeedXAxisText = $"{value.ActualSpeedXAxis:0.00} m/min";
            ActualPositionXAxisText = $"{value.ActualPositionXAxis:0.00} mm";
            ActualLineSpeedYAxisText = $"{value.ActualLineSpeedYAxis:0.00} m/s";
            ActualRotateSpeedYAxisText = $"{value.ActualRotateSpeedYAxis:0.00} rpm";
            ActualPositionZAxisText = $"{value.ActualPositionZAxis:0.00} mm";

            RaiseDerivedChanged();
        }

        /// <summary>
        /// 连接建立（含断线重连）时触发一次：X/Y/Z 三轴手动设置速度不在 MotionInitStatus 整包推送里，
        /// 得自己 ReadAsync 一次权威值。事件处理器里的 async void 是项目约定允许的唯一例外。
        /// 四个字段各自独立 try/catch（见 ReadManualSpeedAsync）：LineSpeedYAxis 现在接的是占位符号，
        /// 预期会读失败，不能让它拖累 X/角速度/Z 这三个已确认符号——不放在同一个 try 块里。
        /// </summary>
        private async void OnConnected(object? sender, EventArgs e)
        {
            await ReadManualSpeedAsync(SpeedXAxis, PlcVariables.GPersistentVar.Motion.ManualSpeedAxisX);
            await ReadManualSpeedAsync(RotateSpeedYAxis, PlcVariables.GPersistentVar.Motion.ManualSpeedAxisY);
            await ReadManualSpeedAsync(LineSpeedYAxis, PlcVariables.GPersistentVar.Motion.ManualLineSpeedAxisY);
            await ReadManualSpeedAsync(SpeedZAxis, PlcVariables.GPersistentVar.Motion.ManualSpeedAxisZ);
        }

        private async Task ReadManualSpeedAsync(RollField field, PlcVariable<float> variable)
        {
            try
            {
                var value = await _variableService.ReadAsync(variable);
                Logger.Information("初始化页：读取 {Label} = {Value}{Unit} <- {Variable}", field.Label, value, field.Unit, variable.Path);
                _ = _dispatcher.BeginInvoke(() => field.Value = value);
                CacheManualSpeed(field, value);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "初始化页：读取 {Label} 失败", field.Label);
                ShowToast($"{field.Label} 读取失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 断线时不能停留在可能过期的旧值上，全部回到"未知"（灰/--），符合工程规范。顺手清掉
        /// _pendingStatus——不然断线前残留的最后一份缓冲数据，可能在这里刚置成"未知"之后又被
        /// _statusRefreshTimer 的下一次 Tick 取出来"复活"，盖回旧值。
        /// </summary>
        private void OnDisconnected(object? sender, EventArgs e)
        {
            lock (_statusGate)
            {
                _pendingStatus = null;
            }

            _dispatcher.BeginInvoke(() =>
            {
                IsOnline = false;
                Ready = false;
                InitStatusAxisX = false;
                InitStatusAxisY = false;
                InitStatusAxisZ = false;
                ZeroReady = false;
                ZeroStatusAllAxis = false;
                MoveEnableXAxis = false;
                MoveEnableYAxis = false;
                MoveEnableZAxis = false;

                ActualSpeedXAxisText = "-- m/min";
                ActualPositionXAxisText = "-- mm";
                ActualLineSpeedYAxisText = "-- m/s";
                ActualRotateSpeedYAxisText = "-- rpm";
                ActualPositionZAxisText = "-- mm";

                SpeedXAxis.Value = null;
                RotateSpeedYAxis.Value = null;
                LineSpeedYAxis.Value = null;
                SpeedZAxis.Value = null;

                RaiseDerivedChanged();
            });
        }

        private void RaiseDerivedChanged()
        {
            OnPropertyChanged(nameof(IsUnlocked));
            OnPropertyChanged(nameof(UnlockStatusText));
            OnPropertyChanged(nameof(HeaderBadgeText));
            OnPropertyChanged(nameof(HeaderBadgeIsPositive));
            CommandManager.InvalidateRequerySuggested();
        }

        public override void Dispose()
        {
            _statusRefreshTimer.Stop();
            _statusSubscription?.Dispose();
            _statusSubscription = null;
            _connectionManager.Connected -= OnConnected;
            _connectionManager.Disconnected -= OnDisconnected;
            base.Dispose();
        }
    }
}
