using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表 V1.1 Sheet1 第 62-71 行（序号 56-65），符号路径：
    /// GVL.ADSData.CarveItem.EngravingFileParameter 里 <b>除 FileName 之外</b>的 10 个字段。
    ///
    /// 为什么从 X 开始而不是从子结构开头：EngravingFileParameter 的第一个字段 FileName 是 STRING，
    /// 含引用类型的 C# 结构体不满足 MemoryMarshal.Read&lt;T&gt; 的 unmanaged 约束。但 X 往后这 10 个
    /// 字段在 PLC 内存里是连续的，所以订阅时直接拿 "....EngravingFileParameter.X" 这个符号当起点、
    /// 用本结构体的 Marshal.SizeOf 当长度，就能一次性把它们整包订下来（跟 CarveItemStatusStruct
    /// "只订开头一段"是同一个套路，只是这里改成"从中间某个字段开始订一段"）。
    /// FileName 不在这里，需要的时候走 PlcVariables.AdsData.CarveItem.EngravingFileParameter.FileName
    /// 单独 Read/Write。
    ///
    /// 字段顺序、类型要和 PLC 侧保持一致，改动时两边一起改。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct CarveItemFileParameterStruct
    {
        public float X;                                                 // 起雕 X（读写）
        public float Y;                                                 // 起雕 Y（读写）
        public float FocusStep;                                         // 焦距值步进（读写）
        [MarshalAs(UnmanagedType.I1)] public bool SeamlessJoint;        // 无缝接 0-无缝接 1-缝接（读写）
        [MarshalAs(UnmanagedType.I1)] public bool Jump;                 // 蛙跳 0-无蛙跳 1-蛙跳（读写）
        public float XResolution;                                       // 分辨率 X（读写）
        public float YResolution;                                       // 分辨率 Y（读写）
        public float SpindleSpeed;                                      // 转速（读写）
        [MarshalAs(UnmanagedType.I1)] public bool DualLaser;            // 双光 0-无双光 1-双光（读写）
        public LaserPriorityType LaserPriority;                         // 优先激光 UINT（读写）
    }
}
