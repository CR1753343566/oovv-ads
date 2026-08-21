using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>焦距测试：单激光，照抄原型 TEST_FIELDS.focus（13 个字段）。</summary>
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
            var fields = new[]
            {
                TestField.Numeric("w", "功率", "W", 40, 70, 86, 42, false, c => c.W, (c, v) => c.W = v),
                TestField.Numeric("hz", "频率", "kHz", 40, 116, 86, 42, false, c => c.Hz, (c, v) => c.Hz = v),
                TestField.Numeric("ns", "脉宽", "ns", 40, 162, 86, 42, false, c => c.Ns, (c, v) => c.Ns = v),
                TestField.Numeric("gap", "焦距值", "mm", 590, 186, 104, 46, true, c => c.Gap, (c, v) => c.Gap = v),
                TestField.Numeric("step", "焦距步进", "µm", 772, 60, 108, 48, true, c => c.Step, (c, v) => c.Step = v),
                TestField.Numeric("count", "测试数量", "", 772, 120, 108, 48, true, c => c.Count, (c, v) => c.Count = v),
                TestField.Numeric("x", "起雕X", "mm", 250, 150, 104, 46, false, c => c.X, (c, v) => c.X = v),
                TestField.Numeric("y", "起雕Y", "mm", 368, 150, 104, 46, false, c => c.Y, (c, v) => c.Y = v),
                TestField.Numeric("mps", "线速度", "m/s", 34, 248, 112, 46, false, c => c.Mps, (c, v) => c.Mps = v),
                TestField.Numeric("rpm", "角速度", "r/min", 34, 334, 112, 46, false, c => c.Rpm, (c, v) => c.Rpm = v),
                TestField.Text("file", "测试文件", "", 34, 410, 288, 46, true, c => c.File, (c, v) => c.File = v),
                TestField.Numeric("dx", "分辨率X", "dpi", 660, 400, 108, 48, false, c => c.Dx, (c, v) => c.Dx = v),
                TestField.Numeric("dy", "分辨率Y", "dpi", 780, 400, 108, 48, false, c => c.Dy, (c, v) => c.Dy = v),
            };

            foreach (var field in fields)
                field.RefreshFromConfig(cfg);

            return fields;
        }
    }
}
