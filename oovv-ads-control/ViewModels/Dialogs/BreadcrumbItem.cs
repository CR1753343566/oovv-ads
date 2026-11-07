namespace oovv_ads_control.ViewModels.Dialogs
{
    /// <summary>
    /// 文件选择弹窗工具行里面包屑的一段。Depth=0 是根目录；点击某一段会截断路径到这一段
    /// （见 FileSelectDialogViewModel.GoBreadcrumbCommand）。
    /// </summary>
    public sealed class BreadcrumbItem
    {
        public BreadcrumbItem(string label, int depth)
        {
            Label = label;
            Depth = depth;
        }

        public string Label { get; }

        public int Depth { get; }

        public bool IsRoot => Depth == 0;
    }
}
