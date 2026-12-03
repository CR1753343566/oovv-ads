using System.Windows;

namespace oovv_ads_control.Views.Dialogs
{
    /// <summary>触屏二次确认；这里只处理窗口交互，不执行解析或 PLC 操作。</summary>
    public partial class ConfirmDialog : Window
    {
        private ConfirmDialog(string message)
        {
            InitializeComponent();
            DataContext = message;
        }

        /// <summary>关闭窗口或返回均不确认。</summary>
        public static bool Ask(Window? owner, string message)
        {
            var dialog = new ConfirmDialog(message);
            if (owner != null)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return dialog.ShowDialog() == true;
        }

        private void OnBackClick(object sender, RoutedEventArgs e) => DialogResult = false;
        private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
