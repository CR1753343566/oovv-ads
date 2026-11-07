using System.Runtime.InteropServices;

namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表 Sheet1 第 231-254 行，符号路径：GVL.ADSData.ServiceMode.PFT
    /// （Service 页面"气压&amp;水流量&amp;温度"，24 项全部只读遥测）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct ServiceModePftStruct
    {
        public float InletPressure;                    // 进气压力 Bar
        public float TablePressure;                     // 台面压力 Bar
        public float FlowCoolWaterCircuit1;              // 冷却水路1流量 L/min
        public float FlowCoolWaterCircuit2;              // 冷却水路2流量 L/min
        public float FlowCoolWaterCircuit3;              // 冷却水路3流量 L/min
        public float TemperatureLens1;                   // 镜片1温度 ℃
        public float TemperatureLens2;                   // 镜片2温度 ℃
        public float TemperatureLens3;                   // 镜片3温度 ℃
        public float TemperatureAOM1;                    // AOM1温度 ℃
        public float TemperatureLaser1;                  // 激光1温度 ℃
        public float TemperatureEmittingHeadLaser1;      // 激光发射头1温度 ℃
        public float TemperatureBeamCollector1;          // 光束收集器1温度 ℃
        public float TemperatureBeamReducerLens1;        // 缩束镜片1温度 ℃
        public float TemperatureBeamPickupMirror1;       // 拾束镜1温度 ℃
        public float TemperatureShutter;                 // 快门温度 ℃
        public float TemperatureLens4;                   // 镜片4温度 ℃
        public float TemperatureLens5;                   // 镜片5温度 ℃
        public float TemperatureLens6;                   // 镜片6温度 ℃
        public float TemperatureAOM2;                    // AOM2温度 ℃
        public float TemperatureLaser2;                  // 激光2温度 ℃
        public float TemperatureEmittingHeadLaser2;      // 激光发射头2温度 ℃
        public float TemperatureBeamCollector2;          // 光束收集器2温度 ℃
        public float TemperatureBeamReducerLens2;        // 缩束镜片2温度 ℃
        public float TemperatureBeamPickupMirror2;       // 拾束镜2温度 ℃
    }
}
