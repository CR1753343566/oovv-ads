namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 系统调试页步骤③候选卡片的一项，对应原型 state.test.candidates 数组里的一个值 +
    /// 是否被选中（state.test.sel === i）。Index 从 0 开始，卡片上显示的序号是 Index+1。
    /// </summary>
    public sealed class TestCandidate : ViewModelBase
    {
        private bool _isSelected;

        public TestCandidate(int index, double value)
        {
            Index = index;
            Value = value;
        }

        public int Index { get; }

        /// <summary>卡片上显示的序号（从 1 开始），对应原型 i+1。</summary>
        public int DisplayIndex => Index + 1;

        public double Value { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }
    }
}
