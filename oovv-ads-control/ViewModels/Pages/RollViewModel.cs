using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using TwinCAT.Ads;
using oovv_ads_control.Ads;
using oovv_ads_control.Config;
using oovv_ads_control.Models;
using oovv_ads_control.Models.AdsData;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 版辊尺寸页：对接《版辊尺寸页_变量映射需求 V1.0》，符号全部在 PlcVariables.AdsData.CylinderEdit* 里登记。
    ///
    /// - 手输值（红气泡，Dia/Len/Rpm/Mps）：点击弹数字键盘，确认后 WriteAsync 到对应 Set*，
    ///   本地先乐观赋值；真正的当前值随 CylinderEditStatus 整包推送持续刷新（本身就是"写入后回读"，
    ///   不需要再单独发一次 ReadAsync）。
    /// - 实测值（绿气泡，RunoutM/MeasCirc/RunoutL/RunoutR/BalL/BalR）：只读，完全由推送刷新。
    /// - 三个检测按钮：可用性直接绑 Enable*Check（走 RelayCommand 的 CanExecute，不在 HMI 里判断
    ///   手输是否填齐——需求文档明确"以 PLC 位为准"，删掉了旧的 IsManualFilled 校验）。
    /// - 检测命令位（Start/Perimeter/RunOutCheck）写 1 后由 PLC 自复位，HMI 不主动清 0（同 Init 页）。
    /// - 页面级总闸：Ready=0 时手输框和三个检测按钮全部禁用（RollView.xaml 的 IsEnabled 绑定 + 各
    ///   Command 的 CanExecute 双重把关），页头另有 HeaderBadgeText/HeaderBadgeIsPositive 锁定标识，
    ///   跟"版辊尺寸"标题同一行显示（见 MainWindow.xaml 和 PageViewModelBase.HasHeaderBadge）。
    /// </summary>
    public sealed class RollViewModel : PageViewModelBase
    {
        private readonly AdsConnectionManager _connectionManager;
        private readonly PlcVariableService _variableService;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Dictionary<RollField, PlcVariable<float>> _manualFieldVariables = new();
        private IDisposable? _statusSubscription;

        private bool _ready;
        private bool _hasLiveData;

        /// <summary>本次连接已收到完整版辊通知；本地缓存不能触发此标志。</summary>
        public bool HasLiveData
        {
            get => _hasLiveData;
            private set => SetField(ref _hasLiveData, value);
        }
        private bool _enableStartCheck;
        private bool _enablePerimeterCheck;
        private bool _enableRunOutCheck;

        public RollViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            _connectionManager = connectionManager;
            _variableService = variableService;

            RunoutM = new RollField("跳动·中", "µm", isManual: false);
            Dia = new RollField("周长", "mm", isManual: true, minimum: 0, maximum: 2000);
            MeasCirc = new RollField("检测周长", "mm", isManual: false);
            RunoutL = new RollField("跳动·左", "µm", isManual: false);
            RunoutR = new RollField("跳动·右", "µm", isManual: false);
            BalL = new RollField("动平衡·左", "%", isManual: false);
            BalR = new RollField("动平衡·右", "%", isManual: false);
            Len = new RollField("版长", "mm", isManual: true, minimum: 0, maximum: 5000);
            Rpm = new RollField("角速度", "r/min", isManual: true, minimum: 0, maximum: 2000);
            Mps = new RollField("线速度", "m/s", isManual: true, minimum: 0, maximum: 50);

            _manualFieldVariables[Dia] = PlcVariables.AdsData.CylinderEdit.SetPerimeter;
            _manualFieldVariables[Len] = PlcVariables.AdsData.CylinderEdit.SetLength;
            _manualFieldVariables[Rpm] = PlcVariables.AdsData.CylinderEdit.SetRotateSpeed;
            _manualFieldVariables[Mps] = PlcVariables.AdsData.CylinderEdit.SetLineSpeed;

            // 还没连上 PLC 之前，先拿本地记的"上次的值"垫一下手输气泡，避免空白；
            // 一旦连上，会被下面 CylinderEditStatus 的真实推送覆盖掉，不会一直停留在本地缓存上。
            var lastKnownRoll = AppStateService.Current.Roll;
            Dia.Value = lastKnownRoll.SetPerimeter;
            Len.Value = lastKnownRoll.SetLength;
            Rpm.Value = lastKnownRoll.SetRotateSpeed;
            Mps.Value = lastKnownRoll.SetLineSpeed;

            _connectionManager.Disconnected += OnDisconnected;

            _statusSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.CylinderEditStatus.Path,
                Marshal.SizeOf<CylinderEditStatusStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 100, 0),
                OnStatusChanged);

            EditFieldCommand = new RelayCommand(field => _ = EditFieldAsync((RollField)field!), _ => Ready);
            DetectAllCommand = new RelayCommand(_ => _ = DetectAsync(PlcVariables.AdsData.CylinderEdit.StartCheck, "开始检测"), _ => Ready && EnableStartCheck);
            DetectCircCommand = new RelayCommand(_ => _ = DetectAsync(PlcVariables.AdsData.CylinderEdit.PerimeterCheck, "周长检测"), _ => Ready && EnablePerimeterCheck);
            DetectRunoutCommand = new RelayCommand(_ => _ = DetectAsync(PlcVariables.AdsData.CylinderEdit.RunOutCheck, "跳动检测"), _ => Ready && EnableRunOutCheck);
        }

        public override string Title => "版辊尺寸";

        /// <summary>可执行版辊尺寸编辑：0 时本页所有命令按钮置灰（见 RollView.xaml 的 IsEnabled 绑定）。</summary>
        public bool Ready
        {
            get => _ready;
            private set => SetField(ref _ready, value);
        }

        /// <summary>页头徽标：跟"版辊尺寸"标题同一行显示锁定/可编辑状态，只反映 Ready。</summary>
        public override bool HasHeaderBadge => true;

        public override string HeaderBadgeText => Ready ? "🔓 可编辑" : "🔒 已锁定";

        public override bool HeaderBadgeIsPositive => Ready;

        public RollField RunoutM { get; }
        public RollField Dia { get; }
        public RollField MeasCirc { get; }
        public RollField RunoutL { get; }
        public RollField RunoutR { get; }
        public RollField BalL { get; }
        public RollField BalR { get; }
        public RollField Len { get; }
        public RollField Rpm { get; }
        public RollField Mps { get; }

        public bool EnableStartCheck
        {
            get => _enableStartCheck;
            private set => SetField(ref _enableStartCheck, value);
        }

        public bool EnablePerimeterCheck
        {
            get => _enablePerimeterCheck;
            private set => SetField(ref _enablePerimeterCheck, value);
        }

        public bool EnableRunOutCheck
        {
            get => _enableRunOutCheck;
            private set => SetField(ref _enableRunOutCheck, value);
        }

        /// <summary>CommandParameter 传对应的 RollField 实例。</summary>
        public ICommand EditFieldCommand { get; }

        public ICommand DetectAllCommand { get; }
        public ICommand DetectCircCommand { get; }
        public ICommand DetectRunoutCommand { get; }

        private async Task EditFieldAsync(RollField field)
        {
            if (!field.IsManual || !_manualFieldVariables.TryGetValue(field, out var variable))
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

            try
            {
                await _variableService.WriteAsync(variable, (float)newValue.Value);
                field.Value = newValue.Value; // 乐观更新，真正确认以后续 CylinderEditStatus 推送为准
            }
            catch (Exception ex)
            {
                ShowToast($"{field.Label} 写入失败：{ex.Message}");
            }
        }

        private async Task DetectAsync(PlcVariable<bool> command, string label)
        {
            try
            {
                await _variableService.WriteAsync(command, true);
                ShowToast($"{label}已下发");
            }
            catch (Exception ex)
            {
                ShowToast($"{label}下发失败：{ex.Message}");
            }
        }

        private void OnStatusChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<CylinderEditStatusStruct>(data.Span);

            _dispatcher.Invoke(() =>
            {
                Ready = value.Ready;

                Dia.Value = value.SetPerimeter;
                Len.Value = value.SetLength;
                Rpm.Value = value.SetRotateSpeed;
                Mps.Value = value.SetLineSpeed;
                HasLiveData = true;

                // 手输值持续同步到本地运行时状态，供下次启动时垫场；AppStateService.Update 内部会
                // 比较是不是真的变了，PLC 推送里其它字段（实测值等）的变化不会触发这里多余的落盘。
                AppStateService.Update(s => s with
                {
                    Roll = s.Roll with
                    {
                        SetPerimeter = value.SetPerimeter,
                        SetLength = value.SetLength,
                        SetLineSpeed = value.SetLineSpeed,
                        SetRotateSpeed = value.SetRotateSpeed,
                    }
                });

                MeasCirc.Value = value.ActualPerimeter;
                BalL.Value = value.ActualLeftDynamicBalance;
                BalR.Value = value.ActualRightDynamicBalance;
                RunoutL.Value = value.ActualLeftRunOut;
                RunoutR.Value = value.ActualRightRunOut;
                RunoutM.Value = value.ActualMiddleRunOut;

                EnableStartCheck = value.EnableStartCheck;
                EnablePerimeterCheck = value.EnablePerimeterCheck;
                EnableRunOutCheck = value.EnableRunOutCheck;

                OnPropertyChanged(nameof(HeaderBadgeText));
                OnPropertyChanged(nameof(HeaderBadgeIsPositive));
                CommandManager.InvalidateRequerySuggested();
            });
        }

        /// <summary>断线时不能停留在可能过期的旧值上，全部字段回到"未知"（RollField.Value=null 显示"—"）。</summary>
        private void OnDisconnected(object? sender, EventArgs e)
        {
            _dispatcher.Invoke(() =>
            {
                Ready = false;
                HasLiveData = false;

                Dia.Value = null;
                Len.Value = null;
                Rpm.Value = null;
                Mps.Value = null;
                MeasCirc.Value = null;
                BalL.Value = null;
                BalR.Value = null;
                RunoutL.Value = null;
                RunoutR.Value = null;
                RunoutM.Value = null;

                EnableStartCheck = false;
                EnablePerimeterCheck = false;
                EnableRunOutCheck = false;

                OnPropertyChanged(nameof(HeaderBadgeText));
                OnPropertyChanged(nameof(HeaderBadgeIsPositive));
                CommandManager.InvalidateRequerySuggested();
            });
        }

        public override void Dispose()
        {
            _statusSubscription?.Dispose();
            _statusSubscription = null;
            _connectionManager.Disconnected -= OnDisconnected;
            base.Dispose();
        }
    }
}
