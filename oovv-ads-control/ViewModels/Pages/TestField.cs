using System;
using System.Globalization;
using System.IO;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 系统调试页步骤①舞台上的一个参数气泡，对应原型 TEST_FIELDS 表里的一项 + state.test.cfg
    /// 里对应的当前值。位置(X/Y/W/H)是 900×460 舞台坐标系里的绝对坐标，照抄各 TestKindDefinition
    /// 子类里搬过来的原型数据。不内置对 TestConfig 的读写逻辑——每个字段绑定的 getter/setter
    /// 由构造它的 TestKindDefinition 子类传入，DebugViewModel 只管调用 RefreshFromConfig/ApplyXxx，
    /// 不关心具体是哪个 TestConfig 属性。
    /// </summary>
    public sealed class TestField : ViewModelBase
    {
        private readonly Func<TestConfig, double>? _numericGetter;
        private readonly Action<TestConfig, double>? _numericSetter;
        private readonly Func<TestConfig, string>? _textGetter;
        private readonly Action<TestConfig, string>? _textSetter;

        private string _value = string.Empty;

        private TestField(string key, string label, string unit, double x, double y, double w, double h,
            bool isRequired, bool isText, bool isFileSelect,
            Func<TestConfig, double>? numericGetter, Action<TestConfig, double>? numericSetter,
            Func<TestConfig, string>? textGetter, Action<TestConfig, string>? textSetter)
        {
            Key = key;
            Label = label;
            Unit = unit;
            X = x;
            Y = y;
            W = w;
            H = h;
            IsRequired = isRequired;
            IsText = isText;
            IsFileSelect = isFileSelect;
            _numericGetter = numericGetter;
            _numericSetter = numericSetter;
            _textGetter = textGetter;
            _textSetter = textSetter;
        }

        /// <summary>数值字段（页面里除"测试文件"外都是这种），点开 NumericInputDialog 编辑。</summary>
        public static TestField Numeric(string key, string label, string unit, double x, double y, double w, double h,
            bool isRequired, Func<TestConfig, double> getter, Action<TestConfig, double> setter)
            => new(key, label, unit, x, y, w, h, isRequired, isText: false, isFileSelect: false, getter, setter, null, null);

        /// <summary>
        /// 文件选择字段（目前只有"测试文件" file），点开 FileSelectDialog 从雕刻文件目录里选，
        /// 跟 EngraveViewModel.EditFileName 是同一套弹窗/同一个目录，不是自由输入文本——
        /// 复用 IsText 的 Value 显示/GetTextValue/ApplyText 机制，只是编辑弹窗由 IsFileSelect 分流。
        /// </summary>
        public static TestField FileSelect(string key, string label, string unit, double x, double y, double w, double h,
            bool isRequired, Func<TestConfig, string> getter, Action<TestConfig, string> setter)
            => new(key, label, unit, x, y, w, h, isRequired, isText: true, isFileSelect: true, null, null, getter, setter);

        public string Key { get; }
        public string Label { get; }
        public string Unit { get; }

        /// <summary>舞台坐标系（900×460）里的位置，对应原型 TEST_FIELDS 里的 x/y/w/h。</summary>
        public double X { get; }
        public double Y { get; }
        public double W { get; }
        public double H { get; }

        /// <summary>必填标记，气泡右上角显示一个小红点，对应原型 .tb.req。</summary>
        public bool IsRequired { get; }

        public bool IsText { get; }

        /// <summary>true 时点这个气泡要弹 FileSelectDialog（选文件），而不是 TextInputDialog（打字）。</summary>
        public bool IsFileSelect { get; }

        public string Value
        {
            get => _value;
            private set => SetField(ref _value, value);
        }

        /// <summary>构建 Fields 列表时调用一次，把 TestConfig 里的当前值同步到 Value 上显示。</summary>
        public void RefreshFromConfig(TestConfig cfg)
            => Value = IsText ? FormatText(_textGetter!(cfg)) : FormatNumber(_numericGetter!(cfg));

        /// <summary>打开 NumericInputDialog 时用来做"实际值"快照。</summary>
        public double GetNumericValue(TestConfig cfg) => _numericGetter!(cfg);

        /// <summary>打开 TextInputDialog 时用来做"当前值"快照。</summary>
        public string GetTextValue(TestConfig cfg) => _textGetter!(cfg);

        /// <summary>数值弹窗确认后回写：既写回 TestConfig，也刷新 Value 显示。</summary>
        public void ApplyNumeric(TestConfig cfg, double value)
        {
            _numericSetter!(cfg, value);
            Value = FormatNumber(value);
        }

        /// <summary>
        /// 文件/文本弹窗确认后回写：既写回 TestConfig，也刷新 Value 显示。文件选择字段传入的是完整路径
        /// （落盘/持久化都要用全路径，见 DebugViewModel.EditTestFile），气泡上为了不挤爆固定宽度，
        /// 只显示 FormatText 截出来的文件名部分。
        /// </summary>
        public void ApplyText(TestConfig cfg, string value)
        {
            _textSetter!(cfg, value);
            Value = FormatText(value);
        }

        private static string FormatNumber(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private string FormatText(string value) => IsFileSelect && value.Length > 0 ? Path.GetFileName(value) : value;
    }
}
