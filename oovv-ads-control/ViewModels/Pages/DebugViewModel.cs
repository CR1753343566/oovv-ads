using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Config;
using oovv_ads_control.Services;
using oovv_ads_control.ViewModels.Dialogs;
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

        // 四种测试模式各自独立的一份参数存储，互不共享（见 TestConfig 类注释）；Cfg 属性按
        // CurrentDefinition.Kind 挑出当前这一份。
        private readonly TestConfig _focusCfg = new();
        private readonly TestConfig _offsetCfg = new();
        private readonly TestConfig _delayCfg = new();
        private readonly TestConfig _tailingCfg = new();

        private TestKindDefinition _currentDefinition;
        private int _step = 1;
        private bool _engraved;
        private TestCandidate? _selectedCandidate;

        public DebugViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            RestoreState();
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

        /// <summary>当前测试模式自己的一份参数；四种模式互不共享，切换 tab 不会带出别的模式的值。</summary>
        public TestConfig Cfg => CurrentDefinition.Kind switch
        {
            "offset" => _offsetCfg,
            "delay" => _delayCfg,
            "tailing" => _tailingCfg,
            _ => _focusCfg,
        };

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

        /// <summary>
        /// 单激光测试（焦距/拖影）专用，1/2，对应原型 state.test.tlaser——同时只能测一个激光，
        /// 用这个切换编辑的是哪一路。实际存在当前模式自己的 TestConfig.TLaser 上，所以焦距和拖影
        /// 各自记自己上次选的激光，互不影响。Offset/延迟测试是双激光同时显示，不需要切换，
        /// BuildFields 里直接忽略这个参数。
        /// </summary>
        public int TLaser => Cfg.TLaser;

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
            OnPropertyChanged(nameof(TLaser)); // Cfg 换了实例，TLaser 要跟着刷新成新模式自己记的那个
            OnPropertyChanged(nameof(IsLaser1Selected));
            OnPropertyChanged(nameof(IsLaser2Selected));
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

            Cfg.TLaser = laser;
            OnPropertyChanged(nameof(TLaser));
            OnPropertyChanged(nameof(IsLaser1Selected));
            OnPropertyChanged(nameof(IsLaser2Selected));
            RebuildFields();
            PersistCurrentKind();
        }

        private void RebuildFields()
        {
            Fields.Clear();
            foreach (var field in CurrentDefinition.BuildFields(Cfg, TLaser))
                Fields.Add(field);
        }

        private void EditField(TestField field)
        {
            if (field.IsFileSelect)
            {
                EditTestFile(field);
                return;
            }

            if (field.IsText)
            {
                var newText = TextInputDialog.ShowDialog(Application.Current.MainWindow, field.Label, field.GetTextValue(Cfg));
                if (newText != null)
                {
                    field.ApplyText(Cfg, newText);
                    PersistCurrentKind();
                }
                return;
            }

            var current = field.GetNumericValue(Cfg);
            var newValue = NumericInputDialog.ShowDialog(Application.Current.MainWindow, field.Label, field.Unit, current, current, 0, 100000);
            if (newValue.HasValue)
            {
                field.ApplyNumeric(Cfg, newValue.Value);
                PersistCurrentKind();
            }
        }

        /// <summary>
        /// "测试文件"气泡：跟 EngraveViewModel.EditFileName 同一套弹窗/同一个目录（AppConfigService
        /// 的 EngraveFilesFolder）。存的是 FileSelectDialog 返回的、相对这个根目录的路径（停在根目录
        /// 就是裸文件名，钻进子文件夹选的话带上子文件夹前缀）——不拼根目录本身，根目录换了/挪了
        /// 不用重存；气泡上显示只截文件名部分（见 TestField.FormatText），不会被路径撑爆。
        /// 四种测试模式都走这个方法，各自存到自己的 Cfg.File。
        /// </summary>
        private void EditTestFile(TestField field)
        {
            var folder = AppConfigService.Load().EngraveFilesFolder;

            if (string.IsNullOrWhiteSpace(folder))
            {
                ShowToast("未配置雕刻文件目录（config.json 的 EngraveFilesFolder）");
                return;
            }

            if (!Directory.Exists(folder))
            {
                ShowToast($"雕刻文件目录不可达：{folder}");
                return;
            }

            var filters = new[]
            {
                new FileFilterOption("雕刻文件 (*.tif;*.tiff)", ".tif", ".tiff"),
                new FileFilterOption("所有文件 (*.*)"),
            };

            var selected = FileSelectDialog.ShowDialog(Application.Current.MainWindow, folder, filters, field.GetTextValue(Cfg));
            if (selected == null)
                return;

            field.ApplyText(Cfg, selected);
            PersistCurrentKind();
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

        // ==================== 持久化（跨重启回显上次的手输值，写 AppState.Debug） ====================

        /// <summary>构造函数里调用一次：把四个模式各自上次保存的手输值回填进对应的 TestConfig 实例；
        /// 没存过的字段保持 TestConfig 里写死的出厂默认值（见 nullable 字段 + HasValue 判断）。</summary>
        private void RestoreState()
        {
            var state = AppStateService.Current.Debug;
            ApplyFocusState(state.Focus);
            ApplyOffsetState(state.Offset);
            ApplyDelayState(state.Delay);
            ApplyTailingState(state.Tailing);
        }

        private void ApplyFocusState(FocusTestState s)
        {
            if (s.W1.HasValue) _focusCfg.W1 = s.W1.Value;
            if (s.Hz1.HasValue) _focusCfg.Hz1 = s.Hz1.Value;
            if (s.Ns1.HasValue) _focusCfg.Ns1 = s.Ns1.Value;
            if (s.W2.HasValue) _focusCfg.W2 = s.W2.Value;
            if (s.Hz2.HasValue) _focusCfg.Hz2 = s.Hz2.Value;
            if (s.Ns2.HasValue) _focusCfg.Ns2 = s.Ns2.Value;
            if (s.TLaser.HasValue) _focusCfg.TLaser = s.TLaser.Value;
            if (s.Gap.HasValue) _focusCfg.Gap = s.Gap.Value;
            if (s.Step.HasValue) _focusCfg.Step = s.Step.Value;
            if (s.Count.HasValue) _focusCfg.Count = s.Count.Value;
            if (s.X.HasValue) _focusCfg.X = s.X.Value;
            if (s.Y.HasValue) _focusCfg.Y = s.Y.Value;
            if (s.Mps.HasValue) _focusCfg.Mps = s.Mps.Value;
            if (s.Rpm.HasValue) _focusCfg.Rpm = s.Rpm.Value;
            if (s.Dx.HasValue) _focusCfg.Dx = s.Dx.Value;
            if (s.Dy.HasValue) _focusCfg.Dy = s.Dy.Value;
            if (s.File != null) _focusCfg.File = s.File;
        }

        private void ApplyOffsetState(OffsetTestState s)
        {
            if (s.W1.HasValue) _offsetCfg.W1 = s.W1.Value;
            if (s.Hz1.HasValue) _offsetCfg.Hz1 = s.Hz1.Value;
            if (s.Ns1.HasValue) _offsetCfg.Ns1 = s.Ns1.Value;
            if (s.W2.HasValue) _offsetCfg.W2 = s.W2.Value;
            if (s.Hz2.HasValue) _offsetCfg.Hz2 = s.Hz2.Value;
            if (s.Ns2.HasValue) _offsetCfg.Ns2 = s.Ns2.Value;
            if (s.Step.HasValue) _offsetCfg.Step = s.Step.Value;
            if (s.Count.HasValue) _offsetCfg.Count = s.Count.Value;
            if (s.X.HasValue) _offsetCfg.X = s.X.Value;
            if (s.Y.HasValue) _offsetCfg.Y = s.Y.Value;
            if (s.Mps.HasValue) _offsetCfg.Mps = s.Mps.Value;
            if (s.Rpm.HasValue) _offsetCfg.Rpm = s.Rpm.Value;
            if (s.Dx.HasValue) _offsetCfg.Dx = s.Dx.Value;
            if (s.Dy.HasValue) _offsetCfg.Dy = s.Dy.Value;
            if (s.File != null) _offsetCfg.File = s.File;
        }

        private void ApplyDelayState(DelayTestState s)
        {
            if (s.W1.HasValue) _delayCfg.W1 = s.W1.Value;
            if (s.Hz1.HasValue) _delayCfg.Hz1 = s.Hz1.Value;
            if (s.Ns1.HasValue) _delayCfg.Ns1 = s.Ns1.Value;
            if (s.W2.HasValue) _delayCfg.W2 = s.W2.Value;
            if (s.Hz2.HasValue) _delayCfg.Hz2 = s.Hz2.Value;
            if (s.Ns2.HasValue) _delayCfg.Ns2 = s.Ns2.Value;
            if (s.Start.HasValue) _delayCfg.Start = s.Start.Value;
            if (s.Step.HasValue) _delayCfg.Step = s.Step.Value;
            if (s.Count.HasValue) _delayCfg.Count = s.Count.Value;
            if (s.X.HasValue) _delayCfg.X = s.X.Value;
            if (s.Y.HasValue) _delayCfg.Y = s.Y.Value;
            if (s.Mps.HasValue) _delayCfg.Mps = s.Mps.Value;
            if (s.Rpm.HasValue) _delayCfg.Rpm = s.Rpm.Value;
            if (s.File != null) _delayCfg.File = s.File;
        }

        private void ApplyTailingState(TailingTestState s)
        {
            if (s.TW1.HasValue) _tailingCfg.TW1 = s.TW1.Value;
            if (s.THz1.HasValue) _tailingCfg.THz1 = s.THz1.Value;
            if (s.TNs1.HasValue) _tailingCfg.TNs1 = s.TNs1.Value;
            if (s.TW2.HasValue) _tailingCfg.TW2 = s.TW2.Value;
            if (s.THz2.HasValue) _tailingCfg.THz2 = s.THz2.Value;
            if (s.TNs2.HasValue) _tailingCfg.TNs2 = s.TNs2.Value;
            if (s.TLaser.HasValue) _tailingCfg.TLaser = s.TLaser.Value;
            if (s.X.HasValue) _tailingCfg.X = s.X.Value;
            if (s.Y.HasValue) _tailingCfg.Y = s.Y.Value;
            if (s.Mps.HasValue) _tailingCfg.Mps = s.Mps.Value;
            if (s.Rpm.HasValue) _tailingCfg.Rpm = s.Rpm.Value;
            if (s.Dx.HasValue) _tailingCfg.Dx = s.Dx.Value;
            if (s.Dy.HasValue) _tailingCfg.Dy = s.Dy.Value;
            if (s.File != null) _tailingCfg.File = s.File;
        }

        /// <summary>字段编辑/激光切换后调用：只把当前这个模式的最新值整体映射一份写回 AppState.Debug，
        /// 不动另外三个模式——AppStateService.Update 内部按 record 相等比较，值没变不会触发落盘。</summary>
        private void PersistCurrentKind()
        {
            AppStateService.Update(s => CurrentDefinition.Kind switch
            {
                "offset" => s with { Debug = s.Debug with { Offset = BuildOffsetState() } },
                "delay" => s with { Debug = s.Debug with { Delay = BuildDelayState() } },
                "tailing" => s with { Debug = s.Debug with { Tailing = BuildTailingState() } },
                _ => s with { Debug = s.Debug with { Focus = BuildFocusState() } },
            });
        }

        private FocusTestState BuildFocusState() => new()
        {
            W1 = _focusCfg.W1,
            Hz1 = _focusCfg.Hz1,
            Ns1 = _focusCfg.Ns1,
            W2 = _focusCfg.W2,
            Hz2 = _focusCfg.Hz2,
            Ns2 = _focusCfg.Ns2,
            TLaser = _focusCfg.TLaser,
            Gap = _focusCfg.Gap,
            Step = _focusCfg.Step,
            Count = _focusCfg.Count,
            X = _focusCfg.X,
            Y = _focusCfg.Y,
            Mps = _focusCfg.Mps,
            Rpm = _focusCfg.Rpm,
            Dx = _focusCfg.Dx,
            Dy = _focusCfg.Dy,
            File = _focusCfg.File,
        };

        private OffsetTestState BuildOffsetState() => new()
        {
            W1 = _offsetCfg.W1,
            Hz1 = _offsetCfg.Hz1,
            Ns1 = _offsetCfg.Ns1,
            W2 = _offsetCfg.W2,
            Hz2 = _offsetCfg.Hz2,
            Ns2 = _offsetCfg.Ns2,
            Step = _offsetCfg.Step,
            Count = _offsetCfg.Count,
            X = _offsetCfg.X,
            Y = _offsetCfg.Y,
            Mps = _offsetCfg.Mps,
            Rpm = _offsetCfg.Rpm,
            Dx = _offsetCfg.Dx,
            Dy = _offsetCfg.Dy,
            File = _offsetCfg.File,
        };

        private DelayTestState BuildDelayState() => new()
        {
            W1 = _delayCfg.W1,
            Hz1 = _delayCfg.Hz1,
            Ns1 = _delayCfg.Ns1,
            W2 = _delayCfg.W2,
            Hz2 = _delayCfg.Hz2,
            Ns2 = _delayCfg.Ns2,
            Start = _delayCfg.Start,
            Step = _delayCfg.Step,
            Count = _delayCfg.Count,
            X = _delayCfg.X,
            Y = _delayCfg.Y,
            Mps = _delayCfg.Mps,
            Rpm = _delayCfg.Rpm,
            File = _delayCfg.File,
        };

        private TailingTestState BuildTailingState() => new()
        {
            TW1 = _tailingCfg.TW1,
            THz1 = _tailingCfg.THz1,
            TNs1 = _tailingCfg.TNs1,
            TW2 = _tailingCfg.TW2,
            THz2 = _tailingCfg.THz2,
            TNs2 = _tailingCfg.TNs2,
            TLaser = _tailingCfg.TLaser,
            X = _tailingCfg.X,
            Y = _tailingCfg.Y,
            Mps = _tailingCfg.Mps,
            Rpm = _tailingCfg.Rpm,
            Dx = _tailingCfg.Dx,
            Dy = _tailingCfg.Dy,
            File = _tailingCfg.File,
        };
    }
}
