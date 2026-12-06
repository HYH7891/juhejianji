using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DouJian
{
    public partial class MainForm
    {
        private const int PropWidth = 280;

        private void BuildProperties()
        {
            if (_propsFlow == null) return;
            _buildingProps = true;
            _propsFlow.SuspendLayout();
            _propsFlow.Controls.Clear();

            if (_timeline.SelectedKind == TrackKind.Video)
            {
                var clip = _project.Clips.FirstOrDefault(c => c.Id == _timeline.SelectedId);
                if (clip != null)
                {
                    _propsTypeLabel.Text = "视频片段";
                    BuildClipProps(clip);
                }
                else
                {
                    _propsTypeLabel.Text = "项目";
                    BuildProjectProps();
                }
            }
            else if (_timeline.SelectedKind == TrackKind.Text)
            {
                var t = _project.Texts.FirstOrDefault(x => x.Id == _timeline.SelectedId);
                if (t != null)
                {
                    _propsTypeLabel.Text = "文字";
                    BuildTextProps(t);
                }
                else
                {
                    _propsTypeLabel.Text = "项目";
                    BuildProjectProps();
                }
            }
            else if (_timeline.SelectedKind == TrackKind.Music)
            {
                var m = _project.Musics.FirstOrDefault(x => x.Id == _timeline.SelectedId);
                if (m != null)
                {
                    _propsTypeLabel.Text = "音乐";
                    BuildMusicProps(m);
                }
                else
                {
                    _propsTypeLabel.Text = "项目";
                    BuildProjectProps();
                }
            }
            else
            {
                _propsTypeLabel.Text = "项目";
                BuildProjectProps();
            }

            _propsFlow.ResumeLayout(true);
            _buildingProps = false;

            if (!string.IsNullOrEmpty(_pendingFocusTextId))
            {
                var box = _propsFlow.Controls.OfType<UiTextBox>().FirstOrDefault(b => (b.Tag as string) == "textcontent");
                if (box != null)
                {
                    _pendingFocusTextId = null;
                    BeginInvoke(new Action(() =>
                    {
                        box.SelectAllText();
                    }));
                }
            }
        }

        private void BuildProjectProps()
        {
            AddSection("项目设置");

            AddCaption("项目名称");
            var name = new UiTextBox { Height = 38, Text = _project.Name };
            name.TextChanged += (s, e) =>
            {
                if (_buildingProps) return;
                _project.Name = name.Text;
                UpdateTitle();
                RestartEditGroup();
            };
            name.Enter += (s, e) => PushUndoSnapshot();
            Add(name);

            AddCaption("画幅");
            var aspect = new DarkComboBox { Width = PropWidth };
            aspect.Items.AddRange(new object[] { "横屏 16:9（B站 / 电视）", "竖屏 9:16（抖音 / 视频号）", "方形 1:1（朋友圈）", "经典 4:3" });
            aspect.SelectedIndex = _project.Aspect == "9:16" ? 1 : _project.Aspect == "1:1" ? 2 : _project.Aspect == "4:3" ? 3 : 0;
            aspect.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || aspect.SelectedIndex < 0) return;
                PushUndoSnapshot();
                _project.Aspect = aspect.SelectedIndex == 1 ? "9:16" : aspect.SelectedIndex == 2 ? "1:1" : aspect.SelectedIndex == 3 ? "4:3" : "16:9";
                LayoutStage();
                SchedulePreview();
                CompleteMutation(false);
                CommitNow();
                UpdateStats();
            };
            Add(aspect);

            AddCaption("帧率");
            var fps = new DarkComboBox { Width = PropWidth };
            fps.Items.AddRange(new object[] { "30 帧 / 秒（推荐）", "25 帧 / 秒（电影感）", "60 帧 / 秒（更流畅）" });
            fps.SelectedIndex = _project.Fps == 25 ? 1 : _project.Fps == 60 ? 2 : 0;
            fps.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || fps.SelectedIndex < 0) return;
                PushUndoSnapshot();
                _project.Fps = fps.SelectedIndex == 1 ? 25 : fps.SelectedIndex == 2 ? 60 : 30;
                SchedulePreview();
                CompleteMutation(false);
                CommitNow();
            };
            Add(fps);

            AddCaption("图片显示方式");
            var fit = new DarkComboBox { Width = PropWidth };
            fit.Items.AddRange(new object[] { "模糊背景（好看）", "适应画面（留黑边）", "裁剪填满（无黑边）" });
            fit.SelectedIndex = _project.ImageFit == "适应画面" ? 1 : _project.ImageFit == "裁剪填满" ? 2 : 0;
            fit.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || fit.SelectedIndex < 0) return;
                PushUndoSnapshot();
                _project.ImageFit = fit.SelectedIndex == 1 ? "适应画面" : fit.SelectedIndex == 2 ? "裁剪填满" : "模糊背景";
                SchedulePreview();
                CompleteMutation(false);
                CommitNow();
            };
            Add(fit);

            AddSection("界面");
            AddToggle("云母背景", Mica.Enabled, ToggleMica);
            AddNote("Windows 11 的半透明磨砂质感。\n如果电脑比较卡，可以关掉它。");

            AddSection("项目概况");
            var (w, h) = _project.CanvasSize(1080);
            AddNote($"素材库 {_project.Media.Count} 个素材\n时间线 {_project.Clips.Count} 段画面 · {_project.Texts.Count} 条文字 · {_project.Musics.Count} 段音乐\n画布 {w}×{h} · 总时长 {TimeText.Short(_project.Duration)}");

            AddSection("快捷操作");
            var quick = new UiButton { Kind = UiButtonKind.Soft, Text = "✨ 一键成片", Size = new Size(PropWidth, 34), Font = Theme.Font(9f) };
            quick.Click += (s, e) => QuickMovie();
            Add(quick);
            var export = new UiButton { Kind = UiButtonKind.Primary, Text = "导出视频", Size = new Size(PropWidth, 36), Font = Theme.Font(9f, FontStyle.Bold) };
            export.Click += (s, e) => OpenExportDialog();
            Add(export);
            var help = new UiButton { Kind = UiButtonKind.Ghost, Text = "打开新手教程", Size = new Size(PropWidth, 32), Font = Theme.Font(8.5f) };
            help.Click += (s, e) => OpenHelp();
            Add(help);

            AddNote("小技巧：\n· 双击素材卡片，就能加到时间线\n· 拖动片段左右边缘可以裁剪\n· 文字和音乐可以拖动改变出现时间");
        }

        private void ToggleMica(bool on)
        {
            Mica.Enabled = on;
            AppSettings.Data.MicaEnabled = on;
            AppSettings.Save();
            try { Mica.ApplyNative(this, on); } catch { }
            Mica.Invalidate();
            Invalidate(true);
            Refresh();
            ShowToast(on ? "云母背景已开启" : "云母背景已关闭");
        }

        private void BuildClipProps(Clip c)
        {
            var media = _project.MediaOf(c);
            AddSection("视频片段");
            var title = new Label
            {
                Text = media?.Name ?? "素材",
                Font = Theme.Font(10f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = false,
                Width = PropWidth,
                Height = 22,
                AutoEllipsis = true
            };
            Add(title);
            AddNote(media == null ? "素材丢失" :
                $"原片 {TimeText.Short(media.Duration)} · {media.Width}×{media.Height}\n当前片段 {TimeText.Short(c.Duration)} · 速度 {c.Speed:0.##}×");

            AddButtonRow(
                MakeAction("✂ 分割", () => SplitSelected()),
                MakeAction("复制", () => DuplicateSelected()),
                MakeAction("删除", () => DeleteSelected(), UiButtonKind.Danger));

            AddSection("裁剪");
            double maxTrim = media != null && media.Kind == MediaKind.Video && media.Duration > 0
                ? Math.Max(0, media.Duration - c.Duration * c.Speed) : 600;
            AddSlider("片头偏移", 0, Math.Max(0.01, maxTrim), c.TrimStart, " 秒", false, v =>
            {
                c.TrimStart = Math.Max(0, Math.Min(maxTrim, v));
                if (media != null && media.Duration > 0)
                    c.Duration = Math.Min(c.Duration, Math.Max(0.2, (media.Duration - c.TrimStart) / Math.Max(0.25, c.Speed)));
            }, true);

            double maxDur = media != null && media.Kind == MediaKind.Video && media.Duration > 0
                ? Math.Max(0.2, (media.Duration - c.TrimStart) / Math.Max(0.25, c.Speed)) : 600;
            AddSlider("片段时长", 0.2, maxDur, c.Duration, " 秒", false, v =>
            {
                c.Duration = Math.Max(0.2, Math.Min(maxDur, v));
            }, true);

            AddSection("速度");
            AddSlider("播放速度", 0.5, 2.0, c.Speed, "×", false, v =>
            {
                double oldDur = c.Duration;
                double oldSpeed = c.Speed;
                double newSpeed = Math.Max(0.5, Math.Min(2.0, v));
                c.Speed = newSpeed;
                double newDur = oldDur * oldSpeed / newSpeed;
                double max = media != null && media.Duration > 0
                    ? Math.Max(0.2, (media.Duration - c.TrimStart) / newSpeed) : 600;
                c.Duration = Math.Max(0.2, Math.Min(max, newDur));
            }, true);
            AddNote("加速后片段会变短，减速会变长。");

            AddSection("声音");
            AddSlider("片段音量", 0, 200, c.Volume * 100, "%", true, v => c.Volume = v / 100.0, false);
            AddToggle("静音原声", c.Mute, v => c.Mute = v);

            AddSection("画面");
            AddCaption("滤镜");
            var filter = new DarkComboBox { Width = PropWidth };
            filter.Items.AddRange(FilterPresets.Names);
            filter.SelectedItem = c.Filter;
            if (filter.SelectedIndex < 0) filter.SelectedIndex = 0;
            filter.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || filter.SelectedIndex < 0) return;
                PushUndoSnapshot();
                c.Filter = filter.SelectedItem.ToString();
                CompleteMutation(false);
                CommitNow();
            };
            Add(filter);

            AddSlider("亮度", -30, 30, c.Brightness * 100, "", true, v => c.Brightness = v / 100.0, false);
            AddSlider("对比度", 50, 160, c.Contrast * 100, "%", true, v => c.Contrast = v / 100.0, false);
            AddSlider("饱和度", 0, 200, c.Saturation * 100, "%", true, v => c.Saturation = v / 100.0, false);
            AddSlider("画面放大", 100, 200, c.Zoom * 100, "%", true, v => c.Zoom = v / 100.0, false);

            AddSection("转场");
            AddSlider("淡入时长", 0, 2, c.FadeIn, " 秒", false, v => c.FadeIn = v, false);
            AddSlider("淡出时长", 0, 2, c.FadeOut, " 秒", false, v => c.FadeOut = v, false);
            AddToggle("淡出到白色", c.FadeWhite, v => c.FadeWhite = v);
            AddNote("给所有片段统一加淡入淡出，可以点时间线上方的“淡入淡出”。");

            AddDivider();
            var del = new UiButton { Kind = UiButtonKind.Danger, Text = "删除这个片段", Size = new Size(PropWidth, 36), Font = Theme.Font(9f) };
            del.Click += (s, e) => DeleteSelected();
            Add(del);
        }

        private void BuildTextProps(TextItem t)
        {
            AddSection("文字内容");
            var box = new UiTextBox { Height = 86, Multiline = true, Tag = "textcontent", Text = t.Text };
            box.TextChanged += (s, e) =>
            {
                if (_buildingProps) return;
                PushUndoSnapshot();
                t.Text = box.Text;
                CompleteMutation(false);
                RestartEditGroup();
            };
            Add(box);
            AddNote("可以换行。文字会实时出现在预览里。");

            AddSection("快速样式");
            AddButtonRow(
                MakeTextPreset("大标题", 0),
                MakeTextPreset("底部字幕", 1),
                MakeTextPreset("综艺花字", 2));
            AddNote("先点样式，再改下面的字体和颜色。");

            AddSection("样式");
            AddCaption("字体");
            var font = new DarkComboBox { Width = PropWidth };
            font.Items.AddRange(new object[] { "Microsoft YaHei UI", "微软雅黑", "SimHei", "KaiTi", "FangSong", "Arial", "Impact", "Comic Sans MS" });
            font.SelectedItem = t.FontFamily;
            if (font.SelectedIndex < 0) font.SelectedIndex = 0;
            font.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || font.SelectedIndex < 0) return;
                PushUndoSnapshot();
                t.FontFamily = font.SelectedItem.ToString();
                CompleteMutation(false);
                CommitNow();
            };
            Add(font);

            AddSlider("字号", 24, 160, t.FontSize, "", true, v => t.FontSize = v, false);
            AddToggle("加粗", t.Bold, v => t.Bold = v);
            AddToggle("文字阴影", t.Shadow, v => t.Shadow = v);
            AddSlider("描边粗细", 0, 8, t.OutlineWidth, "", false, v => t.OutlineWidth = v, false);
            AddColor("文字颜色", t.Color, v => { t.Color = v; });
            AddColor("描边颜色", t.OutlineColor, v => { t.OutlineColor = v; });

            AddSection("位置");
            AddCaption("水平对齐");
            var hAlign = new DarkComboBox { Width = PropWidth };
            hAlign.Items.AddRange(new object[] { "靠左", "居中", "靠右" });
            hAlign.SelectedIndex = (int)t.HAlign;
            hAlign.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || hAlign.SelectedIndex < 0) return;
                PushUndoSnapshot();
                t.HAlign = (TextHAlign)hAlign.SelectedIndex;
                CompleteMutation(false);
                CommitNow();
            };
            Add(hAlign);

            AddCaption("垂直位置");
            var vAlign = new DarkComboBox { Width = PropWidth };
            vAlign.Items.AddRange(new object[] { "顶部", "中间", "底部（字幕）" });
            vAlign.SelectedIndex = (int)t.VAlign;
            vAlign.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || vAlign.SelectedIndex < 0) return;
                PushUndoSnapshot();
                t.VAlign = (TextVAlign)vAlign.SelectedIndex;
                CompleteMutation(false);
                CommitNow();
            };
            Add(vAlign);

            AddSection("出现时间");
            double maxStart = Math.Max(0, _project.Duration - 0.2);
            AddSlider("开始时间", 0, Math.Max(0.01, maxStart), t.Start, " 秒", false, v =>
            {
                t.Start = Math.Max(0, Math.Min(maxStart, v));
                if (t.Start + t.Duration > _project.Duration)
                    t.Duration = Math.Max(0.2, _project.Duration - t.Start);
            }, true);
            AddSlider("显示时长", 0.2, Math.Max(0.2, _project.Duration - t.Start), t.Duration, " 秒", false, v => t.Duration = v, true);

            AddCaption("出场动画");
            var anim = new DarkComboBox { Width = PropWidth };
            anim.Items.AddRange(new object[] { "无（直接出现）", "淡入（推荐）", "上滑进入" });
            anim.SelectedIndex = (int)t.Anim;
            anim.SelectedIndexChanged += (s, e) =>
            {
                if (_buildingProps || anim.SelectedIndex < 0) return;
                PushUndoSnapshot();
                t.Anim = (TextAnim)anim.SelectedIndex;
                CompleteMutation(false);
                CommitNow();
            };
            Add(anim);

            var fromPlayhead = new UiButton { Kind = UiButtonKind.Soft, Text = "从播放头开始", Size = new Size(PropWidth, 32), Font = Theme.Font(8.5f) };
            fromPlayhead.Click += (s, e) =>
            {
                PushUndoSnapshot();
                t.Start = Math.Max(0, Math.Min(_project.Duration - 0.2, _timeline.Playhead));
                if (t.Start + t.Duration > _project.Duration) t.Duration = Math.Max(0.2, _project.Duration - t.Start);
                CompleteMutation(true);
                CommitNow();
            };
            Add(fromPlayhead);

            AddButtonRow(
                MakeAction("复制", () => DuplicateSelected()),
                MakeAction("删除", () => DeleteSelected(), UiButtonKind.Danger));
        }

        private void BuildMusicProps(MusicItem m)
        {
            var media = _project.MediaOf(m);
            AddSection("背景音乐");
            var title = new Label
            {
                Text = media?.Name ?? "音乐",
                Font = Theme.Font(10f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = false,
                Width = PropWidth,
                Height = 22,
                AutoEllipsis = true
            };
            Add(title);
            AddNote(media == null ? "素材丢失" : $"原曲 {TimeText.Short(media.Duration)} · 已用 {TimeText.Short(m.Duration)}");

            AddSection("音量");
            AddSlider("音乐音量", 0, 100, m.Volume * 100, "%", true, v => m.Volume = v / 100.0, false);
            AddNote("建议 25%～40%，这样不会盖住视频里的说话声。");

            AddSection("时间");
            double maxStart = Math.Max(0, _project.Duration - 0.5);
            AddSlider("开始时间", 0, Math.Max(0.01, maxStart), m.Start, " 秒", false, v =>
            {
                m.Start = Math.Max(0, Math.Min(maxStart, v));
                if (m.Start + m.Duration > _project.Duration)
                    m.Duration = Math.Max(0.5, _project.Duration - m.Start);
            }, true);
            double maxDur = Math.Max(0.5, _project.Duration - m.Start);
            AddSlider("播放时长", 0.5, maxDur, m.Duration, " 秒", false, v => m.Duration = v, true);

            AddSection("衔接");
            AddSlider("淡入", 0, 3, m.FadeIn, " 秒", false, v => m.FadeIn = v, false);
            AddSlider("淡出", 0, 3, m.FadeOut, " 秒", false, v => m.FadeOut = v, false);
            AddToggle("循环播放（不够长时）", m.Loop, v => m.Loop = v);

            AddDivider();
            var del = new UiButton { Kind = UiButtonKind.Danger, Text = "删除这段音乐", Size = new Size(PropWidth, 36), Font = Theme.Font(9f) };
            del.Click += (s, e) => DeleteSelected();
            Add(del);
        }

        // ---------- property helpers ----------
        private void AddSection(string text)
        {
            var l = new Label
            {
                Text = text,
                Font = Theme.Font(9.8f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = false,
                Width = PropWidth,
                Height = 24,
                Margin = new Padding(0, 12, 0, 8)
            };
            _propsFlow.Controls.Add(l);
        }

        private void AddCaption(string text)
        {
            var l = new Label
            {
                Text = text,
                Font = Theme.Font(8.2f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Width = PropWidth,
                Height = 18,
                Margin = new Padding(0, 2, 0, 4)
            };
            _propsFlow.Controls.Add(l);
        }

        private void AddNote(string text)
        {
            var l = new Label
            {
                Text = text,
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                Width = PropWidth,
                Height = 20 + (text.Count(ch => ch == '\n') * 15),
                Margin = new Padding(0, 2, 0, 8)
            };
            _propsFlow.Controls.Add(l);
        }

        private void Add(Control c)
        {
            c.Width = PropWidth;
            c.Margin = new Padding(0, 0, 0, 8);
            _propsFlow.Controls.Add(c);
        }

        private void AddDivider()
        {
            var p = new Panel
            {
                Width = PropWidth,
                Height = 1,
                BackColor = Theme.BorderSoft,
                Margin = new Padding(0, 8, 0, 12)
            };
            _propsFlow.Controls.Add(p);
        }

        private UiButton MakeTextPreset(string text, int preset)
        {
            var b = new UiButton { Kind = UiButtonKind.Soft, Text = text, Size = new Size(88, 32), Font = Theme.Font(8.2f) };
            b.Click += (s, e) =>
            {
                var t = _project.Texts.FirstOrDefault(x => x.Id == _timeline.SelectedId);
                if (t == null) return;
                PushUndoSnapshot();
                FlushEditGroup();
                ApplyTextPreset(t, preset);
                CompleteMutation(true);
                CommitNow();
                ShowToast("样式已套用，还能继续改");
            };
            return b;
        }

        private static void ApplyTextPreset(TextItem t, int preset)
        {
            if (preset == 1)
            {
                t.FontFamily = "Microsoft YaHei UI";
                t.FontSize = 54;
                t.Bold = false;
                t.Color = "#FFFFFF";
                t.OutlineColor = "#101010";
                t.OutlineWidth = 2;
                t.Shadow = true;
                t.HAlign = TextHAlign.Center;
                t.VAlign = TextVAlign.Bottom;
                t.Anim = TextAnim.None;
            }
            else if (preset == 2)
            {
                t.FontFamily = "Microsoft YaHei UI";
                t.FontSize = 84;
                t.Bold = true;
                t.Color = "#FFE066";
                t.OutlineColor = "#20140A";
                t.OutlineWidth = 5;
                t.Shadow = true;
                t.HAlign = TextHAlign.Center;
                t.VAlign = TextVAlign.Middle;
                t.Anim = TextAnim.SlideUp;
            }
            else
            {
                t.FontFamily = "Microsoft YaHei UI";
                t.FontSize = 92;
                t.Bold = true;
                t.Color = "#FFFFFF";
                t.OutlineColor = "#101010";
                t.OutlineWidth = 4;
                t.Shadow = true;
                t.HAlign = TextHAlign.Center;
                t.VAlign = TextVAlign.Middle;
                t.Anim = TextAnim.Fade;
            }
        }

        private UiButton MakeAction(string text, Action action, UiButtonKind kind = UiButtonKind.Ghost)
        {
            var b = new UiButton { Kind = kind, Text = text, Size = new Size(88, 32), Font = Theme.Font(8.2f) };
            b.Click += (s, e) => action();
            return b;
        }

        private void AddButtonRow(params UiButton[] buttons)
        {
            var p = new Panel { Width = PropWidth, Height = 36, Margin = new Padding(0, 2, 0, 10), BackColor = Theme.Panel };
            int x = 0;
            foreach (var b in buttons)
            {
                b.Location = new Point(x, 2);
                b.Size = new Size(88, 32);
                p.Controls.Add(b);
                x += 92;
            }
            _propsFlow.Controls.Add(p);
        }

        private void AddToggle(string caption, bool value, Action<bool> onChange)
        {
            var p = new Panel { Width = PropWidth, Height = 30, Margin = new Padding(0, 0, 0, 6), BackColor = Theme.Panel };
            var l = new Label
            {
                Text = caption,
                Font = Theme.Font(8.8f),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(0, 5),
                Size = new Size(220, 20)
            };
            var t = new ToggleSwitch { Location = new Point(242, 3), Size = new Size(38, 22), Checked = value };
            t.CheckedChanged += (s, e) =>
            {
                if (_buildingProps) return;
                PushUndoSnapshot();
                onChange(t.Checked);
                CompleteMutation(false);
                CommitNow();
            };
            p.Controls.Add(l);
            p.Controls.Add(t);
            _propsFlow.Controls.Add(p);
        }

        private void AddSlider(string caption, double min, double max, double value, string suffix, bool integer, Action<double> onChange, bool rebuildOnCommit)
        {
            var s = new LabeledSlider
            {
                Caption = caption,
                Minimum = Math.Min(min, max),
                Maximum = Math.Max(min, max),
                Value = Math.Max(Math.Min(min, max), Math.Min(Math.Max(min, max), value)),
                Suffix = suffix,
                Integer = integer,
                Width = PropWidth,
                Height = 54,
                Margin = new Padding(0, 2, 0, 4)
            };
            s.ValueChanged += (ev, args) =>
            {
                if (_buildingProps) return;
                PushUndoSnapshot();
                onChange(s.Value);
                CompleteMutation(false);
                RestartEditGroup();
            };
            s.DragCompleted += (ev, args) =>
            {
                if (_buildingProps) return;
                CommitNow();
                if (rebuildOnCommit)
                {
                    BuildProperties();
                }
            };
            _propsFlow.Controls.Add(s);
        }

        private void AddColor(string caption, string hex, Action<string> onChange)
        {
            AddCaption(caption);
            var color = TextPainter.ParseColor(hex, Color.White);
            var b = new UiButton
            {
                Kind = UiButtonKind.Soft,
                Text = "■  " + hex.ToUpperInvariant(),
                Size = new Size(PropWidth, 34),
                Font = Theme.Font(8.5f),
                ForeColor = color
            };
            b.Click += (s, e) =>
            {
                using var dlg = new ColorDialog { Color = color, FullOpen = true };
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                color = dlg.Color;
                string h = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                b.Text = "■  " + h;
                b.ForeColor = color;
                PushUndoSnapshot();
                onChange(h);
                CompleteMutation(false);
                CommitNow();
            };
            Add(b);
        }
    }
}

