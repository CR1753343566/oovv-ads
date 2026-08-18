using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 初始化页（骨架占位）。TODO：对应 Assets/本机HMI原型_1024x768.html 里的 pInit()——
    /// X/Y/Z 三轴初始化 + 回零，未完成三轴初始化+回零前其它页面应保持锁定（骨架阶段暂不实现锁定逻辑）。
    /// </summary>
    public sealed class InitViewModel : ViewModelBase, IPageViewModel
    {
        public InitViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
        }

        public string Title => "初始化";
    }
}
