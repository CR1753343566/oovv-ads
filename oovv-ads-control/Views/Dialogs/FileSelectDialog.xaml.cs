using System.Collections.Generic;
using System.Windows;
using oovv_ads_control.ViewModels.Dialogs;

namespace oovv_ads_control.Views.Dialogs
{
    /// <summary>
    /// Interaction logic for FileSelectDialog.xaml
    /// </summary>
    public partial class FileSelectDialog : Window
    {
        private FileSelectDialog(FileSelectDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.RequestClose += (_, _) => DialogResult = viewModel.Result != null;
        }

        /// <summary>
        /// 打开文件选择弹窗，浏览范围锁定在 rootFolder 内（调用方需自行确认 rootFolder 存在/可达，
        /// 见 EngraveViewModel.EditFileName）。currentValue 传当前已选中的相对路径就能"回显"——
        /// 弹窗打开时直接导航到对应子文件夹并高亮那个文件；传 null（默认）就是原来的行为，停在
        /// 根目录、什么都不选。返回 null 表示用户取消；否则是选中文件相对 rootFolder 的路径
        /// （停在根目录就是裸文件名，钻进子文件夹选的话带上子文件夹前缀）。
        /// </summary>
        public static string? ShowDialog(Window? owner, string rootFolder, IReadOnlyList<FileFilterOption> filters, string? currentValue = null)
        {
            var viewModel = new FileSelectDialogViewModel(rootFolder, filters, currentValue);
            var dialog = new FileSelectDialog(viewModel);

            if (owner != null)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            dialog.ShowDialog();
            return viewModel.Result;
        }
    }
}
