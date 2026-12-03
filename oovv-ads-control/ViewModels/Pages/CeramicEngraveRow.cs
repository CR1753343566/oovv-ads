using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>陶瓷区域表行，整圈模式的有效 Y/高度与手填值分开。</summary>
    public sealed class CeramicEngraveRow : ViewModelBase
    {
        private readonly CeramicRowData _data;
        private readonly Func<double?> _circumference;
        private readonly Func<Guid?, CeramicProcess?> _findProcess;
        private readonly Action _changed;
        private string _errorText = string.Empty;
        private int _index;

        public CeramicEngraveRow(CeramicRowData data, Func<double?> circumference,
            Func<Guid?, CeramicProcess?> findProcess, Action changed)
        {
            _data = data.Clone();
            _circumference = circumference;
            _findProcess = findProcess;
            _changed = changed;
            CeramicNumericField F(string label, Func<double?> read, Action<double> write, Func<bool>? canEdit = null)
                => new(label, "mm", read, value => { write(value); NotifyChanged(); }, canEdit: canEdit);
            X = F("起雕 X", () => _data.X, value => _data.X = value);
            Y = F("起雕 Y", () => FullCircle ? 0 : _data.Y, value => _data.Y = value, () => !FullCircle);
            Focus = F("焦距值", () => _data.FocusMm, value => _data.FocusMm = value);
            Width = F("雕宽", () => _data.WidthMm, value => _data.WidthMm = value);
            Height = F("雕高", () => FullCircle ? _circumference() : _data.HeightMm,
                value => _data.HeightMm = value, () => !FullCircle);
        }

        public int Index
        {
            get => _index;
            set => SetField(ref _index, value);
        }

        public Guid? ProcessId
        {
            get => _data.ProcessId;
            set
            {
                if (_data.ProcessId == value)
                    return;
                _data.ProcessId = value;
                NotifyChanged();
            }
        }

        public string ProcessName => _findProcess(ProcessId)?.Name ?? "请选择工艺";
        public string PowerText => _findProcess(ProcessId) is { } process ? $"{process.PowerW:0.###} W" : "—";
        public CeramicPattern Pattern => _findProcess(ProcessId)?.Pattern ?? CeramicPattern.Hex60;
        public CeramicNumericField X { get; }
        public CeramicNumericField Y { get; }
        public CeramicNumericField Focus { get; }
        public CeramicNumericField Width { get; }
        public CeramicNumericField Height { get; }
        public string ErrorText => _errorText;
        public bool HasRangeError => !string.IsNullOrEmpty(_errorText);
        public bool HasHorizontalRangeError { get; private set; }
        public bool HasVerticalRangeError { get; private set; }

        public bool FullCircle
        {
            get => _data.FullCircle;
            set
            {
                if (_data.FullCircle == value)
                    return;
                _data.FullCircle = value;
                NotifyChanged();
            }
        }

        public bool Spiral
        {
            get => _data.Spiral;
            set
            {
                if (_data.Spiral == value)
                    return;
                _data.Spiral = value;
                NotifyChanged();
            }
        }

        public CeramicRowData Snapshot() => _data.Clone();

        public string? Validate(double? length, double? circumference)
        {
            if (_findProcess(ProcessId) == null)
                return "未选择已保存工艺";
            if (length is not > 0 || circumference is not > 0)
                return "版辊尺寸未知或未填写";
            var x = X.Value;
            var y = Y.Value;
            var width = Width.Value;
            var height = Height.Value;
            if (new[] { x, y, width, height, Focus.Value }.Any(value => value == null || !double.IsFinite(value.Value)))
                return "区域参数无效";
            if (x < 0 || y < 0 || Focus.Value < 0 || width <= 0 || height <= 0)
                return "坐标/焦距须非负，雕宽/雕高须为正数";
            if (x + width > length + 1e-8 || y + height > circumference + 1e-8)
                return "雕刻区域超出版长或周长";
            return null;
        }

        public void Refresh(double? length, double? circumference)
        {
            _errorText = Validate(length, circumference) ?? string.Empty;
            HasHorizontalRangeError = length is > 0 && X.Value + Width.Value > length + 1e-8;
            HasVerticalRangeError = !FullCircle && circumference is > 0 && Y.Value + Height.Value > circumference + 1e-8;
            foreach (var field in new[] { X, Y, Focus, Width, Height })
                field.Refresh();
            OnPropertyChanged(string.Empty);
        }

        private void NotifyChanged()
        {
            OnPropertyChanged(string.Empty);
            _changed();
        }
    }
}
