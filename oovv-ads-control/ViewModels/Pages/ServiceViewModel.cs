using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式页（骨架占位）。TODO：对应原型 pService()——气压/冷却水监控、温度信息只读表格
    /// （超限标红）、参数配置入口（密码保护）。
    /// </summary>
    public sealed class ServiceViewModel : ViewModelBase, IPageViewModel
    {
        public ServiceViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
        }

        public string Title => "服务模式";
    }
}
