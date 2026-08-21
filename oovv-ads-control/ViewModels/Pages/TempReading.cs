namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式·监测页温度表格的一行，对应原型 MON_TEMP 数组里的一项 + 固定的 10~40°C 报警范围
    /// （原型里 Low/High 是写死的 10.0/40.0，不是每行各自不同）。纯只读展示，数值不会变，
    /// 不需要 INotifyPropertyChanged。
    /// </summary>
    public sealed record TempReading(string Name, double Value, double Low, double High)
    {
        /// <summary>超出 Low~High 范围，对应原型 table.mon td.bad 的标红条件。</summary>
        public bool IsBad => Value < Low || Value > High;
    }
}
