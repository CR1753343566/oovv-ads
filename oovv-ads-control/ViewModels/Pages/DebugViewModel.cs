using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 系统调试页：对应 Assets/本机HMI原型_1024x768.html 里的 pDebug()（三段式向导版本）——
    /// 顶部四个测试模式 tab（焦距/Offset/延迟/拖影，各自一个 TestKindDefinition 子类），
    /// 每种模式内部走"① 设置参数（图形化舞台+参数气泡）→ ② 雕刻测试（进度条）→ ③ 选优确认（候选卡片）"。
    /// 舞台图形按模式拆成 4 个 View（FocusTestStageView 等），通过 CurrentDefinition 的运行时类型
    /// 由 DebugView.xaml.Resources 里注册的 DataTemplate 自动选择，用法参照 App.xaml 里
    /// "页面 ViewModel 类型 -> View" 的既有套路。
    /// TODO：这里的一切都还是照抄原型 state.test 的本地演示逻辑，没有真正下发 ADS 雕刻测试指令，
    /// 候选值也没有真正写回 PLC 配置——对应的 PLC 符号确认后，按 DashboardViewModel 的写法接上
    /// PlcVariableService/PlcNotificationService。"版辊长度/周长"目前是占位数字，原因和处理方式
    /// 跟 EngraveViewModel 里的同名占位完全一致（两个页面各自独立占位，等版辊尺寸页 PLC 符号
    /// 确认后再收敛）。
    /// </summary>
    public sealed class DebugViewModel : PageViewModelBase
    {
        private readonly IReadOnlyList<TestKindDefinition> _definitions = new TestKindDefinition[]
        {
            new FocusTestKindDefinition(),
            new OffsetTestKindDefinition(),
            new DelayTestKindDefinition(),
            new TailingTestKindDefinition(),
        };

        private TestKindDefinition _currentDefinition;
        private int _tLaser = 1;
        private int _step = 1;
        private bool _engraved;
        private TestCandidate? _selectedCandidate;

        public DebugViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            Cfg = new TestConfig();
            _currentDefinition = _definitions[0];
            RebuildFields();

            SelectTestCommand = new RelayCommand(kind => SelectTest((string)kind!));
            SetTLaserCommand = new RelayCommand(n => SetTLaser(int.Parse((string)n!)));
            EditFieldCommand = new RelayCommand(field => EditField((TestField)field!));

            GotoEngraveCommand = new RelayCommand(_ => { Step = 2; Engraved = false; });
            BackToParamsCommand = new RelayCommand(_ => Step = 1);
            RunEngraveCommand = new RelayCommand(_ => RunEngrave());
            GotoSelectCommand = new RelayCommand(_ => GotoSelect());
            BackToEngraveCommand = new RelayCommand(_ => Step = 2);
            SelectCandidateCommand = new RelayCommand(c => SelectCandidate((TestCandidate)c!));
            ConfirmCommand = new RelayCommand(_ => Confirm());
        }

        public override string Title => "系统调试";

        public TestConfig Cfg { get; }

        /// <summary>当前选中的测试模式定义，驱动步骤①舞台 View 按类型切换。</summary>
        public TestKindDefinition CurrentDefinition
        {
            get => _currentDefinition;
            private set
            {
                if (SetField(ref _currentDefinition, value))
                {
                    OnPropertyChanged(nameof(IsFocusSelected));
                    OnPropertyChanged(nameof(IsOffsetSelected));
                    OnPropertyChanged(nameof(IsDelaySelected));
                    OnPropertyChanged(nameof(IsTailingSelected));
                }
            }
        }

        /// <summary>四个测试模式 tab 各自是否为当前选中项，配合 BoolToBrushConverter 高亮显示。</summary>
        public bool IsFocusSelected => CurrentDefinition.Kind == "focus";
        public bool IsOffsetSelected => CurrentDefinition.Kind == "offset";
        public bool IsDelaySelected => CurrentDefinition.Kind == "delay";
        public bool IsTailingSelected => CurrentDefinition.Kind == "tailing";

        public ObservableCollection<TestField> Fields { get; } = new();

        /// <summary>仅拖影测试使用，1/2，对应原型 state.test.tlaser。</summary>
        public int TLaser
        {
            get => _tLaser;
            private set => SetField(ref _tLaser, value);
        }

        public bool IsLaser1Selected => TLaser == 1;
        public bool IsLaser2Selected => TLaser == 2;

        /// <summary>1=设置参数 2=雕刻测试 3=选优确认，对应原型 state.test.step。</summary>
        public int Step
        {
            get => _step;
            private set
            {
                if (SetField(ref _step, value))
                {
                    OnPropertyChanged(nameof(IsStep1));
                    OnPropertyChanged(nameof(IsStep2));
                    OnPropertyChanged(nameof(IsStep3));
                    OnPropertyChanged(nameof(IsStep1Done));
                    OnPropertyChanged(nameof(IsStep2Done));
                    OnPropertyChanged(nameof(Step1CircleColor));
                    OnPropertyChanged(nameof(Step2CircleColor));
                    OnPropertyChanged(nameof(Step3CircleColor));
                    OnPropertyChanged(nameof(EngraveStatusText));
                }
            }
        }

        public bool IsStep1 => Step == 1;
        public bool IsStep2 => Step == 2;
        public bool IsStep3 => Step == 3;
        public bool IsStep1Done => Step > 1;
        public bool IsStep2Done => Step > 2;

        // 步骤条圆点颜色：done=绿 cur=铜 todo=灰，三态没法用现成的 BoolToBrushConverter(只有两态)表达，
        // 直接算好十六进制颜色字符串——WPF 绑定到 Brush 类型属性时会用内置的 BrushConverter 自动转换。
        public string Step1CircleColor => IsStep1Done ? "#3FB984" : IsStep1 ? "#C67B48" : "#2A343E";
        public string Step2CircleColor => IsStep2Done ? "#3FB984" : IsStep2 ? "#C67B48" : "#2A343E";
        public string Step3CircleColor => IsStep3 ? "#C67B48" : "#2A343E";

        public bool Engraved
        {
            get => _engraved;
            private set
            {
                if (SetField(ref _engraved, value))
                {
                    OnPropertyChanged(nameof(EngraveProgressWidth));
                    OnPropertyChanged(nameof(EngraveStatusText));
                }
            }
        }

        /// <summary>进度条轨道宽度写死 360（见 DebugView.xaml），这里只需要返回 0 或者跑满。</summary>
        public double EngraveProgressWidth => Engraved ? 360 : 0;

        public string EngraveStatusText => Engraved
            ? "✓ 测试雕刻已完成，可进入选优"
            : $"即将在辊面雕刻 {(int)Cfg.Count} 个测试块（{CurrentDefinition.StartLabel} 从 {Cfg.Start:0.##} 起，步进 {Cfg.Step:0.##}）";

        public ObservableCollection<TestCandidate> Candidates { get; } = new();

        public TestCandidate? SelectedCandidate
        {
            get => _selectedCandidate;
            private set
            {
                if (SetField(ref _selectedCandidate, value))
                {
                    OnPropertyChanged(nameof(SelectedSummaryText));
                    OnPropertyChanged(nameof(ConfirmButtonText));
                    OnPropertyChanged(nameof(HasSelectedCandidate));
                }
            }
        }

        public bool HasSelectedCandidate => SelectedCandidate != null;

        public string SelectedSummaryText => SelectedCandidate != null
            ? $"已选：{SelectedCandidate.Value:0.##}{CurrentDefinition.Unit} → 将保存到配置"
            : "已选：—";

        public string ConfirmButtonText => CurrentDefinition.Kind == "focus" ? "✓ 确认焦距值" : "✓ 确认选择";

        // TODO：占位数字，等版辊尺寸页对应的 PLC 符号确认后改成真实遥测（见类注释）
        public string RollLengthText => "3000 mm";
        public string CircumferenceText => "784.7 mm";

        public ICommand SelectTestCommand { get; }
        public ICommand SetTLaserCommand { get; }
        public ICommand EditFieldCommand { get; }
        public ICommand GotoEngraveCommand { get; }
        public ICommand BackToParamsCommand { get; }
        public ICommand RunEngraveCommand { get; }
        public ICommand GotoSelectCommand { get; }
        public ICommand BackToEngraveCommand { get; }
        public ICommand SelectCandidateCommand { get; }
        public ICommand ConfirmCommand { get; }

        private void SelectTest(string kind)
        {
            var definition = _definitions.FirstOrDefault(d => d.Kind == kind);
            if (definition == null || definition == CurrentDefinition)
                return;

            CurrentDefinition = definition;
            Step = 1;
            Engraved = false;
            SelectedCandidate = null;
            Candidates.Clear();
            RebuildFields();
        }

        private void SetTLaser(int laser)
        {
            if (TLaser == laser)
                return;

            TLaser = laser;
            OnPropertyChanged(nameof(IsLaser1Selected));
            OnPropertyChanged(nameof(IsLaser2Selected));
            RebuildFields();
        }

        private void RebuildFields()
        {
            Fields.Clear();
            foreach (var field in CurrentDefinition.BuildFields(Cfg, TLaser))
                Fields.Add(field);
        }

        private void EditField(TestField field)
        {
            if (field.IsText)
            {
                var newText = TextInputDialog.ShowDialog(Application.Current.MainWindow, field.Label, field.GetTextValue(Cfg));
                if (newText != null)
                    field.ApplyText(Cfg, newText);
                return;
            }

            var current = field.GetNumericValue(Cfg);
            var newValue = NumericInputDialog.ShowDialog(Application.Current.MainWindow, field.Label, field.Unit, current, current, 0, 100000);
            if (newValue.HasValue)
                field.ApplyNumeric(Cfg, newValue.Value);
        }

        private void RunEngrave()
        {
            var count = (int)Cfg.Count;
            if (count <= 0)
                count = 9;

            Candidates.Clear();
            for (var i = 0; i < count; i++)
            {
                var value = Cfg.Start + i * Cfg.Step;
                Candidates.Add(new TestCandidate(i, value));
            }

            Engraved = true;
        }

        private void GotoSelect()
        {
            Step = 3;
            SelectedCandidate = null;
            foreach (var candidate in Candidates)
                candidate.IsSelected = false;
        }

        private void SelectCandidate(TestCandidate candidate)
        {
            foreach (var c in Candidates)
                c.IsSelected = c == candidate;

            SelectedCandidate = candidate;
        }

        private void Confirm()
        {
            if (SelectedCandidate == null)
            {
                ShowToast("请先选一个");
                return;
            }

            ShowToast($"已确认 {SelectedCandidate.Value:0.##}{CurrentDefinition.Unit}，保存到配置");
        }
    }
}
