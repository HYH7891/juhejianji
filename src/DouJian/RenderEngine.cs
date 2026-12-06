using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DouJian
{
    public class RenderSettings
    {
        public int ShortSide { get; set; } = 1080;
        public int Fps { get; set; } = 30;
        public string Quality { get; set; } = "标准";
        public bool Preview { get; set; }

        public int Crf
        {
            get
            {
                if (Preview) return 30;
                switch (Quality)
                {
                    case "高清": return 19;
                    case "压缩": return 28;
                    default: return 23;
                }
            }
        }

        public string Preset
        {
            get
            {
                if (Preview) return "ultrafast";
                return Quality == "高清" ? "medium" : "veryfast";
            }
        }

        public string AudioBitrate
        {
            get
            {
                if (Preview) return "96k";
                return Quality == "压缩" ? "128k" : "192k";
            }
        }

        public int PreviewFps(int projectFps) => Math.Min(24, Math.Max(15, projectFps));
    }

    public static class RenderEngine
    {
        private static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        public static async Task<string> RenderAsync(
            Project project,
            string outputPath,
            RenderSettings settings,
            Action<int, string> report,
            CancellationToken ct)
        {
            if (project.Clips.Count == 0 && project.Musics.Count == 0 && project.Texts.Count == 0)
                throw new InvalidOperationException("时间线上还没有内容，先拖一段素材进来吧。");
            if (!Ffmpeg.Available)
                throw new InvalidOperationException("找不到 ffmpeg.exe，请确认它和聚合剪辑.exe 在同一个文件夹里。");

            project.Layout();
            double totalDur = project.Duration;
            if (totalDur <= 0.05)
                throw new InvalidOperationException("视频总时长太短了，请至少保留 0.2 秒。");

            int fps = settings.Preview ? settings.PreviewFps(project.Fps) : Math.Max(10, settings.Fps);
            var (w, h) = project.CanvasSize(settings.Preview ? 360 : settings.ShortSide);
            string temp = Path.Combine(Path.GetTempPath(), "DouJian_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            var reportLock = new object();
            int lastPct = -1;
            void Report(int pct, string stage)
            {
                pct = Math.Max(0, Math.Min(100, pct));
                lock (reportLock)
                {
                    if (pct == lastPct && stage != null && pct != 100) { }
                    lastPct = pct;
                }
                try { report?.Invoke(pct, stage); } catch { }
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath) ?? ".");
                string baseFile = Path.Combine(temp, "base.mp4");
                Report(1, "准备开始…");

                if (project.Clips.Count == 0)
                {
                    // 只有音乐 / 文字也能播放和导出：先铺一条纯黑底片，再叠加音乐和文字。
                    Report(8, "正在准备黑色画面…");
                    await RenderBlackBaseAsync(baseFile, w, h, fps, totalDur, settings, ct).ConfigureAwait(false);
                }
                else
                {
                    var segments = new List<string>();
                    double doneDur = 0;

                    for (int i = 0; i < project.Clips.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var clip = project.Clips[i];
                        var media = project.MediaOf(clip);
                        if (media == null || clip.Duration <= 0.01) continue;

                        string seg = Path.Combine(temp, $"seg{i:000}.mp4");
                        int index = i;
                        int totalClips = project.Clips.Count;
                        double baseDone = doneDur;
                        double clipDur = Math.Max(0.05, clip.Duration);

                        Report(2 + (int)(62 * baseDone / totalDur), $"正在渲染第 {index + 1}/{totalClips} 段画面…");

                        await RenderClipAsync(project, clip, media, seg, w, h, fps, settings, ct,
                            sec =>
                            {
                                double inClip = Math.Min(clipDur, Math.Max(0, sec));
                                double overall = baseDone + inClip;
                                Report(2 + (int)(62 * overall / totalDur), $"正在渲染第 {index + 1}/{totalClips} 段画面…");
                            }).ConfigureAwait(false);

                        if (!File.Exists(seg))
                            throw new Exception($"第 {index + 1} 段没有生成成功。");
                        segments.Add(seg);
                        doneDur += clipDur;
                    }

                    if (segments.Count == 0)
                        throw new InvalidOperationException("没有可用的视频片段。");

                    ct.ThrowIfCancellationRequested();
                    Report(66, "正在拼接片段…");
                    await ConcatAsync(project, segments, baseFile, temp, w, h, fps, settings, ct).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
                var validTexts = project.Texts
                    .Where(t => !string.IsNullOrWhiteSpace(t.Text) && t.Duration > 0.05 && t.Start < totalDur - 0.02 && t.End > 0.02)
                    .ToList();
                var validMusics = project.Musics
                    .Where(m => m.Duration > 0.05 && m.Start < totalDur - 0.02 && project.MediaOf(m) != null)
                    .ToList();

                if (validTexts.Count == 0 && validMusics.Count == 0)
                {
                    Report(97, "正在写入文件…");
                    File.Copy(baseFile, outputPath, true);
                    Report(100, "完成");
                    return outputPath;
                }

                Report(72, "正在叠加文字和音乐…");
                var layouts = new List<TextLayout>();
                int ti = 0;
                foreach (var t in validTexts)
                {
                    string png = Path.Combine(temp, $"text{ti:000}.png");
                    var layout = await Task.Run(() => TextPainter.Render(t, w, h, png), ct).ConfigureAwait(false);
                    layouts.Add(layout);
                    ti++;
                }

                await FinalPassAsync(project, baseFile, outputPath, layouts, validMusics, w, h, fps, totalDur, settings, temp, ct,
                    sec => Report(72 + (int)(26 * Math.Min(1, sec / Math.Max(0.1, totalDur))), "正在叠加文字和音乐…")).ConfigureAwait(false);

                Report(100, "完成");
                return outputPath;
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
                throw;
            }
            catch (Exception ex)
            {
                Ffmpeg.Log("Render failed: " + ex);
                try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
                throw;
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch { }
            }
        }

        private static async Task RenderBlackBaseAsync(
            string output, int w, int h, int fps, double duration,
            RenderSettings settings, CancellationToken ct)
        {
            var args = new List<string>
            {
                "-hide_banner", "-y", "-loglevel", "error", "-nostdin",
                "-f", "lavfi", "-i", $"color=c=black:s={w}x{h}:r={fps}:d={F(duration)}",
                "-f", "lavfi", "-i", "anullsrc=channel_layout=stereo:sample_rate=48000",
                "-map", "0:v", "-map", "1:a",
                "-t", F(duration),
                "-c:v", "libx264", "-preset", settings.Preset,
                "-crf", settings.Crf.ToString(CultureInfo.InvariantCulture),
                "-pix_fmt", "yuv420p", "-r", fps.ToString(CultureInfo.InvariantCulture),
                "-c:a", "aac", "-b:a", settings.AudioBitrate,
                "-ar", "48000", "-ac", "2",
                "-shortest", output
            };

            var res = await Ffmpeg.RunAsync(args, null, 0, ct).ConfigureAwait(false);
            if (!res.Ok)
                throw new Exception("黑色画面生成失败：" + res.Tail());
        }

        private static async Task RenderClipAsync(
            Project project,
            Clip clip,
            MediaItem media,
            string output,
            int w, int h, int fps,
            RenderSettings settings,
            CancellationToken ct,
            Action<double> onProgress)
        {
            double srcDur = Math.Max(0.05, clip.Duration * Math.Max(0.25, clip.Speed));
            if (media.Kind == MediaKind.Video && media.Duration > 0)
                srcDur = Math.Min(srcDur, Math.Max(0.05, media.Duration - clip.TrimStart));
            double duration = Math.Max(0.05, clip.Duration);

            var args = new List<string> { "-hide_banner", "-y", "-loglevel", "error", "-nostdin" };
            if (media.Kind == MediaKind.Video)
            {
                if (clip.TrimStart > 0.001)
                {
                    args.Add("-ss"); args.Add(F(clip.TrimStart));
                }
                args.Add("-t"); args.Add(F(srcDur));
                args.Add("-i"); args.Add(media.Path);
            }
            else
            {
                args.Add("-loop"); args.Add("1");
                args.Add("-framerate"); args.Add(fps.ToString(CultureInfo.InvariantCulture));
                args.Add("-t"); args.Add(F(duration));
                args.Add("-i"); args.Add(media.Path);
            }

            var fc = new StringBuilder();
            string fit = project.ImageFit;
            if (fit == "模糊背景")
            {
                string sigma = F(Math.Max(14, h * 0.045));
                fc.Append($"[0:v]split=2[bgs][fgs];");
                fc.Append($"[bgs]scale={w}:{h}:force_original_aspect_ratio=increase,crop={w}:{h},gblur=sigma={sigma},eq=brightness=-0.06[bg];");
                fc.Append($"[fgs]scale={w}:{h}:force_original_aspect_ratio=decrease[fg];");
                fc.Append("[bg][fg]overlay=(W-w)/2:(H-h)/2[base];");
            }
            else if (fit == "裁剪填满")
            {
                fc.Append($"[0:v]scale={w}:{h}:force_original_aspect_ratio=increase,crop={w}:{h},setsar=1[base];");
            }
            else
            {
                fc.Append($"[0:v]scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:color=0x0B0E14,setsar=1[base];");
            }

            fc.Append("[base]");
            fc.Append($"setpts=PTS/{F(Math.Max(0.25, clip.Speed))},");
            fc.Append($"fps={fps},");
            // 视频被拉长到超过原片时，用最后一帧冻住，保证时间线长度和画面长度一致。
            if (media.Kind == MediaKind.Video)
                fc.Append($"tpad=stop_mode=clone:stop_duration={F(duration)},");
            if (clip.Zoom > 1.001)
                fc.Append($"scale=trunc(iw*{F(clip.Zoom)}/2)*2:trunc(ih*{F(clip.Zoom)}/2)*2,crop={w}:{h},");
            fc.Append($"eq=brightness={F(clip.Brightness)}:contrast={F(clip.Contrast)}:saturation={F(clip.Saturation)}");
            string preset = FilterPresets.CodeOf(clip.Filter);
            if (!string.IsNullOrWhiteSpace(preset))
                fc.Append("," + preset);
            if (clip.FadeIn > 0.01)
                fc.Append($",fade=t=in:st=0:d={F(Math.Min(clip.FadeIn, duration * 0.9))}");
            if (clip.FadeOut > 0.01)
            {
                double fo = Math.Min(clip.FadeOut, duration * 0.9);
                string color = clip.FadeWhite ? ":color=white" : "";
                fc.Append($",fade=t=out:st={F(Math.Max(0, duration - fo))}:d={F(fo)}{color}");
            }

            string current = "base";
            int seq = 0;
            bool hasAnimation = !string.IsNullOrWhiteSpace(clip.InAnimation) && clip.InAnimation != "无"
                                || !string.IsNullOrWhiteSpace(clip.OutAnimation) && clip.OutAnimation != "无";
            if (hasAnimation)
            {
                fc.Append("[pre];");
                double animDur = Math.Min(Math.Max(0.1, clip.AnimationDuration), duration * 0.45);
                current = "pre";
                current = AppendClipAnimation(fc, current, clip.InAnimation, true, duration, animDur, w, h, fps, ref seq);
                current = AppendClipAnimation(fc, current, clip.OutAnimation, false, duration, animDur, w, h, fps, ref seq);
                fc.Append($"[{current}]format=yuv420p[v];");
            }
            else
            {
                fc.Append(",format=yuv420p[v];");
            }

            bool useSourceAudio = media.Kind == MediaKind.Video && media.HasAudio && !clip.Mute && clip.Volume > 0.001;
            if (useSourceAudio)
            {
                fc.Append("[0:a]");
                if (Math.Abs(clip.Speed - 1.0) > 0.001)
                    fc.Append(AtempoChain(clip.Speed));
                fc.Append($"volume={F(Math.Min(2.0, Math.Max(0, clip.Volume)))},apad=whole_dur={F(duration)},atrim=duration={F(duration)},aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo");
                if (clip.FadeIn > 0.01)
                    fc.Append($",afade=t=in:st=0:d={F(Math.Min(clip.FadeIn, duration * 0.9))}");
                if (clip.FadeOut > 0.01)
                {
                    double fo = Math.Min(clip.FadeOut, duration * 0.9);
                    fc.Append($",afade=t=out:st={F(Math.Max(0, duration - fo))}:d={F(fo)}");
                }
                fc.Append("[a];");
            }
            else
            {
                fc.Append($"anullsrc=channel_layout=stereo:sample_rate=48000,atrim=duration={F(duration)},asetpts=PTS-STARTPTS[a];");
            }

            args.Add("-filter_complex"); args.Add(fc.ToString());
            args.Add("-map"); args.Add("[v]");
            args.Add("-map"); args.Add("[a]");
            args.Add("-t"); args.Add(F(duration));
            args.Add("-c:v"); args.Add("libx264");
            args.Add("-preset"); args.Add(settings.Preset);
            args.Add("-crf"); args.Add(settings.Crf.ToString(CultureInfo.InvariantCulture));
            args.Add("-pix_fmt"); args.Add("yuv420p");
            args.Add("-r"); args.Add(fps.ToString(CultureInfo.InvariantCulture));
            args.Add("-g"); args.Add((fps * 2).ToString(CultureInfo.InvariantCulture));
            args.Add("-c:a"); args.Add("aac");
            args.Add("-b:a"); args.Add(settings.AudioBitrate);
            args.Add("-ar"); args.Add("48000");
            args.Add("-ac"); args.Add("2");
            args.Add("-progress"); args.Add("pipe:1");
            args.Add("-nostats");
            args.Add("-y"); args.Add(output);

            var res = await Ffmpeg.RunAsync(args, onProgress, duration, ct).ConfigureAwait(false);
            if (!res.Ok)
                throw new Exception("渲染片段失败：" + res.Tail());
        }

        private static string AtempoChain(double speed)
        {
            var sb = new StringBuilder();
            double s = speed;
            while (s < 0.499)
            {
                sb.Append("atempo=0.5,");
                s /= 0.5;
            }
            while (s > 2.001)
            {
                sb.Append("atempo=2.0,");
                s /= 2.0;
            }
            sb.Append("atempo=" + F(s) + ",");
            return sb.ToString();
        }

        private static string AppendClipAnimation(
            StringBuilder fc, string current, string animation, bool entrance,
            double duration, double animDuration, int w, int h, int fps, ref int seq)
        {
            if (string.IsNullOrWhiteSpace(animation) || animation == "无") return current;

            int id = ++seq;
            string next = $"anim{id}";
            double d = Math.Max(0.05, animDuration);
            double outStart = Math.Max(0, duration - d);
            string inExpr = $"min(t/{F(d)},1)";
            string outExpr = $"min(max((t-{F(outStart)})/{F(d)},0),1)";

            switch (animation)
            {
                case "淡入":
                    fc.Append($"[{current}]fade=t=in:st=0:d={F(d)}[{next}];");
                    return next;
                case "闪白入":
                    fc.Append($"[{current}]fade=t=in:st=0:d={F(d)}:color=white[{next}];");
                    return next;
                case "闪黑入":
                    fc.Append($"[{current}]fade=t=in:st=0:d={F(d)}:color=black[{next}];");
                    return next;
                case "淡出":
                    fc.Append($"[{current}]fade=t=out:st={F(outStart)}:d={F(d)}[{next}];");
                    return next;
                case "闪白出":
                    fc.Append($"[{current}]fade=t=out:st={F(outStart)}:d={F(d)}:color=white[{next}];");
                    return next;
                case "闪黑出":
                    fc.Append($"[{current}]fade=t=out:st={F(outStart)}:d={F(d)}:color=black[{next}];");
                    return next;
                case "放大进入":
                case "缩小退出":
                {
                    string z = animation == "放大进入"
                        ? $"min(1+0.14*min(in_time/{F(d)},1),1.14)"
                        : $"max(1.14-0.14*min(max((in_time-{F(outStart)})/{F(d)},0),1),1)";
                    fc.Append($"[{current}]zoompan=z='{z}':x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':d=1:s={w}x{h}:fps={fps}[{next}];");
                    return next;
                }
                case "旋转进入":
                case "旋转退出":
                {
                    string angle = animation == "旋转进入"
                        ? $"0.22*(1-{inExpr})"
                        : $"0.22*{outExpr}";
                    fc.Append($"[{current}]rotate=angle='{angle}':fillcolor=black@1:ow=iw:oh=ih[{next}];");
                    return next;
                }
            }

            string x = "0";
            string y = "0";
            int padW = w;
            int padH = h;
            int padX = 0;
            int padY = 0;
            double inFrames = Math.Max(1, d * fps);
            double outFrames = Math.Max(1, outStart * fps);
            string slideIn = $"min(n/{F(inFrames)},1)";
            string slideOut = $"min(max((n-{F(outFrames)})/{F(inFrames)},0),1)";
            switch (animation)
            {
                case "左滑入":
                    padW = w * 2;
                    x = $"{w}*(1-{slideIn})";
                    break;
                case "右滑入":
                    padW = w * 3;
                    padX = w;
                    x = $"{w}*{slideIn}";
                    break;
                case "上滑入":
                    padH = h * 2;
                    y = $"{h}*(1-{slideIn})";
                    break;
                case "下滑入":
                    padH = h * 3;
                    padY = h;
                    y = $"{h}*{slideIn}";
                    break;
                case "左滑出":
                    padW = w * 2;
                    x = $"{w}*{slideOut}";
                    break;
                case "右滑出":
                    padW = w * 3;
                    padX = w;
                    x = $"{w}*(1-{slideOut})";
                    break;
                case "上滑出":
                    padH = h * 2;
                    y = $"{h}*{slideOut}";
                    break;
                case "下滑出":
                    padH = h * 3;
                    padY = h;
                    y = $"{h}*(1-{slideOut})";
                    break;
                default: return current;
            }

            fc.Append($"[{current}]pad={padW}:{padH}:{padX}:{padY}:black,crop={w}:{h}:x='{x}':y='{y}'[{next}];");
            return next;
        }

        private static async Task<bool> ConcatWithTransitionsAsync(
            Project project,
            List<string> segments,
            string output,
            int w, int h, int fps,
            RenderSettings settings,
            CancellationToken ct)
        {
            var args = new List<string> { "-hide_banner", "-y", "-loglevel", "error", "-nostdin" };
            foreach (var s in segments)
            {
                args.Add("-i");
                args.Add(s);
            }

            var fc = new StringBuilder();
            string currentV = "0:v";
            string currentA = "0:a";
            double composed = Math.Max(0.05, project.Clips[0].Duration);

            for (int i = 1; i < segments.Count; i++)
            {
                var prevClip = project.Clips[Math.Min(i - 1, project.Clips.Count - 1)];
                double d = project.TransitionSeconds(prevClip);
                bool real = d > 0.02;
                if (!real) d = 0.001;
                d = Math.Min(d, Math.Max(0.001, composed - 0.01));
                double offset = Math.Max(0, composed - d);
                string code = real ? TransitionPresets.Code(prevClip.Transition) : "fade";
                string nv = $"vx{i}";
                string na = $"ax{i}";

                fc.Append($"[{currentV}][{i}:v]xfade=transition={code}:duration={F(d)}:offset={F(offset)}[{nv}];");
                fc.Append($"[{currentA}][{i}:a]acrossfade=d={F(d)}:c1=tri:c2=tri[{na}];");
                currentV = nv;
                currentA = na;

                double clipDur = i < project.Clips.Count ? Math.Max(0, project.Clips[i].Duration) : 0;
                composed = Math.Max(0.05, composed + clipDur - d);
            }

            // 时间线比视频长时，视频后面补纯黑画面；音乐/字幕可以继续在黑色画面上播放。
            double totalDur = Math.Max(composed, project.Duration);
            double tail = Math.Max(0, totalDur - composed);
            string finalV = currentV;
            string finalA = currentA;
            if (tail > 0.02)
            {
                fc.Append($"[{currentV}]tpad=stop_mode=add:stop_duration={F(tail)}:color=black[vtail];");
                fc.Append($"[{currentA}]apad=pad_dur={F(tail)}[atail];");
                finalV = "vtail";
                finalA = "atail";
            }

            fc.Append($"[{finalV}]format=yuv420p[vout];");
            fc.Append($"[{finalA}]aformat=sample_fmts=fltp:channel_layouts=stereo,aresample=48000[aout];");

            args.Add("-filter_complex");
            args.Add(fc.ToString());
            args.Add("-map"); args.Add("[vout]");
            args.Add("-map"); args.Add("[aout]");
            args.Add("-t"); args.Add(F(totalDur));
            args.Add("-c:v"); args.Add("libx264");
            args.Add("-preset"); args.Add(settings.Preset);
            args.Add("-crf"); args.Add(settings.Crf.ToString(CultureInfo.InvariantCulture));
            args.Add("-pix_fmt"); args.Add("yuv420p");
            args.Add("-r"); args.Add(fps.ToString(CultureInfo.InvariantCulture));
            args.Add("-g"); args.Add((fps * 2).ToString(CultureInfo.InvariantCulture));
            args.Add("-c:a"); args.Add("aac");
            args.Add("-b:a"); args.Add(settings.AudioBitrate);
            args.Add("-ar"); args.Add("48000");
            args.Add("-ac"); args.Add("2");
            args.Add("-movflags"); args.Add("+faststart");
            args.Add("-progress"); args.Add("pipe:1");
            args.Add("-nostats");
            args.Add("-y"); args.Add(output);

            var res = await Ffmpeg.RunAsync(args, null, composed, ct).ConfigureAwait(false);
            if (!res.Ok || !File.Exists(output) || new FileInfo(output).Length < 1000)
            {
                Ffmpeg.Log("xfade concat failed: " + res.Tail());
                return false;
            }
            return true;
        }

        private static async Task ConcatAsync(
            Project project,
            List<string> segments,
            string output,
            string temp,
            int w, int h, int fps,
            RenderSettings settings,
            CancellationToken ct)
        {
            if (segments.Count == 1)
            {
                File.Copy(segments[0], output, true);
                return;
            }

            bool hasTransition = false;
            for (int i = 0; i < Math.Min(segments.Count - 1, project.Clips.Count - 1); i++)
            {
                if (project.TransitionSeconds(project.Clips[i]) > 0.02)
                {
                    hasTransition = true;
                    break;
                }
            }

            if (hasTransition)
            {
                bool ok = await ConcatWithTransitionsAsync(project, segments, output, w, h, fps, settings, ct)
                    .ConfigureAwait(false);
                if (ok) return;
                Ffmpeg.Log("transition concat failed, falling back to normal concat");
            }

            var list = new StringBuilder();
            foreach (var s in segments)
            {
                string p = s.Replace("\\", "/").Replace("'", "'\\''");
                list.AppendLine($"file '{p}'");
            }
            string listFile = Path.Combine(temp, "segments.txt");
            File.WriteAllText(listFile, list.ToString(), new UTF8Encoding(false));

            var args = new List<string>
            {
                "-hide_banner", "-y", "-loglevel", "error", "-nostdin",
                "-f", "concat", "-safe", "0", "-i", listFile,
                "-c", "copy", "-movflags", "+faststart", "-y", output
            };
            var res = await Ffmpeg.RunAsync(args, null, 0, ct).ConfigureAwait(false);
            if (res.Ok && File.Exists(output) && new FileInfo(output).Length > 1000) return;

            Ffmpeg.Log("concat copy failed, retry re-encode: " + res.Tail());
            var args2 = new List<string>
            {
                "-hide_banner", "-y", "-loglevel", "error", "-nostdin",
                "-f", "concat", "-safe", "0", "-i", listFile,
                "-c:v", "libx264", "-preset", settings.Preset, "-crf", settings.Crf.ToString(CultureInfo.InvariantCulture),
                "-pix_fmt", "yuv420p", "-r", fps.ToString(CultureInfo.InvariantCulture),
                "-c:a", "aac", "-b:a", settings.AudioBitrate, "-ar", "48000", "-ac", "2",
                "-movflags", "+faststart", "-y", output
            };
            var res2 = await Ffmpeg.RunAsync(args2, null, 0, ct).ConfigureAwait(false);
            if (!res2.Ok)
                throw new Exception("拼接视频失败：" + res2.Tail());
        }

        private static async Task FinalPassAsync(
            Project project,
            string baseFile,
            string output,
            List<TextLayout> layouts,
            List<MusicItem> musics,
            int w, int h, int fps,
            double totalDur,
            RenderSettings settings,
            string temp,
            CancellationToken ct,
            Action<double> onProgress)
        {
            var args = new List<string> { "-hide_banner", "-y", "-loglevel", "error", "-nostdin", "-i", baseFile };

            foreach (var l in layouts)
            {
                args.Add("-loop"); args.Add("1");
                args.Add("-framerate"); args.Add(fps.ToString(CultureInfo.InvariantCulture));
                args.Add("-t"); args.Add(F(totalDur));
                args.Add("-i"); args.Add(l.PngPath);
            }
            foreach (var m in musics)
            {
                var media = project.MediaOf(m);
                if (media == null) continue;
                if (m.Loop)
                {
                    args.Add("-stream_loop"); args.Add("-1");
                }
                args.Add("-i"); args.Add(media.Path);
            }

            var fc = new StringBuilder();
            fc.Append("[0:v]null[v0];");
            for (int i = 0; i < layouts.Count; i++)
            {
                var l = layouts[i];
                var t = l.Item;
                double start = Math.Max(0, t.Start);
                double end = Math.Min(totalDur, t.End);
                double fadeIn = Math.Max(0, Math.Min(t.FadeIn, (end - start) * 0.45));
                double fadeOut = Math.Max(0, Math.Min(t.FadeOut, (end - start) * 0.45));

                fc.Append($"[{i + 1}:v]format=rgba");
                if (t.Anim != TextAnim.None)
                {
                    if (fadeIn > 0.01)
                        fc.Append($",fade=t=in:st={F(start)}:d={F(fadeIn)}:alpha=1");
                    if (fadeOut > 0.01)
                        fc.Append($",fade=t=out:st={F(Math.Max(start, end - fadeOut))}:d={F(fadeOut)}:alpha=1");
                }
                fc.Append($"[tx{i}];");

                string yExpr;
                if (t.Anim == TextAnim.SlideUp)
                {
                    int rise = Math.Max(12, (int)(h * 0.045));
                    yExpr = $"'{(int)l.Y}+(1-min(1,(t-{F(start)})/0.4))*{rise}'";
                }
                else
                {
                    yExpr = l.Y.ToString(CultureInfo.InvariantCulture);
                }

                fc.Append($"[v{i}][tx{i}]overlay=x={l.X}:y={yExpr}:enable='between(t,{F(start)},{F(end)})':format=auto[v{i + 1}];");
            }
            fc.Append($"[v{layouts.Count}]null[vout];");

            fc.Append("[0:a]aformat=sample_fmts=fltp:channel_layouts=stereo,aresample=48000[a0];");
            int mixCount = 1;
            for (int i = 0; i < musics.Count; i++)
            {
                var m = musics[i];
                var media = project.MediaOf(m);
                if (media == null) continue;
                int inputIndex = 1 + layouts.Count + i;
                double start = Math.Max(0, m.Start);
                double dur = Math.Max(0.05, Math.Min(m.Duration, totalDur - start));
                double trim = Math.Max(0, m.TrimStart);
                double vol = Math.Max(0, Math.Min(2, m.Volume));

                fc.Append($"[{inputIndex}:a]atrim=start={F(trim)}:duration={F(dur)},asetpts=PTS-STARTPTS,volume={F(vol)}");
                if (m.FadeIn > 0.01)
                    fc.Append($",afade=t=in:st=0:d={F(Math.Min(m.FadeIn, dur * 0.45))}");
                if (m.FadeOut > 0.01)
                    fc.Append($",afade=t=out:st={F(Math.Max(0, dur - Math.Min(m.FadeOut, dur * 0.45)))}:d={F(Math.Min(m.FadeOut, dur * 0.45))}");
                int delayMs = (int)Math.Round(start * 1000);
                if (delayMs > 0)
                    fc.Append($",adelay={delayMs}|{delayMs}");
                fc.Append($"[m{i}];");
                mixCount++;
            }

            if (mixCount == 1)
            {
                fc.Append("[a0]anull[aout]");
            }
            else
            {
                fc.Append("[a0]");
                for (int i = 0; i < musics.Count; i++)
                {
                    if (project.MediaOf(musics[i]) == null) continue;
                    fc.Append($"[m{i}]");
                }
                fc.Append($"amix=inputs={mixCount}:duration=first:normalize=0,alimiter=limit=0.95[aout]");
            }

            args.Add("-filter_complex"); args.Add(fc.ToString());
            args.Add("-map"); args.Add("[vout]");
            args.Add("-map"); args.Add("[aout]");
            args.Add("-t"); args.Add(F(totalDur));
            args.Add("-c:v"); args.Add("libx264");
            args.Add("-preset"); args.Add(settings.Preset);
            args.Add("-crf"); args.Add(settings.Crf.ToString(CultureInfo.InvariantCulture));
            args.Add("-pix_fmt"); args.Add("yuv420p");
            args.Add("-r"); args.Add(fps.ToString(CultureInfo.InvariantCulture));
            args.Add("-c:a"); args.Add("aac");
            args.Add("-b:a"); args.Add(settings.AudioBitrate);
            args.Add("-ar"); args.Add("48000");
            args.Add("-ac"); args.Add("2");
            args.Add("-movflags"); args.Add("+faststart");
            args.Add("-progress"); args.Add("pipe:1");
            args.Add("-nostats");
            args.Add("-y"); args.Add(output);

            var res = await Ffmpeg.RunAsync(args, onProgress, totalDur, ct).ConfigureAwait(false);
            if (!res.Ok)
                throw new Exception("最终合成失败：" + res.Tail());
        }
    }
}

