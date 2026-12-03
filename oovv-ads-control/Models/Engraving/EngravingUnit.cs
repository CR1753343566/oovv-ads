namespace oovv_ads_control.Models.Engraving
{
    /// <summary>点击开始时冻结的一层；两束光的独立参数随任务保存，不冒充协议字段。</summary>
    public sealed record EngravingLayer(
        string FileName, double X, double Y, double FocusStep, bool Seamless, bool LeapEnabled,
        double DpiX, double DpiY, double SpeedRpm, bool DualLaser, int Laser,
        double PowerW, double FrequencyKhz, double PulseNs, bool Spiral, bool Pause);

    /// <summary>一次提交的单光层或完整双光组。</summary>
    public sealed record EngravingUnit(IReadOnlyList<EngravingLayer> Layers)
    {
        /// <summary>验证选中单元并复制，选择双光第二行也取完整组。</summary>
        public static EngravingUnit Capture(IReadOnlyList<EngravingLayer> rows, int selectedIndex)
        {
            if (selectedIndex < 0 || selectedIndex >= rows.Count || rows[selectedIndex].Pause)
                throw new InvalidOperationException("请先选择一个有效的雕刻单元。");
            if (rows.Count is < 1 or > 2 || rows.Any(row => row.Pause))
                throw new InvalidOperationException("当前只支持一条单光记录或两条组成的双光记录，不支持暂停行/整表队列。");
            if (!rows[selectedIndex].DualLaser)
            {
                if (rows.Count != 1)
                    throw new InvalidOperationException("两条记录必须组成一个完整双光组。");
                ValidateLayer(rows[0]);
                return new EngravingUnit(new[] { rows[0] });
            }
            if (rows.Count != 2 || !rows[0].DualLaser || !rows[1].DualLaser || rows[0].Laser != 1 || rows[1].Laser != 2)
                throw new InvalidOperationException("双光组必须由激光1、激光2两条相邻记录组成。");
            var first = rows[0];
            var second = rows[1];
            ValidateLayer(first);
            ValidateLayer(second);
            // 焦距虽不在解析协议中，也不允许默默丢弃双光两行之间的差异。
            if ((first with { Laser = second.Laser, PowerW = second.PowerW,
                    FrequencyKhz = second.FrequencyKhz, PulseNs = second.PulseNs }) != second)
                throw new InvalidOperationException("双光两行须使用同一文件和相同公共参数；仅激光功率、频率、脉宽可以不同。");
            return new EngravingUnit(new[] { first, second });
        }

        private static void ValidateLayer(EngravingLayer row)
        {
            if (string.IsNullOrWhiteSpace(row.FileName) || row.FileName is "." or ".."
                || row.FileName.IndexOfAny(new[] { '/', '\\', ':', '\0', '<', '>', '"', '|', '?', '*' }) >= 0
                || row.FileName.EndsWith('.') || row.FileName.EndsWith(' ') || row.FileName.Any(char.IsControl))
                throw new InvalidOperationException("v1.2 只接受固定目录内的直接文件名，不能包含子目录或绝对路径。");
            if (row.Laser is not (1 or 2) || !double.IsFinite(row.X) || !double.IsFinite(row.Y) || !double.IsFinite(row.FocusStep))
                throw new InvalidOperationException("激光选择、起始位置或焦距无效。");
            Positive(row.SpeedRpm, "转速");
            Positive(row.PowerW, "激光功率");
            Positive(row.FrequencyKhz, "激光频率");
            Positive(row.PulseNs, "激光脉宽");
            Dpi(row.DpiX);
            Dpi(row.DpiY);
        }

        private static void Positive(double value, string name)
        {
            if (!double.IsFinite(value) || value <= 0)
                throw new InvalidOperationException($"{name}必须是有限正数。");
        }

        private static void Dpi(double value)
        {
            if (!double.IsFinite(value) || value <= 0 || value > uint.MaxValue || value != Math.Truncate(value))
                throw new InvalidOperationException("DPI 必须是有效正整数，不能截断小数。");
        }
    }
}
