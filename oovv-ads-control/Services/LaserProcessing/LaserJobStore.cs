using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Laser.V1;
using oovv_ads_control.Config;
using oovv_ads_control.Models.Engraving;

namespace oovv_ads_control.Services.LaserProcessing
{
    /// <summary>本机作业日志；提交前保存请求，服务端替换记录之前保留终态。</summary>
    public sealed class LaserJobRecord
    {
        public string Endpoint { get; set; } = string.Empty;
        public string JobId { get; set; } = string.Empty;
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public EngravingUnit? Unit { get; set; }
        public string? RequestJson { get; set; }
        public string? SnapshotJson { get; set; }
        public bool Rejected { get; set; }
        public bool ConfirmedTerminal { get; set; }
    }

    /// <summary>使用临时文件原子替换；保存失败会中止流程，不假装已经留存结果。</summary>
    public sealed class LaserJobStore
    {
        public static string DirectoryPath => Path.GetFullPath(Path.Combine(AppConfigService.ConfigDirectory, "..", "laser-jobs"));
        private static string CurrentPath => Path.Combine(DirectoryPath, "current.json");
        private readonly SemaphoreSlim _gate = new(1, 1);
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public async Task<LaserJobRecord?> LoadCurrentAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!File.Exists(CurrentPath))
                    return null;
                await using var input = File.OpenRead(CurrentPath);
                if (input.Length > 12 * 1024 * 1024)
                    throw new InvalidOperationException("本地作业日志过大，请检查，不能自动覆盖。");
                var record = await JsonSerializer.DeserializeAsync<LaserJobRecord>(input,
                    cancellationToken: cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("本地作业日志为空，不能自动覆盖。");
                Validate(record);
                if (record.RequestJson != null && SubmitJobRequest.Parser.ParseJson(record.RequestJson).JobId != record.JobId)
                    throw new InvalidOperationException("本地请求与作业 ID 不一致。");
                if (record.SnapshotJson != null)
                {
                    var snapshot = GetJobReply.Parser.ParseJson(record.SnapshotJson);
                    new LaserSnapshotTracker(record.JobId).Accept(snapshot);
                    if (record.ConfirmedTerminal && !LaserSnapshotTracker.IsTerminal(snapshot.State))
                        throw new InvalidOperationException("本地作业终态标志与快照不一致。");
                }
                else if (record.ConfirmedTerminal)
                {
                    throw new InvalidOperationException("本地作业缺少已确认的终态快照。");
                }
                return record;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>先归档再更新当前记录；远端终态单独保存，不覆盖本机完整请求档案。</summary>
        public async Task SaveAsync(LaserJobRecord record, bool makeCurrent, CancellationToken cancellationToken)
        {
            Validate(record);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                var serverKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record.Endpoint)))[..16];
                var prefix = makeCurrent ? string.Empty : "remote-";
                await WriteAtomicAsync(Path.Combine(DirectoryPath, $"{prefix}{serverKey}-{record.JobId}.json"), record, cancellationToken)
                    .ConfigureAwait(false);
                if (makeCurrent)
                    await WriteAtomicAsync(CurrentPath, record, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 磁盘错误不能进入网络断流重试分支。
                throw new InvalidOperationException("本地作业保存失败，已停止跟踪；服务端可能仍在解析，请恢复查询。", ex);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static void Validate(LaserJobRecord record)
        {
            if (!Guid.TryParseExact(record.JobId, "D", out _) || string.IsNullOrWhiteSpace(record.Endpoint))
                throw new InvalidOperationException("本地作业 ID 或服务端地址无效。");
        }

        private static async Task WriteAtomicAsync(string path, LaserJobRecord record, CancellationToken cancellationToken)
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 8192, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await JsonSerializer.SerializeAsync(output, record, JsonOptions, cancellationToken).ConfigureAwait(false);
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                File.Move(temporary, path, true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
