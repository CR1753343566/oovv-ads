using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 拖影测试：单激光（但激光1/2 可切换），照抄原型 TEST_FIELDS.tailing（10 个字段）。
    /// "功率/频率/脉宽"三个气泡的 label/位置固定，但读写目标随 tLaser 在 TW1/THz1/TNs1 和
    /// TW2/THz2/TNs2 之间切换，对应原型 dbgStep1 里对 tailing 分支的 key 重映射
    /// （fields.map(...['w','hz','ns']... -> 'tw'+L 等）。
    /// </summary>
    public sealed class TailingTestKindDefinition : TestKindDefinition
    {
        public override string Kind => "tailing";
        public override string Label => "拖影测试";
        public override string Icon => "≈";
        public override string Title => "拖影测试";
        public override string Unit => "";
        public override string StartLabel => "测试初始值";
        public override string Description => "选拖影最小的参数";

        public override IReadOnlyList<TestField> BuildFields(TestConfig cfg, int tLaser)
        {
            TestField powerField, freqField, pulseField;

            if (tLaser == 2)
            {
                powerField = TestField.Numeric("tw2", "功率", "W", 40, 96, 86, 42, false, c => c.TW2, (c, v) => c.TW2 = v);
                freqField = TestField.Numeric("thz2", "频率", "kHz", 40, 142, 86, 42, false, c => c.THz2, (c, v) => c.THz2 = v);
                pulseField = TestField.Numeric("tns2", "脉宽", "ns", 40, 188, 86, 42, false, c => c.TNs2, (c, v) => c.TNs2 = v);
            }
            else
            {
                powerField = TestField.Numeric("tw1", "功率", "W", 40, 96, 86, 42, false, c => c.TW1, (c, v) => c.TW1 = v);
                freqField = TestField.Numeric("thz1", "频率", "kHz", 40, 142, 86, 42, false, c => c.THz1, (c, v) => c.THz1 = v);
                pulseField = TestField.Numeric("tns1", "脉宽", "ns", 40, 188, 86, 42, false, c => c.TNs1, (c, v) => c.TNs1 = v);
            }

            var fields = new[]
            {
                powerField,
                freqField,
                pulseField,
                TestField.Numeric("x", "起雕X", "mm", 250, 150, 104, 46, false, c => c.X, (c, v) => c.X = v),
                TestField.Numeric("y", "起雕Y", "mm", 368, 150, 104, 46, false, c => c.Y, (c, v) => c.Y = v),
                TestField.Numeric("mps", "线速度", "m/s", 34, 248, 112, 46, false, c => c.Mps, (c, v) => c.Mps = v),
                TestField.Numeric("rpm", "角速度", "r/min", 34, 334, 112, 46, false, c => c.Rpm, (c, v) => c.Rpm = v),
                TestField.FileSelect("file", "测试文件", "", 34, 410, 288, 46, true, c => c.File, (c, v) => c.File = v),
                TestField.Numeric("dx", "分辨率X", "dpi", 660, 400, 108, 48, false, c => c.Dx, (c, v) => c.Dx = v),
                TestField.Numeric("dy", "分辨率Y", "dpi", 780, 400, 108, 48, false, c => c.Dy, (c, v) => c.Dy = v),
            };

            foreach (var field in fields)
                field.RefreshFromConfig(cfg);

            return fields;
        }
    }
}
