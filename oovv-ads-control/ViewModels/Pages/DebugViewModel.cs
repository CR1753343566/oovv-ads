using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 系统调试页（骨架占位）。TODO：对应原型 pDebug()——四项测试（焦距/Offset/延迟/拖影）的
    /// 参数输入阶段 + 候选值结果选择阶段。
    /// </summary>
    public sealed class DebugViewModel : ViewModelBase, IPageViewModel
    {
        public DebugViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
        }

        public string Title => "系统调试";
    }
}
