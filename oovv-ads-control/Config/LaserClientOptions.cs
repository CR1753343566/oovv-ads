using System.IO;
using System.Text.Json;

namespace oovv_ads_control.Config
{
    /// <summary>激光解析配置；仅存身份文件路径，不存私钥内容或占位工艺参数。</summary>
    public sealed class LaserClientOptions
    {
        public string Endpoint { get; set; } = "https://localhost:50051";
        public string CaCertificatePath { get; set; } = string.Empty;
        public string ClientCertificatePath { get; set; } = string.Empty;
        public string ClientPrivateKeyPath { get; set; } = string.Empty;
        public bool CheckCertificateRevocation { get; set; } = true;
        public string CurveFilePath { get; set; } = string.Empty;
        public string EngraveType { get; set; } = "Direct";
        public double? RollerDiameterMm { get; set; }
        public double? RollerFaceLengthMm { get; set; }
        public double? OffsetMm { get; set; }
        public uint? EncoderLines { get; set; }
        public uint PreCouplingTurns { get; set; }
        public uint LeapMinColumns { get; set; }
        public bool NoiseEnabled { get; set; }
        public uint NoiseThreshold { get; set; }
        public bool KeepParsedData { get; set; }
        public int UnaryTimeoutSeconds { get; set; } = 5;
        public int StreamIdleTimeoutSeconds { get; set; } = 30;
        public int ReconnectAttempts { get; set; } = 5;

        /// <summary>与原 ADS 配置分开，避免覆盖现有部署配置。</summary>
        public static string FilePath => Path.Combine(AppConfigService.ConfigDirectory, "laser-client.json");

        /// <summary>不存在时创建模板并阻止提交；错误配置不回退成默认工艺值。</summary>
        public static async Task<LaserClientOptions> LoadAsync(CancellationToken cancellationToken)
        {
            if (!File.Exists(FilePath))
            {
                Directory.CreateDirectory(AppConfigService.ConfigDirectory);
                await using var output = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
                await JsonSerializer.SerializeAsync(output, new LaserClientOptions(),
                    new JsonSerializerOptions { WriteIndented = true }, cancellationToken);
                throw new InvalidOperationException($"请先填写激光通信配置：{FilePath}");
            }
            await using var input = File.OpenRead(FilePath);
            var options = await JsonSerializer.DeserializeAsync<LaserClientOptions>(input, cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("激光通信配置为空。");
            if (options.UnaryTimeoutSeconds is < 1 or > 120 || options.StreamIdleTimeoutSeconds is < 1 or > 600
                || options.ReconnectAttempts is < 0 or > 20)
                throw new InvalidOperationException("客户端超时或恢复次数超出允许范围。");
            return options;
        }
    }
}
