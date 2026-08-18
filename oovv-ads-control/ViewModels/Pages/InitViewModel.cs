using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 初始化页：对应 Assets/本机HMI原型_1024x768.html 里的 pInit()——X/Y/Z 三轴初始化 + 回零，
    /// 全部初始化+回零完成后其它页面才解锁（解锁判定见 ShellViewModel 里导航 ListBox 的 IsEnabled 绑定）。
    /// TODO：X/Y/Z 轴初始化/回零对应的 PLC 符号尚未确认，InitAxisCommand/HomeCommand 目前只驱动本地状态
    /// （对应原型 state.init 那套纯前端演示逻辑），还没有真正下发 ADS 写入；轴的速度/位置显示值也是照抄
    /// 原型里的静态占位数字，不是真实遥测。符号确认后按 DashboardViewModel 的写法接上
    /// PlcVariableService（写初始化/回零指令）和 PlcNotificationService（订阅轴实时位置/速度）。
    /// </summary>
    public sealed class InitViewModel : PageViewModelBase
    {
        private bool _isXInitialized;
        private bool _isYInitialized;
        private bool _isZInitialized;
        private bool _isHomed;

        public InitViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            InitAxisCommand = new RelayCommand(axis => InitAxis((string)axis!));
            HomeCommand = new RelayCommand(_ => Home());
        }

        public override string Title => "初始化";

        public bool IsXInitialized
        {
            get => _isXInitialized;
            private set => SetField(ref _isXInitialized, value);
        }

        public bool IsYInitialized
        {
            get => _isYInitialized;
            private set => SetField(ref _isYInitialized, value);
        }

        public bool IsZInitialized
        {
            get => _isZInitialized;
            private set => SetField(ref _isZInitialized, value);
        }

        public bool IsHomed
        {
            get => _isHomed;
            private set => SetField(ref _isHomed, value);
        }

        /// <summary>三轴初始化 + 回零全部完成，对应原型 unlocked()。</summary>
        public bool IsUnlocked => IsXInitialized && IsYInitialized && IsZInitialized && IsHomed;

        public string UnlockStatusText => IsUnlocked ? "● 已解锁" : "● 未解锁";

        /// <summary>CommandParameter 传 "X"/"Y"/"Z"，对应原型 doInit(id)。</summary>
        public ICommand InitAxisCommand { get; }

        public ICommand HomeCommand { get; }

        private void InitAxis(string axis)
        {
            if ((axis == "X" || axis == "Y") && !IsZInitialized)
            {
                ShowToast("请先初始化 Z 轴");
                return;
            }

            switch (axis)
            {
                case "X":
                    IsXInitialized = true;
                    break;
                case "Y":
                    IsYInitialized = true;
                    break;
                case "Z":
                    IsZInitialized = true;
                    break;
            }

            RaiseUnlockChanged();
        }

        private void Home()
        {
            if (!(IsXInitialized && IsYInitialized && IsZInitialized))
            {
                ShowToast("请先完成三轴初始化");
                return;
            }

            IsHomed = true;
            ShowToast("回零完成，已解锁");
            RaiseUnlockChanged();
        }

        private void RaiseUnlockChanged()
        {
            OnPropertyChanged(nameof(IsUnlocked));
            OnPropertyChanged(nameof(UnlockStatusText));
        }
    }
}
