using System.Windows;
using oovv_ads_control.ViewModels.Dialogs;

namespace oovv_ads_control.Views.Dialogs
{
    /// <summary>
    /// Interaction logic for PasswordDialog.xaml
    /// </summary>
    public partial class PasswordDialog : Window
    {
        private PasswordDialog(PasswordDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.RequestClose += (_, _) => DialogResult = viewModel.Result;
        }

        /// <summary>
        /// 打开密码输入弹窗。返回 true 表示密码正确；取消或直接关闭窗口都是 false。
        /// correctPassword 只是软性门槛（防误触），不是真正的安全机制，调用方自己决定密码内容。
        /// </summary>
        public static bool ShowDialog(Window? owner, string title, string description, string correctPassword, string hint)
        {
            var viewModel = new PasswordDialogViewModel(title, description, correctPassword, hint);
            var dialog = new PasswordDialog(viewModel);

            if (owner != null)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            dialog.ShowDialog();
            return viewModel.Result;
        }
    }
}
