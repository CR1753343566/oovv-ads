using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace oovv_ads_control.Views.Pages
{
    /// <summary>陶瓷页面；参数、持久化与模式状态由 ViewModel 管理。</summary>
    public partial class CeramicEngraveView : UserControl
    {
        /// <summary>初始化陶瓷页面。</summary>
        public CeramicEngraveView()
        {
            InitializeComponent();
        }

        private void OnWorkspaceMenuClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { ContextMenu: { } menu } button)
            {
                menu.PlacementTarget = button;
                menu.Placement = PlacementMode.Top;
                menu.IsOpen = true;
            }
        }
    }
}
