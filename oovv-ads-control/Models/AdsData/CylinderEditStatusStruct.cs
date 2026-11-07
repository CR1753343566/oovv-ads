using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表 Sheet1 第 27-43 行，符号路径：GVL.ADSData.CylinderEdit（Roll 页面：版辊尺寸编辑）。
    /// 设置类字段（Set 开头）走 PlcVariables.AdsData.CylinderEdit 里的单个 PlcVariable&lt;float&gt; 写入，
    /// 当前值随这个整包一起推送显示。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct CylinderEditStatusStruct
    {
        [MarshalAs(UnmanagedType.I1)] public bool Ready;                       // 可执行版辊尺寸编辑
        public float SetPerimeter;                     // 设置周长（读写）
        public float SetLength;                        // 设置版长（读写）
        public float SetLineSpeed;                     // 设置线速度 m/s（读写）
        public float SetRotateSpeed;                    // 设置角速度 rpm（读写）
        public float ActualLeftDynamicBalance;          // 实际左动平衡值
        public float ActualRightDynamicBalance;         // 实际右动平衡值
        public float ActualLeftRunOut;                  // 实际左跳动值
        public float ActualRightRunOut;                 // 实际右跳动值
        public float ActualMiddleRunOut;                // 实际中跳动值
        public float ActualPerimeter;                   // 实际周长
        [MarshalAs(UnmanagedType.I1)] public bool EnableStartCheck;      // 可执行开始检测
        [MarshalAs(UnmanagedType.I1)] public bool EnablePerimeterCheck;  // 可执行周长检测
        [MarshalAs(UnmanagedType.I1)] public bool EnableRunOutCheck;     // 可执行跳动检测
        [MarshalAs(UnmanagedType.I1)] public bool StartCheck;            // 开始检测命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool PerimeterCheck;        // 周长检测命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool RunOutCheck;           // 跳动检测命令（读写）
    }
}
