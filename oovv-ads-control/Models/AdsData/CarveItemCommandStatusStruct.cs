using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表 V1.1 Sheet1 第 72-76 行（序号 66-70），符号路径：GVL.ADSData.CarveItem 尾部的
    /// EnableStartCarve / EnableCancelCarve / StartCarve / CancelCarve / WorkStatus 这 5 个字段。
    ///
    /// 这 5 个字段排在 EngravingFileParameter（含 STRING）之后，没法跟 CarveItemStatusStruct 那段
    /// 开头字段放在同一个 struct 里，所以单独做一个：订阅时拿 "....CarveItem.EnableStartCarve"
    /// 当起点、用本结构体的 Marshal.SizeOf 当长度，连续 5 个字段一次订下来。
    /// 命令位（StartCarve/CancelCarve）的写入仍然走 PlcVariables.AdsData.CarveItem 里的单个
    /// PlcVariable&lt;bool&gt;，这里只负责把当前值读回来。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct CarveItemCommandStatusStruct
    {
        [MarshalAs(UnmanagedType.I1)] public bool EnableStartCarve;   // 可执行开始雕刻（只读）
        [MarshalAs(UnmanagedType.I1)] public bool EnableCancelCarve;  // 可执行取消雕刻（只读）
        [MarshalAs(UnmanagedType.I1)] public bool StartCarve;         // 开始雕刻命令（读写，写走单个变量）
        [MarshalAs(UnmanagedType.I1)] public bool CancelCarve;        // 取消雕刻命令（读写，写走单个变量）
        public ushort WorkStatus;                                     // 雕刻状态信息 UINT（状态索引表待 PLC 侧提供）
    }
}
