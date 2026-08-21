using System.Collections.Generic;
using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式页：对应 Assets/本机HMI原型_1024x768.html 里的 pService()——"监测"/"机器参数配置"两个
    /// tab。监测页是冷却水/压缩空气管路示意 + 温度信息只读表格（超限标红）；参数配置页原型本来就是
    /// 一个占位（密码保护，界面待设计）。
    /// TODO：这一整页的数值（冷却水流量、气压、温度表）目前都是照抄原型里写死的演示数字，
    /// 没有真正订阅 ADS——对应的 PLC 符号确认后，按 DashboardViewModel 的写法接上
    /// PlcNotificationService 订阅实时值，把这些只读属性换成真正的遥测。
    /// </summary>
    public sealed class ServiceViewModel : PageViewModelBase
    {
        private bool _isMonitorSelected = true;

        public ServiceViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            SelectTabCommand = new RelayCommand(tab => SelectTab((string)tab!));
            EnterConfigCommand = new RelayCommand(_ => ShowToast("密码校验尚未接入，界面待设计"));
        }

        public override string Title => "服务模式";

        public bool IsMonitorSelected
        {
            get => _isMonitorSelected;
            private set => SetField(ref _isMonitorSelected, value);
        }

        public bool IsConfigSelected => !IsMonitorSelected;

        // TODO：占位数字，照抄原型 svcMonitor() 里写死的演示值，等 PLC 符号确认后接 PlcNotificationService
        public string CoolingMainDriveText => "3.5 l/min";
        public string CoolingBeamTrapText => "5.4 l/min";
        public string CoolingLaserOutletText => "1.1 l/min";
        public string CoolingLaserDriveText => "4.9 l/min";
        public string CoolingChillerTempText => "31.5 °C";

        public string AirTablePressureText => "4.0 Bar";
        public string AirExhaustBadText => "382.0 hPa";

        public IReadOnlyList<TempReading> TempReadings { get; } = new[]
        {
            new TempReading("镜片1", 24.2, 10.0, 40.0),
            new TempReading("镜片2", 23.8, 10.0, 40.0),
            new TempReading("镜片3", 25.1, 10.0, 40.0),
            new TempReading("AOM1", 21.0, 10.0, 40.0),
            new TempReading("激光1", 26.0, 10.0, 40.0),
            new TempReading("激光发射头1", 28.5, 10.0, 40.0),
            new TempReading("光束收集器1", 22.1, 10.0, 40.0),
            new TempReading("缩束镜1", 23.0, 10.0, 40.0),
            new TempReading("扩束镜1", 23.4, 10.0, 40.0),
            new TempReading("快门", 25.2, 10.0, 40.0),
            new TempReading("镜片4", 24.0, 10.0, 40.0),
            new TempReading("镜片5", 41.2, 10.0, 40.0),
            new TempReading("镜片6", 24.6, 10.0, 40.0),
            new TempReading("AOM2", 20.9, 10.0, 40.0),
            new TempReading("激光2", 25.5, 10.0, 40.0),
            new TempReading("激光发射头2", 27.9, 10.0, 40.0),
        };

        public ICommand SelectTabCommand { get; }
        public ICommand EnterConfigCommand { get; }

        private void SelectTab(string tab)
        {
            IsMonitorSelected = tab == "monitor";
            OnPropertyChanged(nameof(IsConfigSelected));
        }
    }
}
