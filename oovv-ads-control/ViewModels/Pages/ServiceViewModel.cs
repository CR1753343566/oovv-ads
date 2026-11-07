using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using TwinCAT.Ads;
using oovv_ads_control.Ads;
using oovv_ads_control.Models;
using oovv_ads_control.Models.AdsData;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;
using LaserCarriageVars = oovv_ads_control.Models.PlcVariables.AdsData.ServiceMode.MachineParaConfig.LaserCarriage;
using BearingBlockVars = oovv_ads_control.Models.PlcVariables.AdsData.ServiceMode.MachineParaConfig.BearingBlock;
using TemperatureVars = oovv_ads_control.Models.PlcVariables.AdsData.ServiceMode.MachineParaConfig.Temperature;
using AirPressureVars = oovv_ads_control.Models.PlcVariables.AdsData.ServiceMode.MachineParaConfig.AirPressure;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式页：对应 Assets/本机HMI原型_1024x768.html 里的 pService()——"监测"/"机器参数配置"两个
    /// tab。监测页是气压/水流量读数 + 温度信息只读卡片（超限标红）；配置页对应
    /// Assets/服务模式_机器参数配置_原型.html——密码门槛（PasswordDialog，演示密码 1234）+
    /// 左侧分组列表 + 右侧参数列表（只读/编辑两态）+ 读取/写入/保存到文件/从文件恢复/编辑开关。
    ///
    /// 监测页数据对应 PlcVariables.AdsData.ServiceModePft（GVL.ADSData.ServiceMode.PFT，变量表 Sheet1
    /// 第 234~257 行，24 个只读 REAL 字段：进气压力/台面压力/冷却水路1~3流量/19 个温度点），
    /// 整包订阅、OnChange 推送，参照 DashboardViewModel 的写法。
    ///
    /// 配置页 4 个分组里，只有 laser_carriage（19 项）在变量表第 258-276 行有真实符号，已经登记在
    /// PlcVariables.AdsData.ServiceMode.MachineParaConfig.LaserCarriage 里；bearing_block/temperature/
    /// air_pressure 这 3 组变量表里完全没有，符号是按原型英文参数名翻译的"暂定"路径（见
    /// PlcVariables.cs 对应注释），读取/写入这 3 组在真机上会因为符号不存在而失败，这是预期行为，
    /// 等变量表补充后把路径核对改掉就好。"保存到文件/从文件恢复"目前只是占位按钮，功能后续开发。
    /// </summary>
    public sealed class ServiceViewModel : PageViewModelBase
    {
        private const string MachineParaConfigPassword = "1234";

        private readonly AdsConnectionManager _connectionManager;
        private readonly PlcVariableService _variableService;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private IDisposable? _pftSubscription;

        private bool _isMonitorSelected = true;
        private double? _inletPressure;
        private double? _tablePressure;
        private double? _flowCoolWaterCircuit1;
        private double? _flowCoolWaterCircuit2;
        private double? _flowCoolWaterCircuit3;

        private bool _isConfigUnlocked;
        private MachineParamGroup _selectedMachineParamGroup;
        private bool _isEditingMachineParams;

        public ServiceViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            _connectionManager = connectionManager;
            _variableService = variableService;
            _connectionManager.Disconnected += OnDisconnected;

            _pftSubscription = notificationService.Subscribe(
                PlcVariables.AdsData.ServiceModePft.Path,
                Marshal.SizeOf<ServiceModePftStruct>(),
                new NotificationSettings(AdsTransMode.OnChange, 200, 0),
                OnPftChanged);

            MachineParamGroups = BuildMachineParamGroups();
            _selectedMachineParamGroup = MachineParamGroups[0];
            _selectedMachineParamGroup.IsSelected = true;

            SelectTabCommand = new RelayCommand(tab => SelectTab((string)tab!));
            EnterConfigCommand = new RelayCommand(_ => EnterConfig());
            SelectMachineParamGroupCommand = new RelayCommand(g => SelectMachineParamGroup((MachineParamGroup)g!));
            EditMachineParamCommand = new RelayCommand(p => EditMachineParam((MachineParam)p!), _ => IsEditingMachineParams);
            ToggleMachineParamEditCommand = new RelayCommand(_ => ToggleMachineParamEdit());
            ReadMachineParamGroupCommand = new RelayCommand(_ => _ = ReadMachineParamGroupAsync());
            WriteMachineParamGroupCommand = new RelayCommand(_ => _ = WriteMachineParamGroupAsync(), _ => IsEditingMachineParams);
            SaveMachineParamsToFileCommand = new RelayCommand(_ => ShowToast("保存到文件：功能开发中"));
            RestoreMachineParamsFromFileCommand = new RelayCommand(_ => ShowToast("从文件恢复：功能开发中"));
        }

        public override string Title => "服务模式";

        public bool IsMonitorSelected
        {
            get => _isMonitorSelected;
            private set => SetField(ref _isMonitorSelected, value);
        }

        public bool IsConfigSelected => !IsMonitorSelected;

        // ==================== 气压 / 冷却水流量（GVL.ADSData.ServiceMode.PFT 前 5 个字段） ====================

        public double? InletPressure
        {
            get => _inletPressure;
            private set
            {
                if (SetField(ref _inletPressure, value))
                    OnPropertyChanged(nameof(InletPressureText));
            }
        }

        public double? TablePressure
        {
            get => _tablePressure;
            private set
            {
                if (SetField(ref _tablePressure, value))
                    OnPropertyChanged(nameof(TablePressureText));
            }
        }

        public double? FlowCoolWaterCircuit1
        {
            get => _flowCoolWaterCircuit1;
            private set
            {
                if (SetField(ref _flowCoolWaterCircuit1, value))
                    OnPropertyChanged(nameof(FlowCoolWaterCircuit1Text));
            }
        }

        public double? FlowCoolWaterCircuit2
        {
            get => _flowCoolWaterCircuit2;
            private set
            {
                if (SetField(ref _flowCoolWaterCircuit2, value))
                    OnPropertyChanged(nameof(FlowCoolWaterCircuit2Text));
            }
        }

        public double? FlowCoolWaterCircuit3
        {
            get => _flowCoolWaterCircuit3;
            private set
            {
                if (SetField(ref _flowCoolWaterCircuit3, value))
                    OnPropertyChanged(nameof(FlowCoolWaterCircuit3Text));
            }
        }

        public string InletPressureText => FormatOrUnknown(InletPressure, "Bar");
        public string TablePressureText => FormatOrUnknown(TablePressure, "Bar");
        public string FlowCoolWaterCircuit1Text => FormatOrUnknown(FlowCoolWaterCircuit1, "L/min");
        public string FlowCoolWaterCircuit2Text => FormatOrUnknown(FlowCoolWaterCircuit2, "L/min");
        public string FlowCoolWaterCircuit3Text => FormatOrUnknown(FlowCoolWaterCircuit3, "L/min");

        private static string FormatOrUnknown(double? value, string unit) => value.HasValue ? $"{value.Value:0.0} {unit}" : $"-- {unit}";

        // ==================== 温度信息（PFT 剩下的 19 个温度字段） ====================

        /// <summary>
        /// 固定 19 项，顺序跟 ServiceModePftStruct/变量表一致；只建一次，推送来了就地更新每项的
        /// Value，不整表重建——卡片本身是 ViewModelBase 子类，各自的 PropertyChanged 够用，不需要
        /// ObservableCollection。
        /// </summary>
        public IReadOnlyList<TempReading> TempReadings { get; } = new[]
        {
            new TempReading("镜片1", 10.0, 40.0),
            new TempReading("镜片2", 10.0, 40.0),
            new TempReading("镜片3", 10.0, 40.0),
            new TempReading("AOM1", 10.0, 40.0),
            new TempReading("激光1", 10.0, 40.0),
            new TempReading("激光发射头1", 10.0, 40.0),
            new TempReading("光束收集器1", 10.0, 40.0),
            new TempReading("缩束镜片1", 10.0, 40.0),
            new TempReading("拾束镜1", 10.0, 40.0),
            new TempReading("快门", 10.0, 40.0),
            new TempReading("镜片4", 10.0, 40.0),
            new TempReading("镜片5", 10.0, 40.0),
            new TempReading("镜片6", 10.0, 40.0),
            new TempReading("AOM2", 10.0, 40.0),
            new TempReading("激光2", 10.0, 40.0),
            new TempReading("激光发射头2", 10.0, 40.0),
            new TempReading("光束收集器2", 10.0, 40.0),
            new TempReading("缩束镜片2", 10.0, 40.0),
            new TempReading("拾束镜2", 10.0, 40.0),
        };

        // ==================== 机器参数配置（密码保护，Assets/服务模式_机器参数配置_原型.html） ====================

        /// <summary>验证通过才能看到真正的配置页；没通过还是占位的锁图标。只在本次运行有效，重启应用要重新验证。</summary>
        public bool IsConfigUnlocked
        {
            get => _isConfigUnlocked;
            private set => SetField(ref _isConfigUnlocked, value);
        }

        /// <summary>4 个分组：laser_carriage/bearing_block/temperature/air_pressure，固定不变，只建一次。</summary>
        public IReadOnlyList<MachineParamGroup> MachineParamGroups { get; }

        public MachineParamGroup SelectedMachineParamGroup
        {
            get => _selectedMachineParamGroup;
            private set => SetField(ref _selectedMachineParamGroup, value);
        }

        /// <summary>只读/编辑两态：只读时参数气泡不可点；编辑时点气泡弹数字键盘改本地值，改完要点"写入"才真正下发。</summary>
        public bool IsEditingMachineParams
        {
            get => _isEditingMachineParams;
            private set
            {
                if (SetField(ref _isEditingMachineParams, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        public ICommand SelectTabCommand { get; }
        public ICommand EnterConfigCommand { get; }
        public ICommand SelectMachineParamGroupCommand { get; }
        public ICommand EditMachineParamCommand { get; }
        public ICommand ToggleMachineParamEditCommand { get; }
        public ICommand ReadMachineParamGroupCommand { get; }
        public ICommand WriteMachineParamGroupCommand { get; }
        public ICommand SaveMachineParamsToFileCommand { get; }
        public ICommand RestoreMachineParamsFromFileCommand { get; }

        private void SelectTab(string tab)
        {
            IsMonitorSelected = tab == "monitor";
            OnPropertyChanged(nameof(IsConfigSelected));
        }

        private void EnterConfig()
        {
            if (IsConfigUnlocked)
                return;

            var ok = PasswordDialog.ShowDialog(
                Application.Current.MainWindow,
                "机器参数配置 · 密码保护",
                "机器参数误改可能导致设备损坏，请输入维护密码",
                MachineParaConfigPassword,
                $"演示密码：{MachineParaConfigPassword}");

            if (ok)
            {
                IsConfigUnlocked = true;
                ShowToast("验证通过");
            }
        }

        private void SelectMachineParamGroup(MachineParamGroup group)
        {
            if (SelectedMachineParamGroup == group)
                return;

            SelectedMachineParamGroup.IsSelected = false;
            group.IsSelected = true;
            SelectedMachineParamGroup = group;
        }

        /// <summary>编辑模式下点参数气泡：弹数字键盘改本地内存值，不立刻下发，等点"写入"才批量 WriteAsync。</summary>
        private void EditMachineParam(MachineParam param)
        {
            var newValue = NumericInputDialog.ShowDialog(
                Application.Current.MainWindow, param.Name, param.Unit,
                param.Value, param.Value, -100_000_000, 100_000_000);

            if (newValue.HasValue)
                param.Value = newValue.Value;
        }

        private void ToggleMachineParamEdit()
        {
            IsEditingMachineParams = !IsEditingMachineParams;
            ShowToast(IsEditingMachineParams ? "已进入编辑模式" : "已退出编辑");
        }

        /// <summary>
        /// 把当前分组的全部参数从 PLC 整组读回来覆盖本地值。bearing_block/temperature/air_pressure
        /// 这 3 组符号是暂定路径，真机上大概率会在第一项就读取失败——遇到第一个失败就停，报一次 toast，
        /// 不连续刷 N 条失败提示。
        /// </summary>
        private async Task ReadMachineParamGroupAsync()
        {
            var group = SelectedMachineParamGroup;

            foreach (var param in group.Parameters)
            {
                try
                {
                    param.Value = await _variableService.ReadAsync(param.Variable);
                }
                catch (Exception ex)
                {
                    ShowToast($"{param.Name} 读取失败：{ex.Message}");
                    return;
                }
            }

            ShowToast("已从 PLC 读取");
        }

        /// <summary>把当前分组的全部本地值批量写回 PLC，成功后自动退出编辑模式（跟原型 doWrite() 一致）。</summary>
        private async Task WriteMachineParamGroupAsync()
        {
            var group = SelectedMachineParamGroup;

            foreach (var param in group.Parameters)
            {
                try
                {
                    await _variableService.WriteAsync(param.Variable, (float)param.Value);
                }
                catch (Exception ex)
                {
                    ShowToast($"{param.Name} 写入失败：{ex.Message}");
                    return;
                }
            }

            IsEditingMachineParams = false;
            ShowToast("参数已写入 PLC");
        }

        /// <summary>
        /// 4 个分组 + 56 项参数，名称/单位/演示默认值照抄 Assets/服务模式_机器参数配置_原型.html 的
        /// GROUPS 数组。只有 laser_carriage 对应的 PlcVariable 是变量表确认过的，其余 3 组是暂定符号
        /// （见 PlcVariables.cs 对应注释），这里不做区分，统一按同一套逻辑走 Read/Write。
        /// </summary>
        private static IReadOnlyList<MachineParamGroup> BuildMachineParamGroups()
        {
            var laserCarriage = new MachineParamGroup("laser_carriage", "laser_carriage", new[]
            {
                new MachineParam("Fast speed with opened hood", "µm/s", 33000, LaserCarriageVars.FastSpeedOpenedHood),
                new MachineParam("Medium speed", "µm/s", 50000, LaserCarriageVars.MediumSpeed),
                new MachineParam("Slow speed", "µm/s", 5000, LaserCarriageVars.SlowSpeed),
                new MachineParam("Acceleration", "", 250000, LaserCarriageVars.Acceleration),
                new MachineParam("Deceleration", "", 500000, LaserCarriageVars.Deceleration),
                new MachineParam("Quick stop deceleration", "", 1000000, LaserCarriageVars.QuickStopDeceleration),
                new MachineParam("Max stroke", "µm", 3000000, LaserCarriageVars.MaxStroke),
                new MachineParam("Center position", "µm", 2260000, LaserCarriageVars.CenterPosition),
                new MachineParam("Home position", "µm", 0, LaserCarriageVars.HomePosition),
                new MachineParam("Minimal support distance", "µm", 600000, LaserCarriageVars.MinSupportDistance),
                new MachineParam("Offset laser carriage", "µm", -5861000, LaserCarriageVars.OffsetLaserCarriage),
                new MachineParam("Offset light sense", "µm", 6173000, LaserCarriageVars.OffsetLightSense),
                new MachineParam("Left park position", "µm", 140000, LaserCarriageVars.LeftParkPosition),
                new MachineParam("Right park position", "µm", 4300000, LaserCarriageVars.RightParkPosition),
                new MachineParam("Position window", "µm", 0, LaserCarriageVars.PositionWindow),
                new MachineParam("Left Threshold", "µm", 0, LaserCarriageVars.LeftThreshold),
                new MachineParam("Right Threshold", "µm", 3500000, LaserCarriageVars.RightThreshold),
                new MachineParam("Left Threshold Pivot", "µm", 0, LaserCarriageVars.LeftThresholdPivot),
                new MachineParam("Left Threshold Tjc", "µm", 0, LaserCarriageVars.LeftThresholdTjc),
            });

            var bearingBlock = new MachineParamGroup("bearing_block", "bearing_block", new[]
            {
                new MachineParam("Fast speed", "", 3000, BearingBlockVars.FastSpeed),
                new MachineParam("Slow speed", "", 500, BearingBlockVars.SlowSpeed),
                new MachineParam("Acceleration", "", 400, BearingBlockVars.Acceleration),
                new MachineParam("Deceleration", "", 400, BearingBlockVars.Deceleration),
                new MachineParam("Quick stop deceleration", "", 400, BearingBlockVars.QuickStopDeceleration),
                new MachineParam("Maximum radial position", "µm", 240000, BearingBlockVars.MaxRadialPosition),
                new MachineParam("Steps per turn", "", 200, BearingBlockVars.StepsPerTurn),
                new MachineParam("Max current", "mA", 1500, BearingBlockVars.MaxCurrent),
                new MachineParam("Reduced current", "mA", 500, BearingBlockVars.ReducedCurrent),
                new MachineParam("Voltage", "mV", 24000, BearingBlockVars.Voltage),
                new MachineParam("Laser pointer offset radial", "µm", -100000, BearingBlockVars.LaserPointerOffsetRadial),
                new MachineParam("Laser pointer offset axial", "µm", 201000, BearingBlockVars.LaserPointerOffsetAxial),
                new MachineParam("Focus", "µm", 100000, BearingBlockVars.Focus),
            });

            var temperature = new MachineParamGroup("temperature", "temperature", new[]
            {
                new MachineParam("Chiller on - laser", "1/1000 °C", 26000, TemperatureVars.ChillerOnLaser),
                new MachineParam("Chiller off - laser", "1/1000 °C", 23000, TemperatureVars.ChillerOffLaser),
                new MachineParam("Chiller on - laser (2)", "1/1000 °C", 18000, TemperatureVars.ChillerOnLaser2),
                new MachineParam("Chiller on - cooling water", "1/1000 °C", 26000, TemperatureVars.ChillerOnCoolingWater),
                new MachineParam("Chiller off - cooling water", "1/1000 °C", 23000, TemperatureVars.ChillerOffCoolingWater),
                new MachineParam("Chiller on - cooling water (2)", "1/1000 °C", 18000, TemperatureVars.ChillerOnCoolingWater2),
                new MachineParam("Chiller off delay", "s", 900, TemperatureVars.ChillerOffDelay),
                new MachineParam("Chiller on delay", "s", 0, TemperatureVars.ChillerOnDelay),
                new MachineParam("Fan hood temperature regulator", "1/1000 °C", 500, TemperatureVars.FanHoodTemperatureRegulator),
                new MachineParam("Offset BTfiber1 - fiber exit 1", "1/1000 °C", -600, TemperatureVars.OffsetBtFiber1FiberExit1),
                new MachineParam("Offset BTfiber2 - fiber exit 2", "1/1000 °C", -600, TemperatureVars.OffsetBtFiber2FiberExit2),
                new MachineParam("Offset BTAOM - AOM", "1/1000 °C", -400, TemperatureVars.OffsetBtAomAom),
                new MachineParam("Offset BTAUX - AUX", "1/1000 °C", 0, TemperatureVars.OffsetBtAuxAux),
                new MachineParam("Offset BT610 - mirror beam dump", "1/1000 °C", -900, TemperatureVars.OffsetBt610MirrorBeamDump),
                new MachineParam("Offset BT612 - mirror head", "1/1000 °C", -800, TemperatureVars.OffsetBt612MirrorHead),
                new MachineParam("Offset BT616 - head", "1/1000 °C", -700, TemperatureVars.OffsetBt616Head),
                new MachineParam("Offset BT613 - absorber plate 2", "1/1000 °C", -500, TemperatureVars.OffsetBt613AbsorberPlate2),
                new MachineParam("Offset BT401 - DBB belt side", "1/1000 °C", 0, TemperatureVars.OffsetBt401DbbBeltSide),
                new MachineParam("Offset BT402 - DBB cylinder side", "1/1000 °C", 0, TemperatureVars.OffsetBt402DbbCylinderSide),
            });

            var airPressure = new MachineParamGroup("air_pressure", "air_pressure", new[]
            {
                new MachineParam("Pressure on Y8.30 - drain air", "hPa", 2500, AirPressureVars.PressureOnY830DrainAir),
                new MachineParam("Pressure off Y8.30 - drain air", "hPa", 100, AirPressureVars.PressureOffY830DrainAir),
                new MachineParam("Pressure on Y8.31 - spray fluid", "hPa", 2000, AirPressureVars.PressureOnY831SprayFluid),
                new MachineParam("Pressure off Y8.31 - spray fluid", "hPa", 0, AirPressureVars.PressureOffY831SprayFluid),
                new MachineParam("Pressure ok Y8.31 - spray fluid", "hPa", 550, AirPressureVars.PressureOkY831SprayFluid),
                new MachineParam("Value Cross Jet On", "", 1500, AirPressureVars.ValueCrossJetOn),
                new MachineParam("Value Cross Jet Off", "", 0, AirPressureVars.ValueCrossJetOff),
            });

            return new[] { laserCarriage, bearingBlock, temperature, airPressure };
        }

        /// <summary>通知回调在 ADS 内部线程触发，不在 UI 线程——Dispatcher.Invoke 切回去才能安全更新绑定属性。</summary>
        private void OnPftChanged(ReadOnlyMemory<byte> data)
        {
            var value = MemoryMarshal.Read<ServiceModePftStruct>(data.Span);

            _dispatcher.Invoke(() =>
            {
                InletPressure = value.InletPressure;
                TablePressure = value.TablePressure;
                FlowCoolWaterCircuit1 = value.FlowCoolWaterCircuit1;
                FlowCoolWaterCircuit2 = value.FlowCoolWaterCircuit2;
                FlowCoolWaterCircuit3 = value.FlowCoolWaterCircuit3;

                TempReadings[0].Value = value.TemperatureLens1;
                TempReadings[1].Value = value.TemperatureLens2;
                TempReadings[2].Value = value.TemperatureLens3;
                TempReadings[3].Value = value.TemperatureAOM1;
                TempReadings[4].Value = value.TemperatureLaser1;
                TempReadings[5].Value = value.TemperatureEmittingHeadLaser1;
                TempReadings[6].Value = value.TemperatureBeamCollector1;
                TempReadings[7].Value = value.TemperatureBeamReducerLens1;
                TempReadings[8].Value = value.TemperatureBeamPickupMirror1;
                TempReadings[9].Value = value.TemperatureShutter;
                TempReadings[10].Value = value.TemperatureLens4;
                TempReadings[11].Value = value.TemperatureLens5;
                TempReadings[12].Value = value.TemperatureLens6;
                TempReadings[13].Value = value.TemperatureAOM2;
                TempReadings[14].Value = value.TemperatureLaser2;
                TempReadings[15].Value = value.TemperatureEmittingHeadLaser2;
                TempReadings[16].Value = value.TemperatureBeamCollector2;
                TempReadings[17].Value = value.TemperatureBeamReducerLens2;
                TempReadings[18].Value = value.TemperatureBeamPickupMirror2;
            });
        }

        /// <summary>断线时不能停留在可能过期的旧值上，全部字段回到"未知"（显示 --）。</summary>
        private void OnDisconnected(object? sender, EventArgs e)
        {
            _dispatcher.Invoke(() =>
            {
                InletPressure = null;
                TablePressure = null;
                FlowCoolWaterCircuit1 = null;
                FlowCoolWaterCircuit2 = null;
                FlowCoolWaterCircuit3 = null;

                foreach (var reading in TempReadings)
                    reading.Value = null;
            });
        }

        public override void Dispose()
        {
            _pftSubscription?.Dispose();
            _pftSubscription = null;
            _connectionManager.Disconnected -= OnDisconnected;
            base.Dispose();
        }
    }
}
