using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻页（骨架占位）。TODO：对应原型 pEngrave()——模式/螺旋开关、激光1/2 配置弹窗、
    /// 雕刻文件参数表格（增删行/暂停行）、开始/停止雕刻。
    /// </summary>
    public sealed class EngraveViewModel : ViewModelBase, IPageViewModel
    {
        public EngraveViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
        }

        public string Title => "雕刻";
    }
}
