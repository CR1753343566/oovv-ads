using System.IO;
using oovv_ads_control.Models.AdsData;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻文件参数表格的一行（一个"数据层"），对应 Assets/雕刻文件表.md 的列定义。
    /// Pause=true 时对应文档里的"暂停行"，EngraveView 里整行会折叠成一条居中提示，其它字段值无意义，
    /// 也不参与文档里任何"数据层"规则（分组/联动/校验都只看 Pause=false 的行）。
    ///
    /// 双光相关的几个字段由 EngraveViewModel 统一维护，不是各自独立可编辑：
    /// - IsGroupSecond：是否是双光组的第2层，由 EngraveViewModel.RecomputeGroupFlags 计算写入，
    ///   UI 只读用来决定 Interleave/Dx/Dy/Rpm/Laser 这几个格子要不要禁用（R1.2/R1.3）。
    /// - Laser：TwoLaser=true 时由 RecomputeGroupFlags 强制按组内位置锁定（第1层→Laser1，第2层→Laser2），
    ///   只有 TwoLaser=false 的单光层才是真正自由可选。
    /// </summary>
    public sealed class EngraveFileRow : ViewModelBase
    {
        private int _index;
        private string _fileName = string.Empty;
        private double _x;
        private double _y;
        private double _focusStep;
        private bool _seamless;
        private bool _interleave;
        private double _dx;
        private double _dy;
        private double _rpm;
        private bool _twoLaser;
        private LaserPriorityType _laser = LaserPriorityType.Laser1;
        private double _powerW;
        private double _freqKHz;
        private double _pulseNs;
        private bool _spiral;
        private bool _isGroupSecond;
        private bool _pause;

        /// <summary>序号，增删行时由 EngraveViewModel 统一重新编号。</summary>
        public int Index
        {
            get => _index;
            set => SetField(ref _index, value);
        }

        /// <summary>
        /// 相对雕刻文件目录（AppConfig.EngraveFilesFolder）的路径，不含根目录本身——一般是裸文件名，
        /// 只有选文件时钻进了子文件夹才会带上子文件夹前缀，由 EngraveViewModel.EditFileName 弹出的
        /// 文件选择器选出后写入。PLC 侧按自己固定的目录拼这段相对路径去找文件，HMI 不下发绝对路径。
        /// </summary>
        public string FileName
        {
            get => _fileName;
            set
            {
                if (SetField(ref _fileName, value))
                    OnPropertyChanged(nameof(FileNameDisplay));
            }
        }

        /// <summary>
        /// 表格单元格显示用：截掉 FileName 里的子文件夹前缀只留文件名，避免子文件夹路径把单元格撑宽；
        /// 完整的相对路径还在 FileName 上，EngraveView.xaml 里绑到 ToolTip 显示。
        /// </summary>
        public string FileNameDisplay => Path.GetFileName(FileName);

        /// <summary>起雕 X，mm。</summary>
        public double X
        {
            get => _x;
            set => SetField(ref _x, value);
        }

        /// <summary>起雕 Y，mm。</summary>
        public double Y
        {
            get => _y;
            set => SetField(ref _y, value);
        }

        /// <summary>焦距步进，mm，对应 PlcVariables.AdsData.CarveItem.EngravingFileParameter.FocusStep。</summary>
        public double FocusStep
        {
            get => _focusStep;
            set => SetField(ref _focusStep, value);
        }

        /// <summary>无缝接。</summary>
        public bool Seamless
        {
            get => _seamless;
            set => SetField(ref _seamless, value);
        }

        /// <summary>蛙跳。</summary>
        public bool Interleave
        {
            get => _interleave;
            set => SetField(ref _interleave, value);
        }

        /// <summary>分辨率 X，dpi。</summary>
        public double Dx
        {
            get => _dx;
            set => SetField(ref _dx, value);
        }

        /// <summary>分辨率 Y，dpi。</summary>
        public double Dy
        {
            get => _dy;
            set => SetField(ref _dy, value);
        }

        /// <summary>转速，r/min。</summary>
        public double Rpm
        {
            get => _rpm;
            set => SetField(ref _rpm, value);
        }

        /// <summary>双光雕刻。</summary>
        public bool TwoLaser
        {
            get => _twoLaser;
            set => SetField(ref _twoLaser, value);
        }

        /// <summary>优先激光，对应 PlcVariables.AdsData.CarveItem.EngravingFileParameter.LaserPriority。</summary>
        public LaserPriorityType Laser
        {
            get => _laser;
            set => SetField(ref _laser, value);
        }

        /// <summary>功率，W。每层独立、手动填写，无初始默认值(R4)——见 EngraveViewModel.EditPriorityLaserParams。</summary>
        public double PowerW
        {
            get => _powerW;
            set => SetField(ref _powerW, value);
        }

        /// <summary>频率，kHz。同上，每层独立无默认值。</summary>
        public double FreqKHz
        {
            get => _freqKHz;
            set => SetField(ref _freqKHz, value);
        }

        /// <summary>脉宽，ns。同上，每层独立无默认值。</summary>
        public double PulseNs
        {
            get => _pulseNs;
            set => SetField(ref _pulseNs, value);
        }

        /// <summary>
        /// 螺旋。文档 R3：全表所有层必须一致，逐行显示但改任意一行会联动全表——由
        /// EngraveViewModel 监听每行的 PropertyChanged 统一同步，这里只是普通可绑定属性。
        /// </summary>
        public bool Spiral
        {
            get => _spiral;
            set => SetField(ref _spiral, value);
        }

        /// <summary>是否是双光组的第2层，只读，见类注释。</summary>
        public bool IsGroupSecond
        {
            get => _isGroupSecond;
            set => SetField(ref _isGroupSecond, value);
        }

        /// <summary>暂停行。</summary>
        public bool Pause
        {
            get => _pause;
            set => SetField(ref _pause, value);
        }
    }
}
