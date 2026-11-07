namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 系统调试页一种测试模式自己的一份参数存储，对应原型 state.test.cfg——但原型四种模式共用一个
    /// cfg，本项目改成每种模式（DebugViewModel 里 _focusCfg/_offsetCfg/_delayCfg/_tailingCfg）
    /// 各自持有独立实例，互不共享，切换 tab 不会带出别的模式上次改过的值。纯数据类，不需要通知——
    /// 界面上真正绑定显示的是 TestField.Value，这里只是 TestField 编辑弹窗读写的落地存储。
    /// 初始值照抄原型 cfg 对象字面量。
    /// </summary>
    public sealed class TestConfig
    {
        /// <summary>正在编辑激光1还是激光2，只有单激光测试（焦距/拖影）用，Offset/延迟忽略。</summary>
        public int TLaser { get; set; } = 1;

        public double W1 { get; set; } = 90;
        public double Hz1 { get; set; } = 1300;
        public double Ns1 { get; set; } = 120;

        public double W2 { get; set; } = 90;
        public double Hz2 { get; set; } = 1300;
        public double Ns2 { get; set; } = 120;

        /// <summary>拖影测试·激光1 功率/频率/脉宽。</summary>
        public double TW1 { get; set; } = 90;
        public double THz1 { get; set; } = 1300;
        public double TNs1 { get; set; } = 120;

        /// <summary>拖影测试·激光2 功率/频率/脉宽。</summary>
        public double TW2 { get; set; } = 80;
        public double THz2 { get; set; } = 1200;
        public double TNs2 { get; set; } = 110;

        public double Start { get; set; } = 11.85;
        public double Step { get; set; } = 50;
        public double Count { get; set; } = 7;

        public double X { get; set; } = 36.4;
        public double Y { get; set; } = 20.0;
        public double Gap { get; set; } = 7.05;

        public double Dx { get; set; } = 2540;
        public double Dy { get; set; } = 2540;
        public double Rpm { get; set; } = 611.7;
        public double Mps { get; set; } = 8.0;

        public string File { get; set; } = "###2540CS.tif";
    }
}
