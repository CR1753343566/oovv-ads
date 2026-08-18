using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 设置页（骨架占位）。TODO：对应原型 pSettings()——语言/激光激活开关/文件路径、
    /// 雕刻模式选择、温度/水流量/气压等状态只读展示。
    /// </summary>
    public sealed class SettingsViewModel : ViewModelBase, IPageViewModel
    {
        public SettingsViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
        }

        public string Title => "设置";
    }
}
