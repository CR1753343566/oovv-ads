using System.IO;
using System.Text.Json;
using oovv_ads_control.Config;
using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.Services
{
    /// <summary>陶瓷工作区显式保存；损坏的文件不自动覆盖，也不回填原型示例参数。</summary>
    public static class CeramicWorkspaceStore
    {
        public static string FilePath => Path.Combine(AppStateService.StateDirectory, "ceramic-workspace.json");
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

        public static async Task<CeramicWorkspace> LoadAsync()
        {
            if (!File.Exists(FilePath))
                return new CeramicWorkspace();
            await using var stream = File.OpenRead(FilePath);
            if (stream.Length > 8 * 1024 * 1024)
                throw new InvalidOperationException("陶瓷工作区文件超过 8 MiB，请检查后重新加载。");
            var workspace = await JsonSerializer.DeserializeAsync<CeramicWorkspace>(stream)
                ?? throw new InvalidOperationException("陶瓷工作区为空。");
            if (workspace.Version != 1 || workspace.Processes == null || workspace.Rows == null || workspace.ManualRoll == null
                || workspace.Processes.Count > 500 || workspace.Rows.Count > 200)
                throw new InvalidOperationException("陶瓷工作区版本、结构或条目数量无效。");
            foreach (var process in workspace.Processes)
            {
                if (process == null)
                    throw new InvalidOperationException("工艺条目不能为空。");
                process.Validate();
            }
            if (workspace.Processes.Select(process => process.Id).Distinct().Count() != workspace.Processes.Count
                || workspace.Rows.Any(row => row == null))
                throw new InvalidOperationException("工艺 ID 重复或雕刻行为空。");
            return workspace;
        }

        /// <summary>先写临时文件再原子替换；异常交给界面显示，不清除未保存标志。</summary>
        public static async Task SaveAsync(CeramicWorkspace workspace)
        {
            Directory.CreateDirectory(AppStateService.StateDirectory);
            var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 8192, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(stream, workspace, Options);
                    await stream.FlushAsync();
                }
                File.Move(temporary, FilePath, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
