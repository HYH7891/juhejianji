using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Color = Windows.UI.Color;
using Colors = Microsoft.UI.Colors;

namespace DouJian
{
    public enum TimelineItemKind { None, Video, Text, Music }

    internal enum TimelineDragMode { Move, TrimLeft, TrimRight }

    public sealed class TimelineSelectionEventArgs : EventArgs
    {
        public TimelineItemKind Kind { get; init; }
        public string Id { get; init; }
    }

    public sealed class TimelinePlayheadEventArgs : EventArgs
    {
        public double Seconds { get; init; }
    }

    public sealed class TimelineMediaDropEventArgs : EventArgs
    {
        public MediaItem Media { get; init; }
    }

    public sealed partial class TimelineView : UserControl
    {
        private Project _project;
        private TimelineItemKind _selKind = TimelineItemKind.None;
        private string _selId;
        private Border _playheadLine;
        private Ellipse _playheadDot;
        private double _zoom = 1;
        private const double RulerHeight = 30;
        private const double LaneHeight = 56;
        private const double MinZoom = 0.02;
        private const double MaxZoom = 4.0;
        private bool _fitPending;
        private int _minSlot = -1;
        private int _maxSlot = 1;

        private readonly List<(Border Border, TimelineItemKind Kind, string Id)> _cards = new();

        private bool _dragging;
        private TimelineItemKind _dragKind;
        private string _dragId;
        private double _dragStartX;
        private double _dragOrigStart;
        private double _dragOrigDuration;
        private double _dragOrigTrimStart;
        private double _dragOrigAnimation;
        private TimelineDragMode _dragMode = TimelineDragMode.Move;
        private bool _dragIsAnimation;
        private bool _dragOutAnimation;
        private Border _dragBorder;
        private Border _snapGuide;
        private int _dragOrigTrack;
        private int _dragTrack;
        private bool _scrubbing;

        public event EventHandler<TimelineSelectionEventArgs> SelectionChanged;
        public event EventHandler<TimelinePlayheadEventArgs> PlayheadChanged;
        public event EventHandler<TimelineMediaDropEventArgs> MediaDropped;
        public event EventHandler<TimelineSelectionEventArgs> DeleteRequested;
        public event EventHandler ProjectChanged;

        public double Playhead { get; private set; }
        public double Zoom => _zoom;
        private double Pps => 90.0 * _zoom;
        private double Duration => _project?.Duration ?? 0;

        public TimelineView()
        {
            InitializeComponent();
            Scroll.AddHandler(PointerPressedEvent, new PointerEventHandler(Scroll_PointerPressed), true);
            Scroll.AddHandler(PointerMovedEvent, new PointerEventHandler(Scroll_PointerMoved), true);
            Scroll.AddHandler(PointerReleasedEvent, new PointerEventHandler(Scroll_PointerReleased), true);
            Scroll.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(Scroll_PointerCaptureLost), true);
            Scroll.SizeChanged += (_, __) => EnsureWidth();
            Scroll.ViewChanged += (_, __) => { if (!_scrubbing) DrawRuler(); };
            TimelineContent.SizeChanged += (_, __) => PositionPlayhead();
        }

        public void SetProject(Project project)
        {
            bool projectChanged = !ReferenceEquals(_project, project);
            _project = project;
            _project?.Layout();
            if (projectChanged)
                _fitPending = true;
            if (_selId != null && FindItem(_selKind, _selId) == null)
            {
                _selKind = TimelineItemKind.None;
                _selId = null;
            }
            Rebuild();
        }

        public void Refresh() => Rebuild();

        public void SetSelection(TimelineItemKind kind, string id)
        {
            _selKind = kind;
            _selId = id;
            UpdateSelectionVisuals();
        }

        public void SetPlayhead(double seconds, bool raise = true)
        {
            Playhead = Math.Max(0, Math.Min(Duration, seconds));
            PositionPlayhead();
            if (raise)
                PlayheadChanged?.Invoke(this, new TimelinePlayheadEventArgs { Seconds = Playhead });
        }

        public void ZoomBy(double factor)
        {
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, _zoom * factor));
            _fitPending = false;
            Rebuild();
        }

        public void FitToWidth()
        {
            _fitPending = false;
            FitZoomToViewport();
            Rebuild();
        }

        private double ViewportWidth()
        {
            return Math.Max(100, Scroll.ViewportWidth > 0 ? Scroll.ViewportWidth : Scroll.ActualWidth);
        }

        private void FitZoomToViewport(double viewport = 0)
        {
            if (viewport <= 0) viewport = ViewportWidth();
            double dur = Math.Max(8, Duration);
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, (viewport - 40) / (dur * 90.0)));
        }

        private void Scroll_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var pt = e.GetCurrentPoint(TimelineContent).Position;
            if (pt.Y < 0) return;

            // 顶部标尺整段可拖；播放头竖线本身在任意轨道高度也能拖。
            bool onRuler = pt.Y <= 30;
            bool onPlayheadLine = Math.Abs(pt.X - Playhead * Pps) <= 12;
            if (!onRuler && !onPlayheadLine) return;

            _scrubbing = true;
            Scroll.CapturePointer(e.Pointer);
            SetPlayhead(pt.X / Pps);
            e.Handled = true;
        }

        private void Scroll_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_scrubbing) return;
            var pt = e.GetCurrentPoint(TimelineContent).Position;
            SetPlayhead(pt.X / Pps);
            e.Handled = true;
        }

        private void Scroll_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_scrubbing) return;
            _scrubbing = false;
            Scroll.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        }

        private void Scroll_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            _scrubbing = false;
        }

        private void Scroll_DragOver(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.Text)) return;
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "松手加到时间线末尾";
            e.DragUIOverride.IsCaptionVisible = true;
        }

        private async void Scroll_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (!e.DataView.Contains(StandardDataFormats.Text)) return;
                string text = await e.DataView.GetTextAsync();
                const string prefix = "doujian-media:";
                if (string.IsNullOrEmpty(text) || !text.StartsWith(prefix, StringComparison.Ordinal)) return;

                string id = text.Substring(prefix.Length);
                var media = _project?.MediaOf(id);
                if (media == null) return;

                MediaDropped?.Invoke(this, new TimelineMediaDropEventArgs { Media = media });
                e.Handled = true;
            }
            catch { }
        }

        private void EnsureWidth()
        {
            double viewport = ViewportWidth();
            if (_fitPending && viewport > 120)
            {
                _fitPending = false;
                FitZoomToViewport(viewport);
            }
            double wanted = Math.Max(viewport, 140 + Duration * Pps + 80);
            if (Math.Abs(TimelineContent.Width - wanted) > 0.5)
            {
                TimelineContent.Width = wanted;
                LaneContent.Width = wanted;
                ClipCanvas.Width = wanted;
                PositionPlayhead();
            }
        }

        private void Rebuild()
        {
            RulerCanvas.Children.Clear();
            ClipCanvas.Children.Clear();
            PlayheadCanvas.Children.Clear();
            _cards.Clear();

            EnsureWidth();
            BuildLanes();
            DrawRuler();

            if (_project != null)
            {
                foreach (var clip in _project.Clips)
                {
                    var media = _project.MediaOf(clip);
                    bool hasAnimation = HasAnimation(clip);
                    int track = EffectiveTrack(clip.Track, 0);
                    var border = MakeClipCard(
                        TimelineItemKind.Video,
                        clip.Id,
                        media?.Name ?? "视频",
                        clip.TimelineStart,
                        Math.Max(0.1, clip.Duration),
                        App.IsLightMode ? Color.FromArgb(235, 232, 234, 255) : Color.FromArgb(224, 49, 42, 94),
                        App.IsLightMode ? Color.FromArgb(255, 109, 74, 255) : Color.FromArgb(255, 139, 109, 255),
                        media?.ThumbPath, media?.WavePath, media?.HasAudio == true, hasAnimation, track,
                        media?.Duration ?? clip.Duration, clip.TrimStart);
                    ClipCanvas.Children.Add(border);
                }

                foreach (var clip in _project.Clips)
                {
                    if (IsRealAnimation(clip.InAnimation))
                        AddAnimationBar(clip, false);
                    if (IsRealAnimation(clip.OutAnimation))
                        AddAnimationBar(clip, true);
                }

                foreach (var text in _project.Texts)
                {
                    var border = MakeClipCard(
                        TimelineItemKind.Text,
                        text.Id,
                        string.IsNullOrWhiteSpace(text.Text) ? "文字" : text.Text.Replace("\n", " "),
                        text.Start,
                        Math.Max(0.1, text.Duration),
                        App.IsLightMode ? Color.FromArgb(235, 243, 232, 255) : Color.FromArgb(224, 61, 37, 76),
                        App.IsLightMode ? Color.FromArgb(255, 124, 58, 237) : Color.FromArgb(255, 192, 132, 252),
                        null, null, false, false, EffectiveTrack(text.Track, 1));
                    ClipCanvas.Children.Add(border);
                }

                foreach (var music in _project.Musics)
                {
                    var media = _project.MediaOf(music);
                    var border = MakeClipCard(
                        TimelineItemKind.Music,
                        music.Id,
                        media?.Name ?? "音乐",
                        music.Start,
                        Math.Max(0.1, music.Duration),
                        App.IsLightMode ? Color.FromArgb(235, 219, 234, 254) : Color.FromArgb(224, 27, 54, 92),
                        App.IsLightMode ? Color.FromArgb(255, 37, 99, 235) : Color.FromArgb(255, 96, 165, 250),
                        null, media?.WavePath, true, false, EffectiveTrack(music.Track, 2),
                        media?.Duration ?? music.Duration, music.TrimStart);
                    ClipCanvas.Children.Add(border);
                }
            }

            BuildPlayhead();
            UpdateSelectionVisuals();
        }

        private void BuildLanes()
        {
            var used = new List<int>();
            if (_project != null)
            {
                foreach (var clip in _project.Clips) used.Add(TrackSlot(EffectiveTrack(clip.Track, 0)));
                foreach (var text in _project.Texts) used.Add(TrackSlot(EffectiveTrack(text.Track, 1)));
                foreach (var music in _project.Musics) used.Add(TrackSlot(EffectiveTrack(music.Track, 2)));
            }

            _minSlot = used.Count == 0 ? -1 : Math.Max(-20, Math.Min(-1, used.Min()));
            _maxSlot = used.Count == 0 ? 1 : Math.Min(40, Math.Max(1, used.Max()));

            int count = _maxSlot - _minSlot + 1;
            double totalHeight = count * LaneHeight;
            LaneContent.Height = totalHeight;
            ClipCanvas.Height = totalHeight;
            LaneGrid.Children.Clear();
            LaneGrid.RowDefinitions.Clear();

            for (int slot = _minSlot; slot <= _maxSlot; slot++)
            {
                LaneGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(LaneHeight) });
                var lane = new Border
                {
                    Background = (Brush)Application.Current.Resources[slot == 0 ? "MainTrackBrush" : "SubTrackBrush"],
                    CornerRadius = new CornerRadius(9),
                    Margin = new Thickness(0, 3, 0, 3)
                };
                Grid.SetRow(lane, slot - _minSlot);
                LaneGrid.Children.Add(lane);
            }
        }

        private static int TrackSlot(int track)
        {
            if (track == 0) return 0;
            int n = Math.Abs(track);
            return track > 0
                ? (n % 2 == 1 ? -(n + 1) / 2 : n / 2)
                : -n;
        }

        private static int TrackFromSlot(int slot)
        {
            if (slot == 0) return 0;
            int n = Math.Abs(slot);
            return slot < 0 ? n * 2 - 1 : n * 2;
        }

        private double LaneTop(int track)
        {
            return (TrackSlot(track) - _minSlot) * LaneHeight;
        }

        private static double CardHeight(TimelineItemKind kind)
        {
            return kind == TimelineItemKind.Video ? 40 : kind == TimelineItemKind.Music ? 38 : 32;
        }

        // 音乐条按真实时长铺满，避免右边总比播放头短一截；其他卡片保留 2px 间隔。
        private double CardWidth(TimelineItemKind kind, double duration)
        {
            double gap = kind == TimelineItemKind.Music ? 0 : 2;
            return Math.Max(24, duration * Pps - gap);
        }

        private double CardTop(TimelineItemKind kind, int track, bool reserveAnimationBar = false)
        {
            double inner = kind == TimelineItemKind.Video && reserveAnimationBar
                ? 14
                : (LaneHeight - CardHeight(kind)) / 2;
            return LaneTop(track) + inner;
        }

        private Border MakeClipCard(TimelineItemKind kind, string id, string title, double start, double duration,
            Color fill, Color borderColor, string thumbPath, string wavePath, bool hasAudio,
            bool reserveAnimationBar = false, int track = 0, double waveSourceDuration = 0, double waveTrimStart = 0)
        {
            double left = start * Pps;
            double width = CardWidth(kind, duration);
            double cardHeight = CardHeight(kind);

            var border = new Border
            {
                Width = width,
                Height = cardHeight,
                Background = new SolidColorBrush(fill),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, borderColor.R, borderColor.G, borderColor.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 4, 7, 4),
                Tag = new TimelineTag(kind, id)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (kind == TimelineItemKind.Video)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            if (hasAudio)
            {
                // 视频原声只占卡片底部 25%，波形样式和纯音频条一致，只是更矮。
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition
                {
                    Height = new GridLength(kind == TimelineItemKind.Music ? 15 : 10)
                });
            }

            var text = new TextBlock
            {
                Text = title,
                FontSize = kind == TimelineItemKind.Music ? 12 : 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(App.IsLightMode ? Color.FromArgb(255, 27, 34, 48) : Colors.White),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (kind == TimelineItemKind.Music)
            {
                var head = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Top
                };
                head.Children.Add(new FontIcon
                {
                    Glyph = "\uE8D6",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(App.IsLightMode
                        ? Color.FromArgb(255, 37, 99, 235)
                        : Color.FromArgb(255, 147, 197, 253)),
                    VerticalAlignment = VerticalAlignment.Center
                });
                head.Children.Add(text);
                grid.Children.Add(head);
            }
            else
            {
                grid.Children.Add(text);
            }

            if (kind == TimelineItemKind.Video)
            {
                var sub = new TextBlock
                {
                    Text = TimeText.Short(duration),
                    FontSize = 9,
                    Foreground = new SolidColorBrush(App.IsLightMode ? Color.FromArgb(180, 60, 70, 90) : Color.FromArgb(180, 255, 255, 255)),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                Grid.SetColumn(sub, 1);
                grid.Children.Add(sub);
            }

            if (hasAudio)
            {
                var waveHost = new Border
                {
                    Height = kind == TimelineItemKind.Music ? 15 : 10,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    // 纯音频和视频原声用同样的透明底，只靠波形区分，不再给视频条加蓝色底。
                    Background = new SolidColorBrush(Colors.Transparent),
                    CornerRadius = kind == TimelineItemKind.Music ? new CornerRadius(0) : new CornerRadius(0, 0, 5, 5),
                    IsHitTestVisible = false
                };
                waveHost.Child = BuildWaveVisual(
                    wavePath,
                    kind == TimelineItemKind.Music ? 15 : 10,
                    waveSourceDuration > 0 ? waveSourceDuration : duration,
                    waveTrimStart,
                    duration);
                Grid.SetColumnSpan(waveHost, grid.ColumnDefinitions.Count);
                Grid.SetRow(waveHost, 1);
                grid.Children.Add(waveHost);
            }

            border.Child = grid;
            AddTrimHandles(grid, border, kind, id);
            Canvas.SetLeft(border, left);
            Canvas.SetTop(border, CardTop(kind, track, reserveAnimationBar));
            ToolTipService.SetToolTip(border, $"{title}\n{TimeText.Short(duration)} · 点击选中");

            border.PointerPressed += Clip_PointerPressed;
            border.PointerMoved += Clip_PointerMoved;
            border.PointerReleased += Clip_PointerReleased;
            border.PointerCaptureLost += Clip_PointerCaptureLost;

            var menu = new MenuFlyout();
            var delete = new MenuFlyoutItem
            {
                Text = "删除片段",
                Icon = new SymbolIcon(Symbol.Delete)
            };
            delete.Click += (_, __) =>
                DeleteRequested?.Invoke(this, new TimelineSelectionEventArgs { Kind = kind, Id = id });
            menu.Items.Add(delete);
            border.ContextFlyout = menu;

            _cards.Add((border, kind, id));
            return border;
        }

        private static bool IsRealAnimation(string name)
        {
            return !string.IsNullOrWhiteSpace(name) && name != "无";
        }

        private static bool HasAnimation(Clip clip)
        {
            return clip != null && (IsRealAnimation(clip.InAnimation) || IsRealAnimation(clip.OutAnimation));
        }

        private void AddTrimHandles(Grid host, Border card, TimelineItemKind kind, string id,
            bool animation = false, bool outAnimation = false)
        {
            CursorGrid Make(TimelineDragMode mode, HorizontalAlignment align)
            {
                var handle = new CursorGrid
                {
                    Width = 10,
                    Background = new SolidColorBrush(Colors.Transparent),
                    HorizontalAlignment = align,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Tag = new TrimHandleTag(card, kind, id, mode, animation, outAnimation)
                };
                // 不再显示两根白色小条，鼠标移到边缘直接变成左右裁剪光标。
                handle.UseCursor(InputSystemCursorShape.SizeWestEast);
                ToolTipService.SetToolTip(handle, "拖动边缘裁剪");
                handle.PointerPressed += TrimHandle_PointerPressed;
                Grid.SetColumnSpan(handle, Math.Max(1, host.ColumnDefinitions.Count));
                host.Children.Add(handle);
                return handle;
            }

            Make(TimelineDragMode.TrimLeft, HorizontalAlignment.Left);
            Make(TimelineDragMode.TrimRight, HorizontalAlignment.Right);
        }

        private void AddAnimationBar(Clip clip, bool outAnimation)
        {
            string name = outAnimation ? clip.OutAnimation : clip.InAnimation;
            if (!IsRealAnimation(name) || _project == null) return;

            double duration = Math.Clamp(clip.AnimationDuration, 0.1, Math.Max(0.1, clip.Duration));
            double left = outAnimation
                ? clip.TimelineStart + Math.Max(0, clip.Duration - duration)
                : clip.TimelineStart;
            double width = Math.Min(Math.Max(34, duration * Pps - 2), Math.Max(34, clip.Duration * Pps - 2));

            var bar = new Border
            {
                Width = width,
                Height = 14,
                Background = new SolidColorBrush(App.IsLightMode
                    ? Color.FromArgb(235, 124, 58, 237)
                    : Color.FromArgb(235, 109, 74, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Tag = new AnimationBarTag(clip.Id, outAnimation)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = new TextBlock
            {
                Text = name,
                FontSize = 8,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            grid.Children.Add(label);
            bar.Child = grid;
            AddTrimHandles(grid, bar, TimelineItemKind.Video, clip.Id, true, outAnimation);
            bar.PointerPressed += AnimationBar_PointerPressed;
            ToolTipService.SetToolTip(bar, $"{name}\n拖动两端可以裁剪动画时长");
            Canvas.SetLeft(bar, left * Pps);
            Canvas.SetTop(bar, LaneTop(EffectiveTrack(clip.Track, 0)) + 1);

            var menu = new MenuFlyout();
            var remove = new MenuFlyoutItem { Text = "删除动画", Icon = new SymbolIcon(Symbol.Delete) };
            remove.Click += (_, __) =>
            {
                if (outAnimation) clip.OutAnimation = "无";
                else clip.InAnimation = "无";
                ProjectChanged?.Invoke(this, EventArgs.Empty);
                Rebuild();
            };
            menu.Items.Add(remove);
            bar.ContextFlyout = menu;

            ClipCanvas.Children.Add(bar);
        }

        private void AnimationBar_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not Border bar || bar.Tag is not AnimationBarTag tag) return;
            SelectInternal(TimelineItemKind.Video, tag.ClipId, true);
            e.Handled = true;
        }

        private FrameworkElement BuildWaveVisual(string wavePath, double height, double sourceDuration,
            double trimStart, double visibleDuration)
        {
            if (!string.IsNullOrWhiteSpace(wavePath) && System.IO.File.Exists(wavePath))
            {
                try
                {
                    return new WaveCropView(wavePath, sourceDuration, trimStart, Pps, height);
                }
                catch { }
            }

            // 波形还没生成时只画一条淡淡的基准线，不再用正弦曲线冒充真实波形。
            return BuildWavePlaceholder(height);
        }

        private static FrameworkElement BuildWavePlaceholder(double height)
        {
            var color = App.IsLightMode
                ? Color.FromArgb(90, 37, 99, 235)
                : Color.FromArgb(70, 147, 197, 253);
            return new Border
            {
                Height = 1,
                Margin = new Thickness(2, 0, 2, 0),
                Background = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
        }

        private void TrimHandle_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not FrameworkElement handle || handle.Tag is not TrimHandleTag tag) return;
            if (e.GetCurrentPoint(handle).Properties.IsRightButtonPressed) return;

            SelectInternal(tag.Kind, tag.Id, true);
            var item = FindItem(tag.Kind, tag.Id);
            if (item == null) return;

            _dragging = true;
            _dragMode = tag.Mode;
            _dragKind = tag.Kind;
            _dragId = tag.Id;
            _dragIsAnimation = tag.IsAnimation;
            _dragOutAnimation = tag.OutAnimation;
            _dragStartX = e.GetCurrentPoint(TimelineContent).Position.X;
            if (item is Clip clip)
            {
                _dragOrigStart = clip.TimelineStart;
                _dragOrigDuration = clip.Duration;
                _dragOrigTrimStart = clip.TrimStart;
                _dragOrigAnimation = clip.AnimationDuration;
            }
            else if (item is TextItem text)
            {
                _dragOrigStart = text.Start;
                _dragOrigDuration = text.Duration;
            }
            else if (item is MusicItem music)
            {
                _dragOrigStart = music.Start;
                _dragOrigDuration = music.Duration;
                _dragOrigTrimStart = music.TrimStart;
            }

            _dragBorder = tag.Card;
            tag.Card.CapturePointer(e.Pointer);
            e.Handled = true;
        }

        private void Clip_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not Border border || border.Tag is not TimelineTag tag) return;
            SelectInternal(tag.Kind, tag.Id, true);
            var point = e.GetCurrentPoint(border);
            if (point.Properties.IsRightButtonPressed)
            {
                e.Handled = true;
                return;
            }
            if (tag.Kind == TimelineItemKind.Text || tag.Kind == TimelineItemKind.Music || tag.Kind == TimelineItemKind.Video)
            {
                var item = FindItem(tag.Kind, tag.Id);
                if (item != null)
                {
                    _dragging = true;
                    _dragMode = TimelineDragMode.Move;
                    _dragIsAnimation = false;
                    _dragKind = tag.Kind;
                    _dragId = tag.Id;
                    _dragStartX = e.GetCurrentPoint(TimelineContent).Position.X;
                    _dragOrigStart = item switch
                    {
                        Clip clip => clip.TimelineStart,
                        TextItem text => text.Start,
                        MusicItem music => music.Start,
                        _ => 0
                    };
                    _dragOrigTrack = GetItemTrack(tag.Kind, item);
                    _dragTrack = _dragOrigTrack;
                    _dragBorder = border;
                    border.CapturePointer(e.Pointer);
                }
            }
            e.Handled = true;
        }

        private void Clip_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_dragging || sender != _dragBorder) return;
            var point = e.GetCurrentPoint(TimelineContent);
            double x = point.Position.X;
            var item = FindItem(_dragKind, _dragId);
            if (item == null) return;

            if (_dragMode == TimelineDragMode.Move)
            {
                double start = Math.Max(0, _dragOrigStart + (x - _dragStartX) / Pps);
                if (start > 24 * 3600) start = 24 * 3600;
                _dragTrack = TrackAtY(point.Position.Y);
                start = SnapStart(start, _dragKind, _dragId, out _);

                if (item is TextItem text)
                {
                    text.Start = start;
                    text.Track = _dragTrack;
                }
                else if (item is MusicItem music)
                {
                    music.Start = start;
                    music.Track = _dragTrack;
                }
                else if (item is Clip clip)
                {
                    clip.TimelineStart = start;
                    clip.Track = _dragTrack;
                }
                if (_dragBorder != null)
                {
                    Canvas.SetLeft(_dragBorder, start * Pps);
                    Canvas.SetTop(_dragBorder, CardTop(_dragKind, _dragTrack,
                        _dragKind == TimelineItemKind.Video && item is Clip c && HasAnimation(c)));
                }
                ProjectChanged?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }

            double delta = (x - _dragStartX) / Pps;
            if (_dragIsAnimation && item is Clip animClip)
            {
                double dur = _dragOrigAnimation + (_dragMode == TimelineDragMode.TrimRight ? delta : -delta);
                dur = Math.Max(0.1, Math.Min(Math.Min(3, Math.Max(0.1, animClip.Duration)), dur));
                animClip.AnimationDuration = dur;
                if (_dragBorder != null)
                {
                    _dragBorder.Width = Math.Max(24, dur * Pps - 2);
                    if (_dragOutAnimation)
                        Canvas.SetLeft(_dragBorder, (animClip.TimelineStart + animClip.Duration - dur) * Pps);
                }
            }
            else if (item is TextItem text)
            {
                double end = _dragOrigStart + _dragOrigDuration;
                if (_dragMode == TimelineDragMode.TrimLeft)
                {
                    text.Start = Math.Max(0, Math.Min(end - 0.1, _dragOrigStart + delta));
                    text.Duration = Math.Max(0.1, end - text.Start);
                    if (_dragBorder != null) Canvas.SetLeft(_dragBorder, text.Start * Pps);
                }
                else
                {
                    text.Duration = Math.Max(0.1, _dragOrigDuration + delta);
                }
                if (_dragBorder != null) _dragBorder.Width = CardWidth(TimelineItemKind.Text, text.Duration);
            }
            else if (item is MusicItem music)
            {
                double end = _dragOrigStart + _dragOrigDuration;
                if (_dragMode == TimelineDragMode.TrimLeft)
                {
                    double newStart = Math.Max(0, Math.Min(end - 0.1, _dragOrigStart + delta));
                    music.TrimStart = Math.Max(0, _dragOrigTrimStart + (newStart - _dragOrigStart));
                    music.Start = newStart;
                    music.Duration = Math.Max(0.1, end - newStart);
                    if (_dragBorder != null) Canvas.SetLeft(_dragBorder, music.Start * Pps);
                }
                else
                {
                    music.Duration = Math.Max(0.1, _dragOrigDuration + delta);
                }
                if (_dragBorder != null) _dragBorder.Width = CardWidth(TimelineItemKind.Music, music.Duration);
            }
            else if (item is Clip clip)
            {
                var media = _project?.MediaOf(clip);
                if (_dragMode == TimelineDragMode.TrimLeft)
                {
                    double maxTrim = media != null && media.Duration > 0 ? Math.Max(0, media.Duration - 0.1) : double.MaxValue;
                    clip.TrimStart = Math.Min(maxTrim, Math.Max(0, _dragOrigTrimStart + delta));
                    clip.Duration = Math.Max(0.1, _dragOrigDuration - (clip.TrimStart - _dragOrigTrimStart));
                }
                else
                {
                    double maxDuration = media != null && media.Duration > 0
                        ? Math.Max(0.1, media.Duration - clip.TrimStart)
                        : double.MaxValue;
                    clip.Duration = Math.Min(maxDuration, Math.Max(0.1, _dragOrigDuration + delta));
                }
                if (_dragBorder != null)
                {
                    _dragBorder.Width = CardWidth(TimelineItemKind.Video, clip.Duration);
                    Canvas.SetLeft(_dragBorder, clip.TimelineStart * Pps);
                }
            }

            ProjectChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }

        private void Clip_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            _dragBorder?.ReleasePointerCapture(e.Pointer);
            _dragBorder = null;
            if (_snapGuide != null) _snapGuide.Visibility = Visibility.Collapsed;
            bool trackChanged = _dragTrack != _dragOrigTrack;
            bool structural = _dragMode != TimelineDragMode.Move;
            _dragMode = TimelineDragMode.Move;
            _dragIsAnimation = false;
            _dragTrack = _dragOrigTrack;
            if (structural)
                _project?.Layout();
            if (trackChanged || structural) Rebuild();
            else EnsureWidth();
            e.Handled = true;
        }

        private void Clip_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            _dragging = false;
            _dragMode = TimelineDragMode.Move;
            _dragIsAnimation = false;
            _dragBorder = null;
            if (_snapGuide != null) _snapGuide.Visibility = Visibility.Collapsed;
        }

        private static int EffectiveTrack(int track, int fallback)
        {
            if (track == int.MinValue || track < 0) return fallback;
            return Math.Min(200, track);
        }

        private int GetItemTrack(TimelineItemKind kind, object item)
        {
            if (item is Clip clip) return EffectiveTrack(clip.Track, 0);
            if (item is TextItem text) return EffectiveTrack(text.Track, 1);
            if (item is MusicItem music) return EffectiveTrack(music.Track, 2);
            return 0;
        }

        private int TrackAtY(double y)
        {
            double laneY = y - RulerHeight;
            int index = (int)Math.Floor(laneY / LaneHeight);
            int slot = Math.Max(-20, Math.Min(40, _minSlot + index));
            return TrackFromSlot(slot);
        }

        private double SnapStart(double start, TimelineItemKind kind, string id, out double guideTime)
        {
            guideTime = 0;
            double threshold = 9.0 / Pps;
            double best = double.NaN;
            double bestDistance = threshold + 0.0001;

            void Consider(double t)
            {
                if (double.IsNaN(t) || t < 0) return;
                double d = Math.Abs(start - t);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = t;
                }
            }

            Consider(0);
            Consider(Playhead);
            if (_project != null)
            {
                foreach (var clip in _project.Clips)
                {
                    Consider(clip.TimelineStart);
                    Consider(clip.TimelineEnd);
                }
                foreach (var text in _project.Texts)
                {
                    if (kind == TimelineItemKind.Text && text.Id == id) continue;
                    Consider(text.Start);
                    Consider(text.End);
                }
                foreach (var music in _project.Musics)
                {
                    if (kind == TimelineItemKind.Music && music.Id == id) continue;
                    Consider(music.Start);
                    Consider(music.End);
                }
            }

            if (!double.IsNaN(best)) start = best;
            if (_snapGuide != null)
            {
                if (!double.IsNaN(best))
                {
                    Canvas.SetLeft(_snapGuide, best * Pps);
                    Canvas.SetTop(_snapGuide, 0);
                    _snapGuide.Visibility = Visibility.Visible;
                    guideTime = best;
                }
                else
                {
                    _snapGuide.Visibility = Visibility.Collapsed;
                }
            }
            return start;
        }

        private void SelectInternal(TimelineItemKind kind, string id, bool raise)
        {
            _selKind = kind;
            _selId = id;
            UpdateSelectionVisuals();
            if (raise)
                SelectionChanged?.Invoke(this, new TimelineSelectionEventArgs { Kind = kind, Id = id });
        }

        private static Color AccentFor(TimelineItemKind kind)
        {
            return kind switch
            {
                TimelineItemKind.Video => App.IsLightMode
                    ? Color.FromArgb(255, 109, 74, 255)
                    : Color.FromArgb(255, 139, 109, 255),
                TimelineItemKind.Text => App.IsLightMode
                    ? Color.FromArgb(255, 124, 58, 237)
                    : Color.FromArgb(255, 192, 132, 252),
                TimelineItemKind.Music => App.IsLightMode
                    ? Color.FromArgb(255, 5, 150, 105)
                    : Color.FromArgb(255, 52, 211, 153),
                _ => Colors.Gray
            };
        }

        private void UpdateSelectionVisuals()
        {
            foreach (var (border, kind, id) in _cards)
            {
                bool active = kind == _selKind && id == _selId;
                border.BorderThickness = new Thickness(active ? 2 : 1);
                var color = active
                    ? (App.IsLightMode ? Color.FromArgb(255, 55, 40, 135) : Colors.White)
                    : Color.FromArgb(120, AccentFor(kind).R, AccentFor(kind).G, AccentFor(kind).B);
                border.BorderBrush = new SolidColorBrush(color);
            }
        }

        private object FindItem(TimelineItemKind kind, string id)
        {
            if (_project == null || string.IsNullOrEmpty(id)) return null;
            return kind switch
            {
                TimelineItemKind.Video => _project.Clips.FirstOrDefault(c => c.Id == id),
                TimelineItemKind.Text => _project.Texts.FirstOrDefault(t => t.Id == id),
                TimelineItemKind.Music => _project.Musics.FirstOrDefault(m => m.Id == id),
                _ => null
            };
        }

        private void DrawRuler()
        {
            double major = new[] { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 }
                .FirstOrDefault(s => s * Pps >= 82);
            if (major <= 0) major = 3600;
            double minor = major / 5.0;

            // 只画当前视口附近的刻度，长时间线不会因为整段重绘而卡顿。
            double viewport = ViewportWidth();
            double offset = Scroll.HorizontalOffset;
            double start = Math.Max(0, (offset / Pps) - major * 2);
            double end = (offset + viewport) / Pps + major * 2;
            if (Duration > 0) end = Math.Min(end, Duration + major * 2);

            for (double t = Math.Floor(start / minor) * minor; t <= end; t += minor)
            {
                double x = t * Pps;
                bool isMajor = Math.Abs(t / major - Math.Round(t / major)) < 0.001;
                var line = new Line
                {
                    X1 = x, X2 = x,
                    Y1 = isMajor ? 20 : 24,
                    Y2 = 29,
                    Stroke = new SolidColorBrush(App.IsLightMode ? (isMajor ? Color.FromArgb(80, 0, 0, 0) : Color.FromArgb(35, 0, 0, 0)) : (isMajor ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(40, 255, 255, 255))),
                    StrokeThickness = 1
                };
                RulerCanvas.Children.Add(line);

                if (isMajor)
                {
                    var label = new TextBlock
                    {
                        Text = TimeText.Short(Math.Round(t, 2)),
                        FontSize = 9,
                        Foreground = new SolidColorBrush(App.IsLightMode ? Color.FromArgb(255, 92, 102, 120) : Color.FromArgb(185, 174, 183, 202))
                    };
                    Canvas.SetLeft(label, x + 4);
                    Canvas.SetTop(label, 3);
                    RulerCanvas.Children.Add(label);
                }
            }
        }

        private void BuildPlayhead()
        {
            _snapGuide = new Border
            {
                Width = 1,
                Height = 226,
                Background = new SolidColorBrush(App.IsLightMode ? Color.FromArgb(255, 236, 72, 153) : Color.FromArgb(255, 244, 114, 182)),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            PlayheadCanvas.Children.Add(_snapGuide);

            _playheadLine = new Border
            {
                Width = 2,
                Height = 226,
                Background = new SolidColorBrush(App.IsLightMode ? Color.FromArgb(255, 8, 145, 178) : Color.FromArgb(255, 34, 211, 238)),
                IsHitTestVisible = false
            };
            PlayheadCanvas.Children.Add(_playheadLine);

            _playheadDot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = new SolidColorBrush(App.IsLightMode ? Color.FromArgb(255, 8, 145, 178) : Color.FromArgb(255, 34, 211, 238)),
                IsHitTestVisible = false
            };
            PlayheadCanvas.Children.Add(_playheadDot);
            PositionPlayhead();
        }

        private void PositionPlayhead()
        {
            double x = Playhead * Pps;
            if (_playheadLine != null)
                Canvas.SetLeft(_playheadLine, x);
            if (_playheadDot != null)
            {
                Canvas.SetLeft(_playheadDot, x - 3.5);
                Canvas.SetTop(_playheadDot, 0);
            }
        }
    }

    internal sealed class WaveCropView : Canvas
    {
        private readonly Image _image;
        private readonly double _sourceDuration;
        private readonly double _trimStart;
        private readonly double _pps;
        private readonly double _height;

        public WaveCropView(string path, double sourceDuration, double trimStart, double pps, double height)
        {
            _sourceDuration = Math.Max(0.1, sourceDuration);
            _trimStart = Math.Max(0, trimStart);
            _pps = Math.Max(0.01, pps);
            _height = Math.Max(1, height);

            Height = _height;
            IsHitTestVisible = false;
            _image = new Image
            {
                Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path)),
                Stretch = Stretch.Fill,
                Height = _height,
                IsHitTestVisible = false
            };
            Children.Add(_image);
            SizeChanged += (_, __) => UpdateCrop();
        }

        private void UpdateCrop()
        {
            double width = ActualWidth;
            if (width <= 0) return;

            // 波形图按整段素材的时长铺开，再按 TrimStart 左移；
            // 外层 Canvas 负责裁掉超出片段的部分，这样裁剪后看到的仍是同一段真实波形。
            double sourceWidth = Math.Max(width, _sourceDuration * _pps);
            _image.Width = sourceWidth;
            _image.Height = ActualHeight > 0 ? ActualHeight : _height;
            Canvas.SetLeft(_image, -_trimStart * _pps);
            Canvas.SetTop(_image, 0);
            Clip = new RectangleGeometry
            {
                Rect = new Rect(0, 0, width, ActualHeight > 0 ? ActualHeight : _height)
            };
        }
    }

    internal sealed class TimelineTag
    {
        public TimelineItemKind Kind { get; }
        public string Id { get; }

        public TimelineTag(TimelineItemKind kind, string id)
        {
            Kind = kind;
            Id = id;
        }
    }

    internal sealed class TrimHandleTag
    {
        public Border Card { get; }
        public TimelineItemKind Kind { get; }
        public string Id { get; }
        public TimelineDragMode Mode { get; }
        public bool IsAnimation { get; }
        public bool OutAnimation { get; }

        public TrimHandleTag(Border card, TimelineItemKind kind, string id, TimelineDragMode mode,
            bool isAnimation, bool outAnimation)
        {
            Card = card;
            Kind = kind;
            Id = id;
            Mode = mode;
            IsAnimation = isAnimation;
            OutAnimation = outAnimation;
        }
    }

    internal sealed class AnimationBarTag
    {
        public string ClipId { get; }
        public bool OutAnimation { get; }

        public AnimationBarTag(string clipId, bool outAnimation)
        {
            ClipId = clipId;
            OutAnimation = outAnimation;
        }
    }
}




