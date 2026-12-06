using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DouJian
{
    public partial class MainForm : Form
    {
        private Project _project = new Project();
        private string _projectPath;
        private bool _dirty;
        private bool _buildingProps;
        private bool _suppressSeek;
        private bool _autoPreview;
        private bool _playWhenReady;
        private bool _renderingPreview;
        private bool _previewDirty = true;
        private int _previewGen;
        private CancellationTokenSource _previewCts;
        private string _lastPreviewFile;
        private string _lastSnapshot = "";
        private bool _inEditGroup;
        private bool _importing;
        private string _pendingFocusTextId;
        private bool _closingConfirmed;

        private readonly Stack<string> _undo = new Stack<string>();
        private readonly Stack<string> _redo = new Stack<string>();

        private System.Windows.Forms.Timer _previewDebounce;
        private System.Windows.Forms.Timer _editGroupTimer;
        private System.Windows.Forms.Timer _playTimer;
        private System.Windows.Forms.Timer _toastTimer;

        private Label _projectNameLabel;
        private Label _saveStateLabel;
        private UiButton _undoBtn;
        private UiButton _redoBtn;
        private UiButton _exportBtn;

        private Panel _leftPanel;
        private FlowLayoutPanel _libraryFlow;
        private Label _libCountLabel;
        private Control _libraryEmpty;
        private UiButton _importVisualBtn;
        private UiButton _importAudioBtn;

        private Panel _centerPanel;
        private Panel _centerArea;
        private Panel _stageFrame;
        private Panel _stageHost;
        private PreviewPlayer _preview;
        private Panel _welcome;
        private Label _welcomeEmoji;
        private Label _welcomeTitle;
        private Label _welcomeSub;
        private UiButton _step1;
        private UiButton _step2;
        private UiButton _step3;
        private UiButton _welcomeImport;
        private UiButton _welcomeSample;
        private UiButton _welcomeHelp;
        private Label _welcomeHint;
        private Panel _loadingPanel;
        private Label _loadingTitle;
        private Label _loadingStage;
        private ProgressBarEx _loadingProgress;
        private Label _loadingPercent;
        private Panel _errorPanel;
        private Label _errorLabel;
        private UiButton _previewBadge;

        private Panel _transport;
        private UiButton _playBtn;
        private Label _timeLabel;
        private SliderEx _seekSlider;
        private SliderEx _volumeSlider;
        private UiButton _refreshBtn;
        private ToggleSwitch _autoToggle;
        private Label _volumeIcon;

        private FlowLayoutPanel _propsFlow;
        private Label _propsTypeLabel;

        private TimelinePanel _timeline;
        private Label _zoomLabel;

        private Label _statusLeft;
        private Label _statusRight;
        private Label _toast;

        public MainForm()
        {
            InitializeForm();
            Mica.Enabled = AppSettings.Data.MicaEnabled;
            BuildUi();
            WireEvents();
            InitializeState();
        }

        private void InitializeForm()
        {
            Text = "聚合剪辑 · 新手视频剪辑";
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(1460, 920);
            MinimumSize = new Size(1180, 760);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9f);
            KeyPreview = true;
            AllowDrop = true;
            DoubleBuffered = true;
        }

        private void InitializeState()
        {
            _autoPreview = AppSettings.Data.AutoPreview;
            _autoToggle.Checked = _autoPreview;
            _autoPreview = _autoToggle.Checked;
            _preview.Volume = AppSettings.Data.PreviewVolume;
            _volumeSlider.Value = AppSettings.Data.PreviewVolume * 100;

            _previewDebounce = new System.Windows.Forms.Timer { Interval = 1300 };
            _previewDebounce.Tick += async (s, e) =>
            {
                _previewDebounce.Stop();
                await RefreshPreviewAsync(false);
            };
            _editGroupTimer = new System.Windows.Forms.Timer { Interval = 900 };
            _editGroupTimer.Tick += (s, e) =>
            {
                _editGroupTimer.Stop();
                _inEditGroup = false;
                _lastSnapshot = ProjectJson.Serialize(_project);
                UpdateUndoButtons();
            };
            _playTimer = new System.Windows.Forms.Timer { Interval = 100 };
            _playTimer.Tick += (s, e) => UpdatePlayback();
            _toastTimer = new System.Windows.Forms.Timer { Interval = 2600 };
            _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); _toast.Visible = false; };

            _timeline.SetProject(_project);
            _timeline.SetPlayhead(0, false);
            _lastSnapshot = ProjectJson.Serialize(_project);
            RefreshLibrary();
            BuildProperties();
            UpdateTitle();
            UpdateStats();
            UpdateTimeLabels();
            ShowWelcome(true);
            LayoutStage();
            SetStatus("正在检查剪辑引擎…", false);

            if (Screen.PrimaryScreen != null)
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                if (wa.Width < Width || wa.Height < Height)
                    WindowState = FormWindowState.Maximized;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Mica.ApplyNative(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Mica.ApplyNative(this);
            _ = CheckEngineAsync();
            LayoutStage();
            LayoutWelcome();
        }

        private async Task CheckEngineAsync()
        {
            if (!Ffmpeg.Available)
            {
                SetStatus("● 找不到 ffmpeg.exe，剪辑功能暂时不可用", true);
                _statusLeft.ForeColor = Theme.Danger;
                return;
            }
            var v = await Ffmpeg.VersionAsync();
            string shortV = "ffmpeg";
            var m = System.Text.RegularExpressions.Regex.Match(v ?? "", @"ffmpeg version\s+([^\s]+)");
            if (m.Success) shortV = "ffmpeg " + m.Groups[1].Value;
            SetStatus("● 剪辑引擎就绪 · " + shortV, false);
            _statusLeft.ForeColor = Theme.Green;
        }

        private void WireEvents()
        {
            _timeline.PlayheadChanged += OnTimelinePlayheadChanged;
            _timeline.SelectionChanged += OnTimelineSelectionChanged;
            _timeline.BeforeEdit += OnTimelineBeforeEdit;
            _timeline.AfterEdit += OnTimelineAfterEdit;
            _timeline.RequestAddText += AddTextAtPlayhead;
            _timeline.RequestAddMusic += AddMusicFromLibrary;
            _timeline.RequestSplit += SplitSelected;
            _timeline.RequestDelete += DeleteSelected;
            _timeline.RequestDuplicate += DuplicateSelected;
            _timeline.EmptyDoubleClicked += () => ImportFilesDialog();

            _preview.MediaOpened += OnPreviewMediaOpened;
            _preview.MediaFailedEvent += OnPreviewMediaFailed;
            _preview.PlayStateChanged += (s, e) => UpdatePlayButton();

            EnableFileDrop(this);
            EnableFileDrop(_timeline);
            EnableFileDrop(_libraryFlow);
            EnableFileDrop(_stageFrame);

            FormClosing += OnFormClosing;
            Resize += (s, e) => { LayoutStage(); LayoutWelcome(); PositionToast(); };
        }

        private void EnableFileDrop(Control c)
        {
            c.AllowDrop = true;
            c.DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent("DouJianMedia"))
                    e.Effect = DragDropEffects.Copy;
                else
                    e.Effect = DragDropEffects.None;
            };
            c.DragDrop += async (s, e) =>
            {
                try
                {
                    if (e.Data.GetDataPresent(DataFormats.FileDrop))
                    {
                        var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                        var added = await ImportFilesAsync(files);
                        if (c != _libraryFlow && _project.Clips.Count == 0)
                        {
                            var first = added.FirstOrDefault(m => m.Kind != MediaKind.Audio);
                            if (first != null)
                            {
                                AddMediaToTimeline(first, -1);
                                ShowToast("已经放到时间线，点播放看看");
                            }
                        }
                    }
                    else if (e.Data.GetDataPresent("DouJianMedia"))
                    {
                        var media = e.Data.GetData("DouJianMedia") as MediaItem;
                        if (media == null) return;
                        double at = _timeline.Playhead;
                        if (c == _timeline)
                        {
                            var pt = _timeline.PointToClient(new Point(e.X, e.Y));
                            at = _timeline.TimeAtPoint(pt);
                        }
                        AddMediaToTimeline(media, at);
                    }
                }
                catch (Exception ex)
                {
                    Ffmpeg.Log("Drop error: " + ex);
                }
            };
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_closingConfirmed) return;
            try { _previewCts?.Cancel(); } catch { }
            FlushEditGroup();
            if (_dirty)
            {
                var r = MessageBox.Show(this, "这个项目还没有保存，要保存吗？\n\n选“是”保存项目，选“否”直接退出。", "保存项目", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) { e.Cancel = true; return; }
                if (r == DialogResult.Yes)
                {
                    if (!SaveProject()) { e.Cancel = true; return; }
                }
            }
            _closingConfirmed = true;
            AppSettings.Save();
            try { _preview.CloseMedia(); } catch { }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool editing = IsEditingText();
            if (keyData == Keys.Escape)
            {
                _timeline.Focus();
                return true;
            }
            if (editing) return base.ProcessCmdKey(ref msg, keyData);

            if (keyData == Keys.Space)
            {
                TogglePlay();
                return true;
            }
            if (keyData == Keys.Delete)
            {
                DeleteSelected();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (keyData == (Keys.Control | Keys.Y)) { Redo(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveProject(); return true; }
            if (keyData == (Keys.Control | Keys.O)) { OpenProject(); return true; }
            if (keyData == (Keys.Control | Keys.N)) { NewProject(); return true; }
            if (keyData == (Keys.Control | Keys.E)) { OpenExportDialog(); return true; }
            if (keyData == (Keys.Control | Keys.K)) { SplitSelected(); return true; }
            if (keyData == (Keys.Control | Keys.D)) { DuplicateSelected(); return true; }
            if (keyData == Keys.Left || keyData == (Keys.Shift | Keys.Left))
            {
                SeekTo(_timeline.Playhead - (keyData == (Keys.Shift | Keys.Left) ? 5 : 1));
                return true;
            }
            if (keyData == Keys.Right || keyData == (Keys.Shift | Keys.Right))
            {
                SeekTo(_timeline.Playhead + (keyData == (Keys.Shift | Keys.Right) ? 5 : 1));
                return true;
            }
            if (keyData == Keys.Home) { SeekTo(0); return true; }
            if (keyData == Keys.End) { SeekTo(_project.Duration); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool IsEditingText()
        {
            var a = ActiveControl;
            return a is TextBox || a is ComboBox || a is RichTextBox;
        }

        private void OnTimelinePlayheadChanged(double t)
        {
            if (_syncingPlayback)
            {
                UpdateTimeLabels();
                return;
            }
            if (!_previewDirty && _preview.HasMedia)
                _preview.Seek(Math.Min(t, Math.Max(0, _preview.Duration - 0.05)));
            UpdateTimeLabels();
        }

        private void OnTimelineSelectionChanged(TrackKind kind, string id)
        {
            FlushEditGroup();
            BuildProperties();
            _propsTypeLabel.Text = kind == TrackKind.Video ? "视频片段" : kind == TrackKind.Text ? "文字" : kind == TrackKind.Music ? "音乐" : "项目";
        }

        private void OnTimelineBeforeEdit()
        {
            FlushEditGroup();
            _undo.Push(_lastSnapshot);
            if (_undo.Count > 60) TrimUndo();
            _redo.Clear();
            _inEditGroup = true;
            UpdateUndoButtons();
        }

        private void OnTimelineAfterEdit()
        {
            CompleteMutation(true);
            CommitNow();
        }

        private void SeekTo(double t)
        {
            t = Math.Max(0, Math.Min(_project.Duration, t));
            _timeline.SetPlayhead(t, false);
            if (_preview.HasMedia && !_previewDirty)
                _preview.Seek(Math.Min(t, Math.Max(0, _preview.Duration - 0.05)));
            UpdateTimeLabels();
        }

        private void UpdateTimeLabels()
        {
            double total = _project.Duration;
            _timeLabel.Text = TimeText.Short(_timeline.Playhead) + " / " + TimeText.Short(total);
            if (!_suppressSeek)
            {
                _suppressSeek = true;
                if (total > 0.01) _seekSlider.Value = _timeline.Playhead / total * 1000;
                else _seekSlider.Value = 0;
                _suppressSeek = false;
            }
        }

        private void UpdateStats()
        {
            var (w, h) = _project.CanvasSize(1080);
            _statusRight.Text = $"{_project.AspectLabel}  ·  {w}×{h}  ·  总时长 {TimeText.Short(_project.Duration)}  ·  {_project.Clips.Count} 个片段";
            if (_libCountLabel != null)
                _libCountLabel.Text = _project.Media.Count + " 个素材";
        }

        private void UpdateTitle()
        {
            string name = string.IsNullOrWhiteSpace(_project.Name) ? "未命名项目" : _project.Name;
            Text = "聚合剪辑 · " + name + (_dirty ? " *" : "");
            if (_projectNameLabel != null)
                _projectNameLabel.Text = name;
            if (_saveStateLabel != null)
            {
                _saveStateLabel.Text = _dirty ? "● 未保存" : (_projectPath == null ? "新项目" : "● 已保存");
                _saveStateLabel.ForeColor = _dirty ? Theme.Gold : Theme.Muted2;
            }
        }

        private void UpdateUndoButtons()
        {
            if (_undoBtn == null) return;
            _undoBtn.Enabled = _undo.Count > 0;
            _redoBtn.Enabled = _redo.Count > 0;
        }

        private void TrimUndo()
        {
            var arr = _undo.ToArray();
            _undo.Clear();
            for (int i = Math.Min(arr.Length, 60) - 1; i >= 0; i--)
                _undo.Push(arr[i]);
        }

        private void SetStatus(string text, bool error)
        {
            if (_statusLeft == null) return;
            _statusLeft.Text = text;
            _statusLeft.ForeColor = error ? Theme.Danger : Theme.Muted;
        }

        private void ShowToast(string text)
        {
            _toast.Text = text;
            _toast.Visible = true;
            _toast.BringToFront();
            var size = TextRenderer.MeasureText(text, Theme.Font(9f));
            _toast.Size = new Size(size.Width + 34, 36);
            PositionToast();
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void PositionToast()
        {
            if (_toast == null || !_toast.Visible) return;
            _toast.Location = new Point(Math.Max(10, (ClientSize.Width - _toast.Width) / 2), ClientSize.Height - 72);
        }

        // ---------- project mutation ----------
        private void CompleteMutation(bool rebuildProperties)
        {
            _project.Layout();
            _timeline.RefreshTimeline();
            _dirty = true;
            UpdateTitle();
            UpdateStats();
            if (rebuildProperties) BuildProperties();
            UpdateTimeLabels();
            SchedulePreview();
        }

        private void PushUndoSnapshot()
        {
            if (_inEditGroup) return;
            _undo.Push(string.IsNullOrEmpty(_lastSnapshot) ? ProjectJson.Serialize(_project) : _lastSnapshot);
            if (_undo.Count > 60) TrimUndo();
            _redo.Clear();
            _inEditGroup = true;
            UpdateUndoButtons();
        }

        private void RestartEditGroup()
        {
            _editGroupTimer.Stop();
            _editGroupTimer.Start();
        }

        private void CommitNow()
        {
            _editGroupTimer.Stop();
            _inEditGroup = false;
            _lastSnapshot = ProjectJson.Serialize(_project);
            UpdateUndoButtons();
        }

        private void FlushEditGroup()
        {
            if (_inEditGroup)
            {
                _editGroupTimer.Stop();
                _inEditGroup = false;
                _lastSnapshot = ProjectJson.Serialize(_project);
                UpdateUndoButtons();
            }
        }

        private void AddMediaToTimeline(MediaItem media, double atTime = -1)
        {
            if (media == null) return;
            if (media.Kind == MediaKind.Audio) { AddMusicItem(media, atTime); return; }
            if (_project.Clips.Count == 0 && media.Kind == MediaKind.Video && media.Height > media.Width * 1.05 && _project.Aspect == "16:9")
            {
                _project.Aspect = "9:16";
                LayoutStage();
                ShowToast("检测到竖屏视频，已自动切换为竖屏画布");
            }

            PushUndoSnapshot();
            double duration = media.Kind == MediaKind.Video ? Math.Max(0.5, media.Duration) : 4.0;
            if (media.Kind == MediaKind.Video && duration <= 0.2) duration = 5;
            var clip = new Clip
            {
                MediaId = media.Id,
                TrimStart = 0,
                Duration = duration,
                Speed = 1,
                Filter = "原图"
            };
            if (media.Kind == MediaKind.Video && media.Duration > 0)
                clip.Duration = media.Duration;
            if (atTime < 0)
                _project.Clips.Add(clip);
            else
                _project.Clips.Insert(InsertIndexForTime(atTime), clip);
            _project.Layout();
            _timeline.Select(TrackKind.Video, clip.Id, false);
            CompleteMutation(true);
            CommitNow();
            ShowToast("已添加到时间线，拖动边缘可以裁剪");
        }

        private int InsertIndexForTime(double t)
        {
            if (_project.Clips.Count == 0) return 0;
            double acc = 0;
            for (int i = 0; i < _project.Clips.Count; i++)
            {
                if (t < acc + _project.Clips[i].Duration * 0.5) return i;
                acc += _project.Clips[i].Duration;
            }
            return _project.Clips.Count;
        }

        private void DeleteSelected()
        {
            if (_timeline.SelectedKind == TrackKind.None) { ShowToast("先选中一个片段"); return; }
            PushUndoSnapshot();
            if (_timeline.SelectedKind == TrackKind.Video)
                _project.Clips.RemoveAll(c => c.Id == _timeline.SelectedId);
            else if (_timeline.SelectedKind == TrackKind.Text)
                _project.Texts.RemoveAll(t => t.Id == _timeline.SelectedId);
            else if (_timeline.SelectedKind == TrackKind.Music)
                _project.Musics.RemoveAll(m => m.Id == _timeline.SelectedId);
            _timeline.ClearSelection();
            CompleteMutation(true);
            CommitNow();
            ShowToast("已删除");
        }

        private void DuplicateSelected()
        {
            if (_timeline.SelectedKind == TrackKind.None) { ShowToast("先选中一个片段"); return; }
            PushUndoSnapshot();
            if (_timeline.SelectedKind == TrackKind.Video)
            {
                var c = _project.Clips.FirstOrDefault(x => x.Id == _timeline.SelectedId);
                if (c != null)
                {
                    var n = CloneClip(c);
                    int idx = _project.Clips.IndexOf(c);
                    _project.Clips.Insert(Math.Min(_project.Clips.Count, idx + 1), n);
                    _timeline.Select(TrackKind.Video, n.Id, false);
                }
            }
            else if (_timeline.SelectedKind == TrackKind.Text)
            {
                var t = _project.Texts.FirstOrDefault(x => x.Id == _timeline.SelectedId);
                if (t != null)
                {
                    var n = CloneText(t);
                    n.Start = Math.Min(Math.Max(0, _project.Duration - n.Duration), t.Start + 0.5);
                    _project.Texts.Add(n);
                    _timeline.Select(TrackKind.Text, n.Id, false);
                }
            }
            else if (_timeline.SelectedKind == TrackKind.Music)
            {
                var m = _project.Musics.FirstOrDefault(x => x.Id == _timeline.SelectedId);
                if (m != null)
                {
                    var n = CloneMusic(m);
                    n.Start = Math.Min(Math.Max(0, _project.Duration - n.Duration), m.Start + 0.5);
                    _project.Musics.Add(n);
                    _timeline.Select(TrackKind.Music, n.Id, false);
                }
            }
            CompleteMutation(true);
            CommitNow();
            ShowToast("已复制");
        }

        private static Clip CloneClip(Clip c)
        {
            return new Clip
            {
                Id = Guid.NewGuid().ToString("N"),
                MediaId = c.MediaId,
                TrimStart = c.TrimStart,
                Duration = c.Duration,
                Speed = c.Speed,
                Volume = c.Volume,
                Mute = c.Mute,
                Filter = c.Filter,
                Brightness = c.Brightness,
                Contrast = c.Contrast,
                Saturation = c.Saturation,
                Zoom = c.Zoom,
                FadeIn = c.FadeIn,
                FadeOut = c.FadeOut,
                FadeWhite = c.FadeWhite
            };
        }

        private static TextItem CloneText(TextItem t)
        {
            return new TextItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Text = t.Text,
                FontFamily = t.FontFamily,
                FontSize = t.FontSize,
                Bold = t.Bold,
                Color = t.Color,
                OutlineColor = t.OutlineColor,
                OutlineWidth = t.OutlineWidth,
                Shadow = t.Shadow,
                HAlign = t.HAlign,
                VAlign = t.VAlign,
                Anim = t.Anim,
                Start = t.Start,
                Duration = t.Duration,
                FadeIn = t.FadeIn,
                FadeOut = t.FadeOut
            };
        }

        private static MusicItem CloneMusic(MusicItem m)
        {
            return new MusicItem
            {
                Id = Guid.NewGuid().ToString("N"),
                MediaId = m.MediaId,
                TrimStart = m.TrimStart,
                Start = m.Start,
                Duration = m.Duration,
                Volume = m.Volume,
                FadeIn = m.FadeIn,
                FadeOut = m.FadeOut,
                Loop = m.Loop
            };
        }

        private void SplitSelected()
        {
            if (_timeline.SelectedKind != TrackKind.Video) { ShowToast("先把播放头放到视频片段上"); return; }
            var c = _project.Clips.FirstOrDefault(x => x.Id == _timeline.SelectedId);
            if (c == null) { ShowToast("先选中一个视频片段"); return; }
            double offset = _timeline.Playhead - c.TimelineStart;
            if (offset < 0.15 || offset > c.Duration - 0.15) { ShowToast("把红色播放头移到片段中间再分割"); return; }

            PushUndoSnapshot();
            var n = CloneClip(c);
            n.TrimStart = c.TrimStart + offset * c.Speed;
            n.Duration = c.Duration - offset;
            n.FadeIn = 0;
            c.Duration = offset;
            c.FadeOut = 0;
            int idx = _project.Clips.IndexOf(c);
            _project.Clips.Insert(idx + 1, n);
            _timeline.Select(TrackKind.Video, n.Id, false);
            CompleteMutation(true);
            CommitNow();
            ShowToast("已在播放头处分成两段");
        }

        private void AddTextAtPlayhead()
        {
            if (_project.Clips.Count == 0) { ShowToast("先添加一段视频，再加文字"); return; }
            PushUndoSnapshot();
            double total = _project.Duration;
            double start = Math.Min(_timeline.Playhead, Math.Max(0, total - 0.6));
            double dur = Math.Min(3.0, Math.Max(0.8, total - start));
            if (start + dur > total) start = Math.Max(0, total - dur);
            var t = new TextItem
            {
                Text = "在这里输入文字",
                Start = start,
                Duration = dur,
                FontSize = 72,
                VAlign = TextVAlign.Bottom,
                Anim = TextAnim.Fade
            };
            _project.Texts.Add(t);
            _pendingFocusTextId = t.Id;
            _timeline.Select(TrackKind.Text, t.Id, false);
            CompleteMutation(true);
            CommitNow();
            ShowToast("文字已添加，在右侧改内容");
        }

        private void AddMusicFromLibrary()
        {
            if (_project.Clips.Count == 0) { ShowToast("先添加一段视频，再加音乐"); return; }
            var audios = _project.Media.Where(m => m.Kind == MediaKind.Audio).ToList();
            if (audios.Count == 0)
            {
                ImportFilesDialog("音频文件|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg", media =>
                {
                    if (media != null && media.Kind == MediaKind.Audio) AddMusicItem(media);
                });
                return;
            }
            if (audios.Count == 1)
            {
                AddMusicItem(audios[0]);
                return;
            }
            var menu = new ContextMenuStrip
            {
                BackColor = Theme.Panel2,
                ForeColor = Theme.Text,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable()),
                Font = Theme.Font(9.5f)
            };
            foreach (var a in audios)
            {
                var mi = new ToolStripMenuItem(a.Name);
                mi.Click += (s, e) => AddMusicItem(a);
                menu.Items.Add(mi);
            }
            menu.Show(Cursor.Position);
        }

        private void AddMusicItem(MediaItem media, double atTime = -1)
        {
            if (media == null || media.Kind != MediaKind.Audio) return;
            if (_project.Clips.Count == 0) { ShowToast("先添加视频，再加音乐"); return; }
            PushUndoSnapshot();
            double total = _project.Duration;
            double start = atTime >= 0 ? atTime : _timeline.Playhead;
            start = Math.Max(0, Math.Min(Math.Max(0, total - 0.5), start));
            var m = new MusicItem
            {
                MediaId = media.Id,
                Start = start,
                Duration = Math.Max(0.5, total - start),
                Volume = 0.35,
                FadeIn = 0.6,
                FadeOut = 1.2,
                Loop = true
            };
            _project.Musics.Add(m);
            _timeline.Select(TrackKind.Music, m.Id, false);
            CompleteMutation(true);
            CommitNow();
            ShowToast("背景音乐已添加，默认音量 35%");
        }

        private void ApplyAutoFade()
        {
            if (_project.Clips.Count == 0) { ShowToast("时间线上还没有片段"); return; }
            PushUndoSnapshot();
            bool all = _project.Clips.All(c => c.FadeIn > 0.01 && c.FadeOut > 0.01);
            foreach (var c in _project.Clips)
            {
                if (all) { c.FadeIn = 0; c.FadeOut = 0; }
                else
                {
                    double f = Math.Min(0.4, c.Duration * 0.2);
                    c.FadeIn = f;
                    c.FadeOut = f;
                }
            }
            CompleteMutation(true);
            CommitNow();
            ShowToast(all ? "已取消所有淡入淡出" : "已给所有片段加上柔和的淡入淡出");
        }

        private void QuickMovie()
        {
            var visuals = _project.Media.Where(m => m.Kind == MediaKind.Video || m.Kind == MediaKind.Image).ToList();
            if (visuals.Count == 0)
            {
                ImportFilesDialog("视频和图片|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.jpg;*.jpeg;*.png;*.bmp;*.webp", media =>
                {
                    if (_project.Media.Any(m => m.Kind == MediaKind.Video || m.Kind == MediaKind.Image))
                        QuickMovie();
                });
                return;
            }
            if (_project.Clips.Count > 0)
            {
                var r = MessageBox.Show(this, "一键成片会重新排列素材库里的视频和图片，当前时间线会被替换。\n\n继续吗？", "一键成片", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            PushUndoSnapshot();
            _project.Clips.Clear();
            _project.Texts.Clear();
            _project.Musics.Clear();
            var first = visuals[0];
            if (first.Kind == MediaKind.Video && first.Height > first.Width * 1.05) _project.Aspect = "9:16";

            foreach (var m in visuals)
            {
                double dur = m.Kind == MediaKind.Video ? Math.Min(6.0, Math.Max(0.8, m.Duration)) : 3.5;
                if (m.Kind == MediaKind.Video && m.Duration <= 0.2) dur = 5;
                _project.Clips.Add(new Clip
                {
                    MediaId = m.Id,
                    TrimStart = 0,
                    Duration = dur,
                    Speed = 1,
                    FadeIn = 0.35,
                    FadeOut = 0.35,
                    Filter = "原图"
                });
            }
            _project.Layout();
            double total = _project.Duration;
            _project.Texts.Add(new TextItem
            {
                Text = "我的精彩时刻",
                Start = Math.Min(0.5, Math.Max(0, total * 0.1)),
                Duration = Math.Min(3.2, Math.Max(1, total - 0.8)),
                FontSize = 86,
                VAlign = TextVAlign.Middle,
                HAlign = TextHAlign.Center,
                Anim = TextAnim.Fade
            });
            var music = _project.Media.FirstOrDefault(m => m.Kind == MediaKind.Audio);
            if (music != null)
            {
                _project.Musics.Add(new MusicItem
                {
                    MediaId = music.Id,
                    Start = 0,
                    Duration = total,
                    Volume = 0.28,
                    FadeIn = 1.0,
                    FadeOut = 1.5,
                    Loop = true
                });
            }
            _timeline.ClearSelection();
            CompleteMutation(true);
            CommitNow();
            LayoutStage();
            _previewDirty = true;
            SchedulePreview(true);
            ShowToast("草稿已生成，点播放看看效果");
        }

        private void OpenExportDialog()
        {
            if (_project.Clips.Count == 0) { ShowToast("时间线上还没有片段"); return; }
            FlushEditGroup();
            using var dlg = new ExportDialog(_project);
            dlg.ShowDialog(this);
        }

        private void OpenTools()
        {
            using var dlg = new ToolsDialog();
            dlg.ShowDialog(this);
        }

        private void OpenHelp()
        {
            using var dlg = new HelpDialog();
            dlg.ShowDialog(this);
            AppSettings.Data.SeenTutorial = true;
            AppSettings.Save();
        }
    }
}

