using System;
using System.Linq;

namespace oovv_ads_control.ViewModels.Dialogs
{
    /// <summary>
    /// 文件选择弹窗底部筛选下拉的一项。extensions 为空表示不筛选（对应设计稿里的"所有 (*.*)"）。
    /// </summary>
    public sealed class FileFilterOption
    {
        private readonly string[]? _extensions;

        public FileFilterOption(string label, params string[] extensions)
        {
            Label = label;
            _extensions = extensions.Length > 0 ? extensions : null;
        }

        public string Label { get; }

        public bool Matches(string fileName)
            => _extensions == null || _extensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        public override string ToString() => Label;
    }
}
