using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Models.Ceramic;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>陶瓷雕刻布局和工艺库；不伪造设备进度，不复用缺少陶瓷字段的直雕协议。</summary>
    public sealed class CeramicEngraveViewModel : PageViewModelBase
    {
        private readonly RollViewModel _roll;
        private readonly AdsConnectionManager _connection;
        private CeramicManualRoll _manual = new();
        private CeramicEngraveRow? _selectedRow;
        private CeramicProcessEditorViewModel? _editor;
        private bool _autoRoll = true;
        private bool _isProcessOpen;
        private bool _isLaserTab;
        private bool _isDirty;
        private bool _isBusy;
        private bool _loaded;
        private bool _disposed;
        private string _status = "正在加载陶瓷工作区…";

        public CeramicEngraveViewModel(RollViewModel roll, AdsConnectionManager connection)
        {
            _roll = roll;
            _connection = connection;
            _roll.PropertyChanged += OnRollChanged;
            foreach (var field in new[] { _roll.Dia, _roll.Len, _roll.Mps, _roll.Rpm })
                field.PropertyChanged += OnRollChanged;
            RollLength = ManualField("版长", "mm", () => EffectiveLength, value => _manual.LengthMm = value);
            RollCircumference = ManualField("周长", "mm", () => EffectiveCircumference, value => _manual.CircumferenceMm = value);
            RollSpeed = ManualField("线速度", "m/s", () => EffectiveSpeed, value => _manual.LineSpeedMps = value, 100);
            RollRpm = ManualField("角速度", "r/min", () => EffectiveRpm, value => _manual.RotateSpeedRpm = value, 10000);
            EditNumberCommand = new RelayCommand(EditNumber, _ => IsReady);
            SelectRowProcessCommand = new RelayCommand(parameter =>
            {
                if (parameter is not CeramicEngraveRow row)
                    return;
                SelectedRow = row;
                var process = CeramicProcessPickerDialog.Pick(Application.Current.MainWindow, Processes, row.ProcessId);
                if (process != null)
                    row.ProcessId = process.Id;
            }, _ => IsReady && Processes.Count > 0);
            ShowLayoutCommand = new RelayCommand(_ => CloseProcess(), _ => IsReady);
            ShowProcessCommand = new RelayCommand(_ => OpenEditor(), _ => IsReady);
            ShowPatternCommand = new RelayCommand(_ => IsLaserTab = false);
            ShowLaserCommand = new RelayCommand(_ => IsLaserTab = true);
            NewProcessCommand = new RelayCommand(_ => NewProcess(), _ => IsReady);
            OpenProcessCommand = new RelayCommand(_ => PickProcess(), _ => IsReady && Processes.Count > 0);
            SaveProcessCommand = new AsyncRelayCommand(() => SaveProcessAsync(false), OnError, () => IsReady && Editor != null);
            ApplyProcessCommand = new AsyncRelayCommand(() => SaveProcessAsync(true), OnError, () => IsReady && Editor != null && SelectedRow != null);
            SaveWorkspaceCommand = new AsyncRelayCommand(SaveWorkspaceAsync, OnError, () => IsReady);
            ReloadCommand = new AsyncRelayCommand(LoadAsync, OnError, () => !IsBusy);
            AddRowCommand = new RelayCommand(_ => AddRow(), _ => IsReady && Rows.Count < 200);
            DeleteRowCommand = new RelayCommand(_ => DeleteRow(), _ => IsReady && SelectedRow != null);
            ValidateStartCommand = new RelayCommand(_ => ValidateForStart(), _ => IsReady);
            CancelCommand = new RelayCommand(_ => StatusText = "未发送设备取消指令：当前陶瓷雕刻接口尚未接入。", _ => IsReady);
            _ = LoadAsync();
        }

        public override string Title => "陶瓷雕刻";
        public ObservableCollection<CeramicProcess> Processes { get; } = new();
        public ObservableCollection<CeramicEngraveRow> Rows { get; } = new();
        public IReadOnlyList<CeramicChoice<CeramicPattern>> PatternChoices { get; } = new[]
        {
            new CeramicChoice<CeramicPattern>(CeramicPattern.Hex60, "六角网穴 60°"),
            new CeramicChoice<CeramicPattern>(CeramicPattern.Hex30, "六角网穴 30°"),
            new CeramicChoice<CeramicPattern>(CeramicPattern.Grid, "交叉网格"),
            new CeramicChoice<CeramicPattern>(CeramicPattern.Line, "斜线"),
            new CeramicChoice<CeramicPattern>(CeramicPattern.Wave, "波纹")
        };
        public IReadOnlyList<CeramicChoice<CeramicBeamMode>> BeamChoices { get; } = new[]
        {
            new CeramicChoice<CeramicBeamMode>(CeramicBeamMode.Single, "单光束 1 Beam"),
            new CeramicChoice<CeramicBeamMode>(CeramicBeamMode.Dual, "双光束 2 Beam"),
            new CeramicChoice<CeramicBeamMode>(CeramicBeamMode.DualAnilox, "双光束 · 网纹 Anilox")
        };

        public CeramicNumericField RollLength { get; }
        public CeramicNumericField RollCircumference { get; }
        public CeramicNumericField RollSpeed { get; }
        public CeramicNumericField RollRpm { get; }
        public bool IsReady => _loaded && !IsBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetField(ref _isBusy, value))
                {
                    OnPropertyChanged(nameof(IsReady));
                    OnPropertyChanged(nameof(PrototypeStatusText));
                    foreach (var field in new[] { RollLength, RollCircumference, RollSpeed, RollRpm })
                        field.Refresh();
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }
        public bool IsDirty
        {
            get => _isDirty;
            private set
            {
                if (SetField(ref _isDirty, value))
                {
                    OnPropertyChanged(nameof(SaveText));
                    OnPropertyChanged(nameof(PrototypeStatusText));
                }
            }
        }
        public string SaveText => IsDirty ? "保存布局 *" : "保存布局";
        public string StatusText
        {
            get => _status;
            private set
            {
                if (SetField(ref _status, value))
                    OnPropertyChanged(nameof(PrototypeStatusText));
            }
        }
        public bool IsProcessOpen
        {
            get => _isProcessOpen;
            private set => SetField(ref _isProcessOpen, value);
        }
        public bool IsLaserTab { get => _isLaserTab; private set => SetField(ref _isLaserTab, value); }
        public bool AutoRoll
        {
            get => _autoRoll;
            set
            {
                if (SetField(ref _autoRoll, value))
                {
                    IsDirty = true;
                    RefreshLayout();
                }
            }
        }
        public string RollSourceText => AutoRoll
            ? _connection.IsConnected && _roll.HasLiveData ? "自动 · 本次 PLC 版辊数据" : "自动 · 版辊数据未知"
            : "手动 · 仅本机参数";
        private double? EffectiveLength => Positive(AutoRoll ? Live(_roll.Len) : _manual.LengthMm);
        private double? EffectiveCircumference => Positive(AutoRoll ? Live(_roll.Dia) : _manual.CircumferenceMm);
        private double? EffectiveSpeed => Positive(AutoRoll ? Live(_roll.Mps) : _manual.LineSpeedMps);
        private double? EffectiveRpm => Positive(AutoRoll ? Live(_roll.Rpm) : _manual.RotateSpeedRpm);
        private double? Live(RollField field) => _connection.IsConnected && _roll.HasLiveData ? field.Value : null;
        private static double? Positive(double? value) => value is > 0 && double.IsFinite(value.Value) ? value : null;

        public CeramicEngraveRow? SelectedRow
        {
            get => _selectedRow;
            set
            {
                if (SetField(ref _selectedRow, value))
                {
                    RefreshLayout();
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }
        public CeramicProcessEditorViewModel? Editor
        {
            get => _editor;
            private set => SetField(ref _editor, value);
        }
        public string PrototypeStatusText => !_loaded || IsBusy ? StatusText : $"● 待机 · 共 {Rows.Count} 行 · "
            + (Rows.Any(row => row.HasRangeError) ? $"{Rows.Count(row => row.HasRangeError)} 行参数待完善" : "参数校验通过")
            + (IsDirty ? " · 未保存" : string.Empty)
            + " · 设备执行未接入";
        public string LayoutSummary => $"共 {Rows.Count} 行 · {Rows.Count(row => row.HasRangeError)} 行待完善 · 未下发设备"
            + (SelectedRow?.HasRangeError == true ? $"\n第 {SelectedRow.Index} 行：{SelectedRow.ErrorText}" : string.Empty);
        public bool HasSelection => SelectedRow != null;
        public bool HasRegionPreview => HasSelection && EffectiveLength != null && EffectiveCircumference != null
            && SelectedRow?.Width.Value > 0 && SelectedRow?.Height.Value > 0;
        public double RegionLeft => 70 + 300 * Ratio(SelectedRow?.X.Value, EffectiveLength);
        public double RegionTop => 125 + 100 * Ratio(SelectedRow?.Y.Value, EffectiveCircumference);
        public double RegionWidth => Math.Min(300, Math.Max(4, 300 * Ratio(SelectedRow?.Width.Value, EffectiveLength)));
        public double RegionHeight => Math.Min(100, Math.Max(4, 100 * Ratio(SelectedRow?.Height.Value, EffectiveCircumference)));
        private static double Ratio(double? value, double? total) => value.HasValue && total is > 0
            ? Math.Clamp(value.Value / total.Value, 0, 1) : 0;

        public ICommand EditNumberCommand { get; }
        public ICommand SelectRowProcessCommand { get; }
        public ICommand ShowLayoutCommand { get; }
        public ICommand ShowProcessCommand { get; }
        public ICommand ShowPatternCommand { get; }
        public ICommand ShowLaserCommand { get; }
        public ICommand NewProcessCommand { get; }
        public ICommand OpenProcessCommand { get; }
        public ICommand SaveProcessCommand { get; }
        public ICommand ApplyProcessCommand { get; }
        public ICommand SaveWorkspaceCommand { get; }
        public ICommand ReloadCommand { get; }
        public ICommand AddRowCommand { get; }
        public ICommand DeleteRowCommand { get; }
        public ICommand ValidateStartCommand { get; }
        public ICommand CancelCommand { get; }

        private async Task LoadAsync()
        {
            if (_disposed || IsBusy)
                return;
            if (IsDirty && !ConfirmDialog.Ask(Application.Current.MainWindow, "重新加载会放弃未保存的陶瓷布局，是否继续？"))
                return;
            if (!MayDiscardDraft())
                return;
            IsBusy = true;
            try
            {
                var workspace = await CeramicWorkspaceStore.LoadAsync();
                if (_disposed)
                    return;
                _loaded = false;
                Processes.Clear();
                Rows.Clear();
                foreach (var process in workspace.Processes)
                    Processes.Add(process);
                _manual = workspace.ManualRoll;
                _autoRoll = workspace.AutoRoll;
                foreach (var row in workspace.Rows)
                    Rows.Add(CreateRow(row));
                SelectedRow = Rows.FirstOrDefault();
                Editor = null;
                IsProcessOpen = false;
                _loaded = true;
                IsDirty = false;
                StatusText = "陶瓷工艺与布局仅在本机编辑；设备执行接口尚未接入。";
                RefreshLayout();
                OnPropertyChanged(nameof(AutoRoll));
            }
            catch (Exception ex)
            {
                _loaded = false;
                StatusText = "加载失败，已禁止覆盖原文件：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private CeramicNumericField ManualField(string label, string unit, Func<double?> read, Action<double> write, double maximum = 100000)
            => new(label, unit, read, value => { write(value); MarkDirty(); }, 0.0001, maximum,
                canEdit: () => !AutoRoll && IsReady);

        private void EditNumber(object? parameter)
        {
            if (parameter is not CeramicNumericField field || !field.CanEdit)
                return;
            var row = Rows.FirstOrDefault(item => ReferenceEquals(item.X, field) || ReferenceEquals(item.Y, field)
                || ReferenceEquals(item.Focus, field) || ReferenceEquals(item.Width, field) || ReferenceEquals(item.Height, field));
            if (row != null)
                SelectedRow = row;
            var value = NumericInputDialog.ShowDialog(Application.Current.MainWindow, field.Label, field.Unit,
                field.Value ?? 0, field.Value ?? 0, field.Minimum, field.Maximum);
            if (!value.HasValue)
                return;
            try { field.SetValue(value.Value); }
            catch (Exception ex) { OnError(ex); }
        }

        private CeramicProcess? FindProcess(Guid? id) => Processes.FirstOrDefault(process => process.Id == id);
        private CeramicEngraveRow CreateRow(CeramicRowData data) => new(data, () => EffectiveCircumference, FindProcess, MarkDirty);
        private void AddRow()
        {
            var row = CreateRow(new CeramicRowData { ProcessId = SelectedRow?.ProcessId });
            Rows.Add(row);
            SelectedRow = row;
            MarkDirty();
        }
        private void DeleteRow()
        {
            if (SelectedRow == null || !ConfirmDialog.Ask(Application.Current.MainWindow, $"删除第 {SelectedRow.Index} 行陶瓷区域？保存前可通过重新加载恢复。"))
                return;
            var index = Rows.IndexOf(SelectedRow);
            Rows.Remove(SelectedRow);
            SelectedRow = Rows.Count == 0 ? null : Rows[Math.Min(index, Rows.Count - 1)];
            MarkDirty();
        }
        private void OpenEditor()
        {
            if (Editor == null)
                Editor = new CeramicProcessEditorViewModel(FindProcess(SelectedRow?.ProcessId) ?? Processes.FirstOrDefault() ?? new CeramicProcess(), Processes.Count == 0);
            IsProcessOpen = true;
        }
        private bool MayDiscardDraft() => Editor?.IsDirty != true
            || ConfirmDialog.Ask(Application.Current.MainWindow, "工艺草稿尚未保存，确认放弃这次工艺编辑？已保存工艺与雕刻布局不会被删除。");
        private void CloseProcess()
        {
            if (!MayDiscardDraft())
                return;
            Editor = null;
            IsProcessOpen = false;
        }
        private void NewProcess()
        {
            if (!MayDiscardDraft())
                return;
            Editor = new CeramicProcessEditorViewModel(new CeramicProcess(), true);
            IsProcessOpen = true;
        }
        private void PickProcess()
        {
            if (!MayDiscardDraft())
                return;
            var selected = CeramicProcessPickerDialog.Pick(Application.Current.MainWindow, Processes, Editor?.Snapshot().Id);
            if (selected != null)
                Editor = new CeramicProcessEditorViewModel(selected);
        }

        private CeramicWorkspace CaptureWorkspace(IEnumerable<CeramicProcess>? processes = null) => new()
        {
            AutoRoll = AutoRoll,
            ManualRoll = new CeramicManualRoll
            {
                LengthMm = _manual.LengthMm, CircumferenceMm = _manual.CircumferenceMm,
                LineSpeedMps = _manual.LineSpeedMps, RotateSpeedRpm = _manual.RotateSpeedRpm
            },
            Processes = (processes ?? Processes).Select(process => process.Clone()).ToList(),
            Rows = Rows.Select(row => row.Snapshot()).ToList()
        };

        private async Task SaveWorkspaceAsync()
        {
            IsBusy = true;
            try
            {
                await CeramicWorkspaceStore.SaveAsync(CaptureWorkspace());
                IsDirty = false;
                StatusText = "陶瓷布局已保存到本机；未下发设备。";
            }
            finally { IsBusy = false; }
        }
        private async Task SaveProcessAsync(bool apply)
        {
            var editor = Editor;
            if (editor == null)
                return;
            var candidate = editor.Snapshot();
            candidate.Validate();
            IsBusy = true;
            try
            {
                var library = Processes.Where(process => process.Id != candidate.Id).Select(process => process.Clone()).ToList();
                library.Add(candidate);
                if (library.Count > 500)
                    throw new InvalidOperationException("工艺库最多保存 500 项。");
                var workspace = CaptureWorkspace(library);
                var selectedIndex = SelectedRow == null ? -1 : Rows.IndexOf(SelectedRow);
                if (apply && selectedIndex >= 0)
                    workspace.Rows[selectedIndex].ProcessId = candidate.Id;
                await CeramicWorkspaceStore.SaveAsync(workspace);
                // 先成功落盘，再替换内存库，失败不会让界面谎称已保存。
                Processes.Clear();
                foreach (var process in library)
                    Processes.Add(process);
                if (apply && SelectedRow != null)
                    SelectedRow.ProcessId = candidate.Id;
                editor.MarkSaved();
                if (apply)
                {
                    Editor = null;
                    IsProcessOpen = false;
                }
                IsDirty = false;
                RefreshLayout();
                StatusText = apply ? "工艺已保存并应用到选中行；未下发设备。" : "工艺已保存到本机工艺库；未下发设备。";
            }
            finally { IsBusy = false; }
        }

        private void ValidateForStart()
        {
            if (Rows.Count == 0)
            {
                OnError(new InvalidOperationException("请先增加陶瓷雕刻行。"));
                return;
            }
            foreach (var row in Rows)
            {
                var error = row.Validate(EffectiveLength, EffectiveCircumference);
                if (error != null)
                {
                    SelectedRow = row;
                    OnError(new InvalidOperationException($"第 {row.Index} 行：{error}"));
                    return;
                }
            }
            if (EffectiveSpeed == null || EffectiveRpm == null)
            {
                OnError(new InvalidOperationException("线速度或角速度未知，请检查版辊数据来源。"));
                return;
            }
            StatusText = "区域参数校验通过。陶瓷图案/四通道执行接口尚未定义，本次未启动雕刻、未下发 PLC。";
            ShowToast("校验通过；陶瓷设备执行尚未接入，未启动雕刻");
        }
        private void MarkDirty()
        {
            if (_loaded)
                IsDirty = true;
            RefreshLayout();
        }
        private void OnRollChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_disposed && (e.PropertyName is nameof(RollField.Value) or nameof(RollViewModel.HasLiveData)))
                RefreshLayout();
        }
        private void RefreshLayout()
        {
            for (var index = 0; index < Rows.Count; index++)
            {
                Rows[index].Index = index + 1;
                Rows[index].Refresh(EffectiveLength, EffectiveCircumference);
            }
            foreach (var field in new[] { RollLength, RollCircumference, RollSpeed, RollRpm })
                field.Refresh();
            OnPropertyChanged(string.Empty);
        }
        private void OnError(Exception exception)
        {
            if (_disposed)
                return;
            StatusText = exception.Message;
            ShowToast(exception.Message);
        }

        public override void Dispose()
        {
            _disposed = true;
            _roll.PropertyChanged -= OnRollChanged;
            foreach (var field in new[] { _roll.Dia, _roll.Len, _roll.Mps, _roll.Rpm })
                field.PropertyChanged -= OnRollChanged;
            base.Dispose();
        }
    }
}
