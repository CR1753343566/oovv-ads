using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 系统调试页四种测试模式（焦距/Offset/延迟/拖影）共同的抽象，对应原型 TESTMETA + TEST_ICON +
    /// TEST_FIELDS 里同一个 kind 的那一份数据。每种模式一个子类，各自封装自己的元数据和字段表——
    /// 子类本身也是 DebugViewModel.CurrentDefinition 绑定的对象，DebugView.xaml.Resources 里按
    /// 子类类型注册 DataTemplate 来选择对应的舞台 View（FocusTestStageView 等），
    /// 用法跟 App.xaml 里"页面 ViewModel 类型 -> View"的既有套路一致，只是换到 Debug 页内部这个更小的尺度。
    /// </summary>
    public abstract class TestKindDefinition
    {
        /// <summary>对应原型 TESTS 数组里的 key（focus/offset/delay/tailing），SelectTestCommand 用它匹配。</summary>
        public abstract string Kind { get; }

        /// <summary>对应原型 TESTS 数组里的中文名（焦距测试/Offset测试/延迟测试/拖影测试）。</summary>
        public abstract string Label { get; }

        /// <summary>对应原型 TEST_ICON。</summary>
        public abstract string Icon { get; }

        /// <summary>对应原型 TESTMETA.title。</summary>
        public abstract string Title { get; }

        /// <summary>对应原型 TESTMETA.unit（选优确认阶段候选值后缀单位）。</summary>
        public abstract string Unit { get; }

        /// <summary>对应原型 TESTMETA.start，步骤②文案里"XX 从 xx 起"的那个 XX。</summary>
        public abstract string StartLabel { get; }

        /// <summary>对应原型 TESTMETA.desc，显示在标题行副标题位置。</summary>
        public abstract string Description { get; }

        /// <summary>
        /// 构建这种测试模式在步骤①舞台上要显示的参数气泡列表，对应原型 TEST_FIELDS[kind]（加上
        /// tailing 分支的 w/hz/ns -> tw{L}/thz{L}/tns{L} 重映射）。tLaser 只有拖影测试会用到（1/2）。
        /// </summary>
        public abstract IReadOnlyList<TestField> BuildFields(TestConfig cfg, int tLaser);
    }
}
