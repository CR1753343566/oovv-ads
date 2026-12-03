using oovv_ads_control.Config;
using oovv_ads_control.Models.AdsData;

namespace oovv_ads_control.Services
{
    /// <summary>共享界面模式与 PLC 确认状态；离线切页不表示设备模式已改变。</summary>
    public sealed class EngravingModeService
    {
        private CylinderModuleType _mode = AppStateService.Current.EngravingUiMode;
        private CylinderModuleType? _deviceMode;
        private bool _isOperationActive;
        private bool _isModeSwitching;

        public EngravingModeService()
        {
            if (_mode is not (CylinderModuleType.Direct or CylinderModuleType.Ceramic))
                _mode = CylinderModuleType.Direct;
        }

        public event EventHandler? Changed;
        public CylinderModuleType Mode => _mode;
        public bool IsOperationActive => _isOperationActive;
        public bool IsModeSwitching => _isModeSwitching;
        public bool IsDeviceModeConfirmed => _deviceMode != null && _deviceMode == _mode;
        public string ConfirmationText => _deviceMode == null ? "本机界面模式 · 设备模式未确认"
            : _deviceMode == _mode ? "设备模式已确认" : "界面与设备模式不一致";

        /// <summary>仅用于离线界面选择，不写 PLC。</summary>
        public void SelectLocalMode(CylinderModuleType mode)
        {
            if (mode is not (CylinderModuleType.Direct or CylinderModuleType.Ceramic))
                throw new InvalidOperationException("当前只支持直雕和陶瓷界面。");
            SetMode(mode);
        }

        /// <summary>设备通知是在线模式的确认来源；不支持的模式也不能伪装成直雕。</summary>
        public void ApplyDeviceMode(CylinderModuleType mode)
        {
            _deviceMode = Enum.IsDefined(mode) ? mode : null;
            SetMode(mode);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void SetDeviceUnknown()
        {
            _deviceMode = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void SetOperationActive(bool active)
        {
            if (_isOperationActive == active)
                return;
            _isOperationActive = active;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>设备模式切换等待期间，不允许新建直雕解析任务。</summary>
        public void SetModeSwitching(bool switching)
        {
            if (_isModeSwitching == switching)
                return;
            _isModeSwitching = switching;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void SetMode(CylinderModuleType mode)
        {
            if (_mode == mode)
                return;
            _mode = mode;
            if (mode is CylinderModuleType.Direct or CylinderModuleType.Ceramic)
                AppStateService.Update(state => state with { EngravingUiMode = mode });
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
