using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DouJian
{
    public class FfmpegResult
    {
        public int ExitCode { get; set; }
        public string StdErr { get; set; } = "";
        public string StdOut { get; set; } = "";
        public bool Ok => ExitCode == 0;

        public string Tail(int chars = 1600)
        {
            var s = (StdErr ?? "").Trim();
            return s.Length <= chars ? s : s.Substring(s.Length - chars);
        }
    }

    public class MediaInfo
    {
        public double Duration { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool HasAudio { get; set; }
        public bool HasVideo { get; set; }
    }

    public static class Ffmpeg
    {
        public static string ExePath { get; private set; } = "";
        public static bool Available => !string.IsNullOrWhiteSpace(ExePath) && File.Exists(ExePath);

        public static string AppDataDir
        {
            get
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DouJian");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string CacheDir
        {
            get
            {
                var dir = Path.Combine(AppDataDir, "cache");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        static Ffmpeg()
        {
            ExePath = FindFfmpeg();
        }

        private static string FindFfmpeg()
        {
            var env = Environment.GetEnvironmentVariable("DOUJIAN_FFMPEG");
            if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

            var bases = new List<string>();
            try { bases.Add(AppContext.BaseDirectory); } catch { }
            try { bases.Add(Environment.CurrentDirectory); } catch { }
            try { bases.Add(Path.GetDirectoryName(Environment.ProcessPath)); } catch { }

            foreach (var b in bases.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
            {
                foreach (var rel in new[] { "ffmpeg.exe", @"tools\ffmpeg.exe", @"..\..\..\..\tools\ffmpeg.exe" })
                {
                    try
                    {
                        var full = Path.GetFullPath(Path.Combine(b, rel));
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }
            }

            var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var part in pathVar.Split(';'))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(part)) continue;
                    var full = Path.Combine(part.Trim(), "ffmpeg.exe");
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
            return "";
        }

        public static string CacheKey(string path, string suffix)
        {
            try
            {
                var fi = new FileInfo(path);
                var raw = fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + "|" + suffix;
                using var sha = System.Security.Cryptography.SHA1.Create();
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                return string.Concat(hash.Select(b => b.ToString("x2"))) + suffix;
            }
            catch
            {
                return Guid.NewGuid().ToString("N") + suffix;
            }
        }

        public static async Task<FfmpegResult> RunAsync(
            List<string> args,
            Action<double> onProgress = null,
            double totalSeconds = 0,
            CancellationToken ct = default)
        {
            if (!Available)
                throw new InvalidOperationException("找不到 ffmpeg.exe，请确认它和聚合剪辑.exe 在同一个文件夹。");

            var psi = new ProcessStartInfo
            {
                FileName = ExePath,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            var err = new StringBuilder();
            var stdout = new StringBuilder();
            using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };

            p.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                lock (stdout)
                {
                    stdout.AppendLine(e.Data);
                    if (stdout.Length > 30000) stdout.Remove(0, 15000);
                }
                if (onProgress != null && e.Data.StartsWith("out_time_us=", StringComparison.Ordinal))
                {
                    var v = e.Data.Substring("out_time_us=".Length).Trim();
                    if (long.TryParse(v, out var us) && us >= 0)
                    {
                        try { onProgress(us / 1000000.0); } catch { }
                    }
                }
            };
            p.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                lock (err)
                {
                    err.AppendLine(e.Data);
                    if (err.Length > 60000) err.Remove(0, 30000);
                }
            };

            try
            {
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("无法启动 ffmpeg：" + ex.Message, ex);
            }

            using var reg = ct.Register(() =>
            {
                try { if (!p.HasExited) p.Kill(true); } catch { }
            });

            try
            {
                await p.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!p.HasExited) p.Kill(true); } catch { }
                throw;
            }

            await Task.Delay(40).ConfigureAwait(false);
            lock (err) { }
            lock (stdout) { }

            return new FfmpegResult
            {
                ExitCode = p.ExitCode,
                StdErr = err.ToString(),
                StdOut = stdout.ToString()
            };
        }

        public static async Task<MediaInfo> ProbeAsync(string path, CancellationToken ct = default)
        {
            var args = new List<string> { "-hide_banner", "-nostdin", "-i", path };
            var r = await RunAsync(args, null, 0, ct).ConfigureAwait(false);
            var s = r.StdErr ?? "";
            var info = new MediaInfo();

            var dm = Regex.Match(s, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
            if (dm.Success)
            {
                info.Duration = int.Parse(dm.Groups[1].Value) * 3600.0
                              + int.Parse(dm.Groups[2].Value) * 60.0
                              + double.Parse(dm.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            }

            var vm = Regex.Match(s, @"Stream #\d+:\d+(?:\[[^\]]+\])?(?:\([^)]*\))?: Video: [^\r\n]*?(\d{2,5})x(\d{2,5})");
            if (vm.Success)
            {
                info.Width = int.Parse(vm.Groups[1].Value);
                info.Height = int.Parse(vm.Groups[2].Value);
                info.HasVideo = true;
            }
            info.HasAudio = Regex.IsMatch(s, @"Stream #\d+:\d+(?:\[[^\]]+\])?(?:\([^)]*\))?: Audio:");
            return info;
        }

        public static async Task<bool> MakeThumbAsync(string path, MediaKind kind, double duration, string outPath, CancellationToken ct = default)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? CacheDir);
            var args = new List<string> { "-hide_banner", "-y", "-loglevel", "error", "-nostdin" };
            if (kind == MediaKind.Video)
            {
                double seek = duration > 2 ? Math.Min(duration * 0.35, 3.0) : 0;
                if (seek > 0.05) { args.Add("-ss"); args.Add(seek.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)); }
                args.Add("-i"); args.Add(path);
                args.Add("-frames:v"); args.Add("1");
                args.Add("-vf"); args.Add("scale=480:-2");
                args.Add("-q:v"); args.Add("3");
            }
            else if (kind == MediaKind.Image)
            {
                args.Add("-i"); args.Add(path);
                args.Add("-frames:v"); args.Add("1");
                args.Add("-vf"); args.Add("scale=480:-2");
            }
            else
            {
                args.Add("-i"); args.Add(path);
                args.Add("-filter_complex"); args.Add("showwavespic=s=640x360:colors=0x22D3EE:scale=sqrt");
                args.Add("-frames:v"); args.Add("1");
            }
            args.Add("-y"); args.Add(outPath);

            var r = await RunAsync(args, null, 0, ct).ConfigureAwait(false);
            return r.Ok && File.Exists(outPath) && new FileInfo(outPath).Length > 0;
        }

        public static async Task<bool> MakeWaveAsync(string path, string outPath, CancellationToken ct = default)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? CacheDir);
            try
            {
                if (File.Exists(outPath) && new FileInfo(outPath).Length > 0) return true;
            }
            catch { }

            var args = new List<string>
            {
                "-hide_banner", "-y", "-loglevel", "error", "-nostdin",
                "-i", path,
                // 先把音频降到 8kHz 单声道再画波形，15 分钟素材也不用按原始 48kHz 全量计算。
                "-filter_complex", "[0:a]aformat=sample_rates=8000:channel_layouts=mono,showwavespic=s=1400x160:colors=0x34D399|0x22D3EE:scale=log",
                "-frames:v", "1",
                "-y", outPath
            };
            var r = await RunAsync(args, null, 0, ct).ConfigureAwait(false);
            return r.Ok && File.Exists(outPath) && new FileInfo(outPath).Length > 0;
        }

        public static async Task<string> VersionAsync()
        {
            try
            {
                var r = await RunAsync(new List<string> { "-hide_banner", "-version" }).ConfigureAwait(false);
                var first = (r.StdOut ?? "").Split('\n').FirstOrDefault()?.Trim();
                if (string.IsNullOrEmpty(first)) first = (r.StdErr ?? "").Split('\n').FirstOrDefault()?.Trim();
                return first ?? "";
            }
            catch
            {
                return "";
            }
        }

        public static void Log(string text)
        {
            try
            {
                var dir = Path.Combine(AppDataDir, "logs");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "app.log");
                if (File.Exists(file) && new FileInfo(file).Length > 2 * 1024 * 1024)
                    File.Delete(file);
                File.AppendAllText(file, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\r\n");
            }
            catch { }
        }
    }
}
