namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>触屏数值入口；只更新本机模型，统一由页面命令打开数字键盘。</summary>
    public sealed class CeramicNumericField : ViewModelBase
    {
        private readonly Func<double?> _read;
        private readonly Action<double> _write;
        private readonly Func<bool> _canEdit;
        private readonly string _format;

        public CeramicNumericField(string label, string unit, Func<double?> read, Action<double> write,
            double minimum = 0, double maximum = 100000, bool integer = false,
            Func<bool>? canEdit = null, string format = "0.###")
        {
            Label = label;
            Unit = unit;
            _read = read;
            _write = write;
            Minimum = minimum;
            Maximum = maximum;
            IsInteger = integer;
            _canEdit = canEdit ?? (() => true);
            _format = format;
        }

        public string Label { get; }
        public string Unit { get; }
        public double Minimum { get; }
        public double Maximum { get; }
        public bool IsInteger { get; }
        public double? Value => _read();
        public bool CanEdit => _canEdit();
        public string ValueText => Value is double value && double.IsFinite(value)
            ? value.ToString(_format) : "—";
        public string DisplayText => $"{ValueText} {Unit}";

        public void SetValue(double value)
        {
            if (!CanEdit)
                return;
            if (!double.IsFinite(value) || value < Minimum || value > Maximum || IsInteger && value != Math.Truncate(value))
                throw new InvalidOperationException($"{Label}须在 {Minimum}–{Maximum} 之间" + (IsInteger ? "且为整数。" : "。"));
            _write(value);
            Refresh();
        }

        public void Refresh() => OnPropertyChanged(string.Empty);
    }
}
