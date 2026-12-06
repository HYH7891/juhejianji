using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DouJian
{
    public partial class MainForm
    {
        private CancellationTokenSource _thumbCts;

        private static readonly string[] VideoExt = { ".mp4", ".mov", ".mkv", ".avi", ".webm", ".m4v", ".wmv", ".flv" };
        private static readonly string[] ImageExt = { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif", ".tif", ".tiff" };
        private static readonly string[] AudioExt = { ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".wma" };

        private void ImportFilesDialog(string filter = null, Action<MediaItem> after = null)
        {
            using var ofd = new OpenFileDialog
            {
                Title = "选择素材（可以多选）",
                Multiselect = true,
                Filter = filter ?? "所有支持的素材|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.wmv;*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif;*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg|视频|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.wmv|图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif|音频|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg|所有文件|*.*",
                InitialDirectory = Directory.Exists(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos))
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (ofd.ShowDialog(this) == DialogResult.OK)
                _ = ImportFilesAsync(ofd.FileNames, after);
        }

        private async Task<List<MediaItem>> ImportFilesAsync(IEnumerable<string> paths, Action<MediaItem> after = null)
        {
            if (_importing)
            {
                ShowToast("正在导入，请稍等…");
                return new List<MediaItem>();
            }
            var files = paths.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (files.Count == 0) return new List<MediaItem>();

            _importing = true;
            _importVisualBtn.Enabled = false;
            _importAudioBtn.Enabled = false;
            SetStatus("正在导入素材…", false);
            PushUndoSnapshot();
            int added = 0;
            MediaItem lastAdded = null;
            var addedItems = new List<MediaItem>();
            var beforeIds = new HashSet<string>(_project.Media.Select(m => m.Id));

            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    string path = files[i];
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    if (!VideoExt.Contains(ext) && !ImageExt.Contains(ext) && !AudioExt.Contains(ext)) continue;
                    var existing = _project.Media.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        lastAdded = existing;
                        addedItems.Add(existing);
                        continue;
                    }

                    SetStatus($"正在读取 {Path.GetFileName(path)} …（{i + 1}/{files.Count}）", false);
                    var item = new MediaItem
                    {
                        Path = path,
                        Name = Path.GetFileNameWithoutExtension(path),
                        Kind = ImageExt.Contains(ext) ? MediaKind.Image : AudioExt.Contains(ext) ? MediaKind.Audio : MediaKind.Video
                    };

                    if (item.Kind == MediaKind.Image)
                    {
                        try
                        {
                            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            using var img = Image.FromStream(fs);
                            item.Width = img.Width;
                            item.Height = img.Height;
                        }
                        catch
                        {
                            item.Width = 1920;
                            item.Height = 1080;
                        }
                    }
                    else
                    {
                        try
                        {
                            var info = await Ffmpeg.ProbeAsync(path);
                            item.Duration = info.Duration;
                            item.Width = info.Width;
                            item.Height = info.Height;
                            item.HasAudio = info.HasAudio;
                            if (info.HasVideo) item.Kind = MediaKind.Video;
                            else if (info.HasAudio) item.Kind = MediaKind.Audio;
                            if (item.Kind == MediaKind.Video && item.Duration <= 0.05)
                                item.Duration = 5;
                        }
                        catch (Exception ex)
                        {
                            Ffmpeg.Log("Probe failed: " + ex.Message);
                        }
                    }

                    _project.Media.Add(item);
                    lastAdded = item;
                    addedItems.Add(item);
                    added++;
                }

                RefreshLibrary();
                if (added > 0)
                {
                    _dirty = true;
                    UpdateTitle();
                    UpdateStats();
                    CommitNow();
                    SetStatus($"● 已导入 {added} 个素材", false);
                    ShowToast($"已导入 {added} 个素材，双击卡片加到时间线");
                    if (_project.Clips.Count == 0) ShowWelcome(true);
                }
                else
                {
                    if (_inEditGroup) { _inEditGroup = false; }
                    SetStatus("没有新增素材", false);
                }
                after?.Invoke(lastAdded);
            }
            catch (Exception ex)
            {
                Ffmpeg.Log("Import error: " + ex);
                MessageBox.Show(this, "导入时出了点问题：\n" + ex.Message, "导入素材", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _importing = false;
                _importVisualBtn.Enabled = true;
                _importAudioBtn.Enabled = true;
                _ = CheckEngineAsync();
            }
            return addedItems;
        }

        private void RefreshLibrary()
        {
            if (_libraryFlow == null) return;
            _thumbCts?.Cancel();
            _thumbCts = new CancellationTokenSource();
            _libraryFlow.SuspendLayout();
            while (_libraryFlow.Controls.Count > 0)
            {
                var c = _libraryFlow.Controls[0];
                _libraryFlow.Controls.RemoveAt(0);
                c.Dispose();
            }

            if (_project.Media.Count == 0)
            {
                var empty = new Panel { Width = 248, Height = 166, BackColor = Theme.Panel2, Margin = new Padding(4, 10, 0, 10) };
                empty.Paint += (s, e) =>
                {
                    using var pen = new Pen(Theme.Border) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                    using var path = Theme.Round(new Rectangle(0, 0, empty.Width - 1, empty.Height - 1), 12);
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    e.Graphics.DrawPath(pen, path);
                };
                var icon = new Label
                {
                    Text = "🎞",
                    Font = new Font("Segoe UI Emoji", 26f),
                    ForeColor = Theme.Muted2,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter,
                    AutoSize = false,
                    Location = new Point(0, 20),
                    Size = new Size(248, 50)
                };
                var t1 = new Label
                {
                    Text = "素材库还是空的",
                    Font = Theme.Font(9.5f, FontStyle.Bold),
                    ForeColor = Theme.Text,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter,
                    AutoSize = false,
                    Location = new Point(0, 76),
                    Size = new Size(248, 22)
                };
                var t2 = new Label
                {
                    Text = "点上面按钮，或把文件拖进来",
                    Font = Theme.Font(7.8f),
                    ForeColor = Theme.Muted2,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter,
                    AutoSize = false,
                    Location = new Point(0, 100),
                    Size = new Size(248, 20)
                };
                var btn = new UiButton { Kind = UiButtonKind.Soft, Text = "＋ 导入素材", Size = new Size(116, 30), Location = new Point(66, 126), Font = Theme.Font(8.2f) };
                btn.Click += (s, e) => ImportFilesDialog();
                empty.Controls.Add(icon);
                empty.Controls.Add(t1);
                empty.Controls.Add(t2);
                empty.Controls.Add(btn);
                _libraryEmpty = empty;
                _libraryFlow.Controls.Add(empty);
            }
            else
            {
                foreach (var item in _project.Media.ToList())
                {
                    var card = new MediaCard(item);
                    card.AddRequested += (s, e) => AddMediaToTimeline(item, -1);
                    card.RemoveRequested += (s, e) => RemoveMedia(item);
                    card.RevealRequested += (s, e) => RevealInExplorer(item.Path);
                    _libraryFlow.Controls.Add(card);
                    if (item.ThumbImage == null)
                        _ = LoadThumbAsync(item, card, _thumbCts.Token);
                }
            }

            _libraryFlow.ResumeLayout(true);
            if (_libCountLabel != null)
                _libCountLabel.Text = _project.Media.Count + " 个素材";
        }

        private async Task LoadThumbAsync(MediaItem item, MediaCard card, CancellationToken ct)
        {
            try
            {
                if (item.ThumbImage != null)
                {
                    if (item.Kind == MediaKind.Audio && item.WaveImage == null)
                        _ = LoadWaveAsync(item, ct);
                    return;
                }
                Image image = null;
                if (item.Kind == MediaKind.Image)
                {
                    image = await Task.Run(() =>
                    {
                        try
                        {
                            using var fs = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            using var src = Image.FromStream(fs);
                            return (Image)new Bitmap(src);
                        }
                        catch { return null; }
                    }, ct);
                }
                if (image == null && Ffmpeg.Available)
                {
                    string outPath = Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(item.Path, ".jpg"));
                    if (!File.Exists(outPath) || new FileInfo(outPath).Length < 100)
                        await Ffmpeg.MakeThumbAsync(item.Path, item.Kind, item.Duration, outPath, ct);
                    if (File.Exists(outPath))
                    {
                        image = await Task.Run(() =>
                        {
                            try
                            {
                                using var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                                using var src = Image.FromStream(fs);
                                return (Image)new Bitmap(src);
                            }
                            catch { return null; }
                        }, ct);
                    }
                }
                if (ct.IsCancellationRequested || image == null) return;
                item.ThumbImage = image;
                if (!card.IsDisposed) card.BeginInvoke(new Action(() => card.Invalidate()));
                if (item.Kind == MediaKind.Audio)
                    _ = LoadWaveAsync(item, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Ffmpeg.Log("Thumb error: " + ex.Message); }
        }

        private async Task LoadWaveAsync(MediaItem item, CancellationToken ct)
        {
            try
            {
                if (item.WaveImage != null || !Ffmpeg.Available) return;
                string outPath = Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(item.Path, ".wave.png"));
                if (!File.Exists(outPath) || new FileInfo(outPath).Length < 100)
                    await Ffmpeg.MakeWaveAsync(item.Path, outPath, ct);
                if (!File.Exists(outPath) || ct.IsCancellationRequested) return;
                var image = await Task.Run(() =>
                {
                    try
                    {
                        using var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var src = Image.FromStream(fs);
                        return (Image)new Bitmap(src);
                    }
                    catch { return null; }
                }, ct);
                if (image == null || ct.IsCancellationRequested) return;
                item.WaveImage = image;
                if (_timeline != null && !_timeline.IsDisposed)
                    _timeline.BeginInvoke(new Action(() => _timeline.Invalidate()));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Ffmpeg.Log("Wave error: " + ex.Message); }
        }

        private void RemoveMedia(MediaItem item)
        {
            int used = _project.Clips.Count(c => c.MediaId == item.Id) + _project.Musics.Count(m => m.MediaId == item.Id);
            if (used > 0)
            {
                var r = MessageBox.Show(this, $"“{item.Name}”正在时间线上使用（{used} 处）。\n\n移除素材会同时删除这些片段，继续吗？", "移除素材", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return;
            }
            PushUndoSnapshot();
            _project.Clips.RemoveAll(c => c.MediaId == item.Id);
            _project.Musics.RemoveAll(m => m.MediaId == item.Id);
            _project.Media.Remove(item);
            try { item.ThumbImage?.Dispose(); } catch { }
            item.ThumbImage = null;
            _timeline.ClearSelection();
            CompleteMutation(true);
            RefreshLibrary();
            CommitNow();
            ShowToast("已从素材库移除");
        }

        private void RevealInExplorer(string path)
        {
            try
            {
                if (File.Exists(path))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                else
                    ShowToast("文件找不到了，可能被移动了");
            }
            catch (Exception ex)
            {
                Ffmpeg.Log("Reveal error: " + ex.Message);
            }
        }

        private void NewProject()
        {
            if (_dirty)
            {
                var r = MessageBox.Show(this, "当前项目还没保存，要先保存吗？\n\n选“否”会直接新建一个空项目。", "新建项目", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes && !SaveProject()) return;
            }
            FlushEditGroup();
            _previewCts?.Cancel();
            _playTimer.Stop();
            _playWhenReady = false;
            try { _preview.CloseMedia(); } catch { }
            _project = new Project();
            _projectPath = null;
            _dirty = false;
            _undo.Clear();
            _redo.Clear();
            _inEditGroup = false;
            _lastSnapshot = ProjectJson.Serialize(_project);
            _lastPreviewFile = null;
            _previewDirty = true;
            _timeline.SetProject(_project);
            _timeline.SetPlayhead(0, false);
            RefreshLibrary();
            BuildProperties();
            UpdateTitle();
            UpdateStats();
            UpdateTimeLabels();
            UpdateUndoButtons();
            LayoutStage();
            ShowWelcome(true);
            ShowPreviewLoading(false);
            ShowPreviewError(null);
            SetPreviewBadge(false);
            SetStatus("新项目已准备好，先导入素材吧", false);
            ShowToast("已新建项目");
        }

        private bool SaveProject()
        {
            FlushEditGroup();
            string path = _projectPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                using var sfd = new SaveFileDialog
                {
                    Title = "保存聚合剪辑项目",
                    Filter = "聚合剪辑项目 (*.doujian)|*.doujian|项目文件 (*.json)|*.json",
                    FileName = SafeFileName(_project.Name) + ".doujian",
                    InitialDirectory = Directory.Exists(AppSettings.Data.ExportDir) ? AppSettings.Data.ExportDir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    OverwritePrompt = true
                };
                if (sfd.ShowDialog(this) != DialogResult.OK) return false;
                path = sfd.FileName;
            }
            try
            {
                ProjectJson.Save(_project, path);
                _projectPath = path;
                _dirty = false;
                UpdateTitle();
                SetStatus("● 项目已保存 · " + Path.GetFileName(path), false);
                ShowToast("项目已保存");
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败：\n" + ex.Message, "保存项目", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private void OpenProject()
        {
            if (_dirty)
            {
                var r = MessageBox.Show(this, "当前项目还没保存，要先保存吗？\n\n选“否”会直接打开别的项目。", "打开项目", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes && !SaveProject()) return;
            }
            using var ofd = new OpenFileDialog
            {
                Title = "打开聚合剪辑项目",
                Filter = "聚合剪辑项目 (*.doujian;*.json)|*.doujian;*.json|所有文件|*.*",
                InitialDirectory = Directory.Exists(AppSettings.Data.ExportDir) ? AppSettings.Data.ExportDir : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var loaded = ProjectJson.Load(ofd.FileName);
                if (loaded.Clips.Count == 0 && loaded.Media.Count == 0)
                {
                    var r = MessageBox.Show(this, "这个项目看起来是空的，还是要打开吗？", "打开项目", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r != DialogResult.Yes) return;
                }
                _project = loaded;
                _projectPath = ofd.FileName;
                _dirty = false;
                _undo.Clear();
                _redo.Clear();
                _inEditGroup = false;
                _lastSnapshot = ProjectJson.Serialize(_project);
                _lastPreviewFile = null;
                _previewDirty = true;
                try { _preview.CloseMedia(); } catch { }
                _timeline.SetProject(_project);
                _timeline.SetPlayhead(0, false);
                RefreshLibrary();
                BuildProperties();
                UpdateTitle();
                UpdateStats();
                UpdateTimeLabels();
                LayoutStage();
                ShowWelcome(_project.Clips.Count == 0);
                SetStatus("● 已打开 " + Path.GetFileName(ofd.FileName), false);
                ShowToast("项目已打开");
                SchedulePreview();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打不开这个项目：\n" + ex.Message, "打开失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task LoadSamplesAsync()
        {
            var root = FindSamplesDir();
            if (root == null)
            {
                ShowToast("没有找到示例素材，先导入你自己的视频吧");
                ImportFilesDialog();
                return;
            }
            if (_project.Clips.Count > 0)
            {
                var r = MessageBox.Show(this, "载入示例会替换当前时间线（素材库保留），继续吗？", "载入示例", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }
            var files = new List<string>();
            var video = Path.Combine(root, "sample.mp4");
            var image = Path.Combine(root, "sample.png");
            var music = Path.Combine(root, "sample.m4a");
            if (!File.Exists(video)) video = Path.Combine(root, "test1.mp4");
            if (!File.Exists(image)) image = Path.Combine(root, "testimg.png");
            if (!File.Exists(music)) music = Path.Combine(root, "testmusic.m4a");
            if (File.Exists(video)) files.Add(video);
            if (File.Exists(image)) files.Add(image);
            if (File.Exists(music)) files.Add(music);
            if (files.Count == 0)
            {
                ShowToast("示例素材不完整");
                return;
            }
            await ImportFilesAsync(files);
            var sampleSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            _project.Clips.Clear();
            _project.Texts.Clear();
            _project.Musics.Clear();
            var sampleVisuals = _project.Media
                .Where(x => (x.Kind == MediaKind.Video || x.Kind == MediaKind.Image) && sampleSet.Contains(x.Path))
                .Take(4)
                .ToList();
            if (sampleVisuals.Count == 0)
                sampleVisuals = _project.Media.Where(x => x.Kind == MediaKind.Video || x.Kind == MediaKind.Image).Take(4).ToList();
            foreach (var m in sampleVisuals)
            {
                _project.Clips.Add(new Clip
                {
                    MediaId = m.Id,
                    TrimStart = 0,
                    Duration = m.Kind == MediaKind.Video ? Math.Min(5.0, Math.Max(1.0, m.Duration)) : 3.5,
                    FadeIn = 0.3,
                    FadeOut = 0.3,
                    Filter = "原图"
                });
            }
            _project.Layout();
            double total = _project.Duration;
            if (total > 0)
            {
                _project.Texts.Add(new TextItem
                {
                    Text = "聚合剪辑 · 新手也能剪视频",
                    Start = 0.2,
                    Duration = Math.Min(3.0, Math.Max(1.0, total - 0.4)),
                    FontSize = 80,
                    VAlign = TextVAlign.Middle,
                    HAlign = TextHAlign.Center,
                    Anim = TextAnim.Fade
                });
            }
            var audio = _project.Media.FirstOrDefault(x => x.Kind == MediaKind.Audio);
            if (audio != null && total > 0)
            {
                _project.Musics.Add(new MusicItem
                {
                    MediaId = audio.Id,
                    Start = 0,
                    Duration = total,
                    Volume = 0.3,
                    FadeIn = 0.8,
                    FadeOut = 1.2,
                    Loop = true
                });
            }
            _timeline.ClearSelection();
            CompleteMutation(true);
            CommitNow();
            LayoutStage();
            _previewDirty = true;
            SchedulePreview(true);
            ShowToast("示例已就绪，点播放看看");
        }

        private static string FindSamplesDir()
        {
            var bases = new List<string>();
            try { bases.Add(AppContext.BaseDirectory); } catch { }
            try { bases.Add(Environment.CurrentDirectory); } catch { }
            foreach (var b in bases.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
            {
                foreach (var rel in new[] { "samples", @"..\..\..\..\samples", @"..\..\..\..\..\testmedia", @"testmedia" })
                {
                    try
                    {
                        var p = Path.GetFullPath(Path.Combine(b, rel));
                        if (Directory.Exists(p) &&
                            (File.Exists(Path.Combine(p, "sample.mp4")) || File.Exists(Path.Combine(p, "test1.mp4"))))
                            return p;
                    }
                    catch { }
                }
            }
            return null;
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "未命名项目";
            foreach (var ch in Path.GetInvalidFileNameChars())
                name = name.Replace(ch, '_');
            return name.Trim().TrimEnd('.');
        }
    }
}

