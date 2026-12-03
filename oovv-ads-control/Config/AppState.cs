namespace oovv_ads_control.Config
{
    /// <summary>
    /// Roll 页（版辊尺寸编辑）需要跨重启记住的手输值，对应 GVL.ADSData.CylinderEdit 里的 Set* 字段。
    /// 注意这不是权威数据源——权威值永远在 PLC 里，这份只是"HMI 本地最后一次看到的值"，
    /// 用于刚启动、还没连上 PLC 的那一小段时间给用户看一个参考值，连上之后会被 PLC 推送覆盖。
    /// </summary>
    public sealed record RollState
    {
        public float? SetPerimeter { get; init; }

        public float? SetLength { get; init; }

        public float? SetLineSpeed { get; init; }

        public float? SetRotateSpeed { get; init; }
    }

    /// <summary>
    /// Init 页（轴初始化）需要跨重启记住的手输值，对应 GVL.gPersistentVar.Motion.ManualSpeedAxisX/Y/Z
    /// （X/Y/Z 三轴手动设置速度，变量表 V1.1 新增，跟 GVL.ADSData.MotionInit 不是同一个成员，
    /// 没有整包推送，只能单独 ReadAsync/WriteAsync）。ManualLineSpeedAxisY 是 Y 轴线速度手动设置的
    /// 占位字段（变量表里还没有对应符号，见 PlcVariables.GPersistentVar.Motion.ManualLineSpeedAxisY）。
    /// 同 RollState，不是权威数据源。
    /// </summary>
    public sealed record InitState
    {
        public float? ManualSpeedAxisX { get; init; }

        public float? ManualSpeedAxisY { get; init; }

        public float? ManualLineSpeedAxisY { get; init; }

        public float? ManualSpeedAxisZ { get; init; }
    }

    /// <summary>
    /// 系统调试页·焦距测试的手输值，对应 FocusTestKindDefinition.BuildFields 里真正可编辑的字段
    /// （只读展示的版辊长度/周长不在这里）。同 RollState，不是权威数据源，只是"HMI 本地最后一次
    /// 手输的值"，重启后用来回显。
    /// </summary>
    public sealed record FocusTestState
    {
        public double? W1 { get; init; }
        public double? Hz1 { get; init; }
        public double? Ns1 { get; init; }
        public double? W2 { get; init; }
        public double? Hz2 { get; init; }
        public double? Ns2 { get; init; }
        public int? TLaser { get; init; }
        public double? Gap { get; init; }
        public double? Step { get; init; }
        public double? Count { get; init; }
        public double? X { get; init; }
        public double? Y { get; init; }
        public double? Mps { get; init; }
        public double? Rpm { get; init; }
        public double? Dx { get; init; }
        public double? Dy { get; init; }
        public string? File { get; init; }
    }

    /// <summary>系统调试页·Offset 测试的手输值，对应 OffsetTestKindDefinition.BuildFields。</summary>
    public sealed record OffsetTestState
    {
        public double? W1 { get; init; }
        public double? Hz1 { get; init; }
        public double? Ns1 { get; init; }
        public double? W2 { get; init; }
        public double? Hz2 { get; init; }
        public double? Ns2 { get; init; }
        public double? Step { get; init; }
        public double? Count { get; init; }
        public double? X { get; init; }
        public double? Y { get; init; }
        public double? Mps { get; init; }
        public double? Rpm { get; init; }
        public double? Dx { get; init; }
        public double? Dy { get; init; }
        public string? File { get; init; }
    }

    /// <summary>系统调试页·延迟测试的手输值，对应 DelayTestKindDefinition.BuildFields。</summary>
    public sealed record DelayTestState
    {
        public double? W1 { get; init; }
        public double? Hz1 { get; init; }
        public double? Ns1 { get; init; }
        public double? W2 { get; init; }
        public double? Hz2 { get; init; }
        public double? Ns2 { get; init; }
        public double? Start { get; init; }
        public double? Step { get; init; }
        public double? Count { get; init; }
        public double? X { get; init; }
        public double? Y { get; init; }
        public double? Mps { get; init; }
        public double? Rpm { get; init; }
        public string? File { get; init; }
    }

    /// <summary>系统调试页·拖影测试的手输值，对应 TailingTestKindDefinition.BuildFields。</summary>
    public sealed record TailingTestState
    {
        public double? TW1 { get; init; }
        public double? THz1 { get; init; }
        public double? TNs1 { get; init; }
        public double? TW2 { get; init; }
        public double? THz2 { get; init; }
        public double? TNs2 { get; init; }
        public int? TLaser { get; init; }
        public double? X { get; init; }
        public double? Y { get; init; }
        public double? Mps { get; init; }
        public double? Rpm { get; init; }
        public double? Dx { get; init; }
        public double? Dy { get; init; }
        public string? File { get; init; }
    }

    /// <summary>
    /// 系统调试页需要跨重启记住的手输值。四种测试模式（焦距/Offset/延迟/拖影）运行时各自持有一份
    /// 独立的 TestConfig 实例、互不共享（见 TestConfig 类注释），这里的四个子结构跟运行时实例
    /// 一一对应，只存该模式真正可编辑的字段——不可编辑/只读展示的字段不在这四个结构里。
    /// </summary>
    public sealed record DebugState
    {
        public FocusTestState Focus { get; init; } = new();

        public OffsetTestState Offset { get; init; } = new();

        public DelayTestState Delay { get; init; } = new();

        public TailingTestState Tailing { get; init; } = new();
    }

    /// <summary>
    /// 程序运行时状态的根对象，对应 %LocalAppData%\oovv-ads-control\state\app-state.json。
    /// 不可变（record + init）：改动一律通过 AppStateService.Update 生成新的一份再整体替换引用，
    /// 读的人（AppStateService.Current）直接拿引用用，不用加锁、不用担心被其它线程改到一半。
    /// 以后别的页面要记状态，照着 RollState 的样子加一个新的 XxxState 属性进来即可。
    /// </summary>
    public sealed record AppState
    {
        /// <summary>最后选择的本机界面模式，不作为设备模式确认。</summary>
        public oovv_ads_control.Models.AdsData.CylinderModuleType EngravingUiMode { get; init; }
            = oovv_ads_control.Models.AdsData.CylinderModuleType.Direct;

        public RollState Roll { get; init; } = new();

        public InitState Init { get; init; } = new();

        public DebugState Debug { get; init; } = new();
    }
}
