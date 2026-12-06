using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace DouJian
{
    public class SettingsData
    {
        public string ExportDir { get; set; } = "";
        public bool AutoPreview { get; set; } = true;
        // 默认开启快速预览：编辑时不反复用 ffmpeg 渲染，播放时再更新。
        public bool FastPreview { get; set; } = true;
        public double PreviewVolume { get; set; } = 1.0;
        public bool SeenTutorial { get; set; }
        public bool MicaEnabled { get; set; } = true;
        public bool LightMode { get; set; } = true;
        public int ThemeVersion { get; set; }
        public List<string> RecentProjects { get; set; } = new List<string>();
    }

    public static class AppSettings
    {
        private static string FilePath
        {
            get { return Path.Combine(Ffmpeg.AppDataDir, "settings.json"); }
        }

        public static SettingsData Data { get; private set; } = new SettingsData();

        static AppSettings()
        {
            Load();
        }

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    Data = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(FilePath)) ?? new SettingsData();
            }
            catch { Data = new SettingsData(); }

            if (string.IsNullOrWhiteSpace(Data.ExportDir) || !Directory.Exists(Data.ExportDir))
            {
                var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (string.IsNullOrWhiteSpace(videos) || !Directory.Exists(videos))
                    videos = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                Data.ExportDir = Path.Combine(videos, "聚合剪辑导出");
            }
            Data.PreviewVolume = Math.Max(0, Math.Min(1, Data.PreviewVolume));
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Ffmpeg.AppDataDir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        public static string DefaultExportDir
        {
            get
            {
                try { Directory.CreateDirectory(Data.ExportDir); } catch { }
                return Data.ExportDir;
            }
        }
    }
}
