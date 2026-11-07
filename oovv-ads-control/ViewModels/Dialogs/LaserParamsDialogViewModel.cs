using System;
using System.Windows;
using System.Windows.Input;
using oovv_ads_control.ViewModels.Pages;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Dialogs
{
    /// <summary>
    /// "激光参数"弹窗：编辑雕刻文件表格里某一行自己的功率/频率/脉宽（Assets/雕刻文件表.md 里
    /// "每层独立、手动、无默认"的那三个字段），从"激光参数"列的 ⚙ 按钮打开
    /// （EngraveViewModel.EditPriorityLaserParamsCommand）。
    ///
    /// 跟页面顶部场景图上"激光1/激光2"那套全局参数（EngraveViewModel.Laser1/Laser2，
    /// EditLaserFieldCommand 编辑）完全是两回事，互不影响：那套是机台全局设置，这里是逐层任务参数。
    /// </summary>
    public sealed class LaserParamsDialogViewModel : ViewModelBase
    {
        public LaserParamsDialogViewModel(EngraveFileRow row)
        {
            Row = row;
            Title = $"第 {row.Index} 层 · 激光参数";

            EditPowerCommand = new RelayCommand(_ => EditField("功率 Power", "W", 500, () => Row.PowerW, v => Row.PowerW = v));
            EditFreqCommand = new RelayCommand(_ => EditField("频率 Frequency", "kHz", 5000, () => Row.FreqKHz, v => Row.FreqKHz = v));
            EditPulseCommand = new RelayCommand(_ => EditField("脉宽 Duration", "ns", 1000, () => Row.PulseNs, v => Row.PulseNs = v));
            CloseCommand = new RelayCommand(_ => RequestClose?.Invoke(this, EventArgs.Empty));
        }

        public EngraveFileRow Row { get; }

        /// <summary>弹窗打开那一刻的行号快照，不会跟着后续增删行变化。</summary>
        public string Title { get; }

        public event EventHandler? RequestClose;

        public ICommand EditPowerCommand { get; }
        public ICommand EditFreqCommand { get; }
        public ICommand EditPulseCommand { get; }
        public ICommand CloseCommand { get; }

        private void EditField(string label, string unit, double maximum, Func<double> getter, Action<double> setter)
        {
            var current = getter();
            var newValue = NumericInputDialog.ShowDialog(Application.Current.MainWindow, label, unit, current, current, 0, maximum);
            if (newValue.HasValue)
                setter(newValue.Value);
        }
    }
}
