using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Input;

namespace oovv_ads_control.ViewModels.Dialogs
{
    /// <summary>
    /// 自绘文件选择弹窗（对应 Assets/文件选择弹窗设计稿.html），替代原生 OpenFileDialog——原生对话框
    /// 对不可达的 UNC 路径会直接抛 ArgumentException，且没法定制在触屏 kiosk 上的外观和交互。
    ///
    /// 只在调用方传入的 rootFolder 内浏览，不能跳出去（工控触屏场景不该让操作员随便逛整个网络共享），
    /// 所以没有"地址栏手输路径"这类设计稿之外的功能。目录读取失败（网络共享中途断开等）会转成
    /// ErrorMessage 显示在网格区域，不吞掉、不静默回退到别的目录。
    ///
    /// 触屏场景不依赖双击：设计稿里的"双击文件直接确认"在这里没有实现——单击文件只是选中，
    /// 确认动作统一走底部的"选择"按钮，跟项目里其它弹窗（NumericInputDialog 等）的交互习惯一致。
    /// </summary>
    public sealed class FileSelectDialogViewModel : ViewModelBase
    {
        private readonly string _rootFolder;
        private readonly List<string> _pathSegments = new();

        private FileFilterOption _selectedFilter;
        private FileEntry? _selectedEntry;
        private bool _canGoUp;
        private bool _isCurrentFolderHealthy = true;
        private string _errorMessage = string.Empty;
        private string _selectionInfoText = "未选择";
        private bool _canConfirm;

        /// <summary>
        /// currentValue 传当前已选中的相对路径（EngraveFileRow.FileName / TestConfig.File 那种，
        /// 停在根目录就是裸文件名，钻过子文件夹就带前缀），用来"回显"——弹窗打开时直接导航到
        /// 那个子文件夹并高亮那个文件，不用重新一层层点进去找。传 null/空值就是原来的行为，
        /// 停在根目录、什么都不选。
        /// </summary>
        public FileSelectDialogViewModel(string rootFolder, IReadOnlyList<FileFilterOption> filters, string? currentValue = null)
        {
            _rootFolder = rootFolder;
            Filters = filters;

            var (segments, fileName) = SplitRelativePath(currentValue);

            // 优先选一个能匹配上当前文件扩展名的筛选项，不然文件压根不会出现在列表里、回显也无从谈起；
            // 匹配不到（比如筛选项列表变了）就还是退回默认第一项，跟原来一样。
            _selectedFilter = fileName != null
                ? filters.FirstOrDefault(f => f.Matches(fileName)) ?? filters[0]
                : filters[0];

            Breadcrumbs = new ObservableCollection<BreadcrumbItem>();
            Entries = new ObservableCollection<FileEntry>();

            OpenEntryCommand = new RelayCommand(entry => OpenEntry((FileEntry)entry!));
            GoUpCommand = new RelayCommand(_ => GoUp(), _ => CanGoUp);
            GoBreadcrumbCommand = new RelayCommand(item => GoBreadcrumb((BreadcrumbItem)item!));
            RefreshCommand = new RelayCommand(_ => Refresh());
            ConfirmCommand = new RelayCommand(_ => Confirm(), _ => CanConfirm);
            CancelCommand = new RelayCommand(_ => Cancel());

            // 子文件夹路径失效（文件被删/目录改名/挂载断开）就静默退回根目录，不报错——Refresh() 里
            // 目录读取本身也有自己的一套失败处理，这里只负责"能不能先导航过去"。
            if (segments.Count > 0)
            {
                _pathSegments.AddRange(segments);
                if (!Directory.Exists(CurrentFullPath))
                    _pathSegments.Clear();
            }

            Refresh();

            if (fileName != null)
            {
                var match = Entries.FirstOrDefault(e => !e.IsFolder && string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    SelectedEntry = match;
            }
        }

        /// <summary>把"子文件夹\...\文件名"这种相对路径拆成目录段列表 + 文件名；null/空值两段都是空。</summary>
        private static (List<string> Segments, string? FileName) SplitRelativePath(string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                return (new List<string>(), null);

            var parts = relativePath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0
                ? (new List<string>(), null)
                : (parts[..^1].ToList(), parts[^1]);
        }

        /// <summary>弹窗标题栏里展示的根目录路径，全程不变。</summary>
        public string HostDisplay => _rootFolder;

        public IReadOnlyList<FileFilterOption> Filters { get; }

        public FileFilterOption SelectedFilter
        {
            get => _selectedFilter;
            set
            {
                if (SetField(ref _selectedFilter, value))
                    Refresh();
            }
        }

        public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; }

        public ObservableCollection<FileEntry> Entries { get; }

        public bool CanGoUp
        {
            get => _canGoUp;
            private set => SetField(ref _canGoUp, value);
        }

        /// <summary>最近一次读取当前目录是否成功；失败时头部的连接点变红，网格区域显示 ErrorMessage。</summary>
        public bool IsCurrentFolderHealthy
        {
            get => _isCurrentFolderHealthy;
            private set => SetField(ref _isCurrentFolderHealthy, value);
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set => SetField(ref _errorMessage, value);
        }

        public string SelectionInfoText
        {
            get => _selectionInfoText;
            private set => SetField(ref _selectionInfoText, value);
        }

        public bool CanConfirm
        {
            get => _canConfirm;
            private set => SetField(ref _canConfirm, value);
        }

        /// <summary>
        /// 确认选择时写入相对 rootFolder 的路径（钻进子文件夹选的话，带上子文件夹前缀，用 \ 分隔；
        /// 停在根目录选的话就是裸文件名，两种情况统一处理，调用方不用关心是不是在子文件夹里）；
        /// 取消或直接关闭窗口时保持 null。
        /// </summary>
        public string? Result { get; private set; }

        public event EventHandler? RequestClose;

        /// <summary>CommandParameter 传对应的 FileEntry 实例。</summary>
        public ICommand OpenEntryCommand { get; }
        public ICommand GoUpCommand { get; }
        /// <summary>CommandParameter 传对应的 BreadcrumbItem 实例。</summary>
        public ICommand GoBreadcrumbCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand ConfirmCommand { get; }
        public ICommand CancelCommand { get; }

        private string CurrentFullPath => _pathSegments.Aggregate(_rootFolder, Path.Combine);

        private FileEntry? SelectedEntry
        {
            get => _selectedEntry;
            set
            {
                if (_selectedEntry == value)
                    return;

                if (_selectedEntry != null)
                    _selectedEntry.IsSelected = false;

                _selectedEntry = value;

                if (_selectedEntry != null)
                    _selectedEntry.IsSelected = true;

                SelectionInfoText = _selectedEntry == null ? "未选择" : $"{CurrentFullPath}\\{_selectedEntry.Name}";
                CanConfirm = _selectedEntry != null;
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private void OpenEntry(FileEntry entry)
        {
            if (entry.IsFolder)
            {
                _pathSegments.Add(entry.Name);
                Refresh();
            }
            else
            {
                // 再点一次同一个文件 = 取消选择，跟设计稿的 pick() 一致
                SelectedEntry = SelectedEntry == entry ? null : entry;
            }
        }

        private void GoUp()
        {
            if (_pathSegments.Count == 0)
                return;

            _pathSegments.RemoveAt(_pathSegments.Count - 1);
            Refresh();
        }

        private void GoBreadcrumb(BreadcrumbItem item)
        {
            if (item.Depth >= _pathSegments.Count)
                return;

            _pathSegments.RemoveRange(item.Depth, _pathSegments.Count - item.Depth);
            Refresh();
        }

        /// <summary>重新读取当前目录：切换筛选、导航、手动刷新都走这里，每次都先清掉选择态。</summary>
        private void Refresh()
        {
            SelectedEntry = null;

            Breadcrumbs.Clear();
            Breadcrumbs.Add(new BreadcrumbItem(_rootFolder, 0));
            for (var i = 0; i < _pathSegments.Count; i++)
                Breadcrumbs.Add(new BreadcrumbItem(_pathSegments[i], i + 1));

            CanGoUp = _pathSegments.Count > 0;

            Entries.Clear();

            try
            {
                var current = CurrentFullPath;

                var folders = Directory.GetDirectories(current)
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrEmpty(name))
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

                foreach (var name in folders)
                    Entries.Add(new FileEntry(name!, isFolder: true, metaText: "文件夹"));

                var files = Directory.GetFiles(current)
                    .Select(p => new FileInfo(p))
                    .Where(fi => SelectedFilter.Matches(fi.Name))
                    .OrderBy(fi => fi.Name, StringComparer.OrdinalIgnoreCase);

                foreach (var fi in files)
                    Entries.Add(new FileEntry(fi.Name, isFolder: false, metaText: $"{FormatSize(fi.Length)} · {FormatTime(fi.LastWriteTime)}"));

                IsCurrentFolderHealthy = true;
                ErrorMessage = string.Empty;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                IsCurrentFolderHealthy = false;
                ErrorMessage = $"读取目录失败：{ex.Message}";
            }

            CommandManager.InvalidateRequerySuggested();
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024 * 1024)
                return $"{bytes / (1024.0 * 1024):0.#} MB";
            if (bytes >= 1024)
                return $"{bytes / 1024.0:0.#} KB";
            return $"{bytes} B";
        }

        private static string FormatTime(DateTime time)
        {
            var today = DateTime.Now.Date;
            if (time.Date == today)
                return time.ToString("HH:mm");
            if (time.Date == today.AddDays(-1))
                return "昨天";
            return time.ToString("MM-dd");
        }

        private void Confirm()
        {
            if (SelectedEntry is not { IsFolder: false } entry)
                return;

            Result = _pathSegments.Count == 0
                ? entry.Name
                : string.Join('\\', _pathSegments) + '\\' + entry.Name;
            RequestClose?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel()
        {
            Result = null;
            RequestClose?.Invoke(this, EventArgs.Empty);
        }
    }
}
