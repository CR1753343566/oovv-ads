using System.Globalization;
using System.Text.Json.Serialization;

namespace oovv_ads_control.Models.Ceramic
{
    /// <summary>陶瓷网纹图案；仅描述本机工艺，不表示 PLC 功能码。</summary>
    public enum CeramicPattern { Hex60, Hex30, Grid, Line, Wave }

    /// <summary>一个激光源的分光方式，不等同于直雕协议的两台激光器选择。</summary>
    public enum CeramicBeamMode { Single, Dual, DualAnilox }

    /// <summary>用于触屏下拉选择的值和中文标签。</summary>
    public sealed record CeramicChoice<T>(T Value, string Label);

    /// <summary>单个 AOM 通道的本机工艺参数。</summary>
    public sealed class CeramicChannel
    {
        public bool Enabled { get; set; } = true;
        public double PowerPercent { get; set; }
        public double PitchUm { get; set; }
        public double OffsetYMm { get; set; }
        public double OffsetXMm { get; set; }
        public int PulseCount { get; set; } = 1;
        public double FrequencyMhz { get; set; }

        public CeramicChannel Clone() => (CeramicChannel)MemberwiseClone();
    }

    /// <summary>工艺库条目；以稳定 ID 关联雕刻行，自动命名变化不会使引用失效。</summary>
    public sealed class CeramicProcess
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public CeramicPattern Pattern { get; set; }
        public double DpiX { get; set; } = 180;
        public double DpiY { get; set; } = 180;
        public bool LinkResolution { get; set; } = true;
        public double PowerW { get; set; }
        public double Magnification { get; set; } = 1;
        public double FocusMm { get; set; }
        public double LineSpeedMps { get; set; }
        public CeramicBeamMode BeamMode { get; set; }
        public double LineAngle { get; set; } = 60;
        public double WobbleUm { get; set; }
        public bool CrossLines { get; set; }
        public double WaveAmplitudeUm { get; set; }
        public double WaveLengthUm { get; set; }
        public double WaveStepUm { get; set; }
        public double WaveWobbleUm { get; set; }
        public List<CeramicChannel> Channels { get; set; } = Enumerable.Range(0, 4).Select(_ => new CeramicChannel()).ToList();

        [JsonIgnore]
        public string Name
        {
            get
            {
                static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
                var resolution = DpiX == DpiY ? F(DpiX) : $"{F(DpiX)}x{F(DpiY)}";
                var prefix = Pattern switch
                {
                    CeramicPattern.Hex60 => $"Hex-{resolution}dpi-60°",
                    CeramicPattern.Hex30 => $"Hex-{resolution}dpi-30°",
                    CeramicPattern.Grid => $"Grid-{resolution}dpi",
                    CeramicPattern.Line => $"Line-{F(DpiX)}dpi-{F(LineAngle)}°",
                    _ => $"Wave-{F(DpiX)}dpi"
                };
                return $"{prefix}-{F(Magnification)}x-{F(PowerW)}W-{F(LineSpeedMps)}m/s-{(BeamMode == CeramicBeamMode.Single ? 1 : 2)}beam";
            }
        }

        public CeramicProcess Clone()
        {
            var copy = (CeramicProcess)MemberwiseClone();
            copy.Channels = Channels.Select(channel => channel.Clone()).ToList();
            return copy;
        }

        /// <summary>保存前检查有限值与工艺基本约束；不替代设备侧安全校验。</summary>
        public void Validate()
        {
            if (Id == Guid.Empty || !Enum.IsDefined(Pattern) || !Enum.IsDefined(BeamMode) || Channels == null || Channels.Count != 4)
                throw new InvalidOperationException("工艺 ID、图案、分光模式或通道数量无效。");
            Positive(DpiX, "X 分辨率");
            Positive(DpiY, "Y 分辨率");
            Positive(PowerW, "激光功率");
            Positive(Magnification, "光束放大倍数");
            Positive(LineSpeedMps, "线速度");
            Nonnegative(FocusMm, "焦距");
            if (!double.IsFinite(LineAngle) || LineAngle < 0 || LineAngle > 180)
                throw new InvalidOperationException("线条角度须在 0–180° 范围内。");
            foreach (var value in new[] { WobbleUm, WaveAmplitudeUm, WaveLengthUm, WaveStepUm, WaveWobbleUm })
                Nonnegative(value, "图案参数");
            if (Pattern == CeramicPattern.Wave)
            {
                Positive(WaveLengthUm, "波长");
                Positive(WaveStepUm, "波形步长");
            }
            if (!Channels.Any(channel => channel != null && channel.Enabled))
                throw new InvalidOperationException("请至少启用一个光路通道。");
            foreach (var channel in Channels)
            {
                if (channel == null)
                    throw new InvalidOperationException("工艺通道不能为空。");
                if (!double.IsFinite(channel.PowerPercent) || channel.PowerPercent is < 0 or > 100
                    || !double.IsFinite(channel.OffsetXMm) || !double.IsFinite(channel.OffsetYMm)
                    || channel.PulseCount < 1)
                    throw new InvalidOperationException("通道功率须为 0–100%，偏移须有限，脉冲数须为正整数。");
                Nonnegative(channel.PitchUm, "光点间距");
                Nonnegative(channel.FrequencyMhz, "AOM 频率");
                if (channel.Enabled)
                {
                    Positive(channel.PowerPercent, "启用通道的功率");
                    Positive(channel.PitchUm, "启用通道的光点间距");
                    Positive(channel.FrequencyMhz, "启用通道的 AOM 频率");
                }
            }
        }

        private static void Positive(double value, string label)
        {
            if (!double.IsFinite(value) || value <= 0)
                throw new InvalidOperationException($"{label}须为有限正数。");
        }

        private static void Nonnegative(double value, string label)
        {
            if (!double.IsFinite(value) || value < 0)
                throw new InvalidOperationException($"{label}须为有限非负数。");
        }
    }

    /// <summary>陶瓷雕刻区域；整圈时保留手填 Y/高度，关闭整圈后可恢复。</summary>
    public sealed class CeramicRowData
    {
        public Guid? ProcessId { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double FocusMm { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public bool FullCircle { get; set; }
        public bool Spiral { get; set; } = true;

        public CeramicRowData Clone() => (CeramicRowData)MemberwiseClone();
    }

    /// <summary>手动版辊参数不冒充 PLC 实测值；未填写时保持空。</summary>
    public sealed class CeramicManualRoll
    {
        public double? LengthMm { get; set; }
        public double? CircumferenceMm { get; set; }
        public double? LineSpeedMps { get; set; }
        public double? RotateSpeedRpm { get; set; }
    }

    /// <summary>独立保存陶瓷工艺库及区域表，不覆盖直雕文件表。</summary>
    public sealed class CeramicWorkspace
    {
        public int Version { get; set; } = 1;
        public bool AutoRoll { get; set; } = true;
        public CeramicManualRoll ManualRoll { get; set; } = new();
        public List<CeramicProcess> Processes { get; set; } = new();
        public List<CeramicRowData> Rows { get; set; } = new() { new CeramicRowData() };
    }
}
