using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Serilog;

namespace oovv_ads_control.Config
{
    /// <summary>
    /// AppState 的内存缓存 + 落盘。设计前提：读很频繁、写很少——
    /// 读（<see cref="Current"/>）直接返回不可变对象的引用，不加锁、不拷贝；
    /// 写（<see cref="Update"/>）用 record 的结构相等比较过滤掉"值没变"的调用，真正变化的才会落盘。
    ///
    /// 落盘用一个小队列循环（RunSaveLoopAsync）而不是"改一次存一次"，是为了处理连续两次真变化
    /// 挨得很近时，两次异步落盘可能"后发先至"、最终存成中间某个旧值的问题——循环里每次只处理
    /// "最新的一份待存状态"，处理完再检查有没有更新的进来，保证最终落盘的一定是最后一次的值。
    ///
    /// 写文件本身用"临时文件 + File.Replace 原子替换"，防止写到一半断电把正式文件写坏；
    /// 加载时正式文件读不了就试 .bak 备份，两个都不行就用默认空状态起步，不会因为这个文件崩溃。
    /// </summary>
    public static class AppStateService
    {
        private static readonly ILogger Logger = Log.ForContext(typeof(AppStateService));
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
        private static readonly object WriteGate = new();

        private static AppState _current = new();
        private static AppState? _pendingSave;
        private static bool _saveLoopRunning;
        private static TaskCompletionSource<bool>? _idleSignal;

        public static string StateDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "oovv-ads-control", "state");

        private static string FilePath => Path.Combine(StateDirectory, "app-state.json");

        private static string BackupPath => FilePath + ".bak";

        /// <summary>当前运行时状态的快照，不可变对象，随取随用，不用加锁、不用担心读到改到一半的数据。</summary>
        public static AppState Current => _current;

        /// <summary>程序启动时调用一次：从磁盘加载，正式文件读不了就试备份，都不行就用默认空状态。</summary>
        public static void Initialize()
        {
            Directory.CreateDirectory(StateDirectory);
            _current = LoadFromDisk();
            Logger.Information("运行时状态已加载：{FilePath}", FilePath);
        }

        /// <summary>
        /// 改动状态：传入"旧状态 -&gt; 新状态"的函数。用 record 相等比较判断是不是真的变了，
        /// 没变就直接返回，不会触发落盘——调用方不用自己先判断"值是不是跟以前一样"。
        /// </summary>
        public static void Update(Func<AppState, AppState> mutate)
        {
            lock (WriteGate)
            {
                var before = _current;
                var after = mutate(before);

                if (before == after)
                    return;

                _current = after;
                _pendingSave = after;

                if (_saveLoopRunning)
                    return;

                _saveLoopRunning = true;
                _idleSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            _ = RunSaveLoopAsync();
        }

        /// <summary>
        /// 程序退出时调用：最多等待落盘循环收尾一小段时间，确保最后一次改动真的写进了磁盘。
        /// 没有待保存内容时立刻返回，不会平白拖慢退出速度。
        /// </summary>
        public static async Task ShutdownAsync(TimeSpan? timeout = null)
        {
            Task? idleTask;
            lock (WriteGate)
            {
                idleTask = _idleSignal?.Task;
            }

            if (idleTask == null)
                return;

            await Task.WhenAny(idleTask, Task.Delay(timeout ?? TimeSpan.FromSeconds(3)));
        }

        private static async Task RunSaveLoopAsync()
        {
            while (true)
            {
                AppState toSave;
                lock (WriteGate)
                {
                    if (_pendingSave == null)
                    {
                        _saveLoopRunning = false;
                        _idleSignal?.TrySetResult(true);
                        return;
                    }

                    toSave = _pendingSave;
                    _pendingSave = null;
                }

                await SaveToDiskAsync(toSave);
            }
        }

        private static AppState LoadFromDisk()
        {
            // 文件不存在是第一次运行的正常情况，不该当警告打出来吓人——只有"文件在、但读不出来"才是真异常。
            if (!File.Exists(FilePath) && !File.Exists(BackupPath))
            {
                Logger.Information("app-state.json 不存在（可能是第一次运行），使用默认空状态");
                return new AppState();
            }

            if (TryReadFrom(FilePath, out var state))
                return state;

            Logger.Warning("app-state.json 解析失败，尝试读取备份 {BackupPath}", BackupPath);

            if (TryReadFrom(BackupPath, out state))
                return state;

            Logger.Warning("app-state.json 和备份都解析失败，使用默认空状态");
            return new AppState();
        }

        private static bool TryReadFrom(string path, out AppState state)
        {
            state = new AppState();

            if (!File.Exists(path))
                return false;

            try
            {
                var json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<AppState>(json, JsonOptions);
                if (parsed == null)
                    return false;

                state = parsed;
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "解析 {Path} 失败", path);
                return false;
            }
        }

        private static async Task SaveToDiskAsync(AppState state)
        {
            try
            {
                Directory.CreateDirectory(StateDirectory);

                var json = JsonSerializer.Serialize(state, JsonOptions);
                var tempPath = FilePath + ".tmp";
                await File.WriteAllTextAsync(tempPath, json);

                if (File.Exists(FilePath))
                    File.Replace(tempPath, FilePath, BackupPath);
                else
                    File.Move(tempPath, FilePath);

                Logger.Debug("app-state.json 已保存");
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "app-state.json 保存失败");
            }
        }
    }
}
