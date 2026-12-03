using System.Collections.ObjectModel;
using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>工艺编辑草稿，与已保存库分离；关闭可丢弃，保存/确认才提交。</summary>
    public sealed class CeramicProcessEditorViewModel : ViewModelBase
    {
        private readonly CeramicProcess _data;
        private bool _isDirty;
        public event EventHandler? Changed;

        public CeramicProcessEditorViewModel(CeramicProcess process, bool isNew = false)
        {
            _data = process.Clone();
            _isDirty = isNew;
            DpiX = Field("X 分辨率", "dpi", () => _data.DpiX, value =>
            {
                _data.DpiX = value;
                if (LinkResolution && IsTwoDimensional)
                    _data.DpiY = value;
            }, minimum: 0.01, maximum: 100000, format: "0.00");
            DpiY = Field("Y 分辨率", "dpi", () => _data.DpiY, value => _data.DpiY = value,
                minimum: 0.01, maximum: 100000, enabled: () => !LinkResolution, format: "0.00");
            DpiXLpcm = Field("X 分辨率", "l/cm", () => _data.DpiX / 2.54, value =>
            {
                _data.DpiX = value * 2.54;
                if (LinkResolution && IsTwoDimensional)
                    _data.DpiY = _data.DpiX;
            }, minimum: 0.01, maximum: 100000 / 2.54, format: "0.00");
            DpiYLpcm = Field("Y 分辨率", "l/cm", () => _data.DpiY / 2.54, value => _data.DpiY = value * 2.54,
                minimum: 0.01, maximum: 100000 / 2.54, enabled: () => !LinkResolution, format: "0.00");
            Power = Field("激光功率", "W", () => _data.PowerW, value => _data.PowerW = value);
            Magnification = Field("光束放大", "x", () => _data.Magnification, value => _data.Magnification = value, minimum: 0.01, maximum: 100);
            Focus = Field("焦距", "mm", () => _data.FocusMm, value => _data.FocusMm = value, format: "0.000");
            Speed = Field("线速度", "m/s", () => _data.LineSpeedMps, value => _data.LineSpeedMps = value, maximum: 100);
            LineAngle = Field("线条角度", "°", () => _data.LineAngle, value => _data.LineAngle = value, maximum: 180, format: "0.0");
            Wobble = Field("摆动幅度", "µm", () => _data.WobbleUm, value => _data.WobbleUm = value, format: "0.00");
            WaveAmplitude = Field("波幅", "µm", () => _data.WaveAmplitudeUm, value => _data.WaveAmplitudeUm = value, format: "0.000");
            WaveLength = Field("波长", "µm", () => _data.WaveLengthUm, value => _data.WaveLengthUm = value, format: "0.000");
            WaveStep = Field("波形步长", "µm", () => _data.WaveStepUm, value => _data.WaveStepUm = value, format: "0.000");
            WaveWobble = Field("摆动幅度", "µm", () => _data.WaveWobbleUm, value => _data.WaveWobbleUm = value, format: "0.000");
            for (var index = 0; index < _data.Channels.Count; index++)
                Channels.Add(new CeramicChannelViewModel(index + 1, _data.Channels[index], Touch));
        }

        private readonly List<CeramicNumericField> _fields = new();
        public ObservableCollection<CeramicChannelViewModel> Channels { get; } = new();
        public bool IsDirty => _isDirty;
        public string Name => _data.Name;
        public string DraftLabel => IsDirty ? "未保存草稿" : "已保存工艺";
        public bool IsTwoDimensional => Pattern is not (CeramicPattern.Line or CeramicPattern.Wave);
        public bool IsLine => Pattern == CeramicPattern.Line;
        public bool IsWave => Pattern == CeramicPattern.Wave;
        public bool IsDualBeam => BeamMode != CeramicBeamMode.Single;
        public bool IsSingleBeam => !IsDualBeam;
        public string BeamDescription => IsDualBeam ? "一束激光分成两束，并排雕刻" : "单束雕刻";

        public CeramicPattern Pattern
        {
            get => _data.Pattern;
            set
            {
                if (_data.Pattern == value)
                    return;
                _data.Pattern = value;
                if (LinkResolution && IsTwoDimensional)
                    _data.DpiY = _data.DpiX;
                Touch();
            }
        }

        public CeramicBeamMode BeamMode
        {
            get => _data.BeamMode;
            set
            {
                if (_data.BeamMode == value)
                    return;
                _data.BeamMode = value;
                Touch();
            }
        }

        public bool LinkResolution
        {
            get => _data.LinkResolution;
            set
            {
                if (_data.LinkResolution == value)
                    return;
                _data.LinkResolution = value;
                if (value && IsTwoDimensional)
                    _data.DpiY = _data.DpiX;
                Touch();
            }
        }

        public bool CrossLines
        {
            get => _data.CrossLines;
            set
            {
                if (_data.CrossLines == value)
                    return;
                _data.CrossLines = value;
                Touch();
            }
        }

        public CeramicNumericField DpiX { get; }
        public CeramicNumericField DpiY { get; }
        public CeramicNumericField DpiXLpcm { get; }
        public CeramicNumericField DpiYLpcm { get; }
        public CeramicNumericField Power { get; }
        public CeramicNumericField Magnification { get; }
        public CeramicNumericField Focus { get; }
        public CeramicNumericField Speed { get; }
        public CeramicNumericField LineAngle { get; }
        public CeramicNumericField Wobble { get; }
        public CeramicNumericField WaveAmplitude { get; }
        public CeramicNumericField WaveLength { get; }
        public CeramicNumericField WaveStep { get; }
        public CeramicNumericField WaveWobble { get; }

        public CeramicProcess Snapshot() => _data.Clone();
        public void MarkSaved()
        {
            _isDirty = false;
            OnPropertyChanged(string.Empty);
        }

        private CeramicNumericField Field(string label, string unit, Func<double?> read, Action<double> write,
            double minimum = 0, double maximum = 100000, Func<bool>? enabled = null, string format = "0.###")
        {
            var field = new CeramicNumericField(label, unit, read, value =>
            {
                write(value);
                Touch();
            }, minimum, maximum, canEdit: enabled, format: format);
            _fields.Add(field);
            return field;
        }

        private void Touch()
        {
            _isDirty = true;
            foreach (var field in _fields)
                field.Refresh();
            OnPropertyChanged(string.Empty);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>四通道编辑行；停用通道保留数值，但禁止继续编辑。</summary>
    public sealed class CeramicChannelViewModel : ViewModelBase
    {
        private readonly CeramicChannel _data;
        private readonly Action _changed;
        public int Number { get; }
        public IReadOnlyList<CeramicNumericField> Fields { get; }

        public CeramicChannelViewModel(int number, CeramicChannel data, Action changed)
        {
            Number = number;
            _data = data;
            _changed = changed;
            CeramicNumericField F(string label, string unit, Func<double?> read, Action<double> write,
                double min = 0, double max = 100000, bool integer = false, string format = "0") => new(label, unit, read, value =>
                {
                    write(value);
                    _changed();
                }, min, max, integer, () => Enabled, format);
            Fields = new[]
            {
                F("功率", "%", () => data.PowerPercent, value => data.PowerPercent = value, max: 100),
                F("间距", "µm", () => data.PitchUm, value => data.PitchUm = value, format: "0.00"),
                F("Y 偏移", "mm", () => data.OffsetYMm, value => data.OffsetYMm = value, min: -10000, format: "0.000"),
                F("X 偏移", "mm", () => data.OffsetXMm, value => data.OffsetXMm = value, min: -10000, format: "0.000"),
                F("脉冲", "", () => data.PulseCount, value => data.PulseCount = checked((int)value), min: 1, integer: true),
                F("频率", "MHz", () => data.FrequencyMhz, value => data.FrequencyMhz = value, format: "0.00")
            };
        }

        public bool Enabled
        {
            get => _data.Enabled;
            set
            {
                if (_data.Enabled == value)
                    return;
                _data.Enabled = value;
                OnPropertyChanged();
                foreach (var field in Fields)
                    field.Refresh();
                _changed();
            }
        }
    }
}
