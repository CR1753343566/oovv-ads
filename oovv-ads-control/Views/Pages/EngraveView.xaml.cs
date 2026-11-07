using System.Windows;
using System.Windows.Controls;

namespace oovv_ads_control.Views.Pages
{
    /// <summary>
    /// Interaction logic for EngraveView.xaml
    /// </summary>
    public partial class EngraveView : UserControl
    {
        public EngraveView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// 文件表格（FileTableContentTemplate）里表头和数据区是两个独立的 ScrollViewer——表头固定在顶部
        /// 不跟着纵向滚动，但横向要跟数据区完全同步，否则表头文字和下面的列对不上。数据区滚动时，
        /// 把横向偏移量同步给同一个模板实例里的表头（FindName 在 DataTemplate 内会按当前实例的
        /// NameScope 查找，两处表格——迷你表和抽屉里的完整表——各自的表头/数据区不会互相影响）。
        /// </summary>
        private void BodyScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (sender is not FrameworkElement body)
                return;

            if (e.HorizontalChange != 0 && body.FindName("HeaderScrollViewer") is ScrollViewer header)
                header.ScrollToHorizontalOffset(e.HorizontalOffset);
        }
    }
}
