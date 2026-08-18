using oovv_ads_control.Ads;
using oovv_ads_control.Services;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 版辊尺寸页（骨架占位）。TODO：对应原型 pRoll()——版辊示意图 + 手输字段（周长/版长/角速度等）
    /// + 自动检测字段（检测周长/跳动/动平衡），手输值弹数字键盘输入。
    /// </summary>
    public sealed class RollViewModel : ViewModelBase, IPageViewModel
    {
        public RollViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
        }

        public string Title => "版辊尺寸";
    }
}
