using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using oovv_ads_control.Ads;
using oovv_ads_control.Services;
using oovv_ads_control.Views.Dialogs;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻页：对应 Assets/本机HMI原型_1024x768.html 里的 pEngrave()（用户重新设计过的版本）——
    /// 顶部只读的当前模式 + 螺旋开关、场景图（光路/激光图标/激光参数气泡/版辊只读标注）、
    /// 迷你文件表 + 拉手条展开的底部抽屉（完整文件表 + 增删行操作）、取消/开始雕刻。
    /// 跟上一版比：激光配置不再是"点卡片弹整体对话框"，改成跟版辊页字段气泡一样的"逐字段点开数字键盘"；
    /// 模式不再有 pill 可选，变成纯只读文本；文件表格从"表格+侧边操作栏"改成"迷你表+可展开抽屉"。
    /// TODO：这里的一切都还是照抄原型 state.eng 的本地演示逻辑，没有真正下发 ADS 读写——
    /// 雕刻文件参数、激光配置对应的 PLC 符号确认后，按 DashboardViewModel 的写法接上
    /// PlcVariableService（下发参数/开始雕刻指令）和 PlcNotificationService（订阅雕刻进度/状态）。
    /// "线速度/角速度/版辊长度/周长"目前是原型里的占位数字，本该来自版辊尺寸页——现在每个页面只拿得到
    /// 共享的 ADS 服务、拿不到别的页面 ViewModel，等这些值真的从 PLC 符号读出来之后，两个页面自然会
    /// 经由同一个 PLC 变量收敛一致，不需要再互相引用。
    /// </summary>
    public sealed class EngraveViewModel : PageViewModelBase
    {
        private bool _isSpiral = true;
        private EngraveFileRow? _selectedRow;
        private bool _isRunning;
        private bool _isDrawerOpen;

        public EngraveViewModel(AdsConnectionManager connectionManager, PlcNotificationService notificationService, PlcVariableService variableService)
        {
            // 激光1 在原型里恒为 active=true（laserIcon(120,70,'激光1',true) 写死），激光2 才跟着 state.eng.l2.active
            Laser1 = new LaserConfig("激光 1", active: true, power: 80, pulseRepetition: 1300, pulseDuration: 120);
            Laser2 = new LaserConfig("激光 2", active: false, power: 0, pulseRepetition: 0, pulseDuration: 0);

            Files.Add(new EngraveFileRow
            {
                Index = 1,
                FileName = "061218-CS.tif",
                X = 36.17,
                Y = 22.69,
                Focus = 11.85,
                Seamless = true,
                Interleave = false,
                Dx = 2540,
                Dy = 2540,
                Rpm = 611.7,
                TwoLaser = false,
                Laser = 1,
                Pause = false,
            });

            ToggleSpiralCommand = new RelayCommand(_ => IsSpiral = !IsSpiral);
            EditLaserFieldCommand = new RelayCommand(key => EditLaserField((string)key!));
            ToggleDrawerCommand = new RelayCommand(_ => IsDrawerOpen = !IsDrawerOpen);

            AddRowCommand = new RelayCommand(_ => AddRow(pause: false));
            AddPauseRowCommand = new RelayCommand(_ => AddRow(pause: true));
            DeleteRowCommand = new RelayCommand(_ => DeleteRow(), _ => SelectedRow != null);
            CancelCommand = new RelayCommand(_ => ShowToast("已取消"));

            EditFileNameCommand = new RelayCommand(row => EditFileName((EngraveFileRow)row!));
            EditXCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "起雕 X", "mm", r => r.X, (r, v) => r.X = v));
            EditYCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "起雕 Y", "mm", r => r.Y, (r, v) => r.Y = v));
            EditFocusCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "焦距", "mm", r => r.Focus, (r, v) => r.Focus = v));
            EditDxCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "分辨率 X", "dpi", r => r.Dx, (r, v) => r.Dx = v));
            EditDyCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "分辨率 Y", "dpi", r => r.Dy, (r, v) => r.Dy = v));
            EditRpmCommand = new RelayCommand(row => EditNumericField((EngraveFileRow)row!, "转速", "r/min", r => r.Rpm, (r, v) => r.Rpm = v));

            ToggleSeamlessCommand = new RelayCommand(row => ((EngraveFileRow)row!).Seamless ^= true);
            ToggleInterleaveCommand = new RelayCommand(row => ((EngraveFileRow)row!).Interleave ^= true);
            ToggleTwoLaserCommand = new RelayCommand(row => ((EngraveFileRow)row!).TwoLaser ^= true);
            CycleLaserCommand = new RelayCommand(row => CycleLaser((EngraveFileRow)row!));

            ToggleEngraveCommand = new RelayCommand(_ => ToggleEngrave());
        }

        public override string Title => "雕刻";

        // TODO：只读展示，原型里这一版没有再提供切换模式的界面（跟设置页的模式选择是两套互不同步的状态）
        public string ModeLabel => "直雕";

        /// <summary>螺旋，对应原型 state.eng.spiral。</summary>
        public bool IsSpiral
        {
            get => _isSpiral;
            set => SetField(ref _isSpiral, value);
        }

        public LaserConfig Laser1 { get; }
        public LaserConfig Laser2 { get; }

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

        public bool IsRunning
        {
            get => _isRunning;
            private set => SetField(ref _isRunning, value);
        }

        public string ToggleEngraveText => IsRunning ? "■ 停止雕刻" : "▶ 开始雕刻";

        /// <summary>底部抽屉（完整文件表）是否展开，对应原型 state.eng.drawer。</summary>
        public bool IsDrawerOpen
        {
            get => _isDrawerOpen;
            private set => SetField(ref _isDrawerOpen, value);
        }

        public ICommand ToggleSpiralCommand { get; }

        /// <summary>CommandParameter 传 "1:W"/"1:Hz"/"1:ns"/"2:W"/"2:Hz"/"2:ns"，对应原型 editLaser(n,k,unit)。</summary>
        public ICommand EditLaserFieldCommand { get; }

        public ICommand ToggleDrawerCommand { get; }

        public ICommand AddRowCommand { get; }
        public ICommand AddPauseRowCommand { get; }
        public ICommand DeleteRowCommand { get; }

        /// <summary>底部常驻的"取消"，对应原型 engbottom 里的取消按钮。</summary>
        public ICommand CancelCommand { get; }

        public ICommand EditFileNameCommand { get; }
        public ICommand EditXCommand { get; }
        public ICommand EditYCommand { get; }
        public ICommand EditFocusCommand { get; }
        public ICommand EditDxCommand { get; }
        public ICommand EditDyCommand { get; }
        public ICommand EditRpmCommand { get; }
        public ICommand ToggleSeamlessCommand { get; }
        public ICommand ToggleInterleaveCommand { get; }
        public ICommand ToggleTwoLaserCommand { get; }
        public ICommand CycleLaserCommand { get; }

        public ICommand ToggleEngraveCommand { get; }

        private void EditLaserField(string key)
        {
            var parts = key.Split(':');
            var laserNumber = parts[0];
            var field = parts[1];
            var laser = laserNumber == "1" ? Laser1 : Laser2;

            var (label, unit, current, maximum) = field switch
            {
                "W" => ("Laser-Power", "W", laser.Power, 500d),
                "Hz" => ("Pulse-Repetition", "kHz", laser.PulseRepetition, 5000d),
                "ns" => ("Pulse-Duration", "ns", laser.PulseDuration, 1000d),
                _ => throw new ArgumentOutOfRangeException(nameof(key), key, "未知的激光字段"),
            };

            var newValue = NumericInputDialog.ShowDialog(
                Application.Current.MainWindow,
                $"激光{laserNumber} · {label}",
                unit,
                current,
                current,
                0,
                maximum);

            if (!newValue.HasValue)
                return;

            switch (field)
            {
                case "W":
                    laser.Power = newValue.Value;
                    break;
                case "Hz":
                    laser.PulseRepetition = newValue.Value;
                    break;
                case "ns":
                    laser.PulseDuration = newValue.Value;
                    break;
            }
        }

        private void AddRow(bool pause)
        {
            Files.Add(new EngraveFileRow
            {
                Index = Files.Count + 1,
                FileName = pause ? string.Empty : "new.tif",
                Focus = 11.85,
                Seamless = true,
                Dx = 2540,
                Dy = 2540,
                Rpm = 600,
                Laser = 1,
                Pause = pause,
            });
        }

        private void DeleteRow()
        {
            if (SelectedRow == null)
            {
                ShowToast("请先选一行");
                return;
            }

            Files.Remove(SelectedRow);
            for (var i = 0; i < Files.Count; i++)
                Files[i].Index = i + 1;

            SelectedRow = null;
        }

        private void EditFileName(EngraveFileRow row)
        {
            var newValue = TextInputDialog.ShowDialog(Application.Current.MainWindow, "文件名", row.FileName);
            if (newValue != null)
                row.FileName = newValue;
        }

        private void EditNumericField(EngraveFileRow row, string label, string unit, Func<EngraveFileRow, double> getter, Action<EngraveFileRow, double> setter)
        {
            var current = getter(row);
            var newValue = NumericInputDialog.ShowDialog(Application.Current.MainWindow, label, unit, current, current, 0, 100000);
            if (newValue.HasValue)
                setter(row, newValue.Value);
        }

        private void CycleLaser(EngraveFileRow row)
        {
            row.Laser = row.Laser == 1 ? 2 : 1;
        }

        private void ToggleEngrave()
        {
            IsRunning = !IsRunning;
            OnPropertyChanged(nameof(ToggleEngraveText));
        }
    }
}
