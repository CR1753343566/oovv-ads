using System.Windows;
using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 版辊尺寸页：对应 Assets/本机HMI原型_1024x768.html 里的 pRoll()——版辊示意图上叠 10 个字段气泡，
    /// 红=手动输入（点击弹 NumericInputDialog），绿=机器自动检测（只读）。
    /// TODO：版辊检测（周长/跳动/动平衡）对应的 PLC 符号尚未确认，DetectXxxCommand 目前只是照抄原型
    /// detect() 的本地演示逻辑（测得值=手输周长+0.03 这类写死的демo数字），没有真正下发 ADS 读写；
    /// 手动字段的 Minimum/Maximum 也只是占位范围，不是真实机械限位，符号和范围确认后再接
    /// PlcVariableService，写法参照 DashboardViewModel.EditAbPosAxis1Async。
    /// </summary>
    public sealed class RollViewModel : PageViewModelBase
    {
        public RollViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            Circ = new RollField("周长", "mm", isManual: true, minimum: 0, maximum: 5000);
            Dia = new RollField("直径", "mm", isManual: true, minimum: 0, maximum: 2000);
            MeasCirc = new RollField("检测周长", "mm", isManual: false);
            RunoutL = new RollField("跳动·左", "µm", isManual: false);
            RunoutR = new RollField("跳动·右", "µm", isManual: false);
            BalL = new RollField("动平衡·左", "%", isManual: false);
            BalR = new RollField("动平衡·右", "%", isManual: false);
            Len = new RollField("版长", "mm", isManual: true, minimum: 0, maximum: 5000);
            Rpm = new RollField("角速度", "r/min", isManual: true, minimum: 0, maximum: 2000);
            Mps = new RollField("线速度", "m/s", isManual: true, minimum: 0, maximum: 50);

            // 决定"手输是否填齐"的三项，任一变化都要重新算 IsManualFilled/提示文字（对应原型 manualFilled）
            Circ.PropertyChanged += (_, _) => RaiseManualFilledChanged();
            Len.PropertyChanged += (_, _) => RaiseManualFilledChanged();
            Rpm.PropertyChanged += (_, _) => RaiseManualFilledChanged();

            EditFieldCommand = new RelayCommand(field => EditField((RollField)field!));
            DetectAllCommand = new RelayCommand(_ => Detect(measureCirc: true, measureRunout: true, measureBalance: true));
            DetectCircCommand = new RelayCommand(_ => Detect(measureCirc: true, measureRunout: false, measureBalance: false));
            DetectRunoutCommand = new RelayCommand(_ => Detect(measureCirc: false, measureRunout: true, measureBalance: false));
        }

        public override string Title => "版辊尺寸";

        public RollField Circ { get; }
        public RollField Dia { get; }
        public RollField MeasCirc { get; }
        public RollField RunoutL { get; }
        public RollField RunoutR { get; }
        public RollField BalL { get; }
        public RollField BalR { get; }
        public RollField Len { get; }
        public RollField Rpm { get; }
        public RollField Mps { get; }

        /// <summary>周长/版长/角速度三项手输都已填，对应原型 manualFilled。</summary>
        public bool IsManualFilled => Circ.Value.HasValue && Len.Value.HasValue && Rpm.Value.HasValue;

        public string ManualFilledHintText => IsManualFilled ? "手输就绪，可检测" : "⚠ 周长/版长/角速度未填齐";

        /// <summary>CommandParameter 传对应的 RollField 实例，对应原型 openKeypad(key)。</summary>
        public ICommand EditFieldCommand { get; }

        public ICommand DetectAllCommand { get; }
        public ICommand DetectCircCommand { get; }
        public ICommand DetectRunoutCommand { get; }

        private void EditField(RollField field)
        {
            if (!field.IsManual)
                return;

            var current = field.Value ?? 0;
            var newValue = NumericInputDialog.ShowDialog(
                Application.Current.MainWindow,
                parameterName: field.Label,
                unit: field.Unit,
                actualValue: current,
                currentSetpoint: current,
                minimum: field.Minimum,
                maximum: field.Maximum);

            if (!newValue.HasValue)
                return;

            field.Value = newValue.Value;
        }

        private void Detect(bool measureCirc, bool measureRunout, bool measureBalance)
        {
            if (!IsManualFilled)
            {
                ShowToast("请先填齐手输值");
                return;
            }

            if (measureCirc)
                MeasCirc.Value = (Circ.Value ?? 0) + 0.03;

            if (measureRunout)
            {
                RunoutL.Value = 8;
                RunoutR.Value = 6;
            }

            if (measureBalance)
            {
                BalL.Value = 99.2;
                BalR.Value = 100.4;
            }

            ShowToast("检测完成");
        }

        private void RaiseManualFilledChanged()
        {
            OnPropertyChanged(nameof(IsManualFilled));
            OnPropertyChanged(nameof(ManualFilledHintText));
        }
    }
}
