using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>对应 GVL.ADSData.SystemSet.Temperature 子结构（8 路温度显示，全部只读）。</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct TemperatureStruct
    {
        public float CollimatorLaser1;  // 激光器1准直器温度 ℃
        public float AOM1Laser1;        // 激光器1声光调制器1温度 ℃
        public float AOM2Laser1;        // 激光器1声光调制器2温度 ℃
        public float Mirror1Laser1;     // 激光器1反射镜1温度 ℃
        public float Mirror2Laser1;     // 激光器1反射镜2温度 ℃
        public float Mirror3Laser1;     // 激光器1反射镜3温度 ℃
        public float BeamDumpLaser1;    // 激光器1光束收集器温度 ℃
        public float Shutter;           // 快门温度 ℃
    }

    /// <summary>
    /// 对应变量表 Sheet1 第 71-82 行，符号路径：GVL.ADSData.SystemSet（Settings 页面）。
    ///
    /// 变量表第 83-106 行（水流量显示×8 / 氧气压力显示×8 / 压缩空气压力显示×8）在源表格里
    /// 变量名称列只写到 "GVL.ADSData.SystemSet.WaterFlow." 就结束了（末尾是空的，没有具体字段名），
    /// 变量说明也只写"后续更新"——这 24 个变量的真实字段名和数量还没有确定，暂不放进这个 struct，
    /// 也没有在 PlcVariables 里登记。这不影响本 struct 已有字段的内存布局，因为它们在
    /// SystemSet 结构体里排在最后。等变量表补齐这部分后再来扩展。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct SystemSetStatusStruct
    {
        [MarshalAs(UnmanagedType.I1)] public bool Ready;         // 可执行设置
        [MarshalAs(UnmanagedType.I1)] public bool EnableLaser1;  // 激活激光1命令（读写）
        [MarshalAs(UnmanagedType.I1)] public bool EnableLaser2;  // 激活激光2命令（读写）
        public CylinderModuleType CylinderModule;                // 版辊类型（读写）：1黑胶/2直雕/3陶瓷
        public TemperatureStruct Temperature;                    // 温度显示（8 路，只读）
    }
}
