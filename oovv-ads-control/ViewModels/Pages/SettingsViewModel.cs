using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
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
    /// 设置页：系统设置来自 PLC 通知；在线模式切换等待设备确认，离线仅选择本机界面。
    /// 激光激活沿用设备 Ready 门控，版本与文件目录保持本机配置逻辑。
    /// </summary>
    public sealed class SettingsViewModel : PageViewModelBase
    {
        private readonly AdsConnectionManager _connectionManager;
        private readonly PlcVariableService _variableService;
        private readonly EngravingModeService _modeService;
        private readonly CancellationTokenSource _lifetime = new();
        private TaskCompletionSource<bool>? _modeConfirmation;
        private CylinderModuleType _requestedMode;
        private string? _modeMessage;
        private bool _disposed;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private IDisposable? _statusSubscription;

        private bool _ready;
        private bool _laser1Active;
        private bool _laser2Active;
        private CylinderModuleType _cylinderModule = CylinderModuleType.Direct;
        private bool _isEnglish;
        private string _engraveFilesFolder = string.Empty;

        public SettingsViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService,
            PlcVariableService variableService, EngravingModeService modeService)
        {
            _connectionManager = connectionManager;
            _variableService = variableService;
            _modeService = modeService;
            _cylinderModule = modeService.Mode;
            _modeService.Changed += OnModeChanged;

            EngraveFilesFolder = AppConfigService.Load().EngraveFilesFolder;

            _connectionManager.Disconnected += OnDisconnected;

            _statusSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.SystemSetStatus.Path,
                Marshal.SizeOf<SystemSetStatusStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 200, 0),
                OnStatusChanged);

            SetChineseCommand = new RelayCommand(_ => IsEnglish = false);
            SetEnglishCommand = new RelayCommand(_ =>
            {
                IsEnglish = true;
                ShowToast("English 界面尚未支持，仍显示中文");
            });

            ToggleLaser1Command = new RelayCommand(_ => _ = ToggleLaserAsync(1), _ => Ready);
            ToggleLaser2Command = new RelayCommand(_ => _ = ToggleLaserAsync(2), _ => Ready);

            SetCylinderModuleCommand = new AsyncRelayCommand(SetCylinderModuleAsync, OnModeError,
                parameter => CanSwitchMode && parameter is CylinderModuleType module
                    && module is CylinderModuleType.Direct or CylinderModuleType.Ceramic);

            BrowseEngraveFilesFolderCommand = new RelayCommand(_ => BrowseEngraveFilesFolder());
        }

        public override string Title => "设置";

        // ---- 版本信息（对应设计稿的"版本信息"分组，纯只读展示）----
        public string SoftwareVersionText { get; } = "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0");

        /// <summary>TODO：目前没有读取 PLC/固件版本的符号或接口，接入后把这里改成真实值。</summary>
        public string PlcVersionText => "—";

        /// <summary>TODO：同上，激光器固件版本暂无数据来源。</summary>
        public string FirmwareVersionText => "—";

        /// <summary>TODO：同上，HMI（本机软件）构建日期等信息暂无数据来源。</summary>
        public string HmiVersionText => "—";

        /// <summary>激光设置仍受 PLC Ready 门控，离线界面选择不依赖此值。</summary>
        public bool Ready
        {
            get => _ready;
            private set
            {
                if (SetField(ref _ready, value))
                    OnPropertyChanged(nameof(CanSwitchMode));
            }
        }

        public bool CanSwitchMode => !_disposed && !_modeService.IsModeSwitching && !_modeService.IsOperationActive
            && (!_connectionManager.IsConnected || Ready);
        public string ModeStatusText => _modeMessage ?? _modeService.ConfirmationText;

        public bool Laser1Active
        {
            get => _laser1Active;
            private set => SetField(ref _laser1Active, value);
        }

        public bool Laser2Active
        {
            get => _laser2Active;
            private set => SetField(ref _laser2Active, value);
        }

        public CylinderModuleType CylinderModule
        {
            get => _cylinderModule;
            private set
            {
                if (SetField(ref _cylinderModule, value))
                {
                    OnPropertyChanged(nameof(IsCylinderModuleRubber));
                    OnPropertyChanged(nameof(IsCylinderModuleDirect));
                    OnPropertyChanged(nameof(IsCylinderModuleCeramic));
                }
            }
        }

        /// <summary>三个分段按钮各自的选中态，供 SettingsView.xaml 的 SegmentButtonStyle 判断高亮（DataTrigger 只能判断简单值，不能直接比较枚举）。</summary>
        public bool IsCylinderModuleRubber => CylinderModule == CylinderModuleType.Rubber;
        public bool IsCylinderModuleDirect => CylinderModule == CylinderModuleType.Direct;
        public bool IsCylinderModuleCeramic => CylinderModule == CylinderModuleType.Ceramic;

        /// <summary>纯本地界面状态，见类注释——项目还没有真正的多语言支持。</summary>
        public bool IsEnglish
        {
            get => _isEnglish;
            private set => SetField(ref _isEnglish, value);
        }

        public string EngraveFilesFolder
        {
            get => _engraveFilesFolder;
            private set
            {
                if (SetField(ref _engraveFilesFolder, value))
                    OnPropertyChanged(nameof(EngraveFilesFolderDisplayText));
            }
        }

        public string EngraveFilesFolderDisplayText => string.IsNullOrWhiteSpace(EngraveFilesFolder) ? "（未配置）" : EngraveFilesFolder;

        public ICommand SetChineseCommand { get; }
        public ICommand SetEnglishCommand { get; }

        public ICommand ToggleLaser1Command { get; }
        public ICommand ToggleLaser2Command { get; }

        /// <summary>CommandParameter 传 CylinderModuleType（黑胶/直雕/陶瓷）。</summary>
        public ICommand SetCylinderModuleCommand { get; }

        public ICommand BrowseEngraveFilesFolderCommand { get; }

        private async Task ToggleLaserAsync(int laserNumber)
        {
            var variable = laserNumber == 1 ? PlcVariables.AdsData.SystemSet.EnableLaser1 : PlcVariables.AdsData.SystemSet.EnableLaser2;
            var newValue = laserNumber == 1 ? !Laser1Active : !Laser2Active;

            try
            {
                await _variableService.WriteAsync(variable, newValue);

                if (laserNumber == 1)
                    Laser1Active = newValue; // 乐观更新，真正确认以后续 SystemSetStatus 推送为准
                else
                    Laser2Active = newValue;
            }
            catch (Exception ex)
            {
                ShowToast($"激光{laserNumber} 激活状态写入失败：{ex.Message}");
            }
        }

        private async Task SetCylinderModuleAsync(object? parameter)
        {
            if (parameter is not CylinderModuleType module || !CanSwitchMode)
                return;
            var label = module == CylinderModuleType.Ceramic ? "陶瓷" : "直雕";
            if (!_connectionManager.IsConnected)
            {
                _modeMessage = null;
                _modeService.SetDeviceUnknown();
                _modeService.SelectLocalMode(module);
                ShowToast($"已切换本机{label}界面，未改变设备模式");
                return;
            }
            if (_modeService.IsDeviceModeConfirmed && _modeService.Mode == module)
            {
                _modeMessage = null;
                OnPropertyChanged(nameof(ModeStatusText));
                ShowToast($"设备已处于{label}模式");
                return;
            }
            if (!ConfirmDialog.Ask(Application.Current.MainWindow,
                $"确认将设备版辊模式切换为『{label}』？\n仅切换模式，不启动雕刻。界面将在收到 PLC 模式确认后切换。"))
                return;
            if (!_connectionManager.IsConnected || !CanSwitchMode)
                throw new InvalidOperationException("连接或可执行状态已变化，请重新确认模式切换。");

            _requestedMode = module;
            var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _modeConfirmation = confirmation;
            _modeMessage = $"正在请求{label}模式，等待 PLC 确认…";
            _modeService.SetModeSwitching(true);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                Serilog.Log.Information("请求版辊模式切换：{Mode}", module);
                await _variableService.WriteAsync(PlcVariables.AdsData.SystemSet.CylinderModule, module, deadline.Token);
                // 写成功只代表请求送达，必须等整包状态通知确认；不乐观修改界面模式。
                await confirmation.Task.WaitAsync(deadline.Token);
                _modeMessage = null;
                Serilog.Log.Information("版辊模式已获 PLC 确认：{Mode}", module);
                if (!_disposed)
                    ShowToast($"设备已确认{label}模式");
            }
            catch (Exception ex)
            {
                _modeService.SetDeviceUnknown();
                if (ex is OperationCanceledException)
                    throw new InvalidOperationException("模式切换未获确认（超时、断线或退出）。设备可能已收到请求，请以重新收到的 PLC 状态为准。", ex);
                throw;
            }
            finally
            {
                _modeConfirmation = null;
                _modeService.SetModeSwitching(false);
            }
        }

        private void OnModeError(Exception exception)
        {
            if (_disposed)
                return;
            _modeMessage = exception.Message;
            OnPropertyChanged(nameof(ModeStatusText));
            ShowToast(exception.Message);
            Serilog.Log.Warning(exception, "版辊模式切换未确认");
        }

        private void OnModeChanged(object? sender, EventArgs e)
        {
            if (_disposed)
                return;
            CylinderModule = _modeService.Mode;
            OnPropertyChanged(nameof(CanSwitchMode));
            OnPropertyChanged(nameof(ModeStatusText));
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>
        /// 编辑雕刻文件目录：这台机器是纯触屏、没有物理键盘，用项目既定的 TextInputDialog（字母数字键盘）
        /// 输入 UNC 路径，跟原生 TextBox 直接输入的约定冲突（见 EngraveView.xaml 顶部注释）。
        /// 这是本机 config.json 里的配置，不是 PLC 变量，保存后立即生效，供雕刻页浏览文件时使用。
        /// </summary>
        private void BrowseEngraveFilesFolder()
        {
            var newValue = TextInputDialog.ShowDialog(
                Application.Current.MainWindow,
                title: "雕刻文件目录",
                currentValue: EngraveFilesFolder);

            if (newValue == null || newValue == EngraveFilesFolder)
                return;

            var config = AppConfigService.Load();
            config.EngraveFilesFolder = newValue;
            AppConfigService.Save(config);

            EngraveFilesFolder = newValue;
            ShowToast("雕刻文件目录已保存");
        }

        /// <summary>通知回调在 ADS 内部线程触发，必须切回 UI 线程再更新绑定属性。</summary>
        private void OnStatusChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<SystemSetStatusStruct>(data.Span);

            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed || !_connectionManager.IsConnected)
                    return;
                Ready = value.Ready;
                Laser1Active = value.EnableLaser1;
                Laser2Active = value.EnableLaser2;
                if (_modeConfirmation == null)
                    _modeMessage = null;
                _modeService.ApplyDeviceMode(value.CylinderModule);
                if (_modeConfirmation != null && value.CylinderModule == _requestedMode)
                    _modeConfirmation.TrySetResult(true);

                CommandManager.InvalidateRequerySuggested();
            });
        }

        /// <summary>断线后保留本机模式选择，但清除设备确认和激光状态。</summary>
        private void OnDisconnected(object? sender, EventArgs e)
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                Ready = false;
                Laser1Active = false;
                Laser2Active = false;
                _modeConfirmation?.TrySetCanceled();
                _modeMessage = null;
                _modeService.SetDeviceUnknown();
                OnPropertyChanged(nameof(CanSwitchMode));
                CommandManager.InvalidateRequerySuggested();
            });
        }

        public override void Dispose()
        {
            _disposed = true;
            _modeService.Changed -= OnModeChanged;
            _lifetime.Cancel();
            _modeConfirmation?.TrySetCanceled();
            _lifetime.Dispose();
            _statusSubscription?.Dispose();
            _statusSubscription = null;
            _connectionManager.Disconnected -= OnDisconnected;
            base.Dispose();
        }
    }
}
