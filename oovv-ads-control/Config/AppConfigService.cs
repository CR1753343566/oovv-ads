using System;
using System.IO;
using System.Text.Json;
using Serilog;

namespace oovv_ads_control.Config
{
    /// <summary>
    /// AppConfig 的加载/保存。文件不存在时用默认值并顺手落盘一份，方便部署现场直接找到这个文件改；
    /// 解析失败也不崩溃，退回默认值。写入用"先写临时文件、再原子替换"，避免写到一半断电把文件写坏。
    /// 原名 AdsConfigService，随 AdsConfig 一起改名；文件名也从 ads-config.json 改成 config.json。
    /// </summary>
    public static class AppConfigService
    {
        private static readonly ILogger Logger = Log.ForContext(typeof(AppConfigService));

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public static string ConfigDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "oovv-ads-control", "config");

        private static string FilePath => Path.Combine(ConfigDirectory, "config.json");

        /// <summary>改名前的文件名——现场机器上可能已经存了自定义的 AmsNetId/Port，不能让改名把这些配置静默丢掉。</summary>
        private static string LegacyFilePath => Path.Combine(ConfigDirectory, "ads-config.json");

        /// <summary>
        /// 加载配置。config.json 不存在时：如果能找到改名前的 ads-config.json 就读它的内容迁移过来
        /// （原地另存为 config.json，不删旧文件，留个痕迹方便排查），否则才用默认值；都不存在或
        /// 解析失败就记警告日志、退回默认值。
        /// </summary>
        public static AppConfig Load()
        {
            Directory.CreateDirectory(ConfigDirectory);

            if (!File.Exists(FilePath))
            {
                if (File.Exists(LegacyFilePath))
                {
                    try
                    {
                        var legacyJson = File.ReadAllText(LegacyFilePath);
                        var legacyConfig = JsonSerializer.Deserialize<AppConfig>(legacyJson, JsonOptions);
                        if (legacyConfig != null)
                        {
                            Logger.Information("发现改名前的 ads-config.json，迁移到 config.json：{FilePath}", FilePath);
                            Save(legacyConfig);
                            return legacyConfig;
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Warning(ex, "ads-config.json 迁移失败，改用默认值：{FilePath}", LegacyFilePath);
                    }
                }

                Logger.Information("config.json 不存在，使用默认值并创建一份：{FilePath}", FilePath);
                var defaultConfig = new AppConfig();
                Save(defaultConfig);
                return defaultConfig;
            }

            try
            {
                var json = File.ReadAllText(FilePath);
                var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (config != null)
                    return config;

                Logger.Warning("config.json 内容解析为空，使用默认值：{FilePath}", FilePath);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "config.json 解析失败，使用默认值：{FilePath}", FilePath);
            }

            return new AppConfig();
        }

        /// <summary>保存配置。写频率很低，直接同步写；用"临时文件 + 原子替换"防止写一半时断电写坏正式文件。</summary>
        public static void Save(AppConfig config)
        {
            try
            {
                Directory.CreateDirectory(ConfigDirectory);

                var json = JsonSerializer.Serialize(config, JsonOptions);
                var tempPath = FilePath + ".tmp";
                File.WriteAllText(tempPath, json);

                if (File.Exists(FilePath))
                    File.Replace(tempPath, FilePath, FilePath + ".bak");
                else
                    File.Move(tempPath, FilePath);

                Logger.Information("config.json 已保存：{FilePath}", FilePath);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "config.json 保存失败：{FilePath}", FilePath);
            }
        }
    }
}
