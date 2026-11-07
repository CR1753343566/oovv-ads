using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表"滚筒激光雕刻系统HMI&amp;PLC ADS通讯变量表V1.1.xlsx"Sheet1 第 1-26 行，
    /// 符号路径：GVL.ADSData.MotionInit（Init 页面：轴初始化 / 回零位 / 点动运动）。
    /// 字段顺序对应 PLC 侧 MotionInitStatusStruct.TcDUT 的声明顺序，改动时两边一起改，不能只改一边；
    /// 每个 BOOL 都要标 [MarshalAs(UnmanagedType.I1)]。
    /// 命令类字段（Init/Zero/Move 开头）虽然是"读写"，但写入走 PlcVariables.AdsData.MotionInit 里的
    /// 单个 PlcVariable&lt;bool&gt;（见 PlcVariableService.WriteAsync），当前值仍随这个整包一起推送显示。
    /// V1.1 变更：ZeroReady/ZeroCommandAllAxis/ZeroStatusAllAxis 是 V1.0 的 HomeReady/HomeCommandAllAxis/
    /// HomeStatusAllAxis 改名；V1.0 时猜测加在这个 struct 末尾的 SetSpeedXAxis/SetRotateSpeedYAxis/
    /// SetLineSpeedYAxis 三项已证实不在 GVL.ADSData.MotionInit 下，删掉了——真正的 X/Y/Z 轴手动速度设置
    /// 在 GVL 程序里跟 ADSData 平级的另一个成员（GVL.gPersistentVar.Motion.ManualSpeedAxisX/Y/Z），
    /// 见 PlcVariables.GPersistentVar.Motion。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct MotionInitStatusStruct
    {
        [MarshalAs(UnmanagedType.I1)] public bool Ready;                    // 可执行初始化
        [MarshalAs(UnmanagedType.I1)] public bool InitCommandAxisX;         // X轴初始化命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool InitCommandAxisY;         // Y轴初始化命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool InitCommandAxisZ;         // Z轴初始化命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool InitStatusAxisX;          // X轴初始化状态
        [MarshalAs(UnmanagedType.I1)] public bool InitStatusAxisY;          // Y轴初始化状态
        [MarshalAs(UnmanagedType.I1)] public bool InitStatusAxisZ;          // Z轴初始化状态
        [MarshalAs(UnmanagedType.I1)] public bool ZeroReady;                // 可执行回零位
        [MarshalAs(UnmanagedType.I1)] public bool ZeroCommandAllAxis;       // 所有轴回零位命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool ZeroStatusAllAxis;        // 所有轴回零位状态
        [MarshalAs(UnmanagedType.I1)] public bool MoveEnableXAxis;          // 可执行X轴运动
        [MarshalAs(UnmanagedType.I1)] public bool MoveEnableYAxis;          // 可执行Y轴运动
        [MarshalAs(UnmanagedType.I1)] public bool MoveEnableZAxis;          // 可执行Z轴运动
        [MarshalAs(UnmanagedType.I1)] public bool MoveLeftXAxis;            // X轴左移命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool MoveRightXAxis;           // X轴右移命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool MoveClockwiseYAxis;       // Y轴顺时针旋转命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool MoveAnticlockwiseYAxis;   // Y轴逆时针旋转命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool MoveBackwardZAxis;        // Z轴后退命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool MoveForwardZAxis;         // Z轴前进命令（读写）
        public float ActualSpeedXAxis;         // X轴实际速度（m/min）
        public float ActualPositionXAxis;      // X轴实际位置（mm）
        public float ActualLineSpeedYAxis;     // Y轴实际线速度（m/s）
        public float ActualRotateSpeedYAxis;   // Y轴实际角速度（rpm）
        public float ActualPositionYAxis;      // Y轴实际位置（°）
        public float ActualSpeedZAxis;         // Z轴实际速度（mm/s）
        public float ActualPositionZAxis;      // Z轴实际位置（mm）
    }
}
