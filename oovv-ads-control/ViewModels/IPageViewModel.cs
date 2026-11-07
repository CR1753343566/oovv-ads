namespace oovv_ads_control.ViewModels
{
    /// <summary>
    /// 所有"页面"（在 Shell 中间内容区切换的 ViewModel）都实现这个接口，
    /// 供导航列表显示标题、供 App.xaml 的 DataTemplate 按类型匹配对应 View。
    /// </summary>
    public interface IPageViewModel
    {
        string Title { get; }

        /// <summary>页头（MainWindow 标题行）右侧是否显示状态徽标，跟 Title 同一行；大多数页面不需要。</summary>
        bool HasHeaderBadge { get; }

        /// <summary>徽标文案，HasHeaderBadge 为 false 时不生效。</summary>
        string HeaderBadgeText { get; }

        /// <summary>徽标颜色：true 用有效色(绿)，false 用警示色(红)。HasHeaderBadge 为 false 时不生效。</summary>
        bool HeaderBadgeIsPositive { get; }
    }
}
