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
    /// 设置页：对应 Assets/设置页面_设计稿.html，符号在 PlcVariables.AdsData.SystemSet* 里登记。
    ///
    /// - 版本信息：纯本地只读展示。软件版本取程序集版本（真实值）；PLC/固件/HMI 版本目前没有对应的
    ///   PLC 符号或本地数据来源，显示"—"而不是编造具体版本号，等以后有真实来源再补。
    /// - 语言：项目目前没有做真正的多语言（Localization/ 下的 resx 都是空模板，没有任何页面接了它们），
    ///   这里先做成纯本地的界面状态（默认中文），切 English 只弹提示、不真的换文案，避免做一半的本地化。
    /// - 激光激活/版辊类型：整包订阅 GVL.ADSData.SystemSet，Ready=0 时整页命令置灰（同 Roll/Init 页的约定）。
    /// - 版辊类型 黑胶/陶瓷目前还没做（同 EngraveViewModel.ModeLabel 的情况），选中只弹提示、不下发；
    ///   只有"直雕"真正写 PLC，对应设计稿里 黑胶/陶瓷 按钮上的"待做"标签。
    /// - 雕刻文件目录：复用 EngraveViewModel 已经在用的 AppConfig.EngraveFilesFolder，点击浏览用
    ///   TextInputDialog（字母数字键盘）编辑路径再存盘——这是本机配置，不是 PLC 变量，不需要走 ADS。
    /// </summary>
    public sealed class SettingsViewModel : PageViewModelBase
    {
        private readonly AdsConnectionManager _connectionManager;
        private readonly PlcVariableService _variableService;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private IDisposable? _statusSubscription;

        private bool _ready;
        private bool _laser1Active;
        private bool _laser2Active;
        private CylinderModuleType _cylinderModule = CylinderModuleType.Direct;
        private bool _isEnglish;
        private string _engraveFilesFolder = string.Empty;

        public SettingsViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            _connectionManager = connectionManager;
            _variableService = variableService;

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

            SetCylinderModuleCommand = new RelayCommand(module => _ = SetCylinderModuleAsync((CylinderModuleType)module!), _ => Ready);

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

        /// <summary>可执行设置：0 时激光激活/版辊类型命令按钮置灰（GVL.ADSData.SystemSet.Ready）。</summary>
        public bool Ready
        {
            get => _ready;
            private set => SetField(ref _ready, value);
        }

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

        private async Task SetCylinderModuleAsync(CylinderModuleType module)
        {
            // 黑胶/陶瓷界面还没做（同 EngraveViewModel.ModeLabel 的情况），先只提示、不下发，
            // 避免把 PLC 切到一个 HMI 侧还没实现对应操作界面的模式。
            if (module != CylinderModuleType.Direct)
            {
                ShowToast("黑胶/陶瓷界面后续更新，当前仅支持直雕");
                return;
            }

            try
            {
                await _variableService.WriteAsync(PlcVariables.AdsData.SystemSet.CylinderModule, module);
                CylinderModule = module; // 乐观更新，真正确认以后续 SystemSetStatus 推送为准
            }
            catch (Exception ex)
            {
                ShowToast($"版辊类型写入失败：{ex.Message}");
            }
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

            _dispatcher.Invoke(() =>
            {
                Ready = value.Ready;
                Laser1Active = value.EnableLaser1;
                Laser2Active = value.EnableLaser2;
                CylinderModule = value.CylinderModule;

                CommandManager.InvalidateRequerySuggested();
            });
        }

        /// <summary>断线时不能停留在可能过期的旧值上，激光激活/Ready 回到"未知/不可用"（版辊类型保留最后已知值仅用于显示，命令因 Ready=false 已置灰）。</summary>
        private void OnDisconnected(object? sender, EventArgs e)
        {
            _dispatcher.Invoke(() =>
            {
                Ready = false;
                Laser1Active = false;
                Laser2Active = false;

                CommandManager.InvalidateRequerySuggested();
            });
        }

        public override void Dispose()
        {
            _statusSubscription?.Dispose();
            _statusSubscription = null;
            _connectionManager.Disconnected -= OnDisconnected;
            base.Dispose();
        }
    }
}
