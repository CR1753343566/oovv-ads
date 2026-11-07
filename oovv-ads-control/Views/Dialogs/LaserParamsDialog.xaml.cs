using System.Windows;
using oovv_ads_control.ViewModels.Dialogs;
using oovv_ads_control.ViewModels.Pages;

namespace oovv_ads_control.Views.Dialogs
{
    /// <summary>
    /// Interaction logic for LaserParamsDialog.xaml
    /// </summary>
    public partial class LaserParamsDialog : Window
    {
        private LaserParamsDialog(LaserParamsDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.RequestClose += (_, _) => Close();
        }

        /// <summary>打开"激光参数"弹窗，直接编辑传入行自己的 PowerW/FreqKHz/PulseNs。</summary>
        public static void ShowDialog(Window? owner, EngraveFileRow row)
        {
            var viewModel = new LaserParamsDialogViewModel(row);
            var dialog = new LaserParamsDialog(viewModel);

            if (owner != null)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            dialog.ShowDialog();
        }
    }
}
