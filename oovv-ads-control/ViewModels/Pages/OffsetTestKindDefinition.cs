using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// Offset 校正测试：双激光，照抄原型 TEST_FIELDS.offset（15 个字段）。
    /// 注意：原型这个分支本身就没有给 Offset 初始值(start) 配字段气泡（只有 step/count），
    /// 这是原型自己的设计，不是本项目翻译时漏了——照抄，不擅自加。
    /// </summary>
    public sealed class OffsetTestKindDefinition : TestKindDefinition
    {
        public override string Kind => "offset";
        public override string Label => "Offset测试";
        public override string Icon => "⊹";
        public override string Title => "Offset 校正";
        public override string Unit => "";
        public override string StartLabel => "Offset 初始值";
        public override string Description => "校正双激光头偏移，选套准最好的一个";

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
                TestField.Numeric("step", "Offset步进", "", 762, 214, 112, 48, true, c => c.Step, (c, v) => c.Step = v),
                TestField.Numeric("count", "测试数量", "", 762, 272, 112, 48, true, c => c.Count, (c, v) => c.Count = v),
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
