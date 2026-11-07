namespace oovv_ads_control.Config
{
    /// <summary>
    /// 应用级静态配置，对应 %LocalAppData%\oovv-ads-control\config\config.json。
    /// 只在启动时/使用时加载，写入频率很低（目前只有用户以后在设置页改连接参数时才会存）。
    /// 原名 AdsConfig——只装 ADS 连接参数时够用，现在加了雕刻文件目录这类非 ADS 专属的配置，
    /// 改成更通用的名字。
    /// </summary>
    public sealed class AppConfig
    {
        public string AmsNetId { get; set; } = "192.168.0.169.1.1";

        public int Port { get; set; } = 851;

        /// <summary>
        /// 雕刻文件所在目录，UNC 路径（如 \\NAS\CarveFiles）。雕刻页文件名列点击弹出的文件选择器
        /// 以这个目录为起始位置，见 EngraveViewModel.EditFileName。
        /// </summary>
        public string EngraveFilesFolder { get; set; } = string.Empty;
    }
}
