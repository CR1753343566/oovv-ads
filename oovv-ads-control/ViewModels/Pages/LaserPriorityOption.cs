using oovv_ads_control.Models.AdsData;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// "优先激光"下拉框的一项。LaserPriorityType 只有 Laser1/Laser2 两个值，这里配上中文显示文本，
    /// 供 EngraveView.xaml 的 ComboBox 用 SelectedValuePath="Value" 绑定 EngraveFileRow.Laser。
    /// </summary>
    public sealed class LaserPriorityOption
    {
        public LaserPriorityOption(LaserPriorityType value, string display)
        {
            Value = value;
            Display = display;
        }

        public LaserPriorityType Value { get; }

        public string Display { get; }

        /// <summary>
        /// 保险丝：ComboBox 配合 SelectedValuePath/SelectedValue 使用自定义模板时，
        /// "选中项显示文字"这条路径在某些绑定时序下不会正确套用 DisplayMemberPath，
        /// 会退化成直接对这个对象调 ToString()——不重写的话就会显示完整类名。见
        /// EngraveView 里"优先激光"下拉框曾经显示成 oovv_ads_control.ViewModels.Pages.LaserPriorityOption 的问题。
        /// </summary>
        public override string ToString() => Display;
    }
}
