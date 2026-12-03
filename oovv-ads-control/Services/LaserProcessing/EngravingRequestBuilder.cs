using System.IO;
using System.Security.Cryptography;
using Google.Protobuf;
using Laser.V1;
using oovv_ads_control.Config;
using oovv_ads_control.Models.Engraving;

namespace oovv_ads_control.Services.LaserProcessing
{
    /// <summary>将冻结单元和显式工艺配置转换为 v1.2 正式解析请求。</summary>
    public static class EngravingRequestBuilder
    {
        public const int MaxMessageBytes = 1024 * 1024;

        /// <summary>曲线有界读取并计算 SHA-256；不使用 Demo 曲线、版辊尺寸或双光 OFFSET。</summary>
        public static async Task<SubmitJobRequest> BuildAsync(EngravingUnit unit, LaserClientOptions options,
            CancellationToken cancellationToken)
        {
            if (options.RollerDiameterMm is not double diameter || !double.IsFinite(diameter) || diameter <= 0
                || options.RollerFaceLengthMm is not double length || !double.IsFinite(length) || length <= 0
                || options.EncoderLines is not uint encoder || encoder == 0)
                throw new InvalidOperationException($"请在 {LaserClientOptions.FilePath} 配置真实版辊直径、面长和编码器线数。");
            if (!Enum.TryParse<EngraveType>(options.EngraveType, false, out var type)
                || !Enum.IsDefined(type) || type == EngraveType.Unspecified)
                throw new InvalidOperationException("EngraveType 必须为 Direct、Ceramic 或 Vinyl。");
            var row = unit.Layers[0];
            if (row.DualLaser && (options.OffsetMm is not double offset || !double.IsFinite(offset)))
                throw new InvalidOperationException("双光必须明确配置有限的 OffsetMm，不自动补 0。");
            if (string.IsNullOrWhiteSpace(options.CurveFilePath))
                throw new InvalidOperationException("请配置本机可读的 CurveFilePath，不能使用占位曲线。");
            await using var input = File.OpenRead(options.CurveFilePath);
            if (input.Length is <= 0 or > MaxMessageBytes)
                throw new InvalidOperationException("曲线文件必须非空，且不能超过 1 MiB。");
            using var buffer = new MemoryStream();
            var block = new byte[8192];
            int count;
            while ((count = await input.ReadAsync(block.AsMemory(), cancellationToken)) > 0)
            {
                if (buffer.Length + count > MaxMessageBytes)
                    throw new InvalidOperationException("读取中的曲线文件超过 1 MiB。");
                await buffer.WriteAsync(block.AsMemory(0, count), cancellationToken);
            }
            var curve = buffer.ToArray();
            if (curve.Length == 0)
                throw new InvalidOperationException("曲线文件不能为空。");
            var parameters = new JobParams
            {
                EngraveType = type,
                EngraveMode = EngraveMode.Production,
                ImageName = row.FileName,
                DpiX = checked((uint)row.DpiX),
                DpiY = checked((uint)row.DpiY),
                RollerDiameterMm = diameter,
                RollerFaceLengthMm = length,
                LaserSelect = row.DualLaser ? LaserSelect.Dual : row.Laser == 1 ? LaserSelect._1 : LaserSelect._2,
                Start = new Point2D { XMm = row.X, YMm = row.Y },
                LeapEnabled = row.LeapEnabled,
                Seamless = row.Seamless,
                ScanMode = row.Spiral ? ScanMode.Spiral : ScanMode.Step,
                SpeedRpm = row.SpeedRpm,
                Curve = new CurveData
                {
                    Name = Path.GetFileName(options.CurveFilePath),
                    Content = ByteString.CopyFrom(curve),
                    Sha256 = Convert.ToHexString(SHA256.HashData(curve)).ToLowerInvariant()
                },
                Config = new SystemConfig
                {
                    EncoderLines = encoder,
                    PreCouplingTurns = options.PreCouplingTurns,
                    LeapMinColumns = options.LeapMinColumns,
                    NoiseEnabled = options.NoiseEnabled,
                    NoiseThreshold = options.NoiseThreshold,
                    KeepParsedData = options.KeepParsedData
                }
            };
            if (row.DualLaser)
                parameters.OffsetMm = options.OffsetMm!.Value;
            var request = new SubmitJobRequest { JobId = Guid.NewGuid().ToString("D"), Params = parameters };
            if (request.CalculateSize() > MaxMessageBytes)
                throw new InvalidOperationException("完整请求超过客户端 1 MiB 上限。");
            return request;
        }
    }
}
