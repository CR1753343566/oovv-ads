namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 版辊页单个字段的显示状态：合并了原型 ROLL_FIELDS 里的元数据（标签/单位/手动或自动）
    /// 和 state.roll 里对应的当前值，方便直接绑定——手动字段(红)可点击弹键盘编辑，
    /// 自动字段(绿)只读、由检测流程写入。Minimum/Maximum 只给手动字段用，作为编辑弹窗的校验范围。
    /// </summary>
    public sealed class RollField : ViewModelBase
    {
        private double? _value;

        public RollField(string label, string unit, bool isManual, double minimum = 0, double maximum = 0)
        {
            Label = label;
            Unit = unit;
            IsManual = isManual;
            Minimum = minimum;
            Maximum = maximum;
        }

        public string Label { get; }

        public string Unit { get; }

        public bool IsManual { get; }

        public double Minimum { get; }

        public double Maximum { get; }

        public double? Value
        {
            get => _value;
            set
            {
                if (SetField(ref _value, value))
                    OnPropertyChanged(nameof(DisplayText));
            }
        }

        public string DisplayText => Value.HasValue ? $"{Value.Value:0.##} {Unit}" : $"-- {Unit}";
    }
}
