namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻页单个激光通道的参数状态，对应原型 state.eng.l1/l2（激活/功率/脉冲频率/脉冲宽度）。
    /// 三个数值字段各自是场景图上的一个小气泡，点击弹 NumericInputDialog 单独编辑（EngraveViewModel.EditLaserField）。
    /// IsActive 只用来决定激光图标的发光颜色，这一版原型里已经没有能改它的界面了（原来的整卡片配置弹窗被拆成了逐字段气泡）。
    /// </summary>
    public sealed class LaserConfig : ViewModelBase
    {
        private bool _isActive;
        private double _power;
        private double _pulseRepetition;
        private double _pulseDuration;

        public LaserConfig(string name, bool active, double power, double pulseRepetition, double pulseDuration)
        {
            Name = name;
            _isActive = active;
            _power = power;
            _pulseRepetition = pulseRepetition;
            _pulseDuration = pulseDuration;
        }

        public string Name { get; }

        public bool IsActive
        {
            get => _isActive;
            set => SetField(ref _isActive, value);
        }

        /// <summary>Laser-Power，单位 W。</summary>
        public double Power
        {
            get => _power;
            set => SetField(ref _power, value);
        }

        /// <summary>Pulse-Repetition，单位 kHz。</summary>
        public double PulseRepetition
        {
            get => _pulseRepetition;
            set => SetField(ref _pulseRepetition, value);
        }

        /// <summary>Pulse-Duration，单位 ns。</summary>
        public double PulseDuration
        {
            get => _pulseDuration;
            set => SetField(ref _pulseDuration, value);
        }
    }
}
