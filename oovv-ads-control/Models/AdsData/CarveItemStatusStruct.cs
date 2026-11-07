using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表 Sheet1 第 44-54 行（序号 44-54），符号路径：GVL.ADSData.CarveItem（Engrave 页面）。
    ///
    /// 这里只镜像 CarveItem 结构体"开头"这一段（Ready + 4 个 Set + 6 个 Actual），
    /// 不是 CarveItem 的完整内容——CarveItem 后面紧跟着 EngravingFileParameter 子结构，
    /// 里面第一个字段就是 STRING（FileName）。C# 里含 string/引用类型的结构体不满足
    /// MemoryMarshal.Read&lt;T&gt; 要求的 unmanaged 约束，没法整体做成一个 Subscribe 用的 struct；
    /// 而且一旦中间插入了不定长的字符串，后面所有字段的内存偏移都无法在不知道 PLC 里
    /// STRING 声明长度的情况下确定，所以 EngravingFileParameter 和 CarveItem 尾部
    /// （EnableStartCarve...WorkStatus）都不放进这个 struct，改成 PlcVariables.AdsData.CarveItem
    /// 里的单个 PlcVariable&lt;T&gt;，按需 Read/Write（见该文件顶部注释）。
    ///
    /// 订阅时用这个 struct 的 Marshal.SizeOf 作为 size 传给 Subscribe("GVL.ADSData.CarveItem", size, ...)——
    /// ADS 允许对同一个符号只订阅它开头的一部分字节，只要没连累到后面不定长的字符串字段即可。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct CarveItemStatusStruct
    {
        [MarshalAs(UnmanagedType.I1)] public bool Ready;   // 可执行雕刻
        public float SetPerimeter;         // 设置周长（读写）
        public float SetLength;            // 设置版长（读写）
        public float SetLineSpeed;         // 设置线速度 m/s（读写）
        public float SetRotateSpeed;       // 设置角速度 rpm（读写）
        public float ActualPowerLaser1;    // 激光1功率 W
        public float ActualFreqLaser1;     // 激光1频率 Hz
        public float ActualPulseLaser1;    // 激光1脉宽 ns
        public float ActualPowerLaser2;    // 激光2功率 W
        public float ActualFreqLaser2;     // 激光2频率 Hz
        public float ActualPulseLaser2;    // 激光2脉宽 ns
    }
}
