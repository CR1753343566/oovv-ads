using oovv_ads_control.Models.AdsData;

namespace oovv_ads_control.Config
{
    /// <summary>
    /// 雕刻文件表格一行的可持久化快照，对应 ViewModels/Pages/EngraveFileRow.cs 的可保存字段。
    /// IsGroupSecond 不在这里——那是派生字段，加载后由 EngraveViewModel.RecomputeGroupFlags 重新算出来，
    /// 不需要也不应该落盘（避免哪天算法变了，磁盘上存的旧值反而带偏新逻辑）。
    /// </summary>
    public sealed class EngraveFileRowData
    {
        public int Index { get; set; }
        public string FileName { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public double FocusStep { get; set; }
        public bool Seamless { get; set; }
        public bool Interleave { get; set; }
        public double Dx { get; set; }
        public double Dy { get; set; }
        public double Rpm { get; set; }
        public bool TwoLaser { get; set; }
        public LaserPriorityType Laser { get; set; } = LaserPriorityType.Laser1;
        public double PowerW { get; set; }
        public double FreqKHz { get; set; }
        public double PulseNs { get; set; }
        public bool Spiral { get; set; }
        public bool Pause { get; set; }

        /// <summary>
        /// 纯粹方便人眼看 JSON 用：同一个双光组的两行给同一个编号，单光层/暂停行是 null。
        /// 只在保存时由 EngraveViewModel.BuildSaveData 算出来写进去，加载时不读取这个字段——
        /// 真正判断"哪两行是一组"依然靠 TwoLaser + 数组里物理相邻（Assets/雕刻文件表.md R1.1
        /// 本来就是"相邻"定义的组，不是"ID"定义的组），这里只是加一份人读的旁注，不是第二个真相来源。
        /// </summary>
        public int? GroupId { get; set; }
    }
}
