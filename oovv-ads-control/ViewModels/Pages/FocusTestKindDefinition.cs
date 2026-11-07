using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 焦距测试：单激光（但激光1/2 可切换），照抄原型 TEST_FIELDS.focus（13 个字段）。
    /// "功率/频率/脉宽"三个气泡的 label/位置固定，但读写目标随 tLaser 在 W1/Hz1/Ns1 和
    /// W2/Hz2/Ns2 之间切换，跟 TailingTestKindDefinition 是同一套模式。
    /// </summary>
    public sealed class FocusTestKindDefinition : TestKindDefinition
    {
        public override string Kind => "focus";
        public override string Label => "焦距测试";
        public override string Icon => "◎";
        public override string Title => "焦距测试";
        public override string Unit => "mm";
        public override string StartLabel => "焦距值";
        public override string Description => "雕多个焦距递增的测试块，选最清晰的一个，反算最佳焦距";

        public override IReadOnlyList<TestField> BuildFields(TestConfig cfg, int tLaser)
        {
            TestField powerField, freqField, pulseField;

            if (tLaser == 2)
            {
                powerField = TestField.Numeric("w2", "功率", "W", 40, 96, 86, 42, false, c => c.W2, (c, v) => c.W2 = v);
                freqField = TestField.Numeric("hz2", "频率", "kHz", 40, 142, 86, 42, false, c => c.Hz2, (c, v) => c.Hz2 = v);
                pulseField = TestField.Numeric("ns2", "脉宽", "ns", 40, 188, 86, 42, false, c => c.Ns2, (c, v) => c.Ns2 = v);
            }
            else
            {
                powerField = TestField.Numeric("w1", "功率", "W", 40, 96, 86, 42, false, c => c.W1, (c, v) => c.W1 = v);
                freqField = TestField.Numeric("hz1", "频率", "kHz", 40, 142, 86, 42, false, c => c.Hz1, (c, v) => c.Hz1 = v);
                pulseField = TestField.Numeric("ns1", "脉宽", "ns", 40, 188, 86, 42, false, c => c.Ns1, (c, v) => c.Ns1 = v);
            }

            var fields = new[]
            {
                powerField,
                freqField,
                pulseField,
                TestField.Numeric("gap", "焦距值", "mm", 590, 186, 104, 46, true, c => c.Gap, (c, v) => c.Gap = v),
                TestField.Numeric("step", "焦距步进", "µm", 772, 60, 108, 48, true, c => c.Step, (c, v) => c.Step = v),
                TestField.Numeric("count", "测试数量", "", 772, 120, 108, 48, true, c => c.Count, (c, v) => c.Count = v),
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
