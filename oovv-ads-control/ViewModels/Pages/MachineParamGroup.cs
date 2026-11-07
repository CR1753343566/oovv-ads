using System.Collections.Generic;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 服务模式·机器参数配置页左侧分组列表的一项，对应原型 GROUPS 数组里的一组（laser_carriage/
    /// bearing_block/temperature/air_pressure）。IsSelected 由 ServiceViewModel.SelectMachineParamGroup
    /// 统一维护，不是用户直接改的。
    /// </summary>
    public sealed class MachineParamGroup : ViewModelBase
    {
        private bool _isSelected;

        public MachineParamGroup(string key, string label, IReadOnlyList<MachineParam> parameters)
        {
            Key = key;
            Label = label;
            Parameters = parameters;
        }

        public string Key { get; }

        public string Label { get; }

        public IReadOnlyList<MachineParam> Parameters { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }
    }
}
