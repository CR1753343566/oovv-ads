using Laser.V1;

namespace oovv_ads_control.Services.LaserProcessing
{
    /// <summary>业务错误与 gRPC 传输错误分开，不把默认空 Status 视为成功。</summary>
    public sealed class LaserBusinessException : InvalidOperationException
    {
        public ErrorCode Code { get; }

        public LaserBusinessException(Laser.V1.Status status)
            : base($"{(int)status.Code} {status.Field}: {status.Message}") => Code = status.Code;
    }

    /// <summary>跨查询和重订阅保持的快照检查器，拒绝旧前缀修改和解析位置回退。</summary>
    public sealed class LaserSnapshotTracker
    {
        private readonly string _jobId;
        private readonly bool? _leapEnabled;
        private readonly JobParams? _parameters;
        private GetJobReply? _previous;

        public LaserSnapshotTracker(string jobId, bool? leapEnabled = null, JobParams? parameters = null)
        {
            _jobId = jobId;
            _leapEnabled = leapEnabled;
            _parameters = parameters?.Clone();
        }

        public static bool IsTerminal(JobState state) => state is JobState.Succeeded or JobState.Failed or JobState.Canceled;

        public static void RequireOk(Laser.V1.Status? status)
        {
            if (status == null)
                throw new InvalidOperationException("协议错误：响应缺少显式 Status。");
            if (status.Code != ErrorCode.Ok)
                throw new LaserBusinessException(status);
        }

        /// <summary>验证后保存独立副本；不依赖进度或解析位置一定存在。</summary>
        public GetJobReply Accept(GetJobReply snapshot)
        {
            RequireOk(snapshot.Status);
            Check(snapshot.JobId == _jobId, "作业 ID 不匹配");
            Check(Enum.IsDefined(snapshot.State) && snapshot.State != JobState.Unspecified && snapshot.Revision > 0,
                "状态或版本无效");
            Check(!snapshot.HasProgressPercent || snapshot.ProgressPercent <= 100, "进度超出范围");
            Check((snapshot.State == JobState.Failed) == (snapshot.JobError != null), "错误与状态不一致");
            Check(snapshot.JobError == null || snapshot.JobError.Code != ErrorCode.Ok, "失败携带 OK 错误码");
            var initial = snapshot.InitialResult;
            Check(snapshot.State is not (JobState.Ready or JobState.Succeeded) || initial != null, "缺少启动参数");
            Check(snapshot.State is not (JobState.Queued or JobState.Running) || initial == null, "初始解析状态不应携带启动参数");
            if (initial != null)
            {
                Check(initial.TotalColumns > 0 && initial.ImageWidthPx > 0 && initial.ImageHeightPx > 0
                    && double.IsFinite(initial.AdvanceMm) && initial.AdvanceMm > 0
                    && double.IsFinite(initial.LineSpeedMps) && initial.LineSpeedMps >= 0, "启动参数无效");
                if (_parameters is { } parameters)
                {
                    var advance = 25.4 / parameters.DpiX;
                    var speed = Math.PI * parameters.RollerDiameterMm * parameters.SpeedRpm / 60000;
                    Check(double.IsFinite(advance) && double.IsFinite(speed)
                        && Math.Abs(initial.AdvanceMm - advance) <= Math.Max(1e-9, Math.Abs(advance) * 1e-6)
                        && Math.Abs(initial.LineSpeedMps - speed) <= Math.Max(1e-9, Math.Abs(speed) * 1e-6),
                        "启动参数与请求的步进或线速度不一致");
                    Check(parameters.LaserSelect == LaserSelect.Dual
                        ? initial.ColumnsLaser1 == initial.ImageWidthPx
                        : initial.ColumnsLaser1 == 0 && initial.OffsetColumns == 0,
                        "启动参数与请求的单双光模式不一致");
                }
            }
            Check(initial != null || (snapshot.Leaps.Count == 0 && !snapshot.HasParsedThroughCol), "蛙跳或解析位置缺少启动参数");
            Check(!snapshot.HasParsedThroughCol || snapshot.ParsedThroughCol < initial!.TotalColumns, "解析位置越界");
            Check(_leapEnabled != false || snapshot.Leaps.Count == 0, "禁用蛙跳却收到区间");
            long lastEnd = -1;
            foreach (var leap in snapshot.Leaps)
            {
                Check(leap.StartCol <= leap.EndCol && leap.StartCol > lastEnd && leap.EndCol < initial!.TotalColumns,
                    "蛙跳区间未升序、重叠或越界");
                Check(!snapshot.HasParsedThroughCol || leap.EndCol <= snapshot.ParsedThroughCol, "蛙跳超过已确认解析位置");
                lastEnd = leap.EndCol;
            }
            if (_previous is { } previous)
            {
                Check(snapshot.Revision >= previous.Revision, "版本倒退");
                Check(snapshot.Revision != previous.Revision || snapshot.Equals(previous), "同版本内容不同");
                Check(!IsTerminal(previous.State) || snapshot.Equals(previous), "终态内容变化");
                Check(IsTerminal(snapshot.State) || Rank(snapshot.State) >= Rank(previous.State), "状态倒退");
                Check(previous.InitialResult == null || previous.InitialResult.Equals(initial), "已发布启动参数被修改/撤回");
                Check(snapshot.Leaps.Count >= previous.Leaps.Count, "蛙跳列表缩短");
                for (var index = 0; index < previous.Leaps.Count; index++)
                    Check(previous.Leaps[index].Equals(snapshot.Leaps[index]), "旧蛙跳前缀被修改");
                if (previous.HasParsedThroughCol)
                {
                    Check(snapshot.HasParsedThroughCol && snapshot.ParsedThroughCol >= previous.ParsedThroughCol, "解析位置倒退/撤回");
                    foreach (var leap in snapshot.Leaps.Skip(previous.Leaps.Count))
                        Check(leap.StartCol > previous.ParsedThroughCol, "向已确认范围补插蛙跳");
                }
            }
            _previous = snapshot.Clone();
            return snapshot;
        }

        private static int Rank(JobState state) => state switch
        {
            JobState.Queued => 0,
            JobState.Running => 1,
            JobState.Ready => 2,
            _ => 3
        };

        private static void Check(bool valid, string message)
        {
            if (!valid)
                throw new InvalidOperationException("协议错误：" + message);
        }
    }
}
