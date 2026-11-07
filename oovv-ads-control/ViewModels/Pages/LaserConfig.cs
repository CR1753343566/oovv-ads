namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻页单个激光通道的实际参数（功率/频率/脉宽），对应变量表 V1.1 里
    /// GVL.ADSData.CarveItem.ActualPowerLaser1/ActualFreqLaser1/ActualPulseLaser1（激光2 同理）。
    ///
    /// 这三项在变量表里是<b>只读</b>（"读"），所以界面上只展示、不可点击编辑——原来那套
    /// "点气泡弹 NumericInputDialog 改值"的写法已经去掉了（见 EngraveView.xaml 的激光参数气泡）。
    /// 值可空：没收到推送/断线时是 null，显示成 "--"，不停留在可能过期的旧值上。
    /// IsActive 只用来决定激光图标的发光颜色，变量表里目前没有对应的信号，仍是本地固定值。
    /// </summary>
    public sealed class LaserConfig : ViewModelBase
    {
        private bool _isActive;
        private double? _power;
        private double? _freq;
        private double? _pulse;

        public LaserConfig(string name, bool active)
        {
            Name = name;
            _isActive = active;
        }

        public string Name { get; }

        public bool IsActive
        {
            get => _isActive;
            set => SetField(ref _isActive, value);
        }

        /// <summary>实际功率，W（只读遥测）。</summary>
        public double? Power
        {
            get => _power;
            set
            {
                if (SetField(ref _power, value))
                    OnPropertyChanged(nameof(PowerText));
            }
        }

        /// <summary>实际频率，Hz（只读遥测，V1.1 变量表单位是 Hz）。</summary>
        public double? Freq
        {
            get => _freq;
            set
            {
                if (SetField(ref _freq, value))
                    OnPropertyChanged(nameof(FreqText));
            }
        }

        /// <summary>实际脉宽，ns（只读遥测）。</summary>
        public double? Pulse
        {
            get => _pulse;
            set
            {
                if (SetField(ref _pulse, value))
                    OnPropertyChanged(nameof(PulseText));
            }
        }

        // 单位文字在 XAML 里单独一个小字号 TextBlock，这里只给数值部分，未知时显示 --
        public string PowerText => Format(Power);
        public string FreqText => Format(Freq);
        public string PulseText => Format(Pulse);

        private static string Format(double? value) => value.HasValue ? value.Value.ToString("0.#") : "--";
    }
}
