using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DouJian
{
    public partial class ToolsDialog
    {
        private async Task RunAsync()
        {
            if (_busy || _files.Count == 0) return;
            string input = _files[0];
            if (!File.Exists(input))
            {
                MessageBox.Show(this, "文件找不到了，可能被移动或删除了。", "文件不存在", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string output;
            List<string> args;
            double total = 0;
            try
            {
                args = BuildArgs(input, out output, out total);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "参数不对", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _busy = true;
            _runBtn.Enabled = false;
            _chooseBtn.Enabled = false;
            _cancelBtn.Visible = true;
            _status.Text = "正在处理，请稍等…";
            _progress.Value = 0;
            _cts = new CancellationTokenSource();

            try
            {
                var res = await Ffmpeg.RunAsync(args, sec =>
                {
                    SafeUi(() =>
                    {
                        if (!_busy) return;
                        int pct = total > 0 ? (int)Math.Min(99, sec / total * 100) : 50;
                        _progress.Value = pct;
                        _status.Text = total > 0 ? $"正在处理… {pct}%" : "正在处理，请稍等…";
                    });
                }, total, _cts.Token);

                if (!res.Ok)
                    throw new Exception("处理失败：" + res.Tail());

                _progress.Value = 100;
                _status.Text = "处理完成！";
                var r = MessageBox.Show(this, "处理完成！\n\n保存为：\n" + output + "\n\n要打开所在文件夹吗？", "完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes)
                    Process.Start("explorer.exe", $"/select,\"{output}\"");
            }
            catch (OperationCanceledException)
            {
                _status.Text = "已取消。";
                _progress.Value = 0;
            }
            catch (Exception ex)
            {
                Ffmpeg.Log("Tool error: " + ex);
                _status.Text = "处理失败。";
                MessageBox.Show(this, ShortError(ex.Message), "处理失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _busy = false;
                _runBtn.Enabled = _files.Count > 0;
                _chooseBtn.Enabled = true;
                _cancelBtn.Visible = false;
            }
        }

        private List<string> BuildArgs(string input, out string output, out double total)
        {
            string dir = Path.GetDirectoryName(input) ?? AppSettings.DefaultExportDir;
            string stem = Path.GetFileNameWithoutExtension(input);
            var args = new List<string> { "-hide_banner", "-y", "-loglevel", "error", "-nostdin" };
            total = 0;

            string MakeOut(string suffix, string ext)
            {
                string p = Path.Combine(dir, stem + suffix + ext);
                int n = 2;
                while (File.Exists(p)) p = Path.Combine(dir, stem + suffix + $"({n++})" + ext);
                return p;
            }

            var probe = Ffmpeg.ProbeAsync(input).GetAwaiter().GetResult();
            switch (_toolIndex)
            {
                case 0:
                {
                    output = MakeOut("_压缩", ".mp4");
                    int crf = _qualityCombo.SelectedIndex == 0 ? 20 : _qualityCombo.SelectedIndex == 2 ? 29 : 24;
                    args.AddRange(new[]
                    {
                        "-i", input,
                        "-vf", "scale='min(1920,iw)':-2",
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", crf.ToString(CultureInfo.InvariantCulture),
                        "-c:a", "aac", "-b:a", "128k",
                        "-movflags", "+faststart",
                        "-progress", "pipe:1", "-nostats", output
                    });
                    total = probe.Duration;
                    break;
                }
                case 1:
                {
                    string fmt = _formatCombo.SelectedItem.ToString();
                    if (fmt.StartsWith("GIF"))
                    {
                        output = MakeOut("_动图", ".gif");
                        args.AddRange(new[]
                        {
                            "-i", input,
                            "-vf", "fps=12,scale=480:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse",
                            "-loop", "0",
                            "-progress", "pipe:1", "-nostats", output
                        });
                        total = probe.Duration;
                    }
                    else if (fmt.StartsWith("MP3") || fmt.StartsWith("WAV"))
                    {
                        bool wav = fmt.StartsWith("WAV");
                        output = MakeOut("_音频", wav ? ".wav" : ".mp3");
                        args.AddRange(new[]
                        {
                            "-i", input, "-vn",
                            "-c:a", wav ? "pcm_s16le" : "libmp3lame",
                            "-q:a", "2",
                            "-progress", "pipe:1", "-nostats", output
                        });
                        total = probe.Duration;
                    }
                    else
                    {
                        string ext = fmt.StartsWith("MOV") ? ".mov" : fmt.StartsWith("AVI") ? ".avi" : fmt.StartsWith("MKV") ? ".mkv" : fmt.StartsWith("WEBM") ? ".webm" : ".mp4";
                        output = MakeOut("_转换", ext);
                        if (ext == ".webm")
                        {
                            args.AddRange(new[]
                            {
                                "-i", input,
                                "-c:v", "libvpx-vp9", "-crf", "34", "-b:v", "0",
                                "-c:a", "libopus", "-b:a", "128k",
                                "-progress", "pipe:1", "-nostats", output
                            });
                        }
                        else
                        {
                            args.AddRange(new[]
                            {
                                "-i", input,
                                "-c:v", "libx264", "-preset", "veryfast", "-crf", "23",
                                "-c:a", "aac", "-b:a", "160k",
                                "-movflags", "+faststart",
                                "-progress", "pipe:1", "-nostats", output
                            });
                        }
                        total = probe.Duration;
                    }
                    break;
                }
                case 2:
                {
                    bool wav = _audioCombo.SelectedIndex == 1;
                    output = MakeOut("_音频", wav ? ".wav" : ".mp3");
                    args.AddRange(new[]
                    {
                        "-i", input, "-vn",
                        "-c:a", wav ? "pcm_s16le" : "libmp3lame",
                        "-q:a", "2",
                        "-progress", "pipe:1", "-nostats", output
                    });
                    total = probe.Duration;
                    break;
                }
                case 3:
                {
                    double st = ParseDouble(_gifStart.Text, 0, "开始时间");
                    double dur = ParseDouble(_gifDuration.Text, 5, "持续时长");
                    int wid = (int)ParseDouble(_gifWidth.Text, 480, "宽度");
                    int fps = (int)ParseDouble(_gifFps.Text, 12, "帧率");
                    if (dur <= 0.1) throw new Exception("持续时长要大于 0.1 秒。");
                    wid = Math.Max(120, Math.Min(1280, wid));
                    fps = Math.Max(5, Math.Min(30, fps));
                    output = MakeOut("_动图", ".gif");
                    args.AddRange(new[]
                    {
                        "-ss", st.ToString("0.###", CultureInfo.InvariantCulture),
                        "-t", dur.ToString("0.###", CultureInfo.InvariantCulture),
                        "-i", input,
                        "-vf", $"fps={fps},scale={wid}:-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse",
                        "-loop", "0",
                        "-progress", "pipe:1", "-nostats", output
                    });
                    total = dur;
                    break;
                }
                case 4:
                {
                    output = MakeOut("_静音", ".mp4");
                    args.AddRange(new[]
                    {
                        "-i", input, "-c:v", "copy", "-an",
                        "-progress", "pipe:1", "-nostats", output
                    });
                    total = probe.Duration;
                    break;
                }
                case 5:
                {
                    output = MakeOut("_旋转", ".mp4");
                    string filter = _directionCombo.SelectedIndex == 1 ? "transpose=2"
                                  : _directionCombo.SelectedIndex == 2 ? "vflip"
                                  : _directionCombo.SelectedIndex == 3 ? "hflip" : "transpose=1";
                    args.AddRange(new[]
                    {
                        "-i", input, "-vf", filter,
                        "-c:v", "libx264", "-preset", "veryfast", "-crf", "20",
                        "-c:a", "copy",
                        "-progress", "pipe:1", "-nostats", output
                    });
                    total = probe.Duration;
                    break;
                }
                case 6:
                {
                    double t = ParseDouble(_shotTime.Text, 1, "截图时间");
                    if (probe.Duration > 0) t = Math.Min(t, Math.Max(0, probe.Duration - 0.05));
                    output = MakeOut("_截图", ".png");
                    args.AddRange(new[]
                    {
                        "-ss", t.ToString("0.###", CultureInfo.InvariantCulture),
                        "-i", input,
                        "-frames:v", "1", "-y", output
                    });
                    total = 0;
                    break;
                }
                default:
                {
                    if (_files.Count < 2) throw new Exception("合并视频至少需要选择 2 个文件。");
                    output = Path.Combine(dir, stem + "_合并.mp4");
                    int n = 2;
                    while (File.Exists(output)) output = Path.Combine(dir, stem + $"_合并({n++}).mp4");
                    string listFile = Path.Combine(Path.GetTempPath(), "doujian_concat_" + Guid.NewGuid().ToString("N") + ".txt");
                    var sb = new StringBuilder();
                    foreach (var f in _files)
                        sb.AppendLine($"file '{f.Replace("\\", "/").Replace("'", "'\\''")}'");
                    File.WriteAllText(listFile, sb.ToString(), new UTF8Encoding(false));
                    args.AddRange(new[]
                    {
                        "-f", "concat", "-safe", "0", "-i", listFile,
                        "-c", "copy", "-movflags", "+faststart", "-y", output
                    });
                    total = 0;
                    break;
                }
            }
            return args;
        }

        private static double ParseDouble(string text, double fallback, string field)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
            if (double.TryParse(text.Trim(), out v)) return v;
            throw new Exception($"{field}要填数字，比如 1.5。");
        }

        private static string ShortError(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "未知错误";
            return s.Length > 900 ? s.Substring(s.Length - 900) : s;
        }
    }
}
