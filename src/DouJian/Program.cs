using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DouJian
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--render-test")
            {
                RunRenderTest(args);
                return;
            }
            if (args.Length > 0 && args[0] == "--probe")
            {
                try
                {
                    var info = Ffmpeg.ProbeAsync(args[1]).GetAwaiter().GetResult();
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "doujian_probe.txt"),
                        $"duration={info.Duration}\nwidth={info.Width}\nheight={info.Height}\naudio={info.HasAudio}\nvideo={info.HasVideo}\nffmpeg={Ffmpeg.ExePath}\n");
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "doujian_probe.txt"), ex.ToString());
                }
                return;
            }
            if (args.Length > 0 && args[0] == "--ui-info")
            {
                Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using var f = new MainForm();
                f.Show();
                Application.DoEvents();
                var info = $"FormSize={f.Size}\nClientSize={f.ClientSize}\nDeviceDpi={f.DeviceDpi}\nAutoScaleMode={f.AutoScaleMode}\nScreen={Screen.PrimaryScreen.Bounds}\nWorkingArea={Screen.PrimaryScreen.WorkingArea}\n";
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "doujian_ui_info.txt"), info);
                f.Close();
                return;
            }
            if (args.Length > 0 && args[0] == "--ui-shot")
            {
                Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try
                {
                    using var f = new MainForm();
                    f.Show();
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(800);
                    Application.DoEvents();
                    string path = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "doujian_ui.png");
                    using var bmp = new System.Drawing.Bitmap(f.ClientSize.Width, f.ClientSize.Height);
                    f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height));
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "doujian_ui_shot.txt"),
                        $"path={path}\nsize={f.Size}\nclient={f.ClientSize}\ndpi={f.DeviceDpi}\n");
                    f.Close();
                }
                catch (Exception ex)
                {
                    LogCrash(ex);
                }
                return;
            }

            Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => LogCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception);
            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                LogCrash(ex);
                throw;
            }
        }

        private static void LogCrash(Exception ex)
        {
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "doujian_crash.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + (ex?.ToString() ?? "unknown") + "\r\n\r\n");
            }
            catch { }
        }

        private static void RunRenderTest(string[] args)
        {
            string log = Path.Combine(Path.GetTempPath(), "doujian_render_test.log");
            try
            {
                File.WriteAllText(log, "start\r\n");
                if (args.Length < 3)
                {
                    File.AppendAllText(log, "usage: --render-test <video> <output> [image] [music]\r\n");
                    return;
                }
                string video = args[1];
                string output = args[2];
                string image = args.Length > 3 ? args[3] : null;
                string music = args.Length > 4 ? args[4] : null;

                var p = new Project { Name = "自测项目", Aspect = "16:9", Fps = 30 };
                var vi = Ffmpeg.ProbeAsync(video).GetAwaiter().GetResult();
                var vm = new MediaItem { Path = video, Kind = MediaKind.Video, Name = Path.GetFileName(video), Duration = vi.Duration, Width = vi.Width, Height = vi.Height, HasAudio = vi.HasAudio };
                p.Media.Add(vm);
                p.Clips.Add(new Clip { MediaId = vm.Id, Duration = Math.Min(6, Math.Max(2, vi.Duration)), TrimStart = 0, FadeIn = 0.4, FadeOut = 0.4 });

                if (!string.IsNullOrWhiteSpace(image) && File.Exists(image))
                {
                    var im = new MediaItem { Path = image, Kind = MediaKind.Image, Name = Path.GetFileName(image), Duration = 0 };
                    p.Media.Add(im);
                    p.Clips.Add(new Clip { MediaId = im.Id, Duration = 3, FadeIn = 0.3, FadeOut = 0.3 });
                }

                if (!string.IsNullOrWhiteSpace(music) && File.Exists(music))
                {
                    var mi = Ffmpeg.ProbeAsync(music).GetAwaiter().GetResult();
                    var mm = new MediaItem { Path = music, Kind = MediaKind.Audio, Name = Path.GetFileName(music), Duration = mi.Duration, HasAudio = true };
                    p.Media.Add(mm);
                    p.Musics.Add(new MusicItem { MediaId = mm.Id, Start = 0, Duration = Math.Min(mi.Duration, p.Duration), Volume = 0.3, Loop = true });
                }

                p.Texts.Add(new TextItem
                {
                    Text = "聚合剪辑 · 新手也能剪视频",
                    Start = 0.6,
                    Duration = 3.2,
                    FontSize = 76,
                    VAlign = TextVAlign.Bottom,
                    Anim = TextAnim.Fade
                });
                p.Texts.Add(new TextItem
                {
                    Text = "把素材拖进来，三步就能导出",
                    Start = 4.2,
                    Duration = 3.0,
                    FontSize = 50,
                    VAlign = TextVAlign.Top,
                    Anim = TextAnim.SlideUp
                });

                p.Layout();
                File.WriteAllText(Path.ChangeExtension(output, ".json"), ProjectJson.Serialize(p));

                var settings = new RenderSettings { ShortSide = 720, Fps = 30, Quality = "标准" };
                string result = RenderEngine.RenderAsync(p, output, settings, (pct, stage) =>
                {
                    File.AppendAllText(log, $"{pct}% {stage}\r\n");
                }, CancellationToken.None).GetAwaiter().GetResult();
                File.AppendAllText(log, "OK: " + result + " size=" + new FileInfo(result).Length + "\r\n");
            }
            catch (Exception ex)
            {
                File.AppendAllText(log, "FAIL: " + ex + "\r\n");
            }
        }
    }
}

