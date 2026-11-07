namespace oovv_ads_control.ViewModels.Dialogs
{
    /// <summary>文件选择弹窗网格里的一个格子：一个子文件夹或一个文件。</summary>
    public sealed class FileEntry : ViewModelBase
    {
        private bool _isSelected;

        public FileEntry(string name, bool isFolder, string metaText)
        {
            Name = name;
            IsFolder = isFolder;
            MetaText = metaText;
        }

        public string Name { get; }

        public bool IsFolder { get; }

        /// <summary>文件夹固定显示"文件夹"；文件显示"大小 · 修改时间"。</summary>
        public string MetaText { get; }

        /// <summary>只有文件会被选中（文件夹点击是进入，不是选择），由 FileSelectDialogViewModel 维护。</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }
    }
}
