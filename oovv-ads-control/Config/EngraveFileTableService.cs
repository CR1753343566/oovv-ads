using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Serilog;

namespace oovv_ads_control.Config
{
    /// <summary>
    /// 雕刻文件表格的"最终保存"版本——对应 %LocalAppData%\oovv-ads-control\state\engrave-files.json。
    /// 跟 AppStateService 不一样：这里不是"改一下自动落盘"，是显式的用户保存动作（EngraveViewModel 的
    /// "保存"按钮），触发频率很低，直接同步写，不需要 AppStateService 那套异步落盘队列。
    /// 写入用"临时文件 + 原子替换"，防止写到一半断电写坏正式文件（跟 AppConfigService 同一套写法）。
    /// </summary>
    public static class EngraveFileTableService
    {
        private static readonly ILogger Logger = Log.ForContext(typeof(EngraveFileTableService));
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private static string FilePath => Path.Combine(AppStateService.StateDirectory, "engrave-files.json");

        /// <summary>加载已保存的表格。文件不存在（第一次运行/还没保存过）或解析失败都返回空表，不抛异常。</summary>
        public static List<EngraveFileRowData> Load()
        {
            if (!File.Exists(FilePath))
            {
                Logger.Information("engrave-files.json 不存在（还没保存过），使用空表：{FilePath}", FilePath);
                return new List<EngraveFileRowData>();
            }

            try
            {
                var json = File.ReadAllText(FilePath);
                var data = JsonSerializer.Deserialize<List<EngraveFileRowData>>(json, JsonOptions);
                return data ?? new List<EngraveFileRowData>();
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "engrave-files.json 解析失败，回退到空表：{FilePath}", FilePath);
                return new List<EngraveFileRowData>();
            }
        }

        /// <summary>
        /// 保存表格。失败时往外抛异常而不是吞掉——调用方（EngraveViewModel）要知道保存到底成没成功，
        /// 不能在磁盘没写成的情况下还把"未保存"标记清掉，那样用户会以为已经存好了，其实没有。
        /// </summary>
        public static void Save(IEnumerable<EngraveFileRowData> rows)
        {
            Directory.CreateDirectory(AppStateService.StateDirectory);

            var json = JsonSerializer.Serialize(rows.ToList(), JsonOptions);
            var tempPath = FilePath + ".tmp";
            File.WriteAllText(tempPath, json);

            if (File.Exists(FilePath))
                File.Replace(tempPath, FilePath, FilePath + ".bak");
            else
                File.Move(tempPath, FilePath);

            Logger.Information("engrave-files.json 已保存：{FilePath}", FilePath);
        }
    }
}
