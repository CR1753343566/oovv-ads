using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Serilog;
using TwinCAT.Ads;
using oovv_ads_control.Ads;
using oovv_ads_control.Config;
using oovv_ads_control.Models;
using oovv_ads_control.Models.AdsData;
using oovv_ads_control.Services;
using oovv_ads_control.Services.LaserProcessing;
using oovv_ads_control.Models.Engraving;
using oovv_ads_control.ViewModels.Dialogs;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻页：对应 Assets/本机HMI原型_1024x768.html 里的 pEngrave()，文件表格的列定义/编辑联动/
    /// 增删规则/单双光切换/提交前校验全部按 Assets/雕刻文件表.md（唯一事实来源，规则编号 R1-R7）实现。
    ///
    /// 核心概念（对应文档第2节）：表格里每一行叫"层"，Pause=true 是插在层之间的暂停行、不算数据层；
    /// 数据层要么是独立的"单光层"(TwoLaser=false)，要么跟紧邻的下一层组成"双光组"(两层都 TwoLaser=true)。
    /// 双光组恒为成对增删（R7），所以运行时不会出现落单的双光层，下面的分组/联动逻辑都依赖这个不变量。
    ///
    /// 分组状态（EngraveFileRow.IsGroupSecond、被锁定的 Laser）不是用户直接改的，是 RecomputeGroupFlags
    /// 每次结构变化后重新算出来再写回去的；组内第1层的 蛙跳/分辨率X/Y/转速 一改，立刻同步给第2层
    /// （R1.2），螺旋一改，立刻同步给全表所有行（R3）——这些联动通过订阅每一行的 PropertyChanged 实现，
    /// 用 _isSyncingRows 防止同步赋值本身再触发一轮联动。
    ///
    /// TODO：文件表格目前仍是纯本地演示状态，没有真正下发 ADS 读写；雕刻文件参数、激光配置对应的
    /// PLC 符号确认后，按 DashboardViewModel 的写法接上 PlcVariableService/PlcNotificationService。
    /// "线速度/角速度/版辊长度/周长"是原型占位数字，本该来自版辊尺寸页，见类型历史注释。
    ///
    /// 表格保存是显式动作，不是自动落盘（跟 Roll/Init 页那些"写入 PLC 就顺手存本地缓存"不一样）：
    /// 内存里的 Files 是"临时修改"，点"保存"按钮才会写成 state 目录下 engrave-files.json 这份
    /// "最终保存"版本（EngraveFileTableService）。IsDirty 跟踪两者是否一致，跟记事本标题栏的
    /// 未保存提示是同一个思路——任何行的编辑/增删都会置脏，只有保存成功才清掉；没保存干净就不允许
    /// 点"开始雕刻"（StartEngravingAsync 先查 IsDirty，再校验当前单元）。
    /// </summary>
    public sealed class EngraveViewModel : PageViewModelBase
    {
        private static readonly ILogger Logger = Log.ForContext<EngraveViewModel>();

        private readonly AdsConnectionManager _connectionManager;
        private readonly EngravingWorkflowService _laserWorkflow;
        private readonly EngravingModeService _modeService;
        private bool _disposed;
        private string _parseStatusText = "未开始解析；未下发 PLC";
        private string _parseDetailsText = "双光共用同一文件，仅两路激光参数不同。";
        private string _laserJobId = string.Empty;

        // 三个整包订阅各自的"最新一份"缓冲 + 统一的限流刷新（跟 InitViewModel 同一套做法）：
        // ADS 回调线程只往缓冲里放，UI 线程按固定节奏取——激光功率/频率/脉宽是真实遥测，
        // 会持续小幅抖动，不能每条通知都直接刷界面。
        private readonly object _statusGate = new();
        private readonly DispatcherTimer _statusRefreshTimer;
        private CarveItemStatusStruct? _pendingStatus;
        private CarveItemFileParameterStruct? _pendingFileParameter;
        private CarveItemCommandStatusStruct? _pendingCommandStatus;

        // "仅监听"的那部分：目前不绑界面，只保留最新值 + 变化时记日志，等后续要绑再从这里取。
        private CarveItemStatusStruct? _lastLoggedStatus;
        private CarveItemFileParameterStruct? _lastLoggedFileParameter;
        private CarveItemCommandStatusStruct? _lastLoggedCommandStatus;

        private IDisposable? _statusSubscription;
        private IDisposable? _fileParameterSubscription;
        private IDisposable? _commandStatusSubscription;

        private EngraveFileRow? _selectedRow;
        private bool _isRunning;
        private bool _isDrawerOpen;
        private bool _isSyncingRows;
        private bool _isDirty;

        public EngraveViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService,
            PlcVariableService variableService, EngravingWorkflowService laserWorkflow,
            EngravingModeService modeService, CeramicEngraveViewModel ceramic)
        {
            _connectionManager = connectionManager;
            _laserWorkflow = laserWorkflow;
            _modeService = modeService;
            Ceramic = ceramic;
            _modeService.Changed += OnModeChanged;
            _laserWorkflow.StatusChanged += OnLaserStatusChanged;

            // 激光1/2 的功率/频率/脉宽是 GVL.ADSData.CarveItem 里的只读遥测（ActualPowerLaser1 等），
            // 由下面的整包订阅刷新，界面上只展示不可编辑。IsActive 只管图标发光颜色，变量表里暂时
            // 没有对应信号，沿用原型的固定值（激光1 恒亮）。
            Laser1 = new LaserConfig("激光 1", active: true);
            Laser2 = new LaserConfig("激光 2", active: false);

            _connectionManager.Disconnected += OnDisconnected;

            _statusSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.CarveItemStatus.Path,
                Marshal.SizeOf<CarveItemStatusStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 500, 0),
                OnStatusChanged);

            _fileParameterSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.CarveItemFileParameterStatus.Path,
                Marshal.SizeOf<CarveItemFileParameterStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 500, 0),
                OnFileParameterChanged);

            _commandStatusSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.CarveItemCommandStatus.Path,
                Marshal.SizeOf<CarveItemCommandStatusStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 500, 0),
                OnCommandStatusChanged);

            _statusRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(200),
            };
            _statusRefreshTimer.Tick += (_, _) => FlushPendingStatus();
            _statusRefreshTimer.Start();

            Files.CollectionChanged += OnFilesCollectionChanged;

            // 从"最终保存"版本回显（Assets/雕刻文件表.md 之外的持久化需求）：没保存过就是空表，
            // 不再用硬编码的演示行——避免交付环境里被误当成真实任务。用 _isSyncingRows 包住整个加载
            // 过程，跳过 R7 自动配对等联动逻辑（存盘的数据本身应该已经是自洽的）和"标记未保存"。
            _isSyncingRows = true;
            try
            {
                foreach (var data in EngraveFileTableService.Load())
                    Files.Add(ToRow(data));
            }
            finally
            {
                _isSyncingRows = false;
            }

            RecomputeGroupFlags();
            Renumber();
            IsDirty = false; // 加载完/空表起步都跟"最终保存"版本一致，不算未保存

            ToggleDrawerCommand = new RelayCommand(_ => IsDrawerOpen = !IsDrawerOpen);

            AddRowCommand = new RelayCommand(_ => AddRow(pause: false), _ => IsEditingEnabled);
            AddPauseRowCommand = new RelayCommand(_ => AddRow(pause: true), _ => IsEditingEnabled);
            DeleteRowCommand = new RelayCommand(_ => DeleteRow(), _ => IsEditingEnabled && SelectedRow != null);
            CancelCommand = new AsyncRelayCommand(CancelParsingAsync, HandleLaserError,
                () => IsRunning && !string.IsNullOrEmpty(LaserJobId));

            EditFileNameCommand = new RelayCommand(row => EditFileName((EngraveFileRow)row!));
            EditXCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "起雕 X", "mm", r => r.X, (r, v) => r.X = v));
            EditYCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "起雕 Y", "mm", r => r.Y, (r, v) => r.Y = v));
            EditFocusStepCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "焦距步进", "mm", r => r.FocusStep, (r, v) => r.FocusStep = v));
            EditDxCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "分辨率 X", "dpi", r => r.Dx, (r, v) => r.Dx = v));
            EditDyCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "分辨率 Y", "dpi", r => r.Dy, (r, v) => r.Dy = v));
            EditRpmCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "转速", "r/min", r => r.Rpm, (r, v) => r.Rpm = v));

            EditPriorityLaserParamsCommand = new RelayCommand(row => EditPriorityLaserParams((EngraveFileRow)row!));

            SaveFileTableCommand = new RelayCommand(_ => SaveFileTable(), _ => IsEditingEnabled);
            ToggleEngraveCommand = new AsyncRelayCommand(StartEngravingAsync, HandleLaserError,
                () => IsDirectMode && !_modeService.IsModeSwitching && !IsRunning && SelectedRow != null);
            ResumeParsingCommand = new AsyncRelayCommand(_laserWorkflow.ResumeAsync, HandleLaserError,
                () => IsDirectMode && !_modeService.IsModeSwitching && !IsRunning);
            SelectedRow = Files.FirstOrDefault();
            ApplyLaserStatus(_laserWorkflow.Current);
        }

        public override string Title => "雕刻";

        /// <summary>陶瓷分支独立维护工艺和布局，不共享直雕文件表。</summary>
        public CeramicEngraveViewModel Ceramic { get; }
        public bool IsDirectMode => _modeService.Mode == CylinderModuleType.Direct;
        public bool IsCeramicMode => _modeService.Mode == CylinderModuleType.Ceramic;
        public bool IsUnsupportedMode => !IsDirectMode && !IsCeramicMode;
        public bool HasBackgroundParsing => IsRunning && !IsDirectMode;
        public string ModeLabel => IsDirectMode ? "直雕" : IsCeramicMode ? "陶瓷" : "未支持的设备模式";
        public string ModeConfirmationText => _modeService.ConfirmationText;

        private void OnModeChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(IsDirectMode));
            OnPropertyChanged(nameof(IsCeramicMode));
            OnPropertyChanged(nameof(IsUnsupportedMode));
            OnPropertyChanged(nameof(HasBackgroundParsing));
            OnPropertyChanged(nameof(ModeLabel));
            OnPropertyChanged(nameof(ModeConfirmationText));
            OnPropertyChanged(nameof(IsEditingEnabled));
            CommandManager.InvalidateRequerySuggested();
        }

        public LaserConfig Laser1 { get; }
        public LaserConfig Laser2 { get; }

        /// <summary>"优先激光"下拉框的选项来源，ComboBox 用 SelectedValuePath="Value" 绑定 EngraveFileRow.Laser。</summary>
        public IReadOnlyList<LaserPriorityOption> LaserPriorityOptions { get; } = new[]
        {
            new LaserPriorityOption(LaserPriorityType.Laser1, "1#激光"),
            new LaserPriorityOption(LaserPriorityType.Laser2, "2#激光"),
        };

        // TODO：占位数字，等版辊尺寸页对应的 PLC 符号确认后改成真实遥测（见类注释）
        public string LineSpeedText => "8.0 m/s";
        public string AngularSpeedText => "611.7 r/min";
        public string RollLengthText => "3000 mm";
        public string CircumferenceText => "784.7 mm";

        public ObservableCollection<EngraveFileRow> Files { get; } = new();

        public EngraveFileRow? SelectedRow
        {
            get => _selectedRow;
            set
            {
                if (SetField(ref _selectedRow, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>仅表示解析通信跟踪中，不代表 PLC 正在雕刻。</summary>
        public bool IsRunning
        {
            get => _isRunning;
            private set
            {
                if (SetField(ref _isRunning, value))
                {
                    OnPropertyChanged(nameof(ToggleEngraveText));
                    OnPropertyChanged(nameof(HasBackgroundParsing));
                    OnPropertyChanged(nameof(IsEditingEnabled));
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public bool IsEditingEnabled => IsDirectMode && !IsRunning && !_modeService.IsModeSwitching;
        public string ToggleEngraveText => IsRunning ? "解析进行中" : "▶ 开始雕刻";
        public string ParseStatusText => _parseStatusText;
        public string ParseDetailsText => _parseDetailsText;
        public string LaserJobId => _laserJobId;
        public ICommand ResumeParsingCommand { get; }

        /// <summary>底部抽屉（完整文件表）是否展开，对应原型 state.eng.drawer。</summary>
        public bool IsDrawerOpen
        {
            get => _isDrawerOpen;
            private set => SetField(ref _isDrawerOpen, value);
        }

        /// <summary>
        /// 表格是否有未保存的改动（内存里的"临时修改"跟磁盘上"最终保存"版本不一致）。
        /// 任何行的字段变化、增删行都会置为 true；只有保存成功或刚加载/起步时才是 false。
        /// </summary>
        public bool IsDirty
        {
            get => _isDirty;
            private set
            {
                if (SetField(ref _isDirty, value))
                    OnPropertyChanged(nameof(SaveButtonText));
            }
        }

        /// <summary>"保存"按钮文案，未保存时带个 * 提示，跟记事本标题栏是同一个思路。</summary>
        public string SaveButtonText => IsDirty ? "💾 保存 *" : "💾 保存";

        public ICommand ToggleDrawerCommand { get; }

        public ICommand AddRowCommand { get; }
        public ICommand AddPauseRowCommand { get; }
        public ICommand DeleteRowCommand { get; }

        /// <summary>独立取消解析命令，不等同于 PLC 停机。</summary>
        public ICommand CancelCommand { get; }

        public ICommand EditFileNameCommand { get; }
        public ICommand EditXCommand { get; }
        public ICommand EditYCommand { get; }
        public ICommand EditFocusStepCommand { get; }
        public ICommand EditDxCommand { get; }
        public ICommand EditDyCommand { get; }
        public ICommand EditRpmCommand { get; }

        /// <summary>"激光参数"列的 ⚙ 按钮：弹 LaserParamsDialog 编辑这一行自己的 PowerW/FreqKHz/PulseNs。</summary>
        public ICommand EditPriorityLaserParamsCommand { get; }

        /// <summary>把当前表格写成"最终保存"版本（state 目录下的 engrave-files.json）。</summary>
        public ICommand SaveFileTableCommand { get; }

        public ICommand ToggleEngraveCommand { get; }

        // ==================== 增删行（Assets/雕刻文件表.md 第4节） ====================

        /// <summary>
        /// 新增数据行/暂停行，插入位置规则相同（文档 4.1/4.2）：插到选中行之后；选中行是双光组第1层
        /// 就跳过其配对第2层、插到整组之后；未选中任何行就追加到表尾。这个位置天然落在"单元边界"上，
        /// 所以暂停行的 R6 限制不需要额外校验。
        /// </summary>
        private void AddRow(bool pause)
        {
            var insertIndex = ResolveInsertIndex();

            EngraveFileRow newRow;
            if (pause)
            {
                newRow = new EngraveFileRow { Pause = true };
            }
            else
            {
                newRow = new EngraveFileRow();
                var template = FindNearestPrecedingDataLayer(insertIndex);
                if (template != null)
                    CopyEditableFields(template, newRow);
            }

            Files.Insert(insertIndex, newRow);
            RecomputeGroupFlags();
            Renumber();

            if (!pause)
                SelectedRow = newRow; // 插入后选中焦点落到新行（文档 4.1 末句）
        }

        private int ResolveInsertIndex()
        {
            if (SelectedRow == null)
                return Files.Count;

            var index = Files.IndexOf(SelectedRow);
            if (index < 0)
                return Files.Count;

            // 选中双光组第1层 -> 插到整组之后（跳过配对的第2层）；选中第2层时 index 已经是组的最后一格，
            // +1 天然也是"组之后"，不用特殊处理。
            if (SelectedRow.TwoLaser && !SelectedRow.IsGroupSecond)
                return index + 2;

            return index + 1;
        }

        /// <summary>文档 R4"带出上值"：从插入点往前找最近一个数据层（跳过暂停行）作为模板。</summary>
        private EngraveFileRow? FindNearestPrecedingDataLayer(int insertIndex)
        {
            for (var i = insertIndex - 1; i >= 0; i--)
            {
                if (!Files[i].Pause)
                    return Files[i];
            }

            return null;
        }

        /// <summary>
        /// 复制"全部参数"（文档 R4/R7.1 用词），Index/Pause/TwoLaser/IsGroupSecond 不复制——
        /// 这几个由调用方按具体场景（普通新增行 vs 双光配对行）决定。
        /// </summary>
        private static void CopyEditableFields(EngraveFileRow source, EngraveFileRow target)
        {
            target.FileName = source.FileName;
            target.X = source.X;
            target.Y = source.Y;
            target.FocusStep = source.FocusStep;
            target.Seamless = source.Seamless;
            target.Interleave = source.Interleave;
            target.Dx = source.Dx;
            target.Dy = source.Dy;
            target.Rpm = source.Rpm;
            target.Laser = source.Laser;
            target.PowerW = source.PowerW;
            target.FreqKHz = source.FreqKHz;
            target.PulseNs = source.PulseNs;
            target.Spiral = source.Spiral;
        }

        /// <summary>
        /// 删除（文档 4.3）：单光层/暂停行直接删；双光组成员禁止直接删，提示改用"双光"列切回单光
        /// （会触发 R7.2 自动删掉配对的第2层）。删除后自动重排序号。
        /// </summary>
        private void DeleteRow()
        {
            if (SelectedRow == null)
            {
                ShowToast("请先选一行");
                return;
            }

            if (SelectedRow.TwoLaser)
            {
                ShowToast("双光组内的行不能直接删除，请用『双光』列切回单光");
                return;
            }

            Files.Remove(SelectedRow);
            SelectedRow = null;
            RecomputeGroupFlags();
            Renumber();
        }

        /// <summary>序号只给数据层编号，暂停行不计数（文档第1节"仅数据层计数"）。</summary>
        private void Renumber()
        {
            var n = 1;
            foreach (var row in Files)
            {
                if (row.Pause)
                    continue;
                row.Index = n++;
            }
        }

        /// <summary>
        /// 重新计算每一行的分组状态：IsGroupSecond + 组内锁定的 Laser（R1.3：第1层→#1，第2层→#2）。
        /// 结构变化（增删行、双光切换）之后都要重新跑一遍，判断只看"这一行和它的前一行是否都 TwoLaser"，
        /// 依赖"双光恒成对"这个不变量（由 HandleSingleToDouble/HandleDoubleToSingle 维护）。
        /// </summary>
        private void RecomputeGroupFlags()
        {
            for (var i = 0; i < Files.Count; i++)
            {
                var row = Files[i];
                row.IsGroupSecond = row.TwoLaser && i > 0 && Files[i - 1].TwoLaser;

                if (row.TwoLaser)
                    row.Laser = row.IsGroupSecond ? LaserPriorityType.Laser2 : LaserPriorityType.Laser1;
            }
        }

        // ==================== 编辑时实时联动（Assets/雕刻文件表.md 第5节） ====================

        private void OnFilesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.OldItems != null)
                foreach (EngraveFileRow row in e.OldItems)
                    row.PropertyChanged -= OnRowPropertyChanged;

            if (e.NewItems != null)
                foreach (EngraveFileRow row in e.NewItems)
                    row.PropertyChanged += OnRowPropertyChanged;

            // _isSyncingRows 为真时是启动加载，不算用户改动；增删行本身（不只是字段编辑）也要标脏。
            if (!_isSyncingRows)
                IsDirty = true;
        }

        private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isSyncingRows || sender is not EngraveFileRow row)
                return;

            IsDirty = true;

            switch (e.PropertyName)
            {
                case nameof(EngraveFileRow.Spiral):
                    SyncSpiralAcrossTable(row.Spiral); // R3：改任意一行，全表联动一致
                    break;
                case nameof(EngraveFileRow.TwoLaser):
                    OnTwoLaserToggled(row); // R7：单光<->双光切换，自动增删配对层
                    break;
                case nameof(EngraveFileRow.Interleave):
                case nameof(EngraveFileRow.Dx):
                case nameof(EngraveFileRow.Dy):
                case nameof(EngraveFileRow.Rpm):
                    SyncGroupFieldIfFirstLayer(row, e.PropertyName); // R1.2：组内第1层改，同步给第2层
                    break;
            }
        }

        private void SyncSpiralAcrossTable(bool value)
        {
            _isSyncingRows = true;
            try
            {
                foreach (var row in Files)
                    row.Spiral = value;
            }
            finally
            {
                _isSyncingRows = false;
            }
        }

        /// <summary>找到 row 所在双光组的另一半，同时报告 row 是不是组内第1层。找不到搭档就返回 false。</summary>
        private bool TryGetGroupPartner(EngraveFileRow row, out EngraveFileRow? partner, out bool isFirst)
        {
            partner = null;
            isFirst = false;

            if (!row.TwoLaser)
                return false;

            var index = Files.IndexOf(row);
            if (index < 0)
                return false;

            if (index + 1 < Files.Count && Files[index + 1].TwoLaser)
            {
                partner = Files[index + 1];
                isFirst = true;
                return true;
            }

            if (index - 1 >= 0 && Files[index - 1].TwoLaser)
            {
                partner = Files[index - 1];
                isFirst = false;
                return true;
            }

            return false;
        }

        private void SyncGroupFieldIfFirstLayer(EngraveFileRow row, string propertyName)
        {
            if (!TryGetGroupPartner(row, out var partner, out var isFirst) || !isFirst || partner == null)
                return;

            _isSyncingRows = true;
            try
            {
                switch (propertyName)
                {
                    case nameof(EngraveFileRow.Interleave):
                        partner.Interleave = row.Interleave;
                        break;
                    case nameof(EngraveFileRow.Dx):
                        partner.Dx = row.Dx;
                        break;
                    case nameof(EngraveFileRow.Dy):
                        partner.Dy = row.Dy;
                        break;
                    case nameof(EngraveFileRow.Rpm):
                        partner.Rpm = row.Rpm;
                        break;
                }
            }
            finally
            {
                _isSyncingRows = false;
            }
        }

        private void OnTwoLaserToggled(EngraveFileRow row)
        {
            if (row.TwoLaser)
                HandleSingleToDouble(row);
            else
                HandleDoubleToSingle(row);

            RecomputeGroupFlags();
            Renumber();
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>
        /// R7.1：单光→双光，在其后新增一条配对层成组，带出本层参数（同 R4），满足 R1.2；
        /// 新行直接插在 row 后面——如果 row 后面原本紧跟一个暂停行，插入会把暂停行自然挤到组后，
        /// 正好满足"暂停插在暂停行之前"的要求（文档 R7.1 最后一句），不需要额外判断。
        /// </summary>
        private void HandleSingleToDouble(EngraveFileRow row)
        {
            var index = Files.IndexOf(row);
            if (index < 0)
                return;

            if (index + 1 < Files.Count && Files[index + 1].TwoLaser)
                return; // 已经配对，理论上不会发生

            var partner = new EngraveFileRow();
            CopyEditableFields(row, partner);
            partner.TwoLaser = true;

            Files.Insert(index + 1, partner);
        }

        /// <summary>
        /// R7.2：双光→单光，不管用户点的是组内哪条，都保留组内第1层、删除第2层。
        /// 如果用户点的正好是第2层，这里会把第1层也顺手拨回单光（触发一次递归调用，
        /// 但那时候第2层已经找不到搭档，递归调用直接空转返回，不会死循环/重复删除）。
        /// </summary>
        private void HandleDoubleToSingle(EngraveFileRow row)
        {
            var index = Files.IndexOf(row);
            if (index < 0)
                return;

            EngraveFileRow first;
            EngraveFileRow second;

            if (index + 1 < Files.Count && Files[index + 1].TwoLaser)
            {
                first = row;
                second = Files[index + 1];
            }
            else if (index - 1 >= 0 && Files[index - 1].TwoLaser)
            {
                first = Files[index - 1];
                second = row;
            }
            else
            {
                return; // 找不到搭档，理论上不会发生
            }

            first.TwoLaser = false;
            Files.Remove(second);
        }

        // ==================== 编辑弹窗 ====================

        /// <summary>
        /// 点文件名弹自绘文件选择弹窗（FileSelectDialog，对应 Assets/文件选择弹窗设计稿.html），
        /// 浏览根目录取 AppConfig.EngraveFilesFolder（UNC 路径，config.json 里配置）。
        /// 只存裸文件名（不含路径）——PLC 侧按固定目录自己找文件，见 EngraveFileRow.FileName 的注释。
        /// </summary>
        private void EditFileName(EngraveFileRow row)
        {
            var folder = AppConfigService.Load().EngraveFilesFolder;

            // 目录没配、或配了但当下访问不到（UNC 共享断线/路径错），直接报错拒绝弹出选择器——
            // 不做"退回默认目录"这种兜底，选错目录选出文件也没意义，让操作员先看到问题去修配置/网络。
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

            var selected = FileSelectDialog.ShowDialog(Application.Current.MainWindow, folder, filters, row.FileName);
            if (selected != null)
                row.FileName = selected;
        }

        private void EditNumericField(EngraveFileRow row, string label, string unit, Func<EngraveFileRow, double> getter, Action<EngraveFileRow, double> setter)
        {
            var current = getter(row);
            var newValue = NumericInputDialog.ShowDialog(Application.Current.MainWindow, label, unit, current, current, 0, 100000);
            if (newValue.HasValue)
                setter(row, newValue.Value);
        }

        private void EditPriorityLaserParams(EngraveFileRow row)
        {
            LaserParamsDialog.ShowDialog(Application.Current.MainWindow, row);
        }

        // ==================== 表格保存（"临时修改" vs "最终保存"） ====================

        private static EngraveFileRow ToRow(EngraveFileRowData data) => new()
        {
            Index = data.Index,
            FileName = data.FileName,
            X = data.X,
            Y = data.Y,
            FocusStep = data.FocusStep,
            Seamless = data.Seamless,
            Interleave = data.Interleave,
            Dx = data.Dx,
            Dy = data.Dy,
            Rpm = data.Rpm,
            TwoLaser = data.TwoLaser,
            Laser = data.Laser,
            PowerW = data.PowerW,
            FreqKHz = data.FreqKHz,
            PulseNs = data.PulseNs,
            Spiral = data.Spiral,
            Pause = data.Pause,
        };

        private static EngraveFileRowData ToData(EngraveFileRow row) => new()
        {
            Index = row.Index,
            FileName = row.FileName,
            X = row.X,
            Y = row.Y,
            FocusStep = row.FocusStep,
            Seamless = row.Seamless,
            Interleave = row.Interleave,
            Dx = row.Dx,
            Dy = row.Dy,
            Rpm = row.Rpm,
            TwoLaser = row.TwoLaser,
            Laser = row.Laser,
            PowerW = row.PowerW,
            FreqKHz = row.FreqKHz,
            PulseNs = row.PulseNs,
            Spiral = row.Spiral,
            Pause = row.Pause,
        };

        private void SaveFileTable()
        {
            try
            {
                EngraveFileTableService.Save(BuildSaveData());
                IsDirty = false;
                ShowToast("文件表已保存");
            }
            catch (Exception ex)
            {
                ShowToast($"文件表保存失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 把 Files 转成落盘用的 DTO，顺手给每个双光组编个 GroupId（1、2、3...，纯粹方便人眼看 JSON，
        /// 加载时不读取，见 EngraveFileRowData.GroupId 的注释）：组内第1层遇到时分配一个新编号，
        /// 第2层沿用同一个。
        /// </summary>
        private IEnumerable<EngraveFileRowData> BuildSaveData()
        {
            var groupId = 0;

            foreach (var row in Files)
            {
                var data = ToData(row);

                if (row.TwoLaser)
                {
                    if (!row.IsGroupSecond)
                        groupId++;

                    data.GroupId = groupId;
                }

                yield return data;
            }
        }

        // ==================== 提交前整表校验（Assets/雕刻文件表.md 第6节） ====================

        /// <summary>
        /// 开始解析前复核文件表的既有分组规则；随后再冻结并严格校验当前单元。
        /// 这里只挑了螺旋一致性和双光组本身的两条硬规则复核——文档里 R1.1"缺配对"分支和 R6 暂停位置
        /// 在正常交互下已经被 R7/插入位置逻辑保证不会出现，文档自己也说这两条"保留作兜底"，
        /// 不在这里重复实现一遍不可达的分支。
        /// </summary>
        private IReadOnlyList<string> ValidateForSubmit()
        {
            var errors = new List<string>();
            var layers = Files.Where(f => !f.Pause).ToList();

            if (layers.Count > 0 && layers.Any(l => l.Spiral != layers[0].Spiral))
                errors.Add("螺旋必须全表一致(R3)");

            for (var i = 0; i < layers.Count; i++)
            {
                if (!layers[i].TwoLaser)
                    continue;

                if (i + 1 >= layers.Count || !layers[i + 1].TwoLaser)
                {
                    errors.Add($"第{layers[i].Index}层双光缺少配对层(R1.1)");
                    continue;
                }

                var a = layers[i];
                var b = layers[i + 1];

                if (a.Interleave != b.Interleave || a.Dx != b.Dx || a.Dy != b.Dy || a.Rpm != b.Rpm)
                    errors.Add($"第{a.Index}/{b.Index}层双光组 蛙跳/分辨率/转速 须一致(R1.2)");

                if (a.Laser != LaserPriorityType.Laser1 || b.Laser != LaserPriorityType.Laser2)
                    errors.Add($"第{a.Index}/{b.Index}层双光组优先激光须为组内 1#/2#(R1.3)");

                i++; // 跳过已经校验过的第2层
            }

            return errors;
        }

        private async Task StartEngravingAsync()
        {
            if (!IsDirectMode || _modeService.IsModeSwitching)
                throw new InvalidOperationException("仅在直雕界面且未切换设备模式时允许开始解析。");
            if (IsDirty)
                throw new InvalidOperationException("文件表未保存，请先保存再开始雕刻。");
            var errors = ValidateForSubmit();
            if (errors.Count > 0)
                throw new InvalidOperationException(errors[0]);
            var rows = Files.Select(row => new EngravingLayer(row.FileName, row.X, row.Y, row.FocusStep,
                row.Seamless, row.Interleave, row.Dx, row.Dy, row.Rpm, row.TwoLaser, (int)row.Laser,
                row.PowerW, row.FreqKHz, row.PulseNs, row.Spiral, row.Pause)).ToArray();
            var unit = EngravingUnit.Capture(rows, SelectedRow == null ? -1 : Files.IndexOf(SelectedRow));
            if (!ConfirmDialog.Ask(Application.Current.MainWindow,
                $"文件：{unit.Layers[0].FileName}\n模式：{(unit.Layers.Count == 2 ? "双光（同一文件）" : "单光")}\n\n"
                + "本次只提交文件解析并保存结果，不启动 PLC，不启用激光。\n解析成功不等于设备雕刻完成。"))
                return;
            if (!IsDirectMode || _modeService.IsModeSwitching)
                throw new InvalidOperationException("模式已变化，请重新确认任务。");
            IsDrawerOpen = false;
            _modeService.SetOperationActive(true);
            try
            {
                await _laserWorkflow.StartAsync(unit);
            }
            finally
            {
                _modeService.SetOperationActive(_laserWorkflow.Current.IsMonitoring);
            }
        }

        private async Task CancelParsingAsync()
        {
            if (!ConfirmDialog.Ask(Application.Current.MainWindow,
                "确认请求取消当前解析？\n此操作不是急停，也不代表 PLC 或激光设备已停止。"))
                return;
            await _laserWorkflow.CancelAsync();
            if (!_disposed)
                ShowToast("取消请求已返回，以解析终态为准；不是设备停机确认");
        }

        private void OnLaserStatusChanged(object? sender, LaserWorkflowStatus status)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!_disposed)
                    ApplyLaserStatus(status);
            });
        }

        private void ApplyLaserStatus(LaserWorkflowStatus status)
        {
            IsRunning = status.IsMonitoring;
            _modeService.SetOperationActive(status.IsMonitoring);
            SetField(ref _parseStatusText, status.Message, nameof(ParseStatusText));
            SetField(ref _laserJobId, status.JobId, nameof(LaserJobId));
            var snapshot = status.Snapshot;
            var details = "未收到启动参数。";
            if (snapshot != null)
            {
                var progress = snapshot.HasProgressPercent ? $"{snapshot.ProgressPercent}%" : "未提供";
                var position = snapshot.HasParsedThroughCol ? snapshot.ParsedThroughCol.ToString() : "未提供";
                details = $"最后已保存：进度 {progress} · 解析到列 {position} · 累计蛙跳 {snapshot.Leaps.Count} · v{snapshot.Revision}";
                if (snapshot.InitialResult is { } initial)
                    details += $"\n步进 {initial.AdvanceMm:G6} mm · 总列 {initial.TotalColumns} · 线速度 {initial.LineSpeedMps:G6} m/s"
                        + $" · 图像 {initial.ImageWidthPx}×{initial.ImageHeightPx}";
            }
            SetField(ref _parseDetailsText, details, nameof(ParseDetailsText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void HandleLaserError(Exception exception)
        {
            if (_disposed)
                return;
            SetField(ref _parseStatusText, "操作未完成：" + exception.Message + "（未下发 PLC）", nameof(ParseStatusText));
            ShowToast(exception.Message);
        }

        // ==================== GVL.ADSData.CarveItem 订阅（变量表 V1.1 第 50-76 行，共 27 项） ====================
        //
        // 分三个整包订阅覆盖：
        //   1. CarveItemStatus        —— 开头 11 项（Ready / 4 个 Set / 6 个激光实际值）
        //   2. CarveItemFileParameter —— EngravingFileParameter 里除 FileName(STRING) 外的 10 项
        //   3. CarveItemCommandStatus —— 尾部 5 项（可执行/命令位/雕刻状态）
        // 唯一没覆盖到的是 EngravingFileParameter.FileName（STRING，字节订阅没法直接 marshal 成
        // C# struct），需要时走 PlcVariables 里登记的单个 PlcVariable<string> 读写。
        //
        // 目前只有激光1/2 的功率/频率/脉宽绑到了界面（只读展示）；其余字段按要求"先只监听不绑界面"，
        // 收到后存最新值 + 变化时记一条 Debug 日志，等要绑界面时直接从这里取。

        private void OnStatusChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<CarveItemStatusStruct>(data.Span);
            lock (_statusGate)
            {
                _pendingStatus = value;
            }
        }

        private void OnFileParameterChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<CarveItemFileParameterStruct>(data.Span);
            lock (_statusGate)
            {
                _pendingFileParameter = value;
            }
        }

        private void OnCommandStatusChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<CarveItemCommandStatusStruct>(data.Span);
            lock (_statusGate)
            {
                _pendingCommandStatus = value;
            }
        }

        /// <summary>_statusRefreshTimer 的 Tick：在 UI 线程上取三份缓冲里的最新值，没有新数据就跳过。</summary>
        private void FlushPendingStatus()
        {
            CarveItemStatusStruct? status;
            CarveItemFileParameterStruct? fileParameter;
            CarveItemCommandStatusStruct? commandStatus;

            lock (_statusGate)
            {
                status = _pendingStatus;
                fileParameter = _pendingFileParameter;
                commandStatus = _pendingCommandStatus;
                _pendingStatus = null;
                _pendingFileParameter = null;
                _pendingCommandStatus = null;
            }

            if (status.HasValue)
                ApplyStatus(status.Value);

            if (fileParameter.HasValue)
                LogFileParameterIfChanged(fileParameter.Value);

            if (commandStatus.HasValue)
                LogCommandStatusIfChanged(commandStatus.Value);
        }

        /// <summary>激光1/2 的功率/频率/脉宽绑到界面（只读）；同一包里其余字段只记日志，暂不绑。</summary>
        private void ApplyStatus(CarveItemStatusStruct value)
        {
            Laser1.Power = value.ActualPowerLaser1;
            Laser1.Freq = value.ActualFreqLaser1;
            Laser1.Pulse = value.ActualPulseLaser1;

            Laser2.Power = value.ActualPowerLaser2;
            Laser2.Freq = value.ActualFreqLaser2;
            Laser2.Pulse = value.ActualPulseLaser2;

            // Ready/Set* 暂不绑界面，只在变化时记一条，方便现场确认数据确实在走
            if (_lastLoggedStatus is { } last &&
                last.Ready == value.Ready &&
                last.SetPerimeter.Equals(value.SetPerimeter) &&
                last.SetLength.Equals(value.SetLength) &&
                last.SetLineSpeed.Equals(value.SetLineSpeed) &&
                last.SetRotateSpeed.Equals(value.SetRotateSpeed))
            {
                return;
            }

            _lastLoggedStatus = value;
            Logger.Debug("雕刻页：CarveItem 状态 Ready={Ready} 周长={Perimeter} 版长={Length} 线速度={LineSpeed} 角速度={RotateSpeed}",
                value.Ready, value.SetPerimeter, value.SetLength, value.SetLineSpeed, value.SetRotateSpeed);
        }

        private void LogFileParameterIfChanged(CarveItemFileParameterStruct value)
        {
            if (_lastLoggedFileParameter is { } last && last.Equals(value))
                return;

            _lastLoggedFileParameter = value;
            Logger.Debug("雕刻页：雕刻文件参数 X={X} Y={Y} 焦距步进={FocusStep} 无缝接={Seamless} 蛙跳={Jump} " +
                         "分辨率X={XRes} 分辨率Y={YRes} 转速={Spindle} 双光={Dual} 优先激光={Priority}",
                value.X, value.Y, value.FocusStep, value.SeamlessJoint, value.Jump,
                value.XResolution, value.YResolution, value.SpindleSpeed, value.DualLaser, value.LaserPriority);
        }

        private void LogCommandStatusIfChanged(CarveItemCommandStatusStruct value)
        {
            if (_lastLoggedCommandStatus is { } last && last.Equals(value))
                return;

            _lastLoggedCommandStatus = value;
            Logger.Debug("雕刻页：雕刻命令/状态 可开始={EnableStart} 可取消={EnableCancel} 开始命令={Start} 取消命令={Cancel} 状态字={WorkStatus}",
                value.EnableStartCarve, value.EnableCancelCarve, value.StartCarve, value.CancelCarve, value.WorkStatus);
        }

        /// <summary>断线时激光参数回到"未知"（显示 --），不停留在可能过期的旧值上。</summary>
        private void OnDisconnected(object? sender, EventArgs e)
        {
            lock (_statusGate)
            {
                _pendingStatus = null;
                _pendingFileParameter = null;
                _pendingCommandStatus = null;
            }

            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                    return;
                Laser1.Power = null;
                Laser1.Freq = null;
                Laser1.Pulse = null;
                Laser2.Power = null;
                Laser2.Freq = null;
                Laser2.Pulse = null;
            });
        }

        public override void Dispose()
        {
            _disposed = true;
            _laserWorkflow.StatusChanged -= OnLaserStatusChanged;
            _modeService.Changed -= OnModeChanged;
            Ceramic.Dispose();
            _statusRefreshTimer.Stop();

            _statusSubscription?.Dispose();
            _statusSubscription = null;
            _fileParameterSubscription?.Dispose();
            _fileParameterSubscription = null;
            _commandStatusSubscription?.Dispose();
            _commandStatusSubscription = null;

            _connectionManager.Disconnected -= OnDisconnected;
            base.Dispose();
        }
    }
}
