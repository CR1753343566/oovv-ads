namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 雕刻文件参数表格的一行，对应原型 state.eng.files 里的一项（FCOLS 12 列）。
    /// Pause=true 时对应原型的"暂停行"，EngraveView 里整行会折叠成一条居中提示，其它字段值无意义。
    /// </summary>
    public sealed class EngraveFileRow : ViewModelBase
    {
        private int _index;
        private string _fileName = string.Empty;
        private double _x;
        private double _y;
        private double _focus;
        private bool _seamless;
        private bool _interleave;
        private double _dx;
        private double _dy;
        private double _rpm;
        private bool _twoLaser;
        private int _laser = 1;
        private bool _pause;

        /// <summary>序号，增删行时由 EngraveViewModel 统一重新编号。</summary>
        public int Index
        {
            get => _index;
            set => SetField(ref _index, value);
        }

        public string FileName
        {
            get => _fileName;
            set => SetField(ref _fileName, value);
        }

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

        /// <summary>焦距，mm。</summary>
        public double Focus
        {
            get => _focus;
            set => SetField(ref _focus, value);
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

        /// <summary>优先激光，1 或 2。</summary>
        public int Laser
        {
            get => _laser;
            set => SetField(ref _laser, value);
        }

        /// <summary>暂停行。</summary>
        public bool Pause
        {
            get => _pause;
            set => SetField(ref _pause, value);
        }
    }
}
