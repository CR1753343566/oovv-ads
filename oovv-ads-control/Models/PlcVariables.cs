using oovv_ads_control.Models.AdsData;
using oovv_ads_control.Models.ReadStatus;

namespace oovv_ads_control.Models
{
    /// <summary>
    /// 全项目已知 PLC 变量的目录，符号路径只在这里出现一次。
    /// 目录结构照着 bnct_plc/DUTs 的文件夹分：ReadStatus 对应 DUTs/Read_Status_Struct。
    /// 新增一个变量就在这里加一个静态字段，其它地方引用 PlcVariables.XXX，不要再手写字符串。
    /// </summary>
    public static class PlcVariables
    {
        /// <summary>对应 bnct_plc/DUTs/Read_Status_Struct，挂在 Call_Values_To_PC 这个全局 PROGRAM 底下。</summary>
        public static class ReadStatus
        {
            public static readonly PlcVariable<ReadBlVac3ValuesToPcStruct> BLVac3 =
                new("Call_Values_To_PC.Read_BLVac3_Values_To_PC.S_BLVac3Values_To_PC");
        }

        /// <summary>独立的 GVL_TCSSys 全局 PROGRAM，不挂在 Call_Values_To_PC 底下。</summary>
        public static readonly PlcVariable<TcssysStruct> TcsSys = new("GVL_TCSSys.TCSSys");

        /// <summary>
        /// 对应 bnct_plc/POUs/Com_StripperEleMach.TcPOU——这是个独立 PROGRAM，字段是打平的 REAL/BOOL，
        /// 没有走 DUTs 里的 Com_StripperEleMach_Struct，符号路径直接是 Com_StripperEleMach.字段名。
        /// </summary>
        public static class StripperEleMach
        {
            public static readonly PlcVariable<float> AbPosAxis1 = new("Com_StripperEleMach.fEM_C_AbPos_Axis1");
        }

        /// <summary>
        /// 对应"滚筒激光雕刻系统HMI&amp;PLC ADS通讯变量表V1.0.xlsx" Sheet1，符号路径统一以
        /// GVL.ADSData 开头，往下按变量表的分组（对应 ShellViewModel 里的六个页面）组织：
        /// MotionInit → Init 页，CylinderEdit → Roll 页，CarveItem → Engrave 页，
        /// SystemSet → Settings 页，SystemDebug → Debug 页，ServiceMode → Service 页。
        ///
        /// 每个分组分两部分登记：
        /// 1. 如果该分组的 PLC 结构体从头到尾都是 BOOL/REAL/UINT（不含 STRING），就在
        ///    Models/AdsData 下建一个整体 struct，这里登记一条 PlcVariable&lt;TStruct&gt;，
        ///    页面用 PlcNotificationService.Subscribe 订阅一次，所有字段随连接推送；
        /// 2. 该分组里"HMI 会写"的字段（含所有 STRING 字段——STRING 是引用类型，含它的结构体
        ///    没法用于 Subscribe 的 MemoryMarshal.Read，只能单独读写），登记成单个
        ///    PlcVariable&lt;T&gt;，配合 PlcVariableService.ReadAsync/WriteAsync 按需读写。
        ///
        /// SystemDebug 下的四个测试子页（FocusTest/OffsetTest/DelayTest/SmearTest）本质是
        /// "填参数表单再下发"，且大多数子结构里都混了 STRING 字段，统一不建 struct，
        /// 全部字段（含只读状态位）都在这里登记成单个 PlcVariable&lt;T&gt;，页面自己决定何时
        /// ReadAsync 刷新、何时 WriteAsync 下发。
        ///
        /// 变量表第 83-106 行（SystemSet 下的水流量×8/氧气压力×8/压缩空气压力×8）源表格里
        /// 变量名称是空的（只写到 "...WaterFlow." 就结束，变量说明是"后续更新"），暂时没有登记，
        /// 等变量表补齐字段名后再加。
        /// </summary>
        public static class AdsData
        {
            /// <summary>Init 页整包订阅：GVL.ADSData.MotionInit，全部 26 个字段。</summary>
            public static readonly PlcVariable<MotionInitStatusStruct> MotionInitStatus =
                new("GVL.ADSData.MotionInit");

            /// <summary>Roll 页整包订阅：GVL.ADSData.CylinderEdit，全部 17 个字段。</summary>
            public static readonly PlcVariable<CylinderEditStatusStruct> CylinderEditStatus =
                new("GVL.ADSData.CylinderEdit");

            /// <summary>
            /// Engrave 页部分订阅：只读 GVL.ADSData.CarveItem 开头的 11 个字段（Ready + 4 个 Set +
            /// 6 个 Actual），size 传 CarveItemStatusStruct 的大小——不是 CarveItem 的全部内容，
            /// 详见 CarveItemStatusStruct 的类型注释。
            /// </summary>
            public static readonly PlcVariable<CarveItemStatusStruct> CarveItemStatus =
                new("GVL.ADSData.CarveItem");

            /// <summary>
            /// Engrave 页部分订阅之二：EngravingFileParameter 里除 FileName(STRING) 之外的 10 个字段，
            /// 从 .X 这个符号开始连续订一段，见 CarveItemFileParameterStruct 的类型注释。
            /// </summary>
            public static readonly PlcVariable<CarveItemFileParameterStruct> CarveItemFileParameterStatus =
                new("GVL.ADSData.CarveItem.EngravingFileParameter.X");

            /// <summary>
            /// Engrave 页部分订阅之三：CarveItem 尾部 5 个命令/状态字段，从 .EnableStartCarve 开始
            /// 连续订一段，见 CarveItemCommandStatusStruct 的类型注释。
            /// </summary>
            public static readonly PlcVariable<CarveItemCommandStatusStruct> CarveItemCommandStatus =
                new("GVL.ADSData.CarveItem.EnableStartCarve");

            /// <summary>Settings 页整包订阅：GVL.ADSData.SystemSet，Ready/激光激活/版辊类型/8路温度。</summary>
            public static readonly PlcVariable<SystemSetStatusStruct> SystemSetStatus =
                new("GVL.ADSData.SystemSet");

            /// <summary>Service 页"气压&amp;水流量&amp;温度"整包订阅：GVL.ADSData.ServiceMode.PFT，24 个只读字段。</summary>
            public static readonly PlcVariable<ServiceModePftStruct> ServiceModePft =
                new("GVL.ADSData.ServiceMode.PFT");

            /// <summary>Init 页会写的命令位，值仍从 MotionInitStatus 整包里读。</summary>
            public static class MotionInit
            {
                public static readonly PlcVariable<bool> InitCommandAxisX = new("GVL.ADSData.MotionInit.InitCommandAxisX");
                public static readonly PlcVariable<bool> InitCommandAxisY = new("GVL.ADSData.MotionInit.InitCommandAxisY");
                public static readonly PlcVariable<bool> InitCommandAxisZ = new("GVL.ADSData.MotionInit.InitCommandAxisZ");

                /// <summary>V1.1 变量表改名：V1.0 是 HomeCommandAllAxis（所有轴寻零命令），现在是"所有轴回零位命令"。</summary>
                public static readonly PlcVariable<bool> ZeroCommandAllAxis = new("GVL.ADSData.MotionInit.ZeroCommandAllAxis");
                public static readonly PlcVariable<bool> MoveLeftXAxis = new("GVL.ADSData.MotionInit.MoveLeftXAxis");
                public static readonly PlcVariable<bool> MoveRightXAxis = new("GVL.ADSData.MotionInit.MoveRightXAxis");
                public static readonly PlcVariable<bool> MoveClockwiseYAxis = new("GVL.ADSData.MotionInit.MoveClockwiseYAxis");
                public static readonly PlcVariable<bool> MoveAnticlockwiseYAxis = new("GVL.ADSData.MotionInit.MoveAnticlockwiseYAxis");
                public static readonly PlcVariable<bool> MoveBackwardZAxis = new("GVL.ADSData.MotionInit.MoveBackwardZAxis");
                public static readonly PlcVariable<bool> MoveForwardZAxis = new("GVL.ADSData.MotionInit.MoveForwardZAxis");
            }

            /// <summary>Roll 页会写的设置量/命令位，值仍从 CylinderEditStatus 整包里读。</summary>
            public static class CylinderEdit
            {
                public static readonly PlcVariable<float> SetPerimeter = new("GVL.ADSData.CylinderEdit.SetPerimeter");
                public static readonly PlcVariable<float> SetLength = new("GVL.ADSData.CylinderEdit.SetLength");
                public static readonly PlcVariable<float> SetLineSpeed = new("GVL.ADSData.CylinderEdit.SetLineSpeed");
                public static readonly PlcVariable<float> SetRotateSpeed = new("GVL.ADSData.CylinderEdit.SetRotateSpeed");
                public static readonly PlcVariable<bool> StartCheck = new("GVL.ADSData.CylinderEdit.StartCheck");
                public static readonly PlcVariable<bool> PerimeterCheck = new("GVL.ADSData.CylinderEdit.PerimeterCheck");
                public static readonly PlcVariable<bool> RunOutCheck = new("GVL.ADSData.CylinderEdit.RunOutCheck");
            }

            /// <summary>
            /// Engrave 页。SetXxx 四项是 CarveItemStatus 开头 11 个字段里"读写"的那部分，
            /// 其余（EnableStartCarve...WorkStatus）在 CarveItem 结构体里排在 EngravingFileParameter
            /// 之后，不在 CarveItemStatus 订阅范围内，只能单独 Read/Write。
            /// </summary>
            public static class CarveItem
            {
                public static readonly PlcVariable<float> SetPerimeter = new("GVL.ADSData.CarveItem.SetPerimeter");
                public static readonly PlcVariable<float> SetLength = new("GVL.ADSData.CarveItem.SetLength");
                public static readonly PlcVariable<float> SetLineSpeed = new("GVL.ADSData.CarveItem.SetLineSpeed");
                public static readonly PlcVariable<float> SetRotateSpeed = new("GVL.ADSData.CarveItem.SetRotateSpeed");

                /// <summary>可执行开始雕刻（只读）。</summary>
                public static readonly PlcVariable<bool> EnableStartCarve = new("GVL.ADSData.CarveItem.EnableStartCarve");
                /// <summary>可执行取消雕刻（只读）。</summary>
                public static readonly PlcVariable<bool> EnableCancelCarve = new("GVL.ADSData.CarveItem.EnableCancelCarve");
                /// <summary>开始雕刻命令：写 1 开始。</summary>
                public static readonly PlcVariable<bool> StartCarve = new("GVL.ADSData.CarveItem.StartCarve");
                /// <summary>取消雕刻命令：写 1 取消。</summary>
                public static readonly PlcVariable<bool> CancelCarve = new("GVL.ADSData.CarveItem.CancelCarve");
                /// <summary>
                /// 雕刻状态信息。变量表原文："暂无定义，后续提供详细状态索引文本对应表"——
                /// 目前只能当作 ushort 读，等 PLC 侧给出状态索引表后再改成枚举。
                /// </summary>
                public static readonly PlcVariable<ushort> WorkStatus = new("GVL.ADSData.CarveItem.WorkStatus");

                /// <summary>雕刻文件参数表单：操作员填好后整体下发，全部字段单独 Read/Write。</summary>
                public static class EngravingFileParameter
                {
                    public static readonly PlcVariable<string> FileName = new("GVL.ADSData.CarveItem.EngravingFileParameter.FileName");
                    public static readonly PlcVariable<float> X = new("GVL.ADSData.CarveItem.EngravingFileParameter.X");
                    public static readonly PlcVariable<float> Y = new("GVL.ADSData.CarveItem.EngravingFileParameter.Y");
                    public static readonly PlcVariable<float> FocusStep = new("GVL.ADSData.CarveItem.EngravingFileParameter.FocusStep");
                    /// <summary>0 - 无缝接，1 - 缝接。</summary>
                    public static readonly PlcVariable<bool> SeamlessJoint = new("GVL.ADSData.CarveItem.EngravingFileParameter.SeamlessJoint");
                    /// <summary>0 - 无蛙跳，1 - 蛙跳。</summary>
                    public static readonly PlcVariable<bool> Jump = new("GVL.ADSData.CarveItem.EngravingFileParameter.Jump");
                    public static readonly PlcVariable<float> XResolution = new("GVL.ADSData.CarveItem.EngravingFileParameter.XResolution");
                    public static readonly PlcVariable<float> YResolution = new("GVL.ADSData.CarveItem.EngravingFileParameter.YResolution");
                    public static readonly PlcVariable<float> SpindleSpeed = new("GVL.ADSData.CarveItem.EngravingFileParameter.SpindleSpeed");
                    /// <summary>0 - 无双光，1 - 双光。</summary>
                    public static readonly PlcVariable<bool> DualLaser = new("GVL.ADSData.CarveItem.EngravingFileParameter.DualLaser");
                    public static readonly PlcVariable<LaserPriorityType> LaserPriority = new("GVL.ADSData.CarveItem.EngravingFileParameter.LaserPriority");
                }
            }

            /// <summary>Settings 页会写的字段，值仍从 SystemSetStatus 整包里读。</summary>
            public static class SystemSet
            {
                public static readonly PlcVariable<bool> EnableLaser1 = new("GVL.ADSData.SystemSet.EnableLaser1");
                public static readonly PlcVariable<bool> EnableLaser2 = new("GVL.ADSData.SystemSet.EnableLaser2");
                public static readonly PlcVariable<CylinderModuleType> CylinderModule = new("GVL.ADSData.SystemSet.CylinderModule");

                // TODO: WaterFlow / O2Pressure / AirPressure 各 8 项，变量表未给出具体字段名，待补齐。
            }

            /// <summary>
            /// Debug 页四个测试子表单。每个子表单本质是"填参数 → 下发 → 查看/挑选最佳值"，
            /// 且大多混了 STRING 字段，所以不建整体 struct，字段全部单独登记。
            /// </summary>
            public static class SystemDebug
            {
                /// <summary>可执行系统调试（只读）：GVL.ADSData.SystemDebug.Ready。</summary>
                public static readonly PlcVariable<bool> Ready = new("GVL.ADSData.SystemDebug.Ready");

                public static class FocusTest
                {
                    private const string Prefix = "GVL.ADSData.SystemDebug.FocusTest.";

                    public static readonly PlcVariable<string> FileName = new(Prefix + "FileName");
                    public static readonly PlcVariable<float> FocusValue = new(Prefix + "FocusValue");
                    public static readonly PlcVariable<float> FocusStepValue = new(Prefix + "FocusStepValue");
                    public static readonly PlcVariable<ushort> TestNumber = new(Prefix + "TestNumber");
                    public static readonly PlcVariable<float> CarveStartPositionX = new(Prefix + "CarveStartPositionX");
                    public static readonly PlcVariable<float> CarveStartPositionY = new(Prefix + "CarveStartPositionY");
                    public static readonly PlcVariable<float> CarveResolutionX = new(Prefix + "CarveResolutionX");
                    public static readonly PlcVariable<float> CarveResolutionY = new(Prefix + "CarveResolutionY");
                    public static readonly PlcVariable<float> PowerLaser1 = new(Prefix + "PowerLaser1");
                    public static readonly PlcVariable<float> FreqLaser1 = new(Prefix + "FreqLaser1");
                    public static readonly PlcVariable<float> PulseLaser1 = new(Prefix + "PulseLaser1");
                    public static readonly PlcVariable<float> PowerLaser2 = new(Prefix + "PowerLaser2");
                    public static readonly PlcVariable<float> FreqLaser2 = new(Prefix + "FreqLaser2");
                    public static readonly PlcVariable<float> PulseLaser2 = new(Prefix + "PulseLaser2");
                    public static readonly PlcVariable<float> CylinderLength = new(Prefix + "CylinderLength");
                    public static readonly PlcVariable<float> CylinderPerimeter = new(Prefix + "CylinderPerimeter");
                    public static readonly PlcVariable<bool> EnableStartCarveTest = new(Prefix + "EnableStartCarveTest");
                    public static readonly PlcVariable<bool> EnableCancelCarveTest = new(Prefix + "EnableCancelCarveTest");
                    public static readonly PlcVariable<bool> StartCarveTest = new(Prefix + "StartCarveTest");
                    public static readonly PlcVariable<bool> CancelCarveTest = new(Prefix + "CancelCarveTest");
                    public static readonly PlcVariable<float> BestFocusValue1 = new(Prefix + "BestFocusValue1");
                    public static readonly PlcVariable<float> BestFocusValue2 = new(Prefix + "BestFocusValue2");
                    public static readonly PlcVariable<float> BestFocusValue3 = new(Prefix + "BestFocusValue3");
                    public static readonly PlcVariable<float> BestFocusValue4 = new(Prefix + "BestFocusValue4");
                    public static readonly PlcVariable<float> BestFocusValue5 = new(Prefix + "BestFocusValue5");
                    public static readonly PlcVariable<float> BestFocusValue6 = new(Prefix + "BestFocusValue6");
                    public static readonly PlcVariable<float> BestFocusValue7 = new(Prefix + "BestFocusValue7");
                    public static readonly PlcVariable<float> BestFocusValue8 = new(Prefix + "BestFocusValue8");
                    public static readonly PlcVariable<float> BestFocusValue9 = new(Prefix + "BestFocusValue9");
                    public static readonly PlcVariable<bool> SelectBestFocusValue1 = new(Prefix + "SelectBestFocusValue1");
                    public static readonly PlcVariable<bool> SelectBestFocusValue2 = new(Prefix + "SelectBestFocusValue2");
                    public static readonly PlcVariable<bool> SelectBestFocusValue3 = new(Prefix + "SelectBestFocusValue3");
                    public static readonly PlcVariable<bool> SelectBestFocusValue4 = new(Prefix + "SelectBestFocusValue4");
                    public static readonly PlcVariable<bool> SelectBestFocusValue5 = new(Prefix + "SelectBestFocusValue5");
                    public static readonly PlcVariable<bool> SelectBestFocusValue6 = new(Prefix + "SelectBestFocusValue6");
                    public static readonly PlcVariable<bool> SelectBestFocusValue7 = new(Prefix + "SelectBestFocusValue7");
                    public static readonly PlcVariable<bool> SelectBestFocusValue8 = new(Prefix + "SelectBestFocusValue8");
                    public static readonly PlcVariable<bool> SelectBestFocusValue9 = new(Prefix + "SelectBestFocusValue9");
                    public static readonly PlcVariable<bool> EnableEnsureFocusValue = new(Prefix + "EnableEnsureFocusValue");
                    public static readonly PlcVariable<bool> EnsureFocusValue = new(Prefix + "EnsureFocusValue");
                }

                public static class OffsetTest
                {
                    private const string Prefix = "GVL.ADSData.SystemDebug.OffsetTest.";

                    public static readonly PlcVariable<float> PowerLaser1 = new(Prefix + "PowerLaser1");
                    public static readonly PlcVariable<float> FreqLaser1 = new(Prefix + "FreqLaser1");
                    public static readonly PlcVariable<float> PulseLaser1 = new(Prefix + "PulseLaser1");
                    public static readonly PlcVariable<float> PowerLaser2 = new(Prefix + "PowerLaser2");
                    public static readonly PlcVariable<float> FreqLaser2 = new(Prefix + "FreqLaser2");
                    public static readonly PlcVariable<float> PulseLaser2 = new(Prefix + "PulseLaser2");
                    public static readonly PlcVariable<float> CarveStartPositionX = new(Prefix + "CarveStartPositionX");
                    public static readonly PlcVariable<float> CarveStartPositionY = new(Prefix + "CarveStartPositionY");
                    /// <summary>变量表此处数据类型是 REAL（其余三个测试子表单的 TestNumber 也一样，唯独 FocusTest 是 UINT，照原表如实登记）。</summary>
                    public static readonly PlcVariable<float> TestNumber = new(Prefix + "TestNumber");
                    public static readonly PlcVariable<float> StepValue = new(Prefix + "StepValue");
                    public static readonly PlcVariable<string> EngravingFile = new(Prefix + "EngravingFile");
                    public static readonly PlcVariable<float> CarveResolutionX = new(Prefix + "CarveResolutionX");
                    public static readonly PlcVariable<float> CarveResolutionY = new(Prefix + "CarveResolutionY");
                    public static readonly PlcVariable<float> RotateSpeed = new(Prefix + "RotateSpeed");
                    public static readonly PlcVariable<float> LineSpeed = new(Prefix + "LineSpeed");
                    public static readonly PlcVariable<float> CylinderLength = new(Prefix + "CylinderLength");
                    public static readonly PlcVariable<float> CylinderPerimeter = new(Prefix + "CylinderPerimeter");
                    public static readonly PlcVariable<bool> EnableStartTest = new(Prefix + "EnableStartTest");
                    public static readonly PlcVariable<bool> StartTest = new(Prefix + "StartTest");
                    public static readonly PlcVariable<float> BestOffsetValue1 = new(Prefix + "BestOffsetValue1");
                    public static readonly PlcVariable<float> BestOffsetValue2 = new(Prefix + "BestOffsetValue2");
                    public static readonly PlcVariable<float> BestOffsetValue3 = new(Prefix + "BestOffsetValue3");
                    public static readonly PlcVariable<float> BestOffsetValue4 = new(Prefix + "BestOffsetValue4");
                    public static readonly PlcVariable<float> BestOffsetValue5 = new(Prefix + "BestOffsetValue5");
                    public static readonly PlcVariable<float> BestOffsetValue6 = new(Prefix + "BestOffsetValue6");
                    public static readonly PlcVariable<float> BestOffsetValue7 = new(Prefix + "BestOffsetValue7");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue1 = new(Prefix + "SelectBestOffsetValue1");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue2 = new(Prefix + "SelectBestOffsetValue2");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue3 = new(Prefix + "SelectBestOffsetValue3");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue4 = new(Prefix + "SelectBestOffsetValue4");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue5 = new(Prefix + "SelectBestOffsetValue5");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue6 = new(Prefix + "SelectBestOffsetValue6");
                    public static readonly PlcVariable<bool> SelectBestOffsetValue7 = new(Prefix + "SelectBestOffsetValue7");
                    public static readonly PlcVariable<bool> EnableEnsureOffsetValue = new(Prefix + "EnableEnsureOffsetValue");
                    public static readonly PlcVariable<bool> EnsureOffsetValue = new(Prefix + "EnsureOffsetValue");
                }

                public static class DelayTest
                {
                    private const string Prefix = "GVL.ADSData.SystemDebug.DelayTest.";

                    public static readonly PlcVariable<float> InitValue = new(Prefix + "InitValue");
                    public static readonly PlcVariable<float> StepValue = new(Prefix + "StepValue");
                    public static readonly PlcVariable<float> TestNumber = new(Prefix + "TestNumber");
                    public static readonly PlcVariable<float> CarveStartPositionX = new(Prefix + "CarveStartPositionX");
                    public static readonly PlcVariable<float> CarveStartPositionY = new(Prefix + "CarveStartPositionY");
                    public static readonly PlcVariable<float> PowerLaser1 = new(Prefix + "PowerLaser1");
                    public static readonly PlcVariable<float> FreqLaser1 = new(Prefix + "FreqLaser1");
                    public static readonly PlcVariable<float> PulseLaser1 = new(Prefix + "PulseLaser1");
                    public static readonly PlcVariable<float> PowerLaser2 = new(Prefix + "PowerLaser2");
                    public static readonly PlcVariable<float> FreqLaser2 = new(Prefix + "FreqLaser2");
                    public static readonly PlcVariable<float> PulseLaser2 = new(Prefix + "PulseLaser2");
                    public static readonly PlcVariable<float> CylinderLength = new(Prefix + "CylinderLength");
                    public static readonly PlcVariable<float> CylinderPerimeter = new(Prefix + "CylinderPerimeter");
                    public static readonly PlcVariable<bool> EnableStartDelayTest = new(Prefix + "EnableStartDelayTest");
                    public static readonly PlcVariable<bool> EnableCancelDelayTest = new(Prefix + "EnableCancelDelayTest");
                    public static readonly PlcVariable<bool> StartDelayTest = new(Prefix + "StartDelayTest");
                    public static readonly PlcVariable<bool> CancelDelayTest = new(Prefix + "CancelDelayTest");
                    public static readonly PlcVariable<bool> SelectBestDelayValue1 = new(Prefix + "SelectBestDelayValue1");
                    public static readonly PlcVariable<bool> SelectBestDelayValue2 = new(Prefix + "SelectBestDelayValue2");
                    public static readonly PlcVariable<bool> SelectBestDelayValue3 = new(Prefix + "SelectBestDelayValue3");
                    public static readonly PlcVariable<bool> SelectBestDelayValue4 = new(Prefix + "SelectBestDelayValue4");
                    public static readonly PlcVariable<bool> SelectBestDelayValue5 = new(Prefix + "SelectBestDelayValue5");
                    public static readonly PlcVariable<bool> SelectBestDelayValue6 = new(Prefix + "SelectBestDelayValue6");
                    public static readonly PlcVariable<bool> SelectBestDelayValue7 = new(Prefix + "SelectBestDelayValue7");
                    public static readonly PlcVariable<bool> EnableEnsureDelayValue = new(Prefix + "EnableEnsureDelayValue");
                    public static readonly PlcVariable<bool> EnsureDelayValue = new(Prefix + "EnsureDelayValue");
                }

                public static class SmearTest
                {
                    private const string Prefix = "GVL.ADSData.SystemDebug.SmearTest.";

                    public static readonly PlcVariable<float> PowerLaser1 = new(Prefix + "PowerLaser1");
                    public static readonly PlcVariable<float> FreqLaser1 = new(Prefix + "FreqLaser1");
                    public static readonly PlcVariable<float> PulseLaser1 = new(Prefix + "PulseLaser1");
                    public static readonly PlcVariable<float> PowerLaser2 = new(Prefix + "PowerLaser2");
                    public static readonly PlcVariable<float> FreqLaser2 = new(Prefix + "FreqLaser2");
                    public static readonly PlcVariable<float> PulseLaser2 = new(Prefix + "PulseLaser2");
                    public static readonly PlcVariable<float> CarveStartPositionX = new(Prefix + "CarveStartPositionX");
                    public static readonly PlcVariable<float> CarveStartPositionY = new(Prefix + "CarveStartPositionY");
                    public static readonly PlcVariable<float> TestNumber = new(Prefix + "TestNumber");
                    public static readonly PlcVariable<float> StepValue = new(Prefix + "StepValue");
                    public static readonly PlcVariable<string> EngravingFile = new(Prefix + "EngravingFile");
                    public static readonly PlcVariable<float> CarveResolutionX = new(Prefix + "CarveResolutionX");
                    public static readonly PlcVariable<float> CarveResolutionY = new(Prefix + "CarveResolutionY");
                    public static readonly PlcVariable<float> RotateSpeed = new(Prefix + "RotateSpeed");
                    public static readonly PlcVariable<float> LineSpeed = new(Prefix + "LineSpeed");
                    public static readonly PlcVariable<float> CylinderLength = new(Prefix + "CylinderLength");
                    public static readonly PlcVariable<float> CylinderPerimeter = new(Prefix + "CylinderPerimeter");
                    public static readonly PlcVariable<bool> EnableStartSmearTest = new(Prefix + "EnableStartSmearTest");
                    public static readonly PlcVariable<bool> EnableCancelSmearTest = new(Prefix + "EnableCancelSmearTest");
                    public static readonly PlcVariable<bool> StartSmearTest = new(Prefix + "StartSmearTest");
                    public static readonly PlcVariable<bool> CancelSmearTest = new(Prefix + "CancelSmearTest");
                }
            }

            /// <summary>
            /// Service 页。Ready 单独一个只读位；PFT（气压/水流量/温度）走上面的 ServiceModePft 整包订阅；
            /// MachineParaConfig.LaserCarriage 是一次性下发的机器参数配置表单，全部单独 Read/Write。
            /// </summary>
            public static class ServiceMode
            {
                /// <summary>可执行服务模式（只读）：GVL.ADSData.ServiceMode.Ready。</summary>
                public static readonly PlcVariable<bool> Ready = new("GVL.ADSData.ServiceMode.Ready");

                public static class MachineParaConfig
                {
                    public static class LaserCarriage
                    {
                        private const string Prefix = "GVL.ADSData.ServiceMode.MachineParaConfig.LaserCarriage.";

                        public static readonly PlcVariable<float> FastSpeedOpenedHood = new(Prefix + "FastSpeedOpenedHood");
                        public static readonly PlcVariable<float> MediumSpeed = new(Prefix + "MediumSpeed");
                        public static readonly PlcVariable<float> SlowSpeed = new(Prefix + "SlowSpeed");
                        public static readonly PlcVariable<float> Acceleration = new(Prefix + "Acceleration");
                        public static readonly PlcVariable<float> Deceleration = new(Prefix + "Deceleration");
                        public static readonly PlcVariable<float> QuickStopDeceleration = new(Prefix + "QuickStopDeceleration");
                        public static readonly PlcVariable<float> MaxStroke = new(Prefix + "MaxStroke");
                        public static readonly PlcVariable<float> CenterPosition = new(Prefix + "CenterPosition");
                        public static readonly PlcVariable<float> HomePosition = new(Prefix + "HomePosition");
                        public static readonly PlcVariable<float> MinSupportDistance = new(Prefix + "MinSupportDistance");
                        public static readonly PlcVariable<float> OffsetLaserCarriage = new(Prefix + "OffsetLaserCarriage");
                        public static readonly PlcVariable<float> OffsetLightSense = new(Prefix + "OffsetLightSense");
                        public static readonly PlcVariable<float> LeftParkPosition = new(Prefix + "LeftParkPosition");
                        public static readonly PlcVariable<float> RightParkPosition = new(Prefix + "RightParkPosition");
                        public static readonly PlcVariable<float> PositionWindow = new(Prefix + "PositionWindow");
                        public static readonly PlcVariable<float> LeftThreshold = new(Prefix + "LeftThreshold");
                        public static readonly PlcVariable<float> RightThreshold = new(Prefix + "RightThreshold");
                        public static readonly PlcVariable<float> LeftThresholdPivot = new(Prefix + "LeftThresholdPivot");
                        public static readonly PlcVariable<float> LeftThresholdTjc = new(Prefix + "LeftThresholdTjc");
                    }

                    /// <summary>
                    /// 占位符号，变量表（滚筒激光雕刻系统HMI&amp;PLC ADS通讯变量表V1.0.xlsx Sheet1）到第 276 行
                    /// 为止只有 LaserCarriage 一组，这一组在变量表里没有任何对应条目——命名是从
                    /// 服务模式_机器参数配置_原型.html 的英文参数名直接翻译过来的"暂定"路径，不是变量表
                    /// 确认过的符号。等 PLC 侧补充变量表后，这里的路径（以及对应的 PLC DUT 字段）要同步核对改掉。
                    /// </summary>
                    public static class BearingBlock
                    {
                        private const string Prefix = "GVL.ADSData.ServiceMode.MachineParaConfig.BearingBlock.";

                        public static readonly PlcVariable<float> FastSpeed = new(Prefix + "FastSpeed");
                        public static readonly PlcVariable<float> SlowSpeed = new(Prefix + "SlowSpeed");
                        public static readonly PlcVariable<float> Acceleration = new(Prefix + "Acceleration");
                        public static readonly PlcVariable<float> Deceleration = new(Prefix + "Deceleration");
                        public static readonly PlcVariable<float> QuickStopDeceleration = new(Prefix + "QuickStopDeceleration");
                        public static readonly PlcVariable<float> MaxRadialPosition = new(Prefix + "MaxRadialPosition");
                        public static readonly PlcVariable<float> StepsPerTurn = new(Prefix + "StepsPerTurn");
                        public static readonly PlcVariable<float> MaxCurrent = new(Prefix + "MaxCurrent");
                        public static readonly PlcVariable<float> ReducedCurrent = new(Prefix + "ReducedCurrent");
                        public static readonly PlcVariable<float> Voltage = new(Prefix + "Voltage");
                        public static readonly PlcVariable<float> LaserPointerOffsetRadial = new(Prefix + "LaserPointerOffsetRadial");
                        public static readonly PlcVariable<float> LaserPointerOffsetAxial = new(Prefix + "LaserPointerOffsetAxial");
                        public static readonly PlcVariable<float> Focus = new(Prefix + "Focus");
                    }

                    /// <summary>占位符号，同 BearingBlock 的注释——变量表里没有，命名是从原型英文参数名翻译的"暂定"路径。</summary>
                    public static class Temperature
                    {
                        private const string Prefix = "GVL.ADSData.ServiceMode.MachineParaConfig.Temperature.";

                        public static readonly PlcVariable<float> ChillerOnLaser = new(Prefix + "ChillerOnLaser");
                        public static readonly PlcVariable<float> ChillerOffLaser = new(Prefix + "ChillerOffLaser");
                        public static readonly PlcVariable<float> ChillerOnLaser2 = new(Prefix + "ChillerOnLaser2");
                        public static readonly PlcVariable<float> ChillerOnCoolingWater = new(Prefix + "ChillerOnCoolingWater");
                        public static readonly PlcVariable<float> ChillerOffCoolingWater = new(Prefix + "ChillerOffCoolingWater");
                        public static readonly PlcVariable<float> ChillerOnCoolingWater2 = new(Prefix + "ChillerOnCoolingWater2");
                        public static readonly PlcVariable<float> ChillerOffDelay = new(Prefix + "ChillerOffDelay");
                        public static readonly PlcVariable<float> ChillerOnDelay = new(Prefix + "ChillerOnDelay");
                        public static readonly PlcVariable<float> FanHoodTemperatureRegulator = new(Prefix + "FanHoodTemperatureRegulator");
                        public static readonly PlcVariable<float> OffsetBtFiber1FiberExit1 = new(Prefix + "OffsetBtFiber1FiberExit1");
                        public static readonly PlcVariable<float> OffsetBtFiber2FiberExit2 = new(Prefix + "OffsetBtFiber2FiberExit2");
                        public static readonly PlcVariable<float> OffsetBtAomAom = new(Prefix + "OffsetBtAomAom");
                        public static readonly PlcVariable<float> OffsetBtAuxAux = new(Prefix + "OffsetBtAuxAux");
                        public static readonly PlcVariable<float> OffsetBt610MirrorBeamDump = new(Prefix + "OffsetBt610MirrorBeamDump");
                        public static readonly PlcVariable<float> OffsetBt612MirrorHead = new(Prefix + "OffsetBt612MirrorHead");
                        public static readonly PlcVariable<float> OffsetBt616Head = new(Prefix + "OffsetBt616Head");
                        public static readonly PlcVariable<float> OffsetBt613AbsorberPlate2 = new(Prefix + "OffsetBt613AbsorberPlate2");
                        public static readonly PlcVariable<float> OffsetBt401DbbBeltSide = new(Prefix + "OffsetBt401DbbBeltSide");
                        public static readonly PlcVariable<float> OffsetBt402DbbCylinderSide = new(Prefix + "OffsetBt402DbbCylinderSide");
                    }

                    /// <summary>占位符号，同 BearingBlock 的注释——变量表里没有，命名是从原型英文参数名翻译的"暂定"路径。</summary>
                    public static class AirPressure
                    {
                        private const string Prefix = "GVL.ADSData.ServiceMode.MachineParaConfig.AirPressure.";

                        public static readonly PlcVariable<float> PressureOnY830DrainAir = new(Prefix + "PressureOnY830DrainAir");
                        public static readonly PlcVariable<float> PressureOffY830DrainAir = new(Prefix + "PressureOffY830DrainAir");
                        public static readonly PlcVariable<float> PressureOnY831SprayFluid = new(Prefix + "PressureOnY831SprayFluid");
                        public static readonly PlcVariable<float> PressureOffY831SprayFluid = new(Prefix + "PressureOffY831SprayFluid");
                        public static readonly PlcVariable<float> PressureOkY831SprayFluid = new(Prefix + "PressureOkY831SprayFluid");
                        public static readonly PlcVariable<float> ValueCrossJetOn = new(Prefix + "ValueCrossJetOn");
                        public static readonly PlcVariable<float> ValueCrossJetOff = new(Prefix + "ValueCrossJetOff");
                    }
                }
            }
        }

        /// <summary>
        /// GVL.gPersistentVar——跟 GVL.ADSData 同级，是 PLC 侧 GVL 程序里另一个独立成员（见
        /// bnct_plc/POUs/GVL.TcPOU 和 DUTs/GPersistentVarStruct.TcDUT），不挂在 ADSData 底下。
        /// 变量表 V1.1 新增（Sheet1 第 27-29 行）：X/Y/Z 三轴的手动设置速度，PLC 侧按"持久化保存"
        /// 的变量区登记，不是 MotionInit 整包推送的一部分——Init 页用的话要单独 ReadAsync/WriteAsync，
        /// 不能指望 MotionInitStatus 的订阅把这几个字段带出来（V1.0 时曾经猜测这三个字段加在
        /// MotionInitStatusStruct 末尾，已证实是错的，见该 struct 类注释）。
        /// </summary>
        public static class GPersistentVar
        {
            public static class Motion
            {
                private const string Prefix = "GVL.gPersistentVar.Motion.";

                /// <summary>X轴手动设置速度，m/min——Init 页"小车速度"对应这个。</summary>
                public static readonly PlcVariable<float> ManualSpeedAxisX = new(Prefix + "ManualSpeedAxisX");

                /// <summary>Y轴手动设置速度，rpm。</summary>
                public static readonly PlcVariable<float> ManualSpeedAxisY = new(Prefix + "ManualSpeedAxisY");

                /// <summary>
                /// 占位符号，变量表 V1.1 里没有——Init 页原型本来就有"线速度"这个手动设置框（Y 轴，m/s），
                /// 只是目前对不上变量表里任何一条，先按 ManualSpeedAxisX/Y/Z 的命名风格编一个暂定路径，
                /// 等变量表补上真实的 Y 轴线速度手动设置符号后改回来。
                /// </summary>
                public static readonly PlcVariable<float> ManualLineSpeedAxisY = new(Prefix + "ManualLineSpeedAxisY");

                /// <summary>Z轴手动设置速度，mm/s。</summary>
                public static readonly PlcVariable<float> ManualSpeedAxisZ = new(Prefix + "ManualSpeedAxisZ");
            }
        }
    }
}
