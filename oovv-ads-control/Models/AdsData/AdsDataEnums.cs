namespace oovv_ads_control.Models.AdsData
{
    /// <summary>
    /// 对应变量表 GVL.ADSData.SystemSet.CylinderModule（UINT）。
    /// 底层是 TwinCAT UINT（16 位无符号），marshal 成 ushort。
    /// </summary>
    public enum CylinderModuleType : ushort
    {
        Rubber = 1,   // 黑胶
        Direct = 2,   // 直雕
        Ceramic = 3,  // 陶瓷
    }

    /// <summary>
    /// 对应变量表 GVL.ADSData.CarveItem.EngravingFileParameter.LaserPriority（UINT）。
    /// </summary>
    public enum LaserPriorityType : ushort
    {
        Laser1 = 1, // 1#激光
        Laser2 = 2, // 2#激光
    }
}
