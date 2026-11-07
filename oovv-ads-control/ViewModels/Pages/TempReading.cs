namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式·监测页温度卡片的一项，对应 PlcVariables.AdsData.ServiceModePft（GVL.ADSData.ServiceMode.PFT）
    /// 里的一个温度字段。Low/High 是固定的 10~40°C 报警范围——变量表（Excel Sheet1 第 234~257 行）本身
    /// 没有登记每项各自的阈值，这里沿用原型统一写死的范围，不是从变量表里读出来的。
    /// Value 可空：刚构造/断线时都是 null，显示"--"，不会停留在上一次的旧值上（跟 RollField 同一个思路）。
    /// </summary>
    public sealed class TempReading : ViewModelBase
    {
        private double? _value;

        public TempReading(string name, double low, double high)
        {
            Name = name;
            Low = low;
            High = high;
        }

        public string Name { get; }

        public double Low { get; }

        public double High { get; }

        public double? Value
        {
            get => _value;
            set
            {
                if (SetField(ref _value, value))
                {
                    OnPropertyChanged(nameof(DisplayText));
                    OnPropertyChanged(nameof(IsBad));
                }
            }
        }

        public string DisplayText => Value.HasValue ? $"{Value.Value:0.0} °C" : "-- °C";

        /// <summary>超出 Low~High 范围才标红；未知值（null）不算超限。</summary>
        public bool IsBad => Value.HasValue && (Value.Value < Low || Value.Value > High);
    }
}
