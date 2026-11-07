using System.Globalization;
using oovv_ads_control.Models;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式·机器参数配置页里的一个参数行，对应 Assets/服务模式_机器参数配置_原型.html GROUPS 数组
    /// 里的一项。Value 是本地内存值：进入编辑模式后点气泡改的是这里，不会立刻下发；只有点"写入"
    /// 才会把当前分组的全部 Value 批量 WriteAsync 到 Variable；点"读取"则反过来，把 PLC 当前值整组
    /// 读回来覆盖 Value。初始值用原型里的演示数字垫场，没点过"读取"之前显示的就是这个演示值。
    /// </summary>
    public sealed class MachineParam : ViewModelBase
    {
        private double _value;

        public MachineParam(string name, string unit, double defaultValue, PlcVariable<float> variable)
        {
            Name = name;
            Unit = unit;
            Variable = variable;
            _value = defaultValue;
        }

        public string Name { get; }

        public string Unit { get; }

        /// <summary>对应的 PLC 符号——部分分组（见 PlcVariables.AdsData.ServiceMode.MachineParaConfig）目前是占位路径，还没在变量表里确认。</summary>
        public PlcVariable<float> Variable { get; }

        public double Value
        {
            get => _value;
            set
            {
                if (SetField(ref _value, value))
                    OnPropertyChanged(nameof(ValueText));
            }
        }

        /// <summary>原型用 JS 的 toLocaleString('en-US') 做千分位显示，这里用等价的数字格式。</summary>
        public string ValueText => Value.ToString("#,0.###", CultureInfo.InvariantCulture);

        /// <summary>原型里单位是可选的（空字符串就不显示那个 [unit] 后缀），这里直接拼好给 XAML 绑定用。</summary>
        public string UnitLabel => string.IsNullOrEmpty(Unit) ? string.Empty : $" [{Unit}]";
    }
}
