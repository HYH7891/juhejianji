using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace DouJian
{
    public enum TrackKind { None, Video, Text, Music }

    public class TimelinePanel : Control
    {
        public Project Project { get; private set; } = new Project();
        public double Playhead { get; private set; }
        public TrackKind SelectedKind { get; private set; }
        public string SelectedId { get; private set; }
        public double Zoom { get; private set; } = 1.0;

        public event Action<double> PlayheadChanged;
        public event Action<TrackKind, string> SelectionChanged;
        public event Action BeforeEdit;
        public event Action AfterEdit;
        public event Action RequestAddText;
        public event Action RequestAddMusic;
        public event Action RequestSplit;
        public event Action RequestDelete;
        public event Action RequestDuplicate;
        public event Action EmptyDoubleClicked;

        private const int HeaderW = 82;
        private const int RulerH = 26;
        private const int VideoTop = 32;
        private const int VideoH = 84;
        private const int TextTop = VideoTop + VideoH + 6;
        private const int TextH = 42;
        private const int MusicTop = TextTop + TextH + 6;
        private const int MusicH = 54;
        private const int ScrollH = 16;

        private double _scrollPx;
        private bool _scrollDragging;
        private int _scrollGrabX;
        private double _scrollStartPx;

        private enum DragMode { None, Playhead, Move, TrimLeft, TrimRight }
        private DragMode _mode;
        private TrackKind _dragTrack;
        private string _dragId;
        private Point _downPoint;
        private bool _editBegun;
        private bool _moved;
        private double _origStartTime;
        private double _origDuration;
        private double _origTrim;
        private double _origTimelineStart;
        private int _dragTargetIndex = -1;
        private int _origIndex = -1;

        private TrackKind _hoverTrack;
        private string _hoverId;

        private readonly ToolTip _tip = new ToolTip();

        public TimelinePanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            MinimumSize = new Size(500, 235);
            TabStop = true;
        }

        public double Pps => 54.0 * Zoom;

        public void SetProject(Project p)
        {
            Project = p;
            SelectedKind = TrackKind.None;
            SelectedId = null;
            Playhead = 0;
            _scrollPx = 0;
            Project.Layout();
            Invalidate();
        }

        public void RefreshTimeline()
        {
            Project.Layout();
            Invalidate();
        }

        public void SetPlayhead(double seconds, bool raise = true)
        {
            double max = Math.Max(0, Project.Duration);
            seconds = Math.Max(0, Math.Min(max, seconds));
            if (Math.Abs(seconds - Playhead) < 0.0005) return;
            Playhead = seconds;
            Invalidate();
            if (raise) PlayheadChanged?.Invoke(Playhead);
        }

        public void Select(TrackKind kind, string id, bool raise = true)
        {
            SelectedKind = kind;
            SelectedId = id;
            Invalidate();
            if (raise) SelectionChanged?.Invoke(kind, id);
        }

        public void ClearSelection()
        {
            SelectedKind = TrackKind.None;
            SelectedId = null;
            Invalidate();
            SelectionChanged?.Invoke(TrackKind.None, null);
        }

        public void SetZoom(double zoom)
        {
            zoom = Math.Max(0.35, Math.Min(6, zoom));
            double centerTime = TimeAtX(HeaderW + Math.Max(1, (Width - HeaderW) / 2));
            Zoom = zoom;
            _scrollPx = centerTime * Pps - Math.Max(1, (Width - HeaderW) / 2);
            ClampScroll();
            Invalidate();
        }

        public void ZoomIn() => SetZoom(Zoom * 1.25);
        public void ZoomOut() => SetZoom(Zoom / 1.25);

        public void ZoomFit()
        {
            double dur = Math.Max(1, Project.Duration);
            double view = Math.Max(100, Width - HeaderW - 30);
            SetZoom(view / (dur * 54.0));
            _scrollPx = 0;
            ClampScroll();
            Invalidate();
        }

        public double TimeAtPoint(Point point)
        {
            return TimeAtX(point.X);
        }

        public void EnsurePlayheadVisible()
        {
            double view = Math.Max(100, Width - HeaderW);
            double x = Playhead * Pps;
            if (x < _scrollPx + 20) _scrollPx = Math.Max(0, x - 40);
            else if (x > _scrollPx + view - 50) _scrollPx = x - view + 70;
            ClampScroll();
            Invalidate();
        }

        private double TimeAtX(int x) => Math.Max(0, (x - HeaderW + _scrollPx) / Pps);
        private int XAtTime(double t) => (int)Math.Round(HeaderW + t * Pps - _scrollPx);

        private double MaxScroll
        {
            get
            {
                double content = Math.Max(0, (Project.Duration + 5) * Pps);
                double view = Math.Max(1, Width - HeaderW - 8);
                return Math.Max(0, content - view);
            }
        }

        private void ClampScroll()
        {
            _scrollPx = Math.Max(0, Math.Min(MaxScroll, _scrollPx));
        }

        private void EnsureEdit()
        {
            if (_editBegun) return;
            _editBegun = true;
            BeforeEdit?.Invoke();
        }

        private void EndEdit()
        {
            if (!_editBegun) return;
            _editBegun = false;
            AfterEdit?.Invoke();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            _downPoint = e.Location;
            _moved = false;
            _mode = DragMode.None;

            if (e.Button != MouseButtons.Left)
            {
                HandleRightClick(e);
                base.OnMouseDown(e);
                return;
            }

            int scrollTop = Height - ScrollH;
            if (e.Y >= scrollTop && MaxScroll > 0.5)
            {
                StartScrollDrag(e.X);
                base.OnMouseDown(e);
                return;
            }

            // header plus buttons
            if (e.X < HeaderW)
            {
                if (PlusRectText.Contains(e.Location)) { RequestAddText?.Invoke(); return; }
                if (PlusRectMusic.Contains(e.Location)) { RequestAddMusic?.Invoke(); return; }
                return;
            }

            if (e.Y < RulerH)
            {
                _mode = DragMode.Playhead;
                SetPlayhead(TimeAtX(e.X));
                Capture = true;
                return;
            }

            var hit = HitTestClip(e.Location);
            if (hit.Kind == TrackKind.None)
            {
                ClearSelection();
                base.OnMouseDown(e);
                return;
            }

            Select(hit.Kind, hit.Id);
            _dragTrack = hit.Kind;
            _dragId = hit.Id;
            _origIndex = -1;
            _dragTargetIndex = -1;

            if (hit.Kind == TrackKind.Video)
            {
                var c = Project.Clips.FirstOrDefault(x => x.Id == hit.Id);
                if (c != null)
                {
                    _origIndex = Project.Clips.IndexOf(c);
                    _origStartTime = c.TimelineStart;
                    _origDuration = c.Duration;
                    _origTrim = c.TrimStart;
                    _origTimelineStart = c.TimelineStart;
                    int x1 = XAtTime(c.TimelineStart);
                    int x2 = XAtTime(c.TimelineStart + c.Duration);
                    bool left = Math.Abs(e.X - x1) <= 8;
                    bool right = Math.Abs(e.X - x2) <= 8;
                    _mode = left ? DragMode.TrimLeft : right ? DragMode.TrimRight : DragMode.Move;
                }
            }
            else if (hit.Kind == TrackKind.Text)
            {
                var t = Project.Texts.FirstOrDefault(x => x.Id == hit.Id);
                if (t != null)
                {
                    _origStartTime = t.Start;
                    _origDuration = t.Duration;
                    int x1 = XAtTime(t.Start);
                    int x2 = XAtTime(t.Start + t.Duration);
                    bool left = Math.Abs(e.X - x1) <= 8;
                    bool right = Math.Abs(e.X - x2) <= 8;
                    _mode = left ? DragMode.TrimLeft : right ? DragMode.TrimRight : DragMode.Move;
                }
            }
            else if (hit.Kind == TrackKind.Music)
            {
                var m = Project.Musics.FirstOrDefault(x => x.Id == hit.Id);
                if (m != null)
                {
                    _origStartTime = m.Start;
                    _origDuration = m.Duration;
                    _origTrim = m.TrimStart;
                    int x1 = XAtTime(m.Start);
                    int x2 = XAtTime(m.Start + m.Duration);
                    bool left = Math.Abs(e.X - x1) <= 8;
                    bool right = Math.Abs(e.X - x2) <= 8;
                    _mode = left ? DragMode.TrimLeft : right ? DragMode.TrimRight : DragMode.Move;
                }
            }
            Capture = true;
            base.OnMouseDown(e);
        }

        private void StartScrollDrag(int x)
        {
            if (MaxScroll <= 0.5) return;
            double content = Math.Max(1, (Project.Duration + 5) * Pps);
            double view = Math.Max(1, Width - HeaderW - 8);
            int trackX = HeaderW;
            int trackW = Math.Max(20, Width - HeaderW - 8);
            int thumbW = Math.Max(34, (int)(trackW * view / Math.Max(view, content)));
            int thumbX = trackX + (int)((trackW - thumbW) * (_scrollPx / Math.Max(1, MaxScroll)));
            if (x >= thumbX && x <= thumbX + thumbW)
            {
                _scrollDragging = true;
                _scrollGrabX = x;
                _scrollStartPx = _scrollPx;
                Capture = true;
            }
            else
            {
                double page = Math.Max(1, view);
                if (x < thumbX) _scrollPx = Math.Max(0, _scrollPx - page);
                else _scrollPx = Math.Min(MaxScroll, _scrollPx + page);
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_scrollDragging)
            {
                int trackW = Math.Max(20, Width - HeaderW - 8);
                double content = Math.Max(1, (Project.Duration + 5) * Pps);
                double view = Math.Max(1, Width - HeaderW - 8);
                int thumbW = Math.Max(34, (int)(trackW * view / Math.Max(view, content)));
                double travel = Math.Max(1, trackW - thumbW);
                _scrollPx = _scrollStartPx + (e.X - _scrollGrabX) / travel * MaxScroll;
                ClampScroll();
                Invalidate();
                base.OnMouseMove(e);
                return;
            }

            if (_mode == DragMode.Playhead && (e.Button & MouseButtons.Left) != 0)
            {
                SetPlayhead(TimeAtX(e.X));
                base.OnMouseMove(e);
                return;
            }

            if (_mode == DragMode.None || !Capture)
            {
                UpdateHover(e.Location);
                base.OnMouseMove(e);
                return;
            }

            int dx = e.X - _downPoint.X;
            if (!_moved && Math.Abs(dx) < 3 && Math.Abs(e.Y - _downPoint.Y) < 3)
            {
                base.OnMouseMove(e);
                return;
            }
            _moved = true;

            double dt = dx / Pps;
            if (_mode == DragMode.Move)
            {
                if (_dragTrack == TrackKind.Video)
                {
                    EnsureEdit();
                    var c = Project.Clips.FirstOrDefault(x => x.Id == _dragId);
                    if (c != null)
                    {
                        double pointer = TimeAtX(e.X);
                        var others = Project.Clips.Where(x => x.Id != c.Id).ToList();
                        int idx = 0;
                        double acc = 0;
                        foreach (var o in others)
                        {
                            if (pointer > acc + o.Duration * 0.5) idx++;
                            acc += o.Duration;
                        }
                        _dragTargetIndex = idx;
                        Invalidate();
                    }
                    return;
                }
                else if (_dragTrack == TrackKind.Text)
                {
                    EnsureEdit();
                    var t = Project.Texts.FirstOrDefault(x => x.Id == _dragId);
                    if (t != null)
                    {
                        double maxStart = Math.Max(0, Project.Duration - t.Duration);
                        t.Start = Math.Max(0, Math.Min(maxStart, _origStartTime + dt));
                        Invalidate();
                    }
                    return;
                }
                else if (_dragTrack == TrackKind.Music)
                {
                    EnsureEdit();
                    var m = Project.Musics.FirstOrDefault(x => x.Id == _dragId);
                    if (m != null)
                    {
                        double maxStart = Math.Max(0, Project.Duration - m.Duration);
                        m.Start = Math.Max(0, Math.Min(maxStart, _origStartTime + dt));
                        Invalidate();
                    }
                    return;
                }
            }
            else if (_mode == DragMode.TrimLeft)
            {
                EnsureEdit();
                if (_dragTrack == TrackKind.Video)
                {
                    var c = Project.Clips.FirstOrDefault(x => x.Id == _dragId);
                    var media = c == null ? null : Project.MediaOf(c);
                    if (c != null)
                    {
                        double shift = Math.Max(-dt, -_origTrim);
                        shift = Math.Max(shift, _origDuration - 0.2);
                        if (media != null && media.Duration > 0)
                            shift = Math.Max(shift, _origTrim + _origDuration * c.Speed - media.Duration);
                        double newTrim = Math.Max(0, _origTrim + shift);
                        double newDur = Math.Max(0.2, _origDuration - shift);
                        if (media != null && media.Duration > 0)
                        {
                            double maxSource = media.Duration - newTrim;
                            newDur = Math.Min(newDur, Math.Max(0.2, maxSource / Math.Max(0.25, c.Speed)));
                        }
                        c.TrimStart = newTrim;
                        c.Duration = newDur;
                        Invalidate();
                    }
                }
                else if (_dragTrack == TrackKind.Text)
                {
                    var t = Project.Texts.FirstOrDefault(x => x.Id == _dragId);
                    if (t != null)
                    {
                        double newStart = Math.Max(0, Math.Min(_origStartTime + _origDuration - 0.2, _origStartTime + dt));
                        double newDur = Math.Max(0.2, _origDuration + (_origStartTime - newStart));
                        t.Start = newStart;
                        t.Duration = newDur;
                        Invalidate();
                    }
                }
                else if (_dragTrack == TrackKind.Music)
                {
                    var m = Project.Musics.FirstOrDefault(x => x.Id == _dragId);
                    if (m != null)
                    {
                        double newStart = Math.Max(0, Math.Min(_origStartTime + _origDuration - 0.2, _origStartTime + dt));
                        double newDur = Math.Max(0.2, _origDuration + (_origStartTime - newStart));
                        if (newStart + newDur > Project.Duration) newDur = Math.Max(0.2, Project.Duration - newStart);
                        m.Start = newStart;
                        m.Duration = newDur;
                        Invalidate();
                    }
                }
                return;
            }
            else if (_mode == DragMode.TrimRight)
            {
                EnsureEdit();
                if (_dragTrack == TrackKind.Video)
                {
                    var c = Project.Clips.FirstOrDefault(x => x.Id == _dragId);
                    var media = c == null ? null : Project.MediaOf(c);
                    if (c != null)
                    {
                        double newDur = Math.Max(0.2, _origDuration + dt);
                        if (media != null && media.Duration > 0)
                        {
                            double remain = Math.Max(0, media.Duration - c.TrimStart);
                            newDur = Math.Min(newDur, Math.Max(0.2, remain / Math.Max(0.25, c.Speed)));
                        }
                        c.Duration = newDur;
                        Invalidate();
                    }
                }
                else if (_dragTrack == TrackKind.Text)
                {
                    var t = Project.Texts.FirstOrDefault(x => x.Id == _dragId);
                    if (t != null)
                    {
                        double maxDur = Math.Max(0.2, Project.Duration - t.Start);
                        t.Duration = Math.Max(0.2, Math.Min(maxDur, _origDuration + dt));
                        Invalidate();
                    }
                }
                else if (_dragTrack == TrackKind.Music)
                {
                    var m = Project.Musics.FirstOrDefault(x => x.Id == _dragId);
                    if (m != null)
                    {
                        double maxDur = Math.Max(0.2, Project.Duration - m.Start);
                        m.Duration = Math.Max(0.2, Math.Min(maxDur, _origDuration + dt));
                        Invalidate();
                    }
                }
                return;
            }

            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_scrollDragging)
            {
                _scrollDragging = false;
                Capture = false;
                Invalidate();
                base.OnMouseUp(e);
                return;
            }

            if (_mode == DragMode.Move && _dragTrack == TrackKind.Video && _moved && _editBegun)
            {
                var c = Project.Clips.FirstOrDefault(x => x.Id == _dragId);
                if (c != null && _dragTargetIndex >= 0)
                {
                    var others = Project.Clips.Where(x => x.Id != c.Id).ToList();
                    int idx = Math.Max(0, Math.Min(others.Count, _dragTargetIndex));
                    Project.Clips.Remove(c);
                    Project.Clips.Insert(idx, c);
                    Project.Layout();
                }
            }

            if (_editBegun) EndEdit();
            _mode = DragMode.None;
            _dragId = null;
            _dragTargetIndex = -1;
            _moved = false;
            Capture = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0)
            {
                double before = TimeAtX(e.X);
                SetZoom(e.Delta > 0 ? Zoom * 1.12 : Zoom / 1.12);
                double after = TimeAtX(e.X);
                _scrollPx += (int)((after - before) * Pps);
                ClampScroll();
                Invalidate();
            }
            else
            {
                _scrollPx -= e.Delta * 1.2;
                ClampScroll();
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (e.Y < RulerH) return;
            var hit = HitTestClip(e.Location);
            if (hit.Kind == TrackKind.Video)
            {
                var c = Project.Clips.FirstOrDefault(x => x.Id == hit.Id);
                if (c != null) SetPlayhead(c.TimelineStart);
            }
            else if (hit.Kind == TrackKind.None && e.Y >= VideoTop && e.Y <= VideoTop + VideoH)
            {
                EmptyDoubleClicked?.Invoke();
            }
            base.OnMouseDoubleClick(e);
        }

        private Rectangle PlusRectText => new Rectangle(HeaderW - 25, TextTop + (TextH - 18) / 2, 18, 18);
        private Rectangle PlusRectMusic => new Rectangle(HeaderW - 25, MusicTop + (MusicH - 18) / 2, 18, 18);

        private void HandleRightClick(MouseEventArgs e)
        {
            var hit = HitTestClip(e.Location);
            var menu = new ContextMenuStrip
            {
                BackColor = Theme.Panel2,
                ForeColor = Theme.Text,
                Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable()),
                Font = Theme.Font(9.5f)
            };
            if (hit.Kind != TrackKind.None)
            {
                Select(hit.Kind, hit.Id);
                var split = new ToolStripMenuItem("在播放头处分割") { ShortcutKeyDisplayString = "Ctrl+K" };
                split.Click += (s, ev) => RequestSplit?.Invoke();
                var dup = new ToolStripMenuItem("复制片段") { ShortcutKeyDisplayString = "Ctrl+D" };
                dup.Click += (s, ev) => RequestDuplicate?.Invoke();
                var del = new ToolStripMenuItem("删除") { ShortcutKeyDisplayString = "Delete" };
                del.ForeColor = Theme.Danger;
                del.Click += (s, ev) => RequestDelete?.Invoke();
                menu.Items.Add(split);
                menu.Items.Add(dup);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(del);
            }
            else
            {
                var addText = new ToolStripMenuItem("添加文字");
                addText.Click += (s, ev) => RequestAddText?.Invoke();
                var addMusic = new ToolStripMenuItem("添加音乐");
                addMusic.Click += (s, ev) => RequestAddMusic?.Invoke();
                menu.Items.Add(addText);
                menu.Items.Add(addMusic);
            }
            menu.Show(this, e.Location);
        }

        private (TrackKind Kind, string Id) HitTestClip(Point p)
        {
            if (p.Y >= VideoTop && p.Y <= VideoTop + VideoH)
            {
                foreach (var c in Project.Clips.AsEnumerable().Reverse())
                {
                    int x1 = XAtTime(c.TimelineStart);
                    int x2 = XAtTime(c.TimelineStart + c.Duration);
                    if (p.X >= x1 && p.X <= x2) return (TrackKind.Video, c.Id);
                }
            }
            if (p.Y >= TextTop && p.Y <= TextTop + TextH)
            {
                foreach (var t in Project.Texts.AsEnumerable().Reverse())
                {
                    int x1 = XAtTime(t.Start);
                    int x2 = XAtTime(t.End);
                    if (p.X >= x1 && p.X <= x2) return (TrackKind.Text, t.Id);
                }
            }
            if (p.Y >= MusicTop && p.Y <= MusicTop + MusicH)
            {
                foreach (var m in Project.Musics.AsEnumerable().Reverse())
                {
                    int x1 = XAtTime(m.Start);
                    int x2 = XAtTime(m.End);
                    if (p.X >= x1 && p.X <= x2) return (TrackKind.Music, m.Id);
                }
            }
            return (TrackKind.None, null);
        }

        private void UpdateHover(Point p)
        {
            var hit = HitTestClip(p);
            bool changed = hit.Kind != _hoverTrack || hit.Id != _hoverId;
            _hoverTrack = hit.Kind;
            _hoverId = hit.Id;
            if (hit.Kind == TrackKind.None)
                Cursor = p.Y < RulerH && p.X >= HeaderW ? Cursors.Hand : Cursors.Default;
            else
            {
                Cursor = Cursors.Hand;
                if (hit.Kind == TrackKind.Video)
                {
                    var c = Project.Clips.FirstOrDefault(x => x.Id == hit.Id);
                    if (c != null)
                    {
                        int x1 = XAtTime(c.TimelineStart);
                        int x2 = XAtTime(c.TimelineStart + c.Duration);
                        if (Math.Abs(p.X - x1) <= 8 || Math.Abs(p.X - x2) <= 8) Cursor = Cursors.SizeWE;
                    }
                }
            }
            if (changed) Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 背景在 OnPaint 里统一绘制，避免透明控件重复请父级重绘。
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Mica.PaintFor(this, g, ClientRectangle, 188);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int laneW = Math.Max(10, Width - HeaderW - 6);
            using (var headerBg = new SolidBrush(Theme.Bg))
                g.FillRectangle(headerBg, 0, 0, HeaderW, Height);
            using (var line = new Pen(Theme.BorderSoft))
                g.DrawLine(line, HeaderW, 0, HeaderW, Height);

            DrawRuler(g);
            DrawLanes(g, laneW);
            DrawVideoClips(g);
            DrawTextClips(g);
            DrawMusicClips(g);
            DrawDragOverlay(g);
            DrawPlayhead(g);
            DrawScrollBar(g);
        }

        private void DrawRuler(Graphics g)
        {
            using (var b = new SolidBrush(Color.FromArgb(178, Theme.Bg2)))
                g.FillRectangle(b, HeaderW, 0, Width - HeaderW, RulerH);
            TextRenderer.DrawText(g, "时间线", Theme.Font(8f, FontStyle.Bold), new Rectangle(12, 0, HeaderW - 12, RulerH), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            double start = Math.Max(0, (_scrollPx - 60) / Pps);
            double end = Math.Max(start + 1, (_scrollPx + Width - HeaderW + 60) / Pps);
            double[] steps = { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600 };
            double major = steps.FirstOrDefault(s => s * Pps >= 66);
            if (major <= 0) major = 600;
            double minor = major / 5.0;

            double first = Math.Floor(start / minor) * minor;
            for (double t = first; t <= end; t += minor)
            {
                int x = XAtTime(t);
                if (x < HeaderW - 2 || x > Width) continue;
                bool isMajor = Math.Abs(t / major - Math.Round(t / major)) < 0.001;
                using var pen = new Pen(isMajor ? Theme.Border : Theme.BorderSoft, 1f);
                g.DrawLine(pen, x, isMajor ? RulerH - 8 : RulerH - 4, x, RulerH - 1);
                if (isMajor)
                {
                    TextRenderer.DrawText(g, TimeText.Short(t), Theme.Font(7.5f), new Rectangle(x + 4, 1, 70, 15), Theme.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
            using (var pen = new Pen(Theme.BorderSoft))
                g.DrawLine(pen, HeaderW, RulerH - 1, Width, RulerH - 1);
        }

        private void DrawLanes(Graphics g, int laneW)
        {
            DrawLane(g, VideoTop, VideoH, Theme.Accent, "视频", "画面轨道", false);
            DrawLane(g, TextTop, TextH, Theme.Purple, "文字", "", true);
            DrawLane(g, MusicTop, MusicH, Theme.Green, "音乐", "", true);

            if (Project.Clips.Count == 0)
            {
                TextRenderer.DrawText(g, "把视频或图片拖到这里，开始你的剪辑 →", Theme.Font(9f),
                    new Rectangle(HeaderW, VideoTop, laneW, VideoH), Theme.Muted2,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }

            DrawPlus(g, PlusRectText);
            DrawPlus(g, PlusRectMusic);
        }

        private void DrawLane(Graphics g, int top, int h, Color color, string title, string subtitle, bool plus)
        {
            var lane = new Rectangle(HeaderW + 2, top, Math.Max(10, Width - HeaderW - 8), h);
            Theme.FillRound(g, Color.FromArgb(216, 12, 16, 24), lane, 8);
            Theme.DrawRound(g, Theme.BorderSoft, lane, 8);

            using (var dot = new SolidBrush(color))
                g.FillEllipse(dot, 13, top + (string.IsNullOrEmpty(subtitle) ? h / 2 - 3 : 11), 6, 6);
            TextRenderer.DrawText(g, title, Theme.Font(9f, FontStyle.Bold),
                new Rectangle(24, top + (string.IsNullOrEmpty(subtitle) ? 0 : 3), HeaderW - 28, string.IsNullOrEmpty(subtitle) ? h : 20),
                Theme.Text,
                (string.IsNullOrEmpty(subtitle) ? TextFormatFlags.VerticalCenter : TextFormatFlags.Top) | TextFormatFlags.Left | TextFormatFlags.NoPadding);
            if (!string.IsNullOrEmpty(subtitle))
            {
                TextRenderer.DrawText(g, subtitle, Theme.Font(7f),
                    new Rectangle(24, top + 21, HeaderW - 28, 14), Theme.Muted2,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
            }
        }

        private void DrawPlus(Graphics g, Rectangle r)
        {
            using var b = new SolidBrush(Theme.PanelHover);
            g.FillEllipse(b, r);
            using var pen = new Pen(Theme.Accent, 1.4f);
            g.DrawLine(pen, r.X + 5, r.Y + r.Height / 2, r.Right - 5, r.Y + r.Height / 2);
            g.DrawLine(pen, r.X + r.Width / 2, r.Y + 5, r.X + r.Width / 2, r.Bottom - 5);
        }

        private void DrawVideoClips(Graphics g)
        {
            foreach (var c in Project.Clips)
            {
                var media = Project.MediaOf(c);
                int x = XAtTime(c.TimelineStart);
                int w = Math.Max(10, (int)Math.Round(c.Duration * Pps));
                if (x > Width || x + w < HeaderW) continue;
                var rect = new Rectangle(x + 1, VideoTop + 3, Math.Max(6, w - 3), VideoH - 7);
                bool selected = SelectedKind == TrackKind.Video && SelectedId == c.Id;
                bool hover = _hoverTrack == TrackKind.Video && _hoverId == c.Id;

                using (var path = Theme.Round(rect, 8))
                {
                    var oldClip = g.Clip;
                    g.SetClip(path);
                    using (var bg = new SolidBrush(Color.FromArgb(28, 38, 60)))
                        g.FillRectangle(bg, rect);

                    var img = media?.ThumbImage;
                    if (img != null)
                    {
                        int tileW = 104;
                        for (int tx = rect.X; tx < rect.Right; tx += tileW)
                        {
                            double scale = Math.Max((double)tileW / img.Width, (double)rect.Height / img.Height);
                            int dw = (int)(img.Width * scale);
                            int dh = (int)(img.Height * scale);
                            g.DrawImage(img, new Rectangle(tx, rect.Y + (rect.Height - dh) / 2, dw, dh));
                        }
                    }
                    using (var shade = new LinearGradientBrush(
                        new Rectangle(rect.X, rect.Y + rect.Height - 34, rect.Width, 34),
                        Color.Transparent, Color.FromArgb(190, 2, 4, 8), 90f))
                    {
                        g.FillRectangle(shade, new Rectangle(rect.X, rect.Y + rect.Height - 34, rect.Width, 34));
                    }

                    if (c.FadeIn > 0.02)
                    {
                        int fw = Math.Min(rect.Width, Math.Max(8, (int)(c.FadeIn * Pps)));
                        using var fb = new LinearGradientBrush(new Rectangle(rect.X, rect.Y, fw, rect.Height),
                            Color.FromArgb(190, 0, 0, 0), Color.Transparent, 0f);
                        g.FillRectangle(fb, new Rectangle(rect.X, rect.Y, fw, rect.Height));
                    }
                    if (c.FadeOut > 0.02)
                    {
                        int fw = Math.Min(rect.Width, Math.Max(8, (int)(c.FadeOut * Pps)));
                        using var fb = new LinearGradientBrush(new Rectangle(rect.Right - fw, rect.Y, fw, rect.Height),
                            Color.Transparent, Color.FromArgb(190, 0, 0, 0), 0f);
                        g.FillRectangle(fb, new Rectangle(rect.Right - fw, rect.Y, fw, rect.Height));
                    }
                    g.Clip = oldClip;
                }

                if (w > 54)
                {
                    string name = media?.Name ?? "素材";
                    TextRenderer.DrawText(g, name, Theme.Font(8.5f, FontStyle.Bold),
                        new Rectangle(rect.X + 8, rect.Y + 4, Math.Max(10, rect.Width - 62), 17), Color.White,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, TimeText.Short(c.Duration), Theme.Font(7.5f),
                        new Rectangle(rect.X + 8, rect.Bottom - 19, 52, 15), Color.FromArgb(225, 235, 245),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    if (Math.Abs(c.Speed - 1) > 0.01)
                    {
                        var sp = new Rectangle(rect.Right - 42, rect.Y + 5, 36, 16);
                        Theme.FillRound(g, Color.FromArgb(210, 9, 13, 20), sp, 5);
                        TextRenderer.DrawText(g, c.Speed.ToString("0.##") + "x", Theme.Font(7f, FontStyle.Bold), sp, Theme.Gold,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }

                using var border = new Pen(selected ? Color.White : hover ? Theme.Accent : Color.FromArgb(80, 120, 170, 255), selected ? 2f : 1f);
                using var path2 = Theme.Round(rect, 8);
                g.DrawPath(border, path2);

                if (selected)
                {
                    using var hb = new SolidBrush(Color.White);
                    g.FillRectangle(hb, rect.X + 2, rect.Y + rect.Height / 2 - 10, 4, 20);
                    g.FillRectangle(hb, rect.Right - 6, rect.Y + rect.Height / 2 - 10, 4, 20);
                }
            }
        }

        private void DrawTextClips(Graphics g)
        {
            foreach (var t in Project.Texts)
            {
                int x = XAtTime(t.Start);
                int w = Math.Max(10, (int)Math.Round(t.Duration * Pps));
                if (x > Width || x + w < HeaderW) continue;
                var rect = new Rectangle(x + 1, TextTop + 4, Math.Max(6, w - 3), TextH - 9);
                bool selected = SelectedKind == TrackKind.Text && SelectedId == t.Id;
                bool hover = _hoverTrack == TrackKind.Text && _hoverId == t.Id;

                using (var path = Theme.Round(rect, 7))
                {
                    using var b = new SolidBrush(Color.FromArgb(selected ? 96 : 62, Theme.Purple));
                    g.FillPath(b, path);
                    using var pen = new Pen(selected ? Color.White : Color.FromArgb(150, Theme.Purple), selected ? 2f : 1f);
                    g.DrawPath(pen, path);
                }
                var icon = new Rectangle(rect.X + 6, rect.Y + (rect.Height - 18) / 2, 18, 18);
                using (var ib = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                    g.FillEllipse(ib, icon);
                TextRenderer.DrawText(g, "T", Theme.Font(8.5f, FontStyle.Bold), icon, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                if (w > 44)
                {
                    TextRenderer.DrawText(g, t.Text.Replace("\n", " "), Theme.Font(8.2f),
                        new Rectangle(rect.X + 28, rect.Y, Math.Max(10, rect.Width - 34), rect.Height), Color.White,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                }
                if (selected)
                {
                    using var hb = new SolidBrush(Color.White);
                    g.FillRectangle(hb, rect.X + 2, rect.Y + rect.Height / 2 - 7, 3, 14);
                    g.FillRectangle(hb, rect.Right - 5, rect.Y + rect.Height / 2 - 7, 3, 14);
                }
            }
        }

        private void DrawMusicClips(Graphics g)
        {
            foreach (var m in Project.Musics)
            {
                var media = Project.MediaOf(m);
                int x = XAtTime(m.Start);
                int w = Math.Max(10, (int)Math.Round(m.Duration * Pps));
                if (x > Width || x + w < HeaderW) continue;
                var rect = new Rectangle(x + 1, MusicTop + 4, Math.Max(6, w - 3), MusicH - 9);
                bool selected = SelectedKind == TrackKind.Music && SelectedId == m.Id;
                bool hover = _hoverTrack == TrackKind.Music && _hoverId == m.Id;

                using (var path = Theme.Round(rect, 7))
                {
                    var old = g.Clip;
                    g.SetClip(path);
                    using (var b = new SolidBrush(Color.FromArgb(50, Theme.Green)))
                        g.FillRectangle(b, rect);
                    var wave = media?.WaveImage;
                    if (wave != null)
                    {
                        using var attr = new ImageAttributes();
                        var cm = new ColorMatrix { Matrix33 = 0.55f };
                        attr.SetColorMatrix(cm);
                        g.DrawImage(wave, rect, 0, 0, wave.Width, wave.Height, GraphicsUnit.Pixel, attr);
                    }
                    g.Clip = old;
                    using var pen = new Pen(selected ? Color.White : Color.FromArgb(150, Theme.Green), selected ? 2f : 1f);
                    g.DrawPath(pen, path);
                }
                if (w > 50)
                {
                    TextRenderer.DrawText(g, "♫ " + (media?.Name ?? "音乐"), Theme.Font(8.2f, FontStyle.Bold),
                        new Rectangle(rect.X + 8, rect.Y + 2, Math.Max(10, rect.Width - 48), 17), Color.White,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                    TextRenderer.DrawText(g, $"音量 {m.Volume * 100:0}%", Theme.Font(7f),
                        new Rectangle(rect.X + 8, rect.Bottom - 16, Math.Max(10, rect.Width - 16), 13), Color.FromArgb(220, 230, 245),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                if (selected)
                {
                    using var hb = new SolidBrush(Color.White);
                    g.FillRectangle(hb, rect.X + 2, rect.Y + rect.Height / 2 - 8, 3, 16);
                    g.FillRectangle(hb, rect.Right - 5, rect.Y + rect.Height / 2 - 8, 3, 16);
                }
            }
        }

        private void DrawDragOverlay(Graphics g)
        {
            if (_mode != DragMode.Move || _dragTrack != TrackKind.Video || !_moved || _dragTargetIndex < 0) return;
            var c = Project.Clips.FirstOrDefault(x => x.Id == _dragId);
            if (c == null) return;
            var others = Project.Clips.Where(x => x.Id != c.Id).ToList();
            double acc = 0;
            for (int i = 0; i < Math.Min(_dragTargetIndex, others.Count); i++) acc += others[i].Duration;
            int lineX = XAtTime(acc);
            using (var pen = new Pen(Theme.Gold, 2.2f))
                g.DrawLine(pen, lineX, VideoTop, lineX, VideoTop + VideoH);
            using var tri = new SolidBrush(Theme.Gold);
            g.FillPolygon(tri, new[] { new Point(lineX - 5, VideoTop), new Point(lineX + 5, VideoTop), new Point(lineX, VideoTop + 7) });
        }

        private void DrawPlayhead(Graphics g)
        {
            int x = XAtTime(Playhead);
            if (x < HeaderW - 2 || x > Width + 2) return;
            using (var pen = new Pen(Theme.Pink, 1.5f))
                g.DrawLine(pen, x, RulerH - 2, x, Math.Min(Height - ScrollH, MusicTop + MusicH + 4));
            using var b = new SolidBrush(Theme.Pink);
            g.FillRectangle(b, x - 1, RulerH - 2, 3, 12);
            g.FillPolygon(b, new[] { new Point(x - 6, RulerH - 14), new Point(x + 6, RulerH - 14), new Point(x, RulerH - 3) });
        }

        private void DrawScrollBar(Graphics g)
        {
            if (MaxScroll <= 0.5) return;
            int y = Height - ScrollH + 5;
            int x = HeaderW;
            int w = Math.Max(20, Width - HeaderW - 8);
            Theme.FillRound(g, Theme.BorderSoft, new Rectangle(x, y, w, 5), 3);
            double content = Math.Max(1, (Project.Duration + 5) * Pps);
            double view = Math.Max(1, Width - HeaderW - 8);
            int thumbW = Math.Max(34, (int)(w * view / Math.Max(view, content)));
            int thumbX = x + (int)((w - thumbW) * (_scrollPx / Math.Max(1, MaxScroll)));
            Theme.FillRound(g, Theme.Muted2, new Rectangle(thumbX, y, thumbW, 5), 3);
        }
    }
}
