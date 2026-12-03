using System.Windows;
using System.Windows.Controls;
using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.Views.Dialogs
{
    /// <summary>只返回选择结果，不修改工艺或雕刻行。</summary>
    public partial class CeramicProcessPickerDialog : Window
    {
        private CeramicProcessPickerDialog(IReadOnlyList<CeramicProcess> processes, Guid? selectedId)
        {
            InitializeComponent();
            ProcessList.ItemsSource = processes;
            ProcessList.SelectedItem = processes.FirstOrDefault(process => process.Id == selectedId);
        }

        public static CeramicProcess? Pick(Window? owner, IEnumerable<CeramicProcess> processes, Guid? selectedId)
        {
            var dialog = new CeramicProcessPickerDialog(processes.ToList(), selectedId);
            if (owner != null)
                dialog.Owner = owner;
            else
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return dialog.ShowDialog() == true ? dialog.ProcessList.SelectedItem as CeramicProcess : null;
        }

        private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
        private void OnProcessClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: CeramicProcess process })
            {
                ProcessList.SelectedItem = process;
                DialogResult = true;
            }
        }
    }
}
