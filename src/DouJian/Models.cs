using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DouJian
{
    public enum MediaKind { Video, Image, Audio }

    public enum TextHAlign { Left, Center, Right }
    public enum TextVAlign { Top, Middle, Bottom }
    public enum TextAnim { None, Fade, SlideUp }

    public class MediaItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Path { get; set; } = "";
        public MediaKind Kind { get; set; }
        public string Name { get; set; } = "";
        public double Duration { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool HasAudio { get; set; }

        // 应用自带的示例音频，只出现在“音频”栏，不混进本地素材。
        public bool BuiltIn { get; set; }

        [JsonIgnore] public string ThumbPath { get; set; }
        [JsonIgnore] public string WavePath { get; set; }
        [JsonIgnore] public bool IsLoading { get; set; }
        [JsonIgnore] public System.Drawing.Image ThumbImage { get; set; }
        [JsonIgnore] public System.Drawing.Image WaveImage { get; set; }

        [JsonIgnore]
        public string KindLabel => Kind == MediaKind.Video ? "视频" : Kind == MediaKind.Image ? "图片" : "音乐";

        public string DurationLabel
        {
            get
            {
                if (Kind == MediaKind.Image) return "图片";
                var t = TimeSpan.FromSeconds(Math.Max(0, Duration));
                return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
            }
        }
    }

    public class Clip
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string MediaId { get; set; } = "";
        public double TrimStart { get; set; }
        public double Duration { get; set; } = 5;
        public double Speed { get; set; } = 1;

        public double Volume { get; set; } = 1;
        public bool Mute { get; set; }
        public string Filter { get; set; } = "原图";

        public double Brightness { get; set; }
        public double Contrast { get; set; } = 1;
        public double Saturation { get; set; } = 1;
        public double Zoom { get; set; } = 1;

        public double FadeIn { get; set; }
        public double FadeOut { get; set; }
        public bool FadeWhite { get; set; }

        // 片段自己的入场 / 出场动画；和两段之间的转场不是一回事。
        public string InAnimation { get; set; } = "无";
        public string OutAnimation { get; set; } = "无";
        public double AnimationDuration { get; set; } = 0.6;

        // 本片段接到下一段时使用的转场；最后一段不使用。
        public string Transition { get; set; } = "无";
        public double TransitionDuration { get; set; } = 0.5;

        // 0=主线路；正数=下方副线路一、二……；负数=上方副线路。
        public int Track { get; set; } = 0;

        [JsonIgnore] public double TimelineStart { get; set; }
        [JsonIgnore] public double TimelineEnd => TimelineStart + Duration;
    }

    public class TextItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Text { get; set; } = "双击修改文字";
        public string FontFamily { get; set; } = "Microsoft YaHei UI";
        public double FontSize { get; set; } = 72;
        public bool Bold { get; set; } = true;
        public string Color { get; set; } = "#FFFFFF";
        public string OutlineColor { get; set; } = "#101010";
        public double OutlineWidth { get; set; } = 3;
        public bool Shadow { get; set; } = true;

        public TextHAlign HAlign { get; set; } = TextHAlign.Center;
        public TextVAlign VAlign { get; set; } = TextVAlign.Bottom;
        public TextAnim Anim { get; set; } = TextAnim.Fade;

        public double Start { get; set; }
        public double Duration { get; set; } = 3;
        public double FadeIn { get; set; } = 0.35;
        public double FadeOut { get; set; } = 0.35;
        // 0=主线路；正数=下方副线路；负数=上方副线路；int.MinValue=旧项目没记录，按类型给默认值。
        public int Track { get; set; } = int.MinValue;

        [JsonIgnore] public double End => Start + Duration;
    }

    public class MusicItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string MediaId { get; set; } = "";
        public double TrimStart { get; set; }
        public double Start { get; set; }
        public double Duration { get; set; } = 10;
        public double Volume { get; set; } = 0.35;
        public double FadeIn { get; set; } = 0.6;
        public double FadeOut { get; set; } = 1.2;
        public bool Loop { get; set; } = true;
        // 0=主线路；正数=下方副线路；负数=上方副线路；int.MinValue=旧项目没记录，按类型给默认值。
        public int Track { get; set; } = int.MinValue;

        [JsonIgnore] public double End => Start + Duration;
    }

    public class Project
    {
        public string Name { get; set; } = "我的第一支视频";
        public string Aspect { get; set; } = "16:9";
        public int Fps { get; set; } = 30;
        public string ImageFit { get; set; } = "模糊背景";
        public List<MediaItem> Media { get; set; } = new List<MediaItem>();
        public List<Clip> Clips { get; set; } = new List<Clip>();
        public List<TextItem> Texts { get; set; } = new List<TextItem>();
        public List<MusicItem> Musics { get; set; } = new List<MusicItem>();

        [JsonIgnore]
        public double Duration
        {
            get
            {
                double t = 0;
                for (int i = 0; i < Clips.Count; i++)
                {
                    t += Math.Max(0, Clips[i].Duration);
                    if (i < Clips.Count - 1)
                        t -= TransitionSeconds(Clips[i]);
                }
                double total = Math.Max(0, t);
                // 文字/音乐可以放在视频结束之后；时间线总长度要跟着它们延长，
                // 多出来的部分预览/导出时是纯黑画面。
                foreach (var text in Texts)
                    total = Math.Max(total, Math.Max(0, text.End));
                foreach (var music in Musics)
                    total = Math.Max(total, Math.Max(0, music.End));
                return total;
            }
        }

        [JsonIgnore]
        public double AspectRatio
        {
            get
            {
                switch (Aspect)
                {
                    case "9:16": return 9.0 / 16.0;
                    case "1:1": return 1.0;
                    case "4:3": return 4.0 / 3.0;
                    default: return 16.0 / 9.0;
                }
            }
        }

        public void Layout()
        {
            double t = 0;
            for (int i = 0; i < Clips.Count; i++)
            {
                Clips[i].TimelineStart = t;
                t += Math.Max(0, Clips[i].Duration);
                if (i < Clips.Count - 1)
                    t -= TransitionSeconds(Clips[i]);
            }
        }

        public double TransitionSeconds(Clip clip)
        {
            if (clip == null || string.Equals(clip.Transition, "无", StringComparison.Ordinal))
                return 0;
            int index = Clips.IndexOf(clip);
            if (index < 0 || index >= Clips.Count - 1) return 0;
            var next = Clips[index + 1];
            double d = Math.Max(0, clip.TransitionDuration);
            double limit = Math.Min(Math.Max(0, clip.Duration), Math.Max(0, next.Duration)) * 0.5;
            return Math.Min(d, Math.Max(0, limit));
        }

        public MediaItem MediaOf(string id)
        {
            return Media.FirstOrDefault(m => m.Id == id);
        }

        public MediaItem MediaOf(Clip c) => MediaOf(c.MediaId);
        public MediaItem MediaOf(MusicItem m) => MediaOf(m.MediaId);

        public (int W, int H) CanvasSize(int shortSide)
        {
            double r = AspectRatio;
            int w, h;
            if (r > 1.001)
            {
                h = shortSide;
                w = (int)Math.Round(h * r);
            }
            else if (r < 0.999)
            {
                w = shortSide;
                h = (int)Math.Round(w / r);
            }
            else
            {
                w = h = shortSide;
            }
            if (w % 2 != 0) w++;
            if (h % 2 != 0) h++;
            return (w, h);
        }

        public string AspectLabel
        {
            get
            {
                switch (Aspect)
                {
                    case "9:16": return "竖屏 9:16";
                    case "1:1": return "方形 1:1";
                    case "4:3": return "经典 4:3";
                    default: return "横屏 16:9";
                }
            }
        }

        public Project Clone()
        {
            var json = ProjectJson.Serialize(this);
            return ProjectJson.Deserialize(json);
        }
    }

    public static class FilterPresets
    {
        public static readonly (string Name, string Code)[] Items =
        {
            ("原图", ""),
            ("鲜艳", "eq=saturation=1.35:contrast=1.05"),
            ("电影", "eq=contrast=1.12:saturation=0.9:brightness=-0.02,colorbalance=rs=-0.05:bs=0.08"),
            ("黑白", "hue=s=0,eq=contrast=1.08"),
            ("复古", "eq=saturation=0.75:contrast=0.95:brightness=0.03,colorbalance=rs=0.08:gs=0.02:bs=-0.08"),
            ("冷调", "colorbalance=bs=0.15:gs=0.03,eq=saturation=1.05"),
            ("暖调", "colorbalance=rs=0.12:gs=0.03,eq=saturation=1.1"),
            ("日系", "eq=brightness=0.06:saturation=0.85:contrast=0.95"),
            ("柔光", "gblur=sigma=1.2,eq=brightness=0.04:saturation=1.05"),
            ("锐化", "unsharp=5:5:0.8:5:5:0.0"),
            ("暗角", "vignette=PI/5"),
            ("胶片", "noise=alls=10:allf=t+u,eq=saturation=0.9:contrast=1.05")
        };

        public static string CodeOf(string name)
        {
            foreach (var item in Items)
                if (item.Name == name) return item.Code;
            return "";
        }

        public static string[] Names => Items.Select(i => i.Name).ToArray();
    }

    public static class ClipAnimationPresets
    {
        public static readonly string[] InNames =
        {
            "无", "淡入", "闪白入", "闪黑入", "左滑入", "右滑入", "上滑入", "下滑入",
            "放大进入", "旋转进入"
        };

        public static readonly string[] OutNames =
        {
            "无", "淡出", "闪白出", "闪黑出", "左滑出", "右滑出", "上滑出", "下滑出",
            "缩小退出", "旋转退出"
        };

        public static string Describe(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "无") return "无";
            if (name.EndsWith("入", StringComparison.Ordinal)) return "入场 · " + name;
            if (name.EndsWith("出", StringComparison.Ordinal)) return "出场 · " + name;
            return name;
        }
    }

    public static class TransitionPresets
    {
        public static readonly string[] Names =
        {
            "无", "叠化", "闪白", "闪黑", "向左滑", "向右滑", "向上滑", "向下滑",
            "圆形展开", "放大进入", "擦除左", "擦除右", "模糊", "旋转", "马赛克", "溶解"
        };

        public static string Code(string name)
        {
            switch (name)
            {
                case "叠化": return "fade";
                case "闪白": return "fadewhite";
                case "闪黑": return "fadeblack";
                case "向左滑": return "slideleft";
                case "向右滑": return "slideright";
                case "向上滑": return "slideup";
                case "向下滑": return "slidedown";
                case "圆形展开": return "circleopen";
                case "放大进入": return "zoomin";
                case "擦除左": return "wipeleft";
                case "擦除右": return "wiperight";
                case "模糊": return "hblur";
                case "旋转": return "radial";
                case "马赛克": return "pixelize";
                case "溶解": return "dissolve";
                default: return "fade";
            }
        }
    }

    public static class ProjectJson
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() },
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static string Serialize(Project p) => JsonSerializer.Serialize(p, Options);

        public static Project Deserialize(string json)
        {
            var p = JsonSerializer.Deserialize<Project>(json, Options) ?? new Project();
            p.Media ??= new List<MediaItem>();
            p.Clips ??= new List<Clip>();
            p.Texts ??= new List<TextItem>();
            p.Musics ??= new List<MusicItem>();
            p.Layout();
            return p;
        }

        public static void Save(Project p, string path)
        {
            File.WriteAllText(path, Serialize(p));
        }

        public static Project Load(string path)
        {
            return Deserialize(File.ReadAllText(path));
        }
    }

    public static class TimeText
    {
        public static string Short(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        public static string Precise(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss\.f") : t.ToString(@"m\:ss\.f");
        }
    }
}
