using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>延迟测试：双激光，照抄原型 TEST_FIELDS.delay（14 个字段）。</summary>
    public sealed class DelayTestKindDefinition : TestKindDefinition
    {
        public override string Kind => "delay";
        public override string Label => "延迟测试";
        public override string Icon => "✛";
        public override string Title => "延迟测试";
        public override string Unit => "µm";
        public override string StartLabel => "测试初始值";
        public override string Description => "点状十字线套印，选对齐最佳的延迟值";

        public override IReadOnlyList<TestField> BuildFields(TestConfig cfg, int tLaser)
        {
            var fields = new[]
            {
                TestField.Numeric("w1", "功率", "W", 26, 44, 84, 42, false, c => c.W1, (c, v) => c.W1 = v),
                TestField.Numeric("hz1", "频率", "kHz", 26, 90, 84, 42, false, c => c.Hz1, (c, v) => c.Hz1 = v),
                TestField.Numeric("ns1", "脉宽", "ns", 26, 136, 84, 42, false, c => c.Ns1, (c, v) => c.Ns1 = v),
                TestField.Numeric("w2", "功率", "W", 798, 44, 84, 42, false, c => c.W2, (c, v) => c.W2 = v),
                TestField.Numeric("hz2", "频率", "kHz", 798, 90, 84, 42, false, c => c.Hz2, (c, v) => c.Hz2 = v),
                TestField.Numeric("ns2", "脉宽", "ns", 798, 136, 84, 42, false, c => c.Ns2, (c, v) => c.Ns2 = v),
                TestField.Numeric("start", "测试初始值", "µm", 762, 214, 112, 48, true, c => c.Start, (c, v) => c.Start = v),
                TestField.Numeric("step", "测试步进值", "µm", 762, 272, 112, 48, true, c => c.Step, (c, v) => c.Step = v),
                TestField.Numeric("count", "测试数量", "", 762, 330, 112, 48, true, c => c.Count, (c, v) => c.Count = v),
                TestField.Numeric("x", "起雕X", "mm", 250, 150, 104, 46, false, c => c.X, (c, v) => c.X = v),
                TestField.Numeric("y", "起雕Y", "mm", 368, 150, 104, 46, false, c => c.Y, (c, v) => c.Y = v),
                TestField.Numeric("mps", "线速度", "m/s", 34, 248, 112, 46, false, c => c.Mps, (c, v) => c.Mps = v),
                TestField.Numeric("rpm", "角速度", "r/min", 34, 334, 112, 46, false, c => c.Rpm, (c, v) => c.Rpm = v),
                TestField.FileSelect("file", "测试文件", "", 34, 410, 288, 46, true, c => c.File, (c, v) => c.File = v),
            };

            foreach (var field in fields)
                field.RefreshFromConfig(cfg);

            return fields;
        }
    }
}
