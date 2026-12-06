using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Color = Windows.UI.Color;
using Colors = Microsoft.UI.Colors;

namespace DouJian
{
    public sealed partial class MainWindow : Window
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        private const int GWLP_HWNDPARENT = -8;
        private const int SW_RESTORE = 9;

        private static MainWindow _homeShellWindow;
        private static MainWindow _editorWindow;

        private readonly bool _editorMode;
        private readonly bool _homeShell;
        private readonly string _startupPath;
        private readonly bool _startupSample;

        private Project _project = new Project();
        private string _projectPath;
        private bool _dirty;
        private bool _buildingProps;
        private bool _suppressSeek;
        private bool _playing;
        private bool _autoPreview = true;
        private bool _micaEnabled = true;
        private bool _lightMode;
        private bool _previewing;
        private bool _previewDirty = true;
        private bool _directPreview;
        private string _directPath;
        private double _directTrim;
        private double _directDuration;
        private double _directTotal;
        private string _directSignature;
        private bool _exporting;
        private bool _propUndoPushed;

        private TimelineItemKind _selKind = TimelineItemKind.None;
        private string _selId;

        private readonly Stack<string> _undo = new();
        private readonly Stack<string> _redo = new();
        private readonly MediaPlayer _player = new();
        private DispatcherQueueTimer _previewTimer;
        private CancellationTokenSource _previewCts;
        private CancellationTokenSource _exportCts;
        private int _previewGen;
        private string _lastPreviewPath;
        private bool _progressivePreview;
        private int _progressiveGen;
        private CancellationTokenSource _progressiveCts;
        private readonly List<(double Start, double Duration, string Path)> _progressiveParts = new();
        private int _progressiveIndex = -1;
        private double _progressiveOffset;
        private double _progressiveTotal;
        private bool _progressiveRenderDone;
        private bool _progressiveAdvancing;
        private string _lastExportPath;
        private AppWindow _appWindow;
        private Windows.UI.ViewManagement.UISettings _uiSettings;
        private bool _closeConfirmed;
        private bool _closePrompting;
        private bool _libraryEffectsMode;
        private bool _textLibraryMode;
        private bool _builtinAudioMode;
        private bool _compactLibrary;
        private bool _importAudioOnly;
        private string _effectCategory = "入场动画";
        private string _leftNav = "本地素材";

        public MainWindow() : this(false, null, false)
        {
        }

        public MainWindow(bool editorMode, string startupPath = null, bool startupSample = false)
        {
            _editorMode = editorMode;
            _homeShell = !editorMode;
            _startupPath = startupPath;
            _startupSample = startupSample;

            InitializeComponent();
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleBarDragArea);

            _appWindow = GetAppWindow();
            SetupWindowChrome();
            if (HomePage != null)
            {
                HomePage.SizeChanged += (_, e) => UpdateHomeContentWidth(e.NewSize.Width);
            }

            _autoPreview = AppSettings.Data.AutoPreview && !AppSettings.Data.FastPreview;
            _micaEnabled = AppSettings.Data.MicaEnabled;
            // 主题跟随 Windows 的“应用模式”，不再每次强制浅色。
            _lightMode = IsSystemLightTheme();
            AppSettings.Data.LightMode = _lightMode;
            AppSettings.Data.ThemeVersion = 3;
            AppSettings.Save();
            AutoPreviewToggle.IsOn = _autoPreview;
            VolumeSlider.Value = AppSettings.Data.PreviewVolume * 100;
            ApplyTheme(_lightMode, false);
            try
            {
                _uiSettings = new Windows.UI.ViewManagement.UISettings();
                _uiSettings.ColorValuesChanged += (_, __) =>
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        bool light = IsSystemLightTheme();
                        if (light != _lightMode) ApplyTheme(light, false);
                    });
                };
            }
            catch { }

            PlayerElement.SetMediaPlayer(_player);
            _player.Volume = AppSettings.Data.PreviewVolume;
            _player.MediaOpened += (_, __) => DispatcherQueue.TryEnqueue(OnMediaOpened);
            _player.MediaEnded += (_, __) => DispatcherQueue.TryEnqueue(OnMediaEnded);
            _player.PlaybackSession.PositionChanged += (_, __) => DispatcherQueue.TryEnqueue(UpdatePlaybackPosition);

            _previewTimer = DispatcherQueue.CreateTimer();
            _previewTimer.Interval = TimeSpan.FromMilliseconds(1200);
            _previewTimer.IsRepeating = false;
            _previewTimer.Tick += async (_, __) => await RefreshPreviewAsync();

            RootGrid.Loaded += RootGrid_Loaded;
            RootGrid.AddHandler(UIElement.PointerPressedEvent,
                new PointerEventHandler((_, __) => CursorGuard.Hold()), true);
            RootGrid.AddHandler(UIElement.PointerMovedEvent,
                new PointerEventHandler((_, __) => CursorGuard.ResetBusyToArrow()), true);
            RootGrid.SizeChanged += (_, e) => UpdateResponsiveLayout(e.NewSize.Width);
            Timeline.SelectionChanged += Timeline_SelectionChanged;
            Timeline.PlayheadChanged += Timeline_PlayheadChanged;
            Timeline.ProjectChanged += Timeline_ProjectChanged;
            Timeline.MediaDropped += Timeline_MediaDropped;
            Timeline.DeleteRequested += Timeline_DeleteRequested;
            BuildLeftNav();
            BuildEffectCategories();
            RefreshEffectLibrary();
            Closed += (_, __) =>
            {
                try { _previewCts?.Cancel(); } catch { }
                try { _exportCts?.Cancel(); } catch { }
                try { _player.Dispose(); } catch { }
                if (_editorMode)
                {
                    if (ReferenceEquals(_editorWindow, this)) _editorWindow = null;
                    ActivateHomeShell();
                }
            };

            ApplyBackdrop(_micaEnabled);
            RefreshHomeRecent();
            if (_homeShell)
            {
                _homeShellWindow = this;
                ShowHome(true);
            }
            else
            {
                ShowHome(false);
                HomeButton.Visibility = Visibility.Collapsed;
            }
            UpdateWindowTitle();
        }

        private void ShowHome(bool show)
        {
            if (HomePage == null) return;
            HomePage.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            HomeButton.Visibility = _editorMode ? Visibility.Collapsed : (show ? Visibility.Collapsed : Visibility.Visible);
            UndoButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            RedoButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            SaveButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            ProjectMenuButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            ExportButton.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            ProjectNameText.Text = show ? "首页" : (_project?.Name ?? "我的聚合剪辑项目");
            SaveStateText.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            if (show) RefreshHomeRecent();
            if (show)
            {
                UpdateHomeContentWidth();
                DispatcherQueue.TryEnqueue(() => UpdateHomeContentWidth());
            }
        }

        private void UpdateHomeContentWidth(double? widthOverride = null)
        {
            if (HomePage == null || HomeContent == null) return;
            double available = widthOverride ?? HomePage.ActualWidth;
            if (available <= 0) return;

            // 首页宽度跟随窗口实时收缩，窗口被贴边、最大化或从最大化还原时都不会
            // 继续沿用上一次的固定宽度，避免右侧卡片被窗口边缘裁掉。
            double safeWidth = Math.Max(320, available - 84);
            HomeContent.Width = Math.Min(1500, safeWidth);
            HomeContent.UpdateLayout();
        }

        private void Home_Click(object sender, RoutedEventArgs e)
        {
            // 编辑器是独立窗口，点“首页”直接关掉编辑器，首页窗口会自己回来。
            if (_editorMode) { Close(); return; }
            ShowHome(true);
        }

        private async void HomeStart_Click(object sender, RoutedEventArgs e)
        {
            if (_homeShell) { OpenEditorWindow(); return; }
            await NewProjectAsync();
        }

        private async void HomeOpen_Click(object sender, RoutedEventArgs e)
        {
            if (_homeShell) { await OpenEditorFromPickerAsync(); return; }
            await OpenProjectAsync();
        }

        private async void HomeSample_Click(object sender, RoutedEventArgs e)
        {
            if (_homeShell) { OpenEditorWindow(null, true); return; }
            await LoadSampleProjectAsync();
        }

        private void HomeTutorial_Click(object sender, RoutedEventArgs e) => Tutorial_Click(sender, e);

        private async void HomeRecent_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string path) return;
            if (_homeShell) { OpenEditorWindow(path); return; }
            if (!await ConfirmLeaveProjectAsync("打开项目", "当前项目还没保存，要先保存再打开别的项目吗？")) return;
            await LoadProjectFromPathAsync(path);
        }

        private async Task OpenEditorFromPickerAsync()
        {
            try
            {
                var picker = new FileOpenPicker { ViewMode = PickerViewMode.List };
                picker.FileTypeFilter.Add(".doujian");
                picker.FileTypeFilter.Add(".json");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;
                OpenEditorWindow(file.Path);
            }
            catch (Exception ex)
            {
                await ShowMessage("打开失败", ex.Message);
            }
        }

        private void OpenEditorWindow(string path = null, bool sample = false)
        {
            if (_editorWindow != null)
            {
                try { _editorWindow.Activate(); } catch { }
                return;
            }

            var editor = new MainWindow(true, path, sample);
            _editorWindow = editor;
            editor.Activate();

            // 让编辑器成为首页的附属窗口：任务栏只保留首页图标，
            // 关闭编辑器后首页自动回到前台。
            try
            {
                var editorHwnd = WindowNative.GetWindowHandle(editor);
                var homeHwnd = WindowNative.GetWindowHandle(this);
                SetWindowLongPtr(editorHwnd, GWLP_HWNDPARENT, homeHwnd);
            }
            catch { }
        }

        private static void ActivateHomeShell()
        {
            if (_homeShellWindow == null) return;
            try
            {
                var hwnd = WindowNative.GetWindowHandle(_homeShellWindow);
                ShowWindow(hwnd, SW_RESTORE);
                SetForegroundWindow(hwnd);
            }
            catch { }
            try { _homeShellWindow.Activate(); } catch { }
        }

        private void RememberRecent(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var recent = AppSettings.Data.RecentProjects ??= new List<string>();
            recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            recent.Insert(0, path);
            if (recent.Count > 8)
                recent.RemoveRange(8, recent.Count - 8);
            AppSettings.Save();
        }

        private void RefreshHomeRecent()
        {
            if (HomeRecentPanel == null) return;
            HomeRecentPanel.Children.Clear();

            var recent = (AppSettings.Data.RecentProjects ?? new List<string>())
                .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList();

            if (recent.Count == 0)
            {
                HomeRecentPanel.Children.Add(new TextBlock
                {
                    Text = "还没有保存过的项目。新建项目并保存一次，就会出现在这里。",
                    FontSize = 12,
                    Foreground = (Brush)Application.Current.Resources["MutedBrush"]
                });
                return;
            }

            var style = Application.Current.Resources["HomeCardButtonStyle"] as Style;
            foreach (var path in recent)
            {
                var button = new Button
                {
                    Style = style,
                    Tag = path,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(14, 10, 14, 10)
                };
                button.Click += HomeRecent_Click;

                var grid = new Grid { ColumnSpacing = 12 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var iconBox = new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(10),
                    Background = (Brush)Application.Current.Resources["AccentSoftBrush"],
                    VerticalAlignment = VerticalAlignment.Center
                };
                iconBox.Child = new FontIcon
                {
                    Glyph = "\uE8B7",
                    FontSize = 17,
                    Foreground = (Brush)Application.Current.Resources["AccentBrush"],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                grid.Children.Add(iconBox);

                var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock
                {
                    Text = Path.GetFileNameWithoutExtension(path),
                    FontSize = 13,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = (Brush)Application.Current.Resources["TextBrush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                info.Children.Add(new TextBlock
                {
                    Text = path,
                    FontSize = 10,
                    Foreground = (Brush)Application.Current.Resources["Muted2Brush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(info, 1);
                grid.Children.Add(info);

                var modified = new TextBlock
                {
                    Text = File.GetLastWriteTime(path).ToString("yyyy/MM/dd HH:mm"),
                    FontSize = 10,
                    Foreground = (Brush)Application.Current.Resources["Muted2Brush"],
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(modified, 2);
                grid.Children.Add(modified);

                button.Content = grid;
                HomeRecentPanel.Children.Add(button);
            }
        }

        private AppWindow GetAppWindow()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var id = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
            return AppWindow.GetFromWindowId(id);
        }

        private void SetupWindowChrome()
        {
            try
            {
                if (_appWindow == null) return;
                _appWindow.Changed += OnAppWindowChanged;
                _appWindow.Closing += OnAppWindowClosing;
                if (_editorMode)
                {
                    // 编辑器窗口不在任务栏单独占一个图标，跟着首页窗口走。
                    try { _appWindow.IsShownInSwitchers = false; } catch { }
                }

                // 用稳定的 OverlappedPresenter 限制窗口最小逻辑尺寸（DIP），
                // 不再靠 SizeChanged 里反复 Resize 去“顶住”窗口。
                var presenter = _appWindow.Presenter as OverlappedPresenter;
                if (presenter != null)
                {
                    presenter.PreferredMinimumWidth = 960;
                    presenter.PreferredMinimumHeight = 600;
                    presenter.IsResizable = true;
                    presenter.IsMaximizable = true;
                }

                var titleBar = _appWindow.TitleBar;
                if (titleBar == null) return;
                titleBar.ButtonBackgroundColor = Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
                ApplyWindowChromeTheme();
            }
            catch { }
        }

        private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (!args.DidSizeChange) return;
            try
            {
                double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
                double widthDip = sender.Size.Width / scale;
                double heightDip = sender.Size.Height / scale;
                ApplyResponsiveLayout(widthDip, heightDip);
                if (HomePage != null && HomePage.Visibility == Visibility.Visible)
                    UpdateHomeContentWidth(widthDip);
            }
            catch { }
        }

        private void ApplyResponsiveLayout(double widthDip, double heightDip)
        {
            if (LibraryColumn == null || PropertiesColumn == null) return;

            _compactLibrary = widthDip < 1040;

            // 窄窗口先把左侧素材栏收窄，再把右侧属性栏整个收起，宁可少一栏也不把预览挤没。
            if (widthDip < 1020)
            {
                LibraryColumn.Width = new GridLength(220);
                PropertiesColumn.Width = new GridLength(0);
                if (PropertiesPanel != null) PropertiesPanel.Visibility = Visibility.Collapsed;
            }
            else if (widthDip < 1260)
            {
                LibraryColumn.Width = new GridLength(240);
                PropertiesColumn.Width = new GridLength(260);
                if (PropertiesPanel != null) PropertiesPanel.Visibility = Visibility.Visible;
            }
            else
            {
                LibraryColumn.Width = new GridLength(280);
                PropertiesColumn.Width = new GridLength(300);
                if (PropertiesPanel != null) PropertiesPanel.Visibility = Visibility.Visible;
            }

            if (ProjectTitlePanel != null)
            {
                ProjectTitlePanel.Visibility = widthDip < 920 ? Visibility.Collapsed : Visibility.Visible;
            }

            // 窗口又窄又矮时，欢迎页只保留标题和按钮，不再把图标、步骤和提示全挤进去。
            bool compactWelcome = widthDip < 980 || heightDip < 650;
            if (WelcomeIcon != null) WelcomeIcon.Visibility = compactWelcome ? Visibility.Collapsed : Visibility.Visible;
            if (WelcomeSubtitle != null) WelcomeSubtitle.Visibility = compactWelcome ? Visibility.Collapsed : Visibility.Visible;
            if (WelcomeSteps != null) WelcomeSteps.Visibility = compactWelcome ? Visibility.Collapsed : Visibility.Visible;
            if (WelcomeHint != null) WelcomeHint.Visibility = compactWelcome ? Visibility.Collapsed : Visibility.Visible;
            if (WelcomeActions != null) WelcomeActions.Visibility = compactWelcome ? Visibility.Collapsed : Visibility.Visible;
            if (WelcomeTitle != null) WelcomeTitle.FontSize = compactWelcome ? 21 : 27;
            if (WelcomeActions != null && (WelcomePanel != null)) WelcomePanel.Spacing = compactWelcome ? 14 : 10;

            // 空素材提示在窄栏里会被挤扁，干脆只保留标题和导入按钮。
            if (LibraryEmpty != null && !_builtinAudioMode && _project.Media.All(m => m.BuiltIn))
            {
                LibraryEmpty.Visibility = _compactLibrary ? Visibility.Collapsed : Visibility.Visible;
            }

            ArrangeImportActions();

            if (TimelineRow != null)
            {
                TimelineRow.Height = new GridLength(heightDip < 620 ? 200 : heightDip < 720 ? 250 : 292);
            }
        }

        private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (_closeConfirmed || !_dirty) return;

            // 先拦下关闭，问清楚要不要保存；用户确认后再真正关。
            args.Cancel = true;
            if (_closePrompting) return;
            _closePrompting = true;
            try
            {
                var result = await new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.RequestedTheme,
                    Title = "退出聚合剪辑",
                    Content = "当前项目还有没保存的修改，要先保存再退出吗？",
                    PrimaryButtonText = "保存并退出",
                    SecondaryButtonText = "不保存",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Primary
                }.ShowAsync();

                if (result == ContentDialogResult.Primary)
                {
                    if (!await SaveProjectAsync()) return;
                    _closeConfirmed = true;
                    Close();
                }
                else if (result == ContentDialogResult.Secondary)
                {
                    _closeConfirmed = true;
                    Close();
                }
            }
            catch { }
            finally
            {
                _closePrompting = false;
            }
        }

        private void ApplyWindowChromeTheme()
        {
            try
            {
                var titleBar = _appWindow?.TitleBar;
                if (titleBar == null) return;
                bool light = _lightMode;
                titleBar.ButtonForegroundColor = light
                    ? Color.FromArgb(255, 27, 34, 48)
                    : Colors.White;
                titleBar.ButtonInactiveForegroundColor = light
                    ? Color.FromArgb(150, 60, 70, 90)
                    : Color.FromArgb(160, 255, 255, 255);
                titleBar.ButtonHoverBackgroundColor = light
                    ? Color.FromArgb(20, 0, 0, 0)
                    : Color.FromArgb(32, 255, 255, 255);
                titleBar.ButtonPressedBackgroundColor = light
                    ? Color.FromArgb(36, 0, 0, 0)
                    : Color.FromArgb(48, 255, 255, 255);
            }
            catch { }
        }

        private void RootGrid_Loaded(object sender, RoutedEventArgs e)
        {
            ResizeWindow();
            double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            if (_appWindow != null) ApplyResponsiveLayout(_appWindow.Size.Width / scale, _appWindow.Size.Height / scale);
            UpdateHomeContentWidth();
            InitializeState();
            if (_editorMode)
            {
                // 编辑器单独开窗时直接进入工作区，不再显示首页。
                if (!string.IsNullOrWhiteSpace(_startupPath))
                    _ = LoadProjectFromPathAsync(_startupPath);
                else if (_startupSample)
                    _ = LoadSampleProjectAsync();
                else
                    _ = NewProjectAsync();
            }
            // 从启动器/桌面拉起时，确保窗口一出现就是前台激活状态。
            // 否则第一次点首页卡片或关闭按钮只会先激活窗口，看起来像“要点两次”。
            DispatcherQueue.TryEnqueue(() =>
            {
                try { SetForegroundWindow(WindowNative.GetWindowHandle(this)); } catch { }
            });
        }

        private void ResizeWindow()
        {
            try
            {
                double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
                int w = (int)(1460 * scale);
                int h = (int)(920 * scale);
                var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
                w = Math.Min(w, area.WorkArea.Width - 40);
                h = Math.Min(h, area.WorkArea.Height - 40);
                _appWindow.Resize(new SizeInt32(w, h));
                _appWindow.Move(new PointInt32(
                    area.WorkArea.X + (area.WorkArea.Width - w) / 2,
                    area.WorkArea.Y + (area.WorkArea.Height - h) / 2));
            }
            catch { }
        }

        private void InitializeState()
        {
            RefreshLibrary();
            RefreshTimeline();
            RefreshProperties();
            ShowWelcome(!HasTimelineContent());
            UpdateStats();
            SetStatus("正在检查剪辑引擎…", false);
            _ = CheckEngineAsync();
            AddKeyboardAccelerators();

            if (AppSettings.Data.SeenTutorial == false)
            {
                // 第一次打开仍然保留欢迎页，不弹窗打断。
                AppSettings.Data.SeenTutorial = true;
                AppSettings.Save();
            }
        }

        private async Task CheckEngineAsync()
        {
            if (!Ffmpeg.Available)
            {
                SetStatus("● 找不到 ffmpeg.exe，剪辑功能暂时不可用", true);
                return;
            }
            try
            {
                var v = await Ffmpeg.VersionAsync();
                string shortV = "ffmpeg";
                var m = System.Text.RegularExpressions.Regex.Match(v ?? "", @"ffmpeg version\s+([^\s]+)");
                if (m.Success) shortV = "ffmpeg " + m.Groups[1].Value;
                SetStatus("● 剪辑引擎就绪 · " + shortV, false);
            }
            catch
            {
                SetStatus("● 剪辑引擎已找到，检查版本失败", false);
            }
        }

        private void SetStatus(string text, bool error)
        {
            StatusText.Text = text;
            StatusText.Foreground = error
                ? GetBrush("DangerBrush")
                : GetBrush("MutedBrush");
        }

        private static bool IsSystemLightTheme()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is int value)
                    return value != 0;
            }
            catch { }
            try
            {
                return Application.Current.RequestedTheme != ApplicationTheme.Dark;
            }
            catch
            {
                return true;
            }
        }

        private void ApplyTheme(bool light, bool save)
        {
            _lightMode = light;
            ThemePalette.Apply(light);
            RootGrid.RequestedTheme = light ? ElementTheme.Light : ElementTheme.Dark;
            if (ThemeMenuItem != null)
                ThemeMenuItem.Text = light ? "主题：跟随系统（浅色）" : "主题：跟随系统（深色）";
            ApplyWindowChromeTheme();
            ApplyBackdrop(_micaEnabled);
            Timeline.Refresh();
            if (RootGrid.IsLoaded) RefreshProperties();
            if (save)
            {
                AppSettings.Data.LightMode = light;
                AppSettings.Save();
            }
        }

        private void UpdateResponsiveLayout(double width)
        {
            // 窄窗口时隐藏时间线中间的长提示，避免和右侧缩放按钮挤在一起。
            if (TimelineHint != null)
                TimelineHint.Visibility = width < 1180 ? Visibility.Collapsed : Visibility.Visible;

            // 预览栏变窄时先收起次要按钮，保证播放、时间、进度条还有位置。
            bool tightPreview = width < 980;
            if (RefreshPreviewButton != null)
                RefreshPreviewButton.Visibility = tightPreview ? Visibility.Collapsed : Visibility.Visible;
            if (AutoPreviewToggle != null)
                AutoPreviewToggle.Visibility = tightPreview ? Visibility.Collapsed : Visibility.Visible;

            if (VolumePanel != null)
                VolumePanel.Visibility = width < 940 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ApplyBackdrop(bool on)
        {
            _micaEnabled = on;
            var fallback = _lightMode
                ? Color.FromArgb(255, 242, 244, 247)
                : Color.FromArgb(255, 11, 14, 20);
            try
            {
                if (on)
                {
                    if (MicaController.IsSupported())
                        SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
                    else
                        SystemBackdrop = new DesktopAcrylicBackdrop();
                    RootGrid.Background = new SolidColorBrush(Colors.Transparent);
                }
                else
                {
                    SystemBackdrop = null;
                    RootGrid.Background = new SolidColorBrush(fallback);
                }
            }
            catch
            {
                SystemBackdrop = null;
                RootGrid.Background = new SolidColorBrush(fallback);
            }
        }

        private static Brush GetBrush(string key)
        {
            return (Brush)Application.Current.Resources[key];
        }

        private void AddKeyboardAccelerators()
        {
            AddAccelerator(Windows.System.VirtualKey.N, Windows.System.VirtualKeyModifiers.Control, () => _ = NewProjectAsync());
            AddAccelerator(Windows.System.VirtualKey.O, Windows.System.VirtualKeyModifiers.Control, () => _ = OpenProjectAsync());
            AddAccelerator(Windows.System.VirtualKey.S, Windows.System.VirtualKeyModifiers.Control, () => _ = SaveProjectAsync());
            AddAccelerator(Windows.System.VirtualKey.E, Windows.System.VirtualKeyModifiers.Control, () => _ = ExportAsync());
            AddAccelerator(Windows.System.VirtualKey.Z, Windows.System.VirtualKeyModifiers.Control, Undo);
            AddAccelerator(Windows.System.VirtualKey.Y, Windows.System.VirtualKeyModifiers.Control, Redo);
            AddAccelerator(Windows.System.VirtualKey.K, Windows.System.VirtualKeyModifiers.Control, SplitAtPlayhead);
            AddAccelerator(Windows.System.VirtualKey.Delete, Windows.System.VirtualKeyModifiers.None, DeleteSelected);
            AddAccelerator(Windows.System.VirtualKey.Space, Windows.System.VirtualKeyModifiers.None, TogglePlay);
        }

        private void AddAccelerator(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers modifiers, Action action)
        {
            var acc = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            acc.Invoked += (_, e) =>
            {
                action();
                e.Handled = true;
            };
            RootGrid.KeyboardAccelerators.Add(acc);
        }

        // ---------- 素材库 ----------

        private void RefreshLibrary()
        {
            EnsureBuiltinAudio();
            MediaList.Items.Clear();

            if (_builtinAudioMode)
            {
                var builtins = _project.Media.Where(m => m.BuiltIn && m.Kind == MediaKind.Audio).ToList();
                if (builtins.Count > 0)
                {
                    AddLibrarySection("应用自带音频", builtins.Count);
                    foreach (var media in builtins) AddMediaCard(media);
                }

                MediaCountText.Text = $"{builtins.Count} 段自带音频";
                MediaCountText.Visibility = Visibility.Visible;
                LibraryEmpty.Visibility = builtins.Count == 0 && !_compactLibrary ? Visibility.Visible : Visibility.Collapsed;
                return;
            }

            var locals = _project.Media.Where(m => !m.BuiltIn).ToList();

            // 素材库不再按音频 / 图片分区，本地素材直接混在一起排列。
            foreach (var media in locals) AddMediaCard(media);

            MediaCountText.Text = $"{locals.Count} 个本地素材";
            MediaCountText.Visibility = Visibility.Visible;
            LibraryEmpty.Visibility = locals.Count == 0 && !_compactLibrary ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddLibrarySection(string title, int count)
        {
            MediaList.Items.Add(new TextBlock
            {
                Text = $"{title} · {count}",
                FontSize = 10,
                Margin = new Thickness(2, 4, 2, 0),
                Foreground = GetBrush("MutedBrush")
            });
        }

        private void AddMediaCard(MediaItem media)
        {
            var card = new MediaCardView();
            card.SetMedia(media);
            card.AddRequested += (_, m) => AddMediaToTimeline(m);
            MediaList.Items.Add(card);
        }

        private void EnsureBuiltinAudio()
        {
            var sounds = new (string Id, string Name, double Duration)[]
            {
                ("builtin-qingkuai", "轻快节拍.m4a", 8),
                ("builtin-shuhuan", "舒缓氛围.m4a", 10),
                ("builtin-dianzi", "电子脉冲.m4a", 8)
            };

            var dir = Path.Combine(AppContext.BaseDirectory, "sounds");
            foreach (var sound in sounds)
            {
                var path = Path.Combine(dir, sound.Name);
                if (!File.Exists(path)) continue;

                var existing = _project.Media.FirstOrDefault(m => m.Id == sound.Id || (m.BuiltIn && m.Name == sound.Name));
                if (existing != null)
                {
                    existing.Path = path;
                    existing.BuiltIn = true;
                    existing.Kind = MediaKind.Audio;
                    existing.Duration = sound.Duration;
                    existing.HasAudio = true;
                    continue;
                }

                _project.Media.Add(new MediaItem
                {
                    Id = sound.Id,
                    Name = sound.Name,
                    Path = path,
                    Kind = MediaKind.Audio,
                    Duration = sound.Duration,
                    HasAudio = true,
                    BuiltIn = true
                });
            }
        }

        private async void ImportVisual_Click(object sender, RoutedEventArgs e) => await ImportAsync(false);
        private async void ImportAudio_Click(object sender, RoutedEventArgs e) => await ImportAsync(true);

        private async Task ImportAsync(bool audioOnly)
        {
            try
            {
                var picker = new FileOpenPicker
                {
                    SuggestedStartLocation = audioOnly ? PickerLocationId.MusicLibrary : PickerLocationId.VideosLibrary,
                    ViewMode = PickerViewMode.List
                };
                if (audioOnly)
                {
                    picker.FileTypeFilter.Add(".mp3");
                    picker.FileTypeFilter.Add(".wav");
                    picker.FileTypeFilter.Add(".m4a");
                    picker.FileTypeFilter.Add(".aac");
                    picker.FileTypeFilter.Add(".flac");
                    picker.FileTypeFilter.Add(".ogg");
                }
                else
                {
                    picker.FileTypeFilter.Add(".mp4");
                    picker.FileTypeFilter.Add(".mov");
                    picker.FileTypeFilter.Add(".mkv");
                    picker.FileTypeFilter.Add(".avi");
                    picker.FileTypeFilter.Add(".webm");
                    picker.FileTypeFilter.Add(".png");
                    picker.FileTypeFilter.Add(".jpg");
                    picker.FileTypeFilter.Add(".jpeg");
                    picker.FileTypeFilter.Add(".bmp");
                    picker.FileTypeFilter.Add(".gif");
                }

                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                var files = await picker.PickMultipleFilesAsync();
                if (files == null || files.Count == 0) return;
                await AddMediaPathsAsync(files.Select(f => f.Path));
            }
            catch (Exception ex)
            {
                await ShowMessage("导入失败", ex.Message);
            }
        }

        private async void RootGrid_Drop(object sender, DragEventArgs e)
        {
            try
            {
                if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                var items = await e.DataView.GetStorageItemsAsync();
                var paths = items.OfType<StorageFile>().Select(f => f.Path).Where(File.Exists);
                await AddMediaPathsAsync(paths);
            }
            catch (Exception ex)
            {
                await ShowMessage("拖入失败", ex.Message);
            }
        }

        private void RootGrid_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "松手导入到聚合剪辑";
                e.DragUIOverride.IsCaptionVisible = true;
            }
        }

        private async Task AddMediaPathsAsync(IEnumerable<string> paths)
        {
            var list = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) return;

            PushUndo();
            var pending = new List<MediaItem>();
            foreach (var path in list)
            {
                if (_project.Media.Any(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var media = CreatePlaceholderMedia(path);
                _project.Media.Add(media);
                pending.Add(media);
            }

            if (pending.Count == 0)
            {
                SetStatus("没有找到可导入的新素材", false);
                return;
            }

            // 先把卡片和转圈放出来，素材可以立刻拖到时间线；
            // 时长、缩略图和音频波形在后台继续补齐。
            RefreshLibrary();
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
            SetStatus($"正在载入 {pending.Count} 个素材…", true);

            foreach (var media in pending)
            {
                await HydrateMediaAsync(media);
                RefreshLibrary();
                RefreshTimeline();
                RefreshProperties();
            }

            SetStatus($"已导入 {pending.Count} 个素材", false);
        }

        private static MediaItem CreatePlaceholderMedia(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            MediaKind kind = ext switch
            {
                ".mp3" or ".wav" or ".m4a" or ".aac" or ".flac" or ".ogg" => MediaKind.Audio,
                ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" => MediaKind.Image,
                _ => MediaKind.Video
            };

            return new MediaItem
            {
                Path = path,
                Kind = kind,
                Name = Path.GetFileName(path),
                Duration = kind == MediaKind.Image ? 5 : 0.5,
                IsLoading = true
            };
        }

        private async Task HydrateMediaAsync(MediaItem media)
        {
            try
            {
                var info = await Ffmpeg.ProbeAsync(media.Path);
                media.Duration = media.Kind == MediaKind.Image ? 5 : Math.Max(0.1, info.Duration);
                media.Width = info.Width;
                media.Height = info.Height;
                media.HasAudio = info.HasAudio;

                if (media.Kind == MediaKind.Audio)
                {
                    string wave = Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(media.Path, ".wave2.png"));
                    if (await Ffmpeg.MakeWaveAsync(media.Path, wave)) media.WavePath = wave;
                    media.ThumbPath = media.WavePath;
                }
                else
                {
                    string thumb = Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(media.Path, ".jpg"));
                    if (await Ffmpeg.MakeThumbAsync(media.Path, media.Kind, media.Duration, thumb)) media.ThumbPath = thumb;
                    if (media.Kind == MediaKind.Video && info.HasAudio)
                    {
                        string wave = Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(media.Path, ".wave2.png"));
                        if (await Ffmpeg.MakeWaveAsync(media.Path, wave)) media.WavePath = wave;
                    }
                }

                // 拖得太快时，时间线里可能还是 0.5 秒的占位片段；
                // 探测完成后把它补成素材的真实长度。
                foreach (var clip in _project.Clips.Where(c => c.MediaId == media.Id && c.Duration <= 0.6))
                    clip.Duration = Math.Max(0.5, media.Duration);
                foreach (var music in _project.Musics.Where(m => m.MediaId == media.Id && m.Duration <= 0.6))
                    music.Duration = Math.Max(0.5, media.Duration);
            }
            catch { }
            finally
            {
                media.IsLoading = false;
            }
        }

        private async Task<MediaItem> ImportPathAsync(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var existing = _project.Media.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            var media = CreatePlaceholderMedia(path);
            _project.Media.Add(media);
            await HydrateMediaAsync(media);
            return media;
        }

        private void Timeline_MediaDropped(object sender, TimelineMediaDropEventArgs e)
        {
            if (e.Media == null) return;
            AddMediaToTimeline(e.Media);
            SetStatus($"“{e.Media.Name}”已加到时间线末尾", false);
        }

        private void AddMediaToTimeline(MediaItem media)
        {
            if (media == null) return;
            if (media.Kind == MediaKind.Audio)
                AddMusicItem(media);
            else
                AddClip(media);
        }

        private void AddClip(MediaItem media)
        {
            if (media == null || media.Kind == MediaKind.Audio) return;
            PushUndo();
            AddClipCore(media, true);
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
        }

        private void AddClipCore(MediaItem media, bool select)
        {
            double duration = media.Kind == MediaKind.Image
                ? 5
                : Math.Max(0.5, media.Duration);
            var clip = new Clip
            {
                MediaId = media.Id,
                Duration = duration,
                TrimStart = 0,
                Filter = "原图"
            };
            if (_project.Clips.Count == 0 && media.Width > 0 && media.Height > media.Width)
                _project.Aspect = "9:16";
            _project.Clips.Add(clip);
            _project.Layout();

            if (select)
                SelectItem(TimelineItemKind.Video, clip.Id, false);
        }

        private void AddMusicItem(MediaItem media)
        {
            if (media == null || media.Kind != MediaKind.Audio) return;
            PushUndo();
            var music = new MusicItem
            {
                MediaId = media.Id,
                Start = Timeline.Playhead,
                Duration = Math.Max(0.5, media.Duration),
                Volume = 0.35,
                Track = 2
            };
            _project.Musics.Add(music);
            SelectItem(TimelineItemKind.Music, music.Id, false);
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
        }

        // ---------- 时间线 ----------

        private void RefreshTimeline()
        {
            _project.Layout();
            Timeline.SetProject(_project);
            Timeline.SetSelection(_selKind, _selId);
            Timeline.SetPlayhead(Timeline.Playhead, false);
            UpdateStats();
        }

        private void UpdateStats()
        {
            StatsText.Text = $"{_project.AspectLabel} · {_project.Clips.Count} 个片段 · {TimeText.Short(_project.Duration)}";
            ProjectNameText.Text = HomePage != null && HomePage.Visibility == Visibility.Visible ? "首页" : _project.Name;
            SaveStateText.Text = _dirty ? "未保存" : "已保存";
            UpdateWindowTitle();
        }

        private void UpdateWindowTitle()
        {
            try
            {
                _appWindow.Title = HomePage != null && HomePage.Visibility == Visibility.Visible
                    ? "聚合剪辑 · 首页"
                    : $"{_project.Name} · 聚合剪辑";
            }
            catch { }
        }

        private void Timeline_SelectionChanged(object sender, TimelineSelectionEventArgs e)
        {
            _selKind = e.Kind;
            _selId = e.Id;
            _propUndoPushed = false;
            RefreshProperties();
            RefreshEffectLibrary();
        }

        private void BuildLeftNav()
        {
            if (LeftNav == null) return;
            LeftNav.Children.Clear();

            var items = new (string Key, string Icon, string Label)[]
            {
                ("本地素材", "\uE8B9", "素材"),
                ("音频", "\uE8D6", "音频"),
                ("文本", "\uE8D2", "文本"),
                ("动画", "\uE945", "动画"),
                ("转场", "\uE8AB", "转场"),
                ("滤镜", "\uE71C", "滤镜"),
                ("调色", "\uE790", "调色")
            };

            foreach (var item in items)
            {
                bool active = _leftNav == item.Key;
                var icon = new FontIcon
                {
                    Glyph = item.Icon,
                    FontSize = 18,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = active ? GetBrush("AccentBrush") : GetBrush("MutedBrush")
                };
                var label = new TextBlock
                {
                    Text = item.Label,
                    FontSize = 9,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = active ? GetBrush("TextBrush") : GetBrush("Muted2Brush")
                };
                var content = new StackPanel { Spacing = 2 };
                content.Children.Add(icon);
                content.Children.Add(label);

                var button = new Button
                {
                    Content = content,
                    Width = 50,
                    MinHeight = 52,
                    Padding = new Thickness(2, 5, 2, 5),
                    CornerRadius = new CornerRadius(9),
                    Background = active ? GetBrush("AccentSoftBrush") : new SolidColorBrush(Colors.Transparent),
                    BorderBrush = active ? GetBrush("AccentBrush") : new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(1),
                    HorizontalContentAlignment = HorizontalAlignment.Center
                };
                ToolTipService.SetToolTip(button, item.Key);
                button.Click += (_, __) => OnLeftNavClick(item.Key);
                LeftNav.Children.Add(button);
            }
        }

        private void OnLeftNavClick(string key)
        {
            _leftNav = key;
            switch (key)
            {
                case "本地素材":
                    _builtinAudioMode = false;
                    SetLibraryMode(false);
                    break;
                case "音频":
                    ShowBuiltinAudioLibrary();
                    break;
                case "文本":
                    ShowTextLibrary();
                    BuildLeftNav();
                    break;
                case "动画":
                    SetLibraryMode(true, "入场动画");
                    break;
                case "转场":
                    SetLibraryMode(true, "转场");
                    break;
                case "滤镜":
                    SetLibraryMode(true, "滤镜");
                    break;
                case "调色":
                    SetLibraryMode(true, "调色");
                    break;
            }
        }

        private void SetLibraryMode(bool effects, string category = null)
        {
            _libraryEffectsMode = effects;
            _textLibraryMode = false;
            _builtinAudioMode = false;
            if (!string.IsNullOrEmpty(category)) _effectCategory = category;
            EffectsPanel.Visibility = effects ? Visibility.Visible : Visibility.Collapsed;
            if (TextLibraryPanel != null) TextLibraryPanel.Visibility = Visibility.Collapsed;
            if (LibraryTitle != null) LibraryTitle.Visibility = Visibility.Visible;
            if (LibraryActions != null) LibraryActions.Visibility = effects ? Visibility.Collapsed : Visibility.Visible;
            if (LibraryList != null) LibraryList.Visibility = effects ? Visibility.Collapsed : Visibility.Visible;
            LibraryModeButton.Content = effects ? "素材库" : "动画库";
            LibraryTitle.Text = effects ? "动画与效果" : "素材库";
            MediaCountText.Visibility = Visibility.Collapsed;
            if (!effects)
            {
                SetImportActions(false);
                RefreshLibrary();
            }
            BuildLeftNav();
            if (effects)
            {
                BuildEffectCategories();
                RefreshEffectLibrary();
            }
        }

        private void ShowBuiltinAudioLibrary()
        {
            _builtinAudioMode = true;
            _libraryEffectsMode = false;
            _textLibraryMode = false;
            _leftNav = "音频";
            if (EffectsPanel != null) EffectsPanel.Visibility = Visibility.Collapsed;
            if (TextLibraryPanel != null) TextLibraryPanel.Visibility = Visibility.Collapsed;
            if (LibraryTitle != null)
            {
                LibraryTitle.Visibility = Visibility.Visible;
                LibraryTitle.Text = "音频";
            }
            if (LibraryActions != null) LibraryActions.Visibility = Visibility.Visible;
            if (LibraryList != null) LibraryList.Visibility = Visibility.Visible;
            SetImportActions(true);
            RefreshLibrary();
            BuildLeftNav();
        }

        private void SetImportActions(bool audioOnly)
        {
            if (ImportVisualAction == null || ImportAudioAction == null) return;
            _importAudioOnly = audioOnly;
            ImportVisualAction.Visibility = audioOnly ? Visibility.Collapsed : Visibility.Visible;
            if (ImportAudioLabel != null) ImportAudioLabel.Text = audioOnly ? "导入本地音频" : "导入音乐";
            ArrangeImportActions();
        }

        private void ArrangeImportActions()
        {
            if (ImportVisualAction == null || ImportAudioAction == null) return;

            if (_compactLibrary)
            {
                // 窄窗口下两个导入按钮竖着排，避免“视频 / 图片”被截成“视频”。
                Grid.SetRow(ImportVisualAction, 0);
                Grid.SetColumn(ImportVisualAction, 0);
                Grid.SetColumnSpan(ImportVisualAction, 2);
                Grid.SetRow(ImportAudioAction, _importAudioOnly ? 0 : 1);
                Grid.SetColumn(ImportAudioAction, 0);
                Grid.SetColumnSpan(ImportAudioAction, 2);
            }
            else
            {
                Grid.SetRow(ImportVisualAction, 0);
                Grid.SetRow(ImportAudioAction, 0);
                if (_importAudioOnly)
                {
                    Grid.SetColumn(ImportAudioAction, 0);
                    Grid.SetColumnSpan(ImportAudioAction, 2);
                }
                else
                {
                    Grid.SetColumn(ImportVisualAction, 0);
                    Grid.SetColumnSpan(ImportVisualAction, 1);
                    Grid.SetColumn(ImportAudioAction, 1);
                    Grid.SetColumnSpan(ImportAudioAction, 1);
                }
            }
        }

        private void ShowTextLibrary()
        {
            _textLibraryMode = true;
            _libraryEffectsMode = false;
            _builtinAudioMode = false;
            _leftNav = "文本";
            if (EffectsPanel != null) EffectsPanel.Visibility = Visibility.Collapsed;
            if (TextLibraryPanel != null) TextLibraryPanel.Visibility = Visibility.Visible;
            if (LibraryTitle != null) LibraryTitle.Visibility = Visibility.Collapsed;
            if (LibraryActions != null) LibraryActions.Visibility = Visibility.Collapsed;
            if (LibraryList != null) LibraryList.Visibility = Visibility.Collapsed;
            if (MediaCountText != null) MediaCountText.Visibility = Visibility.Collapsed;
            BuildTextPresets();
        }

        private void AddDefaultTextPreset_Click(object sender, RoutedEventArgs e)
        {
            AddTextPreset("双击右侧改文字", "#FFFFFF", "#101010", 64, true, TextAnim.SlideUp);
        }

        private void BuildTextPresets()
        {
            if (TextPresetGrid == null) return;
            TextPresetGrid.Children.Clear();
            TextPresetGrid.RowDefinitions.Clear();

            var presets = new (string Color, string Outline, bool Shadow, TextAnim Anim)[]
            {
                ("#FFFFFF", "#111111", true, TextAnim.Fade),
                ("#FFD84D", "#111111", true, TextAnim.Fade),
                ("#FF7AC8", "#FFFFFF", true, TextAnim.Fade),
                ("#7EF0C8", "#111111", true, TextAnim.Fade),
                ("#7CC7FF", "#FFFFFF", true, TextAnim.Fade),
                ("#FF8A65", "#111111", true, TextAnim.Fade),
                ("#C7A4FF", "#FFFFFF", true, TextAnim.Fade),
                ("#B6FF6B", "#111111", true, TextAnim.Fade)
            };

            for (int i = 0; i < presets.Length; i++)
            {
                int row = i / 2;
                while (TextPresetGrid.RowDefinitions.Count <= row)
                {
                    TextPresetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }

                var preset = presets[i];
                var preview = new TextBlock
                {
                    Text = "花字",
                    FontSize = 19,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = new SolidColorBrush(ParseHexColor(preset.Color)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var border = new Border
                {
                    Height = 62,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromArgb(255, 30, 35, 46)),
                    BorderBrush = GetBrush("StrokeBrush"),
                    BorderThickness = new Thickness(1),
                    Child = preview
                };
                var button = new Button
                {
                    Content = border,
                    Padding = new Thickness(0),
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch
                };
                int col = i % 2;
                Grid.SetRow(button, row);
                Grid.SetColumn(button, col);
                button.Click += (_, __) => AddTextPreset("花字", preset.Color, preset.Outline, 74, preset.Shadow, preset.Anim);
                TextPresetGrid.Children.Add(button);
            }
        }

        private static Color ParseHexColor(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex) || hex.Length < 7) return Colors.White;
            try
            {
                return Color.FromArgb(
                    255,
                    Convert.ToByte(hex.Substring(1, 2), 16),
                    Convert.ToByte(hex.Substring(3, 2), 16),
                    Convert.ToByte(hex.Substring(5, 2), 16));
            }
            catch
            {
                return Colors.White;
            }
        }

        private void AddTextPreset(string value, string color, string outline, double size, bool shadow, TextAnim anim)
        {
            PushUndo();
            var text = new TextItem
            {
                Text = value,
                Start = Timeline.Playhead,
                Duration = 3,
                FontSize = size,
                Color = color,
                OutlineColor = outline,
                Shadow = shadow,
                VAlign = TextVAlign.Middle,
                Anim = anim,
                Track = 1
            };
            _project.Texts.Add(text);
            SelectItem(TimelineItemKind.Text, text.Id, false);
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
            SetStatus("已添加文本，到右侧改内容", false);
        }

        private void ToggleLibraryMode_Click(object sender, RoutedEventArgs e)
        {
            if (!_libraryEffectsMode)
            {
                _leftNav = "动画";
                SetLibraryMode(true, "入场动画");
            }
            else
            {
                _leftNav = "本地素材";
                SetLibraryMode(false);
            }
        }

        private void BuildEffectCategories()
        {
            if (EffectCategoryBar == null) return;
            EffectCategoryBar.Children.Clear();
            foreach (var (category, label) in new[]
            {
                ("入场动画", "入场"),
                ("出场动画", "出场"),
                ("转场", "转场"),
                ("滤镜", "滤镜"),
                ("调色", "调色")
            })
            {
                var button = new Button
                {
                    Content = label,
                    Tag = category,
                    Padding = new Thickness(7, 5, 7, 5),
                    FontSize = 10,
                    CornerRadius = new CornerRadius(9)
                };
                bool active = category == _effectCategory;
                button.Background = active ? GetBrush("AccentBrush") : GetBrush("GhostBrush");
                button.Foreground = active ? new SolidColorBrush(Colors.White) : GetBrush("MutedBrush");
                button.BorderBrush = GetBrush("StrokeBrush");
                button.BorderThickness = new Thickness(1);
                button.Click += (_, __) =>
                {
                    _effectCategory = (string)button.Tag;
                    BuildEffectCategories();
                    RefreshEffectLibrary();
                };
                EffectCategoryBar.Children.Add(button);
            }
        }

        private Clip SelectedClipForEffect()
        {
            if (_selKind == TimelineItemKind.Video && SelectedClip != null) return SelectedClip;
            double t = Timeline.Playhead;
            return _project.Clips.FirstOrDefault(c => t >= c.TimelineStart && t < c.TimelineEnd)
                   ?? _project.Clips.FirstOrDefault();
        }

        private void RefreshEffectLibrary()
        {
            if (EffectsList == null) return;
            EffectsList.Children.Clear();

            var clip = SelectedClipForEffect();
            if (clip == null)
            {
                EffectsTargetText.Text = "先在时间线选中一个视频 / 图片片段，再点效果";
            }
            else
            {
                var media = _project.MediaOf(clip);
                string name = media?.Name ?? "当前片段";
                if (name.Length > 14) name = name.Substring(0, 14) + "…";
                EffectsTargetText.Text = $"{name} · 入场：{clip.InAnimation} / 出场：{clip.OutAnimation}";
            }

            string[] names = _effectCategory switch
            {
                "出场动画" => ClipAnimationPresets.OutNames,
                "转场" => TransitionPresets.Names,
                "滤镜" => FilterPresets.Names,
                _ => ClipAnimationPresets.InNames
            };

            if (_effectCategory == "调色")
            {
                BuildColorControls(clip);
                return;
            }

            foreach (string item in names)
            {
                string title = item;
                string desc = _effectCategory switch
                {
                    "入场动画" => item == "无" ? "不加动画" : "片段开头播放",
                    "出场动画" => item == "无" ? "不加动画" : "片段结尾播放",
                    "转场" => item == "无" ? "直接硬切" : "接在当前片段后面",
                    _ => item == "原图" ? "不调色" : "整段画面调色"
                };
                EffectsList.Children.Add(MakeEffectButton(title, desc, () => ApplyEffectToClip(_effectCategory, item)));
            }

            EffectsList.Children.Add(new TextBlock
            {
                Text = "提示：效果加到当前选中的片段；入场 / 出场可以同时加。右键时间线片段可以直接删除。",
                FontSize = 10,
                Foreground = GetBrush("Muted2Brush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 6, 2, 0)
            });
        }

        private void BuildColorControls(Clip clip)
        {
            if (clip == null)
            {
                EffectsList.Children.Add(new TextBlock
                {
                    Text = "先在时间线选中一个视频 / 图片片段，再来调色。",
                    FontSize = 11,
                    Foreground = GetBrush("Muted2Brush"),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            var media = _project.MediaOf(clip);
            EffectsList.Children.Add(new TextBlock
            {
                Text = "调色 · " + (media?.Name ?? "当前片段"),
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = GetBrush("TextBrush")
            });
            AddSlider(EffectsList, "亮度", -0.5, 0.5, clip.Brightness, v =>
            {
                EnsurePropertyUndo();
                clip.Brightness = v;
                OnEdited();
            });
            AddSlider(EffectsList, "对比度", 0.5, 2, clip.Contrast, v =>
            {
                EnsurePropertyUndo();
                clip.Contrast = v;
                OnEdited();
            });
            AddSlider(EffectsList, "饱和度", 0, 2, clip.Saturation, v =>
            {
                EnsurePropertyUndo();
                clip.Saturation = v;
                OnEdited();
            });
            EffectsList.Children.Add(new TextBlock
            {
                Text = "调色会作用在整个片段上，导出和预览都会带上。",
                FontSize = 10,
                Foreground = GetBrush("Muted2Brush"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        private Button MakeEffectButton(string title, string desc, Action apply)
        {
            var text = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = GetBrush("TextBrush")
            };
            var sub = new TextBlock
            {
                Text = desc,
                FontSize = 9,
                Foreground = GetBrush("Muted2Brush")
            };
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(text);
            stack.Children.Add(sub);

            var button = new Button
            {
                Content = stack,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 7, 10, 7),
                Background = GetBrush("CardBrush"),
                BorderBrush = GetBrush("StrokeBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9)
            };
            button.Click += (_, __) => apply();
            return button;
        }

        private void ApplyEffectToClip(string category, string name)
        {
            var clip = SelectedClipForEffect();
            if (clip == null)
            {
                SetStatus("先在时间线选中一个视频 / 图片片段", true);
                return;
            }

            if (category == "转场" && name != "无")
            {
                int index = _project.Clips.IndexOf(clip);
                if (index < 0 || index >= _project.Clips.Count - 1)
                {
                    SetStatus("最后一段没有下一段，转场不生效；请先选中前一段", true);
                    return;
                }
            }

            PushUndo();
            switch (category)
            {
                case "入场动画":
                    clip.InAnimation = name;
                    break;
                case "出场动画":
                    clip.OutAnimation = name;
                    break;
                case "转场":
                    clip.Transition = name;
                    if (name != "无" && clip.TransitionDuration < 0.2) clip.TransitionDuration = 0.5;
                    break;
                case "滤镜":
                    clip.Filter = name;
                    break;
            }
            OnEdited();
            RefreshProperties();
            RefreshTimeline();
            RefreshEffectLibrary();
            SetStatus($"已添加：{ClipAnimationPresets.Describe(name)} · {category}", false);
        }

        private void Timeline_DeleteRequested(object sender, TimelineSelectionEventArgs e)
        {
            SelectItem(e.Kind, e.Id, false);
            DeleteSelected();
        }

        private void Timeline_PlayheadChanged(object sender, TimelinePlayheadEventArgs e)
        {
            if (_player.Source != null)
            {
                if (_directPreview)
                    SeekProject(e.Seconds, false);
                else
                    try { _player.PlaybackSession.Position = TimeSpan.FromSeconds(e.Seconds); } catch { }
            }
            UpdateTimeText();
        }

        private void Timeline_ProjectChanged(object sender, EventArgs e)
        {
            MarkDirty();
            SchedulePreview();
        }

        private void SelectItem(TimelineItemKind kind, string id, bool refresh = true)
        {
            _selKind = kind;
            _selId = id;
            _propUndoPushed = false;
            Timeline.SetSelection(kind, id);
            if (refresh) RefreshProperties();
        }

        private void AddText_Click(object sender, RoutedEventArgs e)
        {
            PushUndo();
            var text = new TextItem
            {
                Text = "双击右侧改文字",
                Start = Timeline.Playhead,
                Duration = 3,
                FontSize = 64,
                VAlign = TextVAlign.Bottom,
                Anim = TextAnim.SlideUp,
                Track = 1
            };
            _project.Texts.Add(text);
            SelectItem(TimelineItemKind.Text, text.Id, false);
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
        }

        private async void SpeakText_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedText == null)
            {
                await ShowMessage("先选中文字", "点时间线上的文字片段，再点“朗读”。");
                return;
            }
            await SpeakTextAsync(SelectedText);
        }

        private async Task SpeakTextAsync(TextItem text)
        {
            if (text == null || string.IsNullOrWhiteSpace(text.Text)) return;
            try
            {
                SetStatus("正在生成朗读…", true);
                string wav = Path.Combine(Ffmpeg.CacheDir,
                    $"tts_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.wav");
                await TextToSpeech.SynthesizeAsync(text.Text, wav);

                PushUndo();
                var media = await ImportPathAsync(wav);
                if (media == null) throw new Exception("朗读文件没有导入成功。");
                string snippet = text.Text.Trim().Replace('\r', ' ').Replace('\n', ' ');
                if (snippet.Length > 14) snippet = snippet.Substring(0, 14) + "…";
                media.Name = "朗读 · " + snippet;

                var music = new MusicItem
                {
                    MediaId = media.Id,
                    Start = text.Start,
                    Duration = Math.Max(0.5, media.Duration),
                    Volume = 1.0,
                    FadeIn = 0.05,
                    FadeOut = 0.05,
                    Loop = false,
                    Track = 2
                };
                _project.Musics.Add(music);
                text.Duration = Math.Max(text.Duration, music.Duration);
                _project.Layout();
                RefreshLibrary();
                SelectItem(TimelineItemKind.Music, music.Id, false);
                RefreshTimeline();
                RefreshProperties();
                MarkDirty();
                SetStatus("朗读已生成，放到了音乐轨", false);
            }
            catch (Exception ex)
            {
                SetStatus("朗读生成失败", false);
                await ShowMessage("朗读生成失败", ex.Message);
            }
        }

        private void AddMusic_Click(object sender, RoutedEventArgs e)
        {
            var audio = _project.Media.FirstOrDefault(m => m.Kind == MediaKind.Audio);
            if (audio == null)
            {
                _ = ShowMessage("还没有音乐", "先点左侧“导入音乐”，再把它加到时间线。");
                return;
            }
            AddMusicItem(audio);
        }

        private void Split_Click(object sender, RoutedEventArgs e) => SplitAtPlayhead();

        private void SplitAtPlayhead()
        {
            var clip = SelectedClip;
            if (clip == null) return;
            double local = Timeline.Playhead - clip.TimelineStart;
            if (local <= 0.2 || local >= clip.Duration - 0.2)
            {
                SetStatus("把播放头移到片段中间，再点分割", false);
                return;
            }

            PushUndo();
            var second = CloneClip(clip);
            second.TrimStart = clip.TrimStart + local * clip.Speed;
            second.Duration = clip.Duration - local;
            clip.Duration = local;
            int index = _project.Clips.IndexOf(clip);
            _project.Clips.Insert(index + 1, second);
            _project.Layout();
            SelectItem(TimelineItemKind.Video, second.Id, false);
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
        }

        private void DeleteSelected_Click(object sender, RoutedEventArgs e) => DeleteSelected();

        private void DeleteSelected()
        {
            if (_selKind == TimelineItemKind.None) return;
            PushUndo();
            switch (_selKind)
            {
                case TimelineItemKind.Video:
                    _project.Clips.RemoveAll(c => c.Id == _selId);
                    break;
                case TimelineItemKind.Text:
                    _project.Texts.RemoveAll(t => t.Id == _selId);
                    break;
                case TimelineItemKind.Music:
                    _project.Musics.RemoveAll(m => m.Id == _selId);
                    break;
            }
            SelectItem(TimelineItemKind.None, null, false);
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
            ShowWelcome(!HasTimelineContent());
        }

        private void Duplicate_Click(object sender, RoutedEventArgs e)
        {
            if (_selKind == TimelineItemKind.Video && SelectedClip != null)
            {
                PushUndo();
                var copy = CloneClip(SelectedClip);
                int index = _project.Clips.IndexOf(SelectedClip);
                _project.Clips.Insert(index + 1, copy);
                _project.Layout();
                SelectItem(TimelineItemKind.Video, copy.Id, false);
                RefreshTimeline();
                RefreshProperties();
                MarkDirty();
            }
            else if (_selKind == TimelineItemKind.Text && SelectedText != null)
            {
                var copy = JsonSerializer.Deserialize<TextItem>(
                    JsonSerializer.Serialize(SelectedText, ProjectJson.Options), ProjectJson.Options);
                copy.Id = Guid.NewGuid().ToString("N");
                copy.Start += 0.5;
                PushUndo();
                _project.Texts.Add(copy);
                SelectItem(TimelineItemKind.Text, copy.Id, false);
                RefreshTimeline();
                RefreshProperties();
                MarkDirty();
            }
            else if (_selKind == TimelineItemKind.Music && SelectedMusic != null)
            {
                var copy = JsonSerializer.Deserialize<MusicItem>(
                    JsonSerializer.Serialize(SelectedMusic, ProjectJson.Options), ProjectJson.Options);
                copy.Id = Guid.NewGuid().ToString("N");
                copy.Start += 0.5;
                PushUndo();
                _project.Musics.Add(copy);
                SelectItem(TimelineItemKind.Music, copy.Id, false);
                RefreshTimeline();
                RefreshProperties();
                MarkDirty();
            }
        }

        private void Fade_Click(object sender, RoutedEventArgs e)
        {
            var clip = SelectedClip;
            if (clip == null) return;
            EnsurePropertyUndo();
            if (clip.FadeIn > 0.01 || clip.FadeOut > 0.01)
            {
                clip.FadeIn = 0;
                clip.FadeOut = 0;
            }
            else
            {
                clip.FadeIn = 0.5;
                clip.FadeOut = 0.5;
            }
            OnEdited();
        }

        private void ZoomOut_Click(object sender, RoutedEventArgs e)
        {
            Timeline.ZoomBy(0.8);
            UpdateZoomText();
        }

        private void ZoomIn_Click(object sender, RoutedEventArgs e)
        {
            Timeline.ZoomBy(1.25);
            UpdateZoomText();
        }

        private void ZoomFit_Click(object sender, RoutedEventArgs e)
        {
            Timeline.FitToWidth();
            UpdateZoomText();
        }

        private void UpdateZoomText()
        {
            ZoomText.Text = $"{Timeline.Zoom * 100:0}%";
        }

        private Clip SelectedClip => _selKind == TimelineItemKind.Video
            ? _project.Clips.FirstOrDefault(c => c.Id == _selId)
            : null;
        private TextItem SelectedText => _selKind == TimelineItemKind.Text
            ? _project.Texts.FirstOrDefault(t => t.Id == _selId)
            : null;
        private MusicItem SelectedMusic => _selKind == TimelineItemKind.Music
            ? _project.Musics.FirstOrDefault(m => m.Id == _selId)
            : null;

        private static Clip CloneClip(Clip clip)
        {
            return new Clip
            {
                Id = Guid.NewGuid().ToString("N"),
                MediaId = clip.MediaId,
                TrimStart = clip.TrimStart,
                Duration = clip.Duration,
                Speed = clip.Speed,
                Volume = clip.Volume,
                Mute = clip.Mute,
                Filter = clip.Filter,
                Brightness = clip.Brightness,
                Contrast = clip.Contrast,
                Saturation = clip.Saturation,
                Zoom = clip.Zoom,
                FadeIn = clip.FadeIn,
                FadeOut = clip.FadeOut,
                FadeWhite = clip.FadeWhite,
                Transition = clip.Transition,
                TransitionDuration = clip.TransitionDuration,
                InAnimation = clip.InAnimation,
                OutAnimation = clip.OutAnimation,
                AnimationDuration = clip.AnimationDuration
            };
        }

        // ---------- 属性面板 ----------

        private void RefreshProperties()
        {
            _buildingProps = true;
            PropsPanel.Children.Clear();
            PropsTypeText.Text = _selKind switch
            {
                TimelineItemKind.Video => "片段",
                TimelineItemKind.Text => "文字",
                TimelineItemKind.Music => "音乐",
                _ => "项目"
            };

            bool hasSelection = _selKind != TimelineItemKind.None;
            if (hasSelection && _selKind == TimelineItemKind.Video && SelectedClip != null)
                AddClipCard(SelectedClip);
            else if (hasSelection && _selKind == TimelineItemKind.Text && SelectedText != null)
                AddTextCard(SelectedText);
            else if (hasSelection && _selKind == TimelineItemKind.Music && SelectedMusic != null)
                AddMusicCard(SelectedMusic);

            AddProjectCard();
            if (!hasSelection || (_selKind == TimelineItemKind.Video && SelectedClip == null)
                || (_selKind == TimelineItemKind.Text && SelectedText == null)
                || (_selKind == TimelineItemKind.Music && SelectedMusic == null))
                AddHintCard();

            AddInterfaceCard();
            _buildingProps = false;
            DispatcherQueue.TryEnqueue(() =>
            {
                PropsScroll.UpdateLayout();
                PropsScroll.ChangeView(null, 0, null, true);
            });
        }

        private void AddCard(string title, UIElement content)
        {
            var stack = new StackPanel { Spacing = 9 };
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetBrush("TextBrush")
            });
            stack.Children.Add(content);
            PropsPanel.Children.Add(new Border
            {
                Background = GetBrush("CardBrush"),
                BorderBrush = GetBrush("StrokeBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Child = stack
            });
        }

        private void AddProjectCard()
        {
            var content = new StackPanel { Spacing = 9 };
            var nameBox = new TextBox
            {
                Text = _project.Name,
                PlaceholderText = "给项目起个名字"
            };
            nameBox.TextChanged += (_, __) =>
            {
                if (_buildingProps) return;
                _project.Name = nameBox.Text;
                ProjectNameText.Text = _project.Name;
                MarkDirty(false);
            };
            content.Children.Add(Labeled("项目名称", nameBox));

            var aspect = AddCombo(content, "画幅",
                new[] { "横屏 16:9", "竖屏 9:16", "方形 1:1", "经典 4:3" },
                _project.Aspect switch { "9:16" => 1, "1:1" => 2, "4:3" => 3, _ => 0 },
                i =>
                {
                    _project.Aspect = i switch { 1 => "9:16", 2 => "1:1", 3 => "4:3", _ => "16:9" };
                    UpdateStats();
                    SchedulePreview();
                });

            AddCombo(content, "帧率",
                new[] { "24 帧/秒", "30 帧/秒", "60 帧/秒" },
                _project.Fps == 24 ? 0 : _project.Fps == 60 ? 2 : 1,
                i =>
                {
                    _project.Fps = i switch { 0 => 24, 2 => 60, _ => 30 };
                    SchedulePreview();
                });

            AddCombo(content, "图片显示",
                new[] { "模糊背景（好看）", "完整显示", "裁剪填满" },
                _project.ImageFit == "完整显示" ? 1 : _project.ImageFit == "裁剪填满" ? 2 : 0,
                i =>
                {
                    _project.ImageFit = i switch { 1 => "完整显示", 2 => "裁剪填满", _ => "模糊背景" };
                    SchedulePreview();
                });

            AddCard("项目设置", content);
        }

        private void AddClipCard(Clip clip)
        {
            var media = _project.MediaOf(clip);
            var content = new StackPanel { Spacing = 9 };
            content.Children.Add(new TextBlock
            {
                Text = media?.Name ?? "视频片段",
                FontSize = 12,
                Foreground = GetBrush("MutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            AddCombo(content, "入场动画", ClipAnimationPresets.InNames,
                Math.Max(0, Array.IndexOf(ClipAnimationPresets.InNames, clip.InAnimation)),
                i =>
                {
                    EnsurePropertyUndo();
                    clip.InAnimation = ClipAnimationPresets.InNames[i];
                    OnEdited();
                    RefreshEffectLibrary();
                });

            AddCombo(content, "出场动画", ClipAnimationPresets.OutNames,
                Math.Max(0, Array.IndexOf(ClipAnimationPresets.OutNames, clip.OutAnimation)),
                i =>
                {
                    EnsurePropertyUndo();
                    clip.OutAnimation = ClipAnimationPresets.OutNames[i];
                    OnEdited();
                    RefreshEffectLibrary();
                });

            AddSlider(content, "动画时长", 0.2, 1.5, clip.AnimationDuration, v =>
            {
                EnsurePropertyUndo();
                clip.AnimationDuration = v;
                OnEdited();
            });

            AddCombo(content, "滤镜", FilterPresets.Names,
                Math.Max(0, Array.IndexOf(FilterPresets.Names, clip.Filter)),
                i =>
                {
                    EnsurePropertyUndo();
                    clip.Filter = FilterPresets.Names[i];
                    OnEdited();
                });

            int speedIndex = clip.Speed <= 0.75 ? 0 : clip.Speed <= 1.25 ? 1 : clip.Speed <= 1.75 ? 2 : 3;
            AddCombo(content, "播放速度", new[] { "0.5x", "1x", "1.5x", "2x" }, speedIndex, i =>
            {
                EnsurePropertyUndo();
                clip.Speed = i switch { 0 => 0.5, 2 => 1.5, 3 => 2.0, _ => 1.0 };
                OnEdited();
            });

            bool hasNext = _project.Clips.IndexOf(clip) >= 0 &&
                           _project.Clips.IndexOf(clip) < _project.Clips.Count - 1;
            if (hasNext)
            {
                AddCombo(content, "转场（接下一段）", TransitionPresets.Names,
                    Math.Max(0, Array.IndexOf(TransitionPresets.Names, clip.Transition)),
                    i =>
                    {
                        EnsurePropertyUndo();
                        clip.Transition = TransitionPresets.Names[i];
                        if (!string.Equals(clip.Transition, "无", StringComparison.Ordinal) &&
                            clip.TransitionDuration < 0.2)
                            clip.TransitionDuration = 0.5;
                        OnEdited();
                        RefreshTimeline();
                    });

                AddSlider(content, "转场时长", 0.2, 2, clip.TransitionDuration, v =>
                {
                    EnsurePropertyUndo();
                    clip.TransitionDuration = v;
                    OnEdited();
                    RefreshTimeline();
                });
            }
            else
            {
                content.Children.Add(new TextBlock
                {
                    Text = "最后一段没有下一段，转场不生效。",
                    FontSize = 10,
                    Foreground = GetBrush("Muted2Brush"),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            AddSlider(content, "亮度", -0.5, 0.5, clip.Brightness, v =>
            {
                EnsurePropertyUndo();
                clip.Brightness = v;
                OnEdited();
            });
            AddSlider(content, "对比度", 0.5, 2, clip.Contrast, v =>
            {
                EnsurePropertyUndo();
                clip.Contrast = v;
                OnEdited();
            });
            AddSlider(content, "饱和度", 0, 2, clip.Saturation, v =>
            {
                EnsurePropertyUndo();
                clip.Saturation = v;
                OnEdited();
            });
            AddSlider(content, "画面放大", 1, 1.6, clip.Zoom, v =>
            {
                EnsurePropertyUndo();
                clip.Zoom = v;
                OnEdited();
            });
            AddSlider(content, "原声音量", 0, 2, clip.Volume, v =>
            {
                EnsurePropertyUndo();
                clip.Volume = v;
                OnEdited();
            });

            var mute = new ToggleSwitch
            {
                Header = "静音",
                IsOn = clip.Mute,
                OnContent = "已静音",
                OffContent = "有声音"
            };
            mute.Toggled += (_, __) =>
            {
                if (_buildingProps) return;
                EnsurePropertyUndo();
                clip.Mute = mute.IsOn;
                OnEdited();
            };
            content.Children.Add(mute);

            AddSlider(content, "淡入", 0, 2, clip.FadeIn, v =>
            {
                EnsurePropertyUndo();
                clip.FadeIn = v;
                OnEdited();
            });
            AddSlider(content, "淡出", 0, 2, clip.FadeOut, v =>
            {
                EnsurePropertyUndo();
                clip.FadeOut = v;
                OnEdited();
            });

            var fadeWhite = new ToggleSwitch
            {
                Header = "淡出到白色",
                IsOn = clip.FadeWhite,
                OnContent = "白色",
                OffContent = "黑色"
            };
            fadeWhite.Toggled += (_, __) =>
            {
                if (_buildingProps) return;
                EnsurePropertyUndo();
                clip.FadeWhite = fadeWhite.IsOn;
                OnEdited();
            };
            content.Children.Add(fadeWhite);

            content.Children.Add(MakeDeleteButton());
            AddCard("片段属性", content);
        }

        private void AddTextCard(TextItem text)
        {
            var content = new StackPanel { Spacing = 9 };
            var box = new TextBox
            {
                Text = text.Text,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 76,
                PlaceholderText = "输入想显示的文字"
            };
            box.TextChanged += (_, __) =>
            {
                if (_buildingProps) return;
                EnsurePropertyUndo();
                text.Text = box.Text;
                OnEdited();
            };
            content.Children.Add(Labeled("文字内容", box));

            AddSlider(content, "字号", 18, 150, text.FontSize, v =>
            {
                EnsurePropertyUndo();
                text.FontSize = v;
                OnEdited();
            });

            AddCombo(content, "颜色",
                new[] { "白色", "金色", "青色", "粉色", "黑色" },
                text.Color switch { "#FFD166" => 1, "#22D3EE" => 2, "#F87171" => 3, "#101010" => 4, _ => 0 },
                i =>
                {
                    EnsurePropertyUndo();
                    text.Color = i switch { 1 => "#FFD166", 2 => "#22D3EE", 3 => "#F87171", 4 => "#101010", _ => "#FFFFFF" };
                    OnEdited();
                });

            AddCombo(content, "位置",
                new[] { "底部字幕", "居中大标题", "顶部标题" },
                text.VAlign == TextVAlign.Middle ? 1 : text.VAlign == TextVAlign.Top ? 2 : 0,
                i =>
                {
                    EnsurePropertyUndo();
                    if (i == 1) { text.VAlign = TextVAlign.Middle; text.FontSize = Math.Max(text.FontSize, 72); }
                    else if (i == 2) { text.VAlign = TextVAlign.Top; }
                    else { text.VAlign = TextVAlign.Bottom; }
                    OnEdited();
                });

            AddCombo(content, "动画",
                new[] { "淡入", "上滑", "无" },
                text.Anim == TextAnim.SlideUp ? 1 : text.Anim == TextAnim.None ? 2 : 0,
                i =>
                {
                    EnsurePropertyUndo();
                    text.Anim = i == 1 ? TextAnim.SlideUp : i == 2 ? TextAnim.None : TextAnim.Fade;
                    OnEdited();
                });

            AddSlider(content, "显示时长", 0.5, 15, text.Duration, v =>
            {
                EnsurePropertyUndo();
                text.Duration = v;
                Timeline.Refresh();
                OnEdited();
            });

            var speak = new Button
            {
                Content = "朗读这段文字",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            speak.Click += async (_, __) => await SpeakTextAsync(text);
            content.Children.Add(speak);
            content.Children.Add(new TextBlock
            {
                Text = "用 Windows 自带中文语音读出来，生成后放到音乐轨，和文字对齐。",
                FontSize = 10,
                Foreground = GetBrush("MutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });

            content.Children.Add(MakeDeleteButton());
            AddCard("文字属性", content);
        }

        private void AddMusicCard(MusicItem music)
        {
            var media = _project.MediaOf(music);
            var content = new StackPanel { Spacing = 9 };
            content.Children.Add(new TextBlock
            {
                Text = media?.Name ?? "背景音乐",
                FontSize = 12,
                Foreground = GetBrush("MutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            AddSlider(content, "音量", 0, 1.5, music.Volume, v =>
            {
                EnsurePropertyUndo();
                music.Volume = v;
                OnEdited();
            });
            AddSlider(content, "淡入", 0, 4, music.FadeIn, v =>
            {
                EnsurePropertyUndo();
                music.FadeIn = v;
                OnEdited();
            });
            AddSlider(content, "淡出", 0, 4, music.FadeOut, v =>
            {
                EnsurePropertyUndo();
                music.FadeOut = v;
                OnEdited();
            });
            AddSlider(content, "时长", 1, 60, music.Duration, v =>
            {
                EnsurePropertyUndo();
                music.Duration = v;
                Timeline.Refresh();
                OnEdited();
            });

            var loop = new ToggleSwitch
            {
                Header = "循环播放",
                IsOn = music.Loop,
                OnContent = "循环",
                OffContent = "只放一次"
            };
            loop.Toggled += (_, __) =>
            {
                if (_buildingProps) return;
                EnsurePropertyUndo();
                music.Loop = loop.IsOn;
                OnEdited();
            };
            content.Children.Add(loop);

            content.Children.Add(MakeDeleteButton());
            AddCard("音乐属性", content);
        }

        private void AddHintCard()
        {
            var content = new StackPanel { Spacing = 8 };
            content.Children.Add(new TextBlock
            {
                Text = "点时间线上的片段，就能在这里改滤镜、音量、文字样式。",
                FontSize = 12,
                Foreground = GetBrush("MutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            content.Children.Add(new TextBlock
            {
                Text = "小技巧：双击素材卡片加时间线；拖动文字/音乐可以改出现时间。",
                FontSize = 11,
                Foreground = GetBrush("Muted2Brush"),
                TextWrapping = TextWrapping.Wrap
            });
            AddCard("小提示", content);
        }

        private void AddInterfaceCard()
        {
            var content = new StackPanel { Spacing = 8 };
            var mica = new ToggleSwitch
            {
                Header = "云母背景",
                IsOn = _micaEnabled,
                OnContent = "原生 Mica",
                OffContent = "纯色背景"
            };
            mica.Toggled += (_, __) =>
            {
                if (_buildingProps) return;
                ApplyBackdrop(mica.IsOn);
                AppSettings.Data.MicaEnabled = mica.IsOn;
                AppSettings.Save();
            };
            content.Children.Add(mica);
            content.Children.Add(new TextBlock
            {
                Text = "Windows 11 原生云母材质，会跟着桌面壁纸轻微变色；Windows 10 自动退回亚克力。",
                FontSize = 10,
                Foreground = GetBrush("Muted2Brush"),
                TextWrapping = TextWrapping.Wrap
            });
            AddCard("界面", content);
        }

        private TextBox Labeled(string label, TextBox box)
        {
            box.Header = label;
            return box;
        }

        private ComboBox AddCombo(StackPanel parent, string label, string[] items, int selected, Action<int> changed)
        {
            var combo = new ComboBox
            {
                Header = label,
                ItemsSource = items,
                SelectedIndex = Math.Max(0, Math.Min(items.Length - 1, selected)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            combo.SelectionChanged += (_, __) =>
            {
                if (_buildingProps || combo.SelectedIndex < 0) return;
                changed(combo.SelectedIndex);
            };
            parent.Children.Add(combo);
            return combo;
        }

        private Slider AddSlider(StackPanel parent, string label, double min, double max, double value, Action<double> changed)
        {
            var wrap = new StackPanel { Spacing = 2 };
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = GetBrush("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var valueText = new TextBlock
            {
                Text = value.ToString("0.##"),
                FontSize = 10,
                Foreground = GetBrush("Muted2Brush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(valueText, 1);
            head.Children.Add(valueText);
            wrap.Children.Add(head);

            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = Math.Max(min, Math.Min(max, value)),
                StepFrequency = 0.01,
                IsThumbToolTipEnabled = true
            };
            slider.ValueChanged += (_, e) =>
            {
                valueText.Text = e.NewValue.ToString("0.##");
                if (_buildingProps) return;
                changed(e.NewValue);
            };
            wrap.Children.Add(slider);
            parent.Children.Add(wrap);
            return slider;
        }

        private Button MakeDeleteButton()
        {
            var button = new Button
            {
                Content = "删除这个对象",
                Margin = new Thickness(0, 5, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            button.Click += (_, __) => DeleteSelected();
            return button;
        }

        private void EnsurePropertyUndo()
        {
            if (_propUndoPushed) return;
            PushUndo();
            _propUndoPushed = true;
        }

        private void OnEdited(bool preview = true)
        {
            MarkDirty(preview);
        }

        // ---------- 预览 ----------

        private void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();

        private async void TogglePlay()
        {
            if (!HasTimelineContent()) return;
            if (_player.Source == null || _previewDirty)
            {
                // 预览过期或还没生成：只在这种情况下渲染，编辑过程中不反复渲染。
                _playing = true;
                PlayIcon.Glyph = "\uE769";
                await RefreshPreviewAsync(true);
                if (_player.Source == null || _previewDirty)
                {
                    _playing = false;
                    PlayIcon.Glyph = "\uE768";
                    return;
                }
                if (_directPreview && CurrentProjectPosition() >= _directTotal - 0.05)
                    SeekProject(0, false);
                try { _player.Play(); } catch { }
                return;
            }
            if (_directPreview && CurrentProjectPosition() >= _directTotal - 0.05)
                SeekProject(0, false);
            _playing = !_playing;
            if (_playing) _player.Play();
            else _player.Pause();
            PlayIcon.Glyph = _playing ? "\uE769" : "\uE768";
        }

        private void OnMediaOpened()
        {
            try
            {
                if (_player.PlaybackSession != null)
                {
                    if (_progressivePreview)
                    {
                        SeekSlider.Maximum = Math.Max(0.1, _progressiveTotal);
                        _suppressSeek = true;
                        SeekSlider.Value = Math.Clamp(_progressiveOffset, 0, Math.Max(0, _progressiveTotal));
                        _suppressSeek = false;
                        Timeline.SetPlayhead(_progressiveOffset, false);
                    }
                    else if (_directPreview)
                    {
                        SeekSlider.Maximum = Math.Max(0.1, _directTotal);
                        double start = Math.Clamp(Timeline.Playhead, 0, Math.Max(0, _directTotal - 0.05));
                        SeekProject(start, false);
                        _suppressSeek = true;
                        SeekSlider.Value = start;
                        _suppressSeek = false;
                        Timeline.SetPlayhead(start, false);
                    }
                    else
                    {
                        _player.PlaybackSession.Position = TimeSpan.FromSeconds(0.05);
                        SeekSlider.Maximum = Math.Max(0.1, _player.PlaybackSession.NaturalDuration.TotalSeconds);
                        Timeline.SetPlayhead(0.05, false);
                    }
                }
            }
            catch { }
            PreviewProgress.IsActive = false;
            PreviewProgress.Visibility = Visibility.Collapsed;
            PreviewStatusText.Visibility = Visibility.Collapsed;
            ShowWelcome(false);

            if (_playing)
            {
                try { _player.Play(); } catch { }
            }
            UpdateTimeText();
        }

        private void OnMediaEnded()
        {
            if (_progressivePreview)
            {
                _ = PlayNextProgressivePartAsync();
                return;
            }
            _playing = false;
            PlayIcon.Glyph = "\uE768";
            try { _player.Pause(); } catch { }
            double end = _directPreview ? _directTotal : (_player.PlaybackSession?.NaturalDuration.TotalSeconds ?? _project.Duration);
            if (_directPreview)
            {
                _suppressSeek = true;
                SeekSlider.Value = end;
                _suppressSeek = false;
            }
            Timeline.SetPlayhead(end, false);
            UpdateTimeText();
        }

        private void UpdatePlaybackPosition()
        {
            if (_suppressSeek || _player.PlaybackSession == null) return;
            _suppressSeek = true;
            try
            {
                if (_progressivePreview)
                {
                    double pos = Math.Clamp(_progressiveOffset + _player.PlaybackSession.Position.TotalSeconds, 0, _progressiveTotal);
                    if (pos >= _progressiveTotal - 0.04)
                    {
                        _playing = false;
                        PlayIcon.Glyph = "\uE768";
                        try { _player.Pause(); } catch { }
                        SeekSlider.Value = _progressiveTotal;
                        Timeline.SetPlayhead(_progressiveTotal, false);
                        UpdateTimeText();
                        return;
                    }
                    SeekSlider.Value = pos;
                    Timeline.SetPlayhead(pos, false);
                    UpdateTimeText();
                    return;
                }

                if (_directPreview)
                {
                    double pos = CurrentProjectPosition();
                    if (pos >= _directTotal - 0.03)
                    {
                        _playing = false;
                        PlayIcon.Glyph = "\uE768";
                        try { _player.Pause(); } catch { }
                        pos = _directTotal;
                        SeekSlider.Value = pos;
                        Timeline.SetPlayhead(pos, false);
                        UpdateTimeText();
                        return;
                    }
                    SeekSlider.Value = pos;
                    Timeline.SetPlayhead(pos, false);
                    UpdateTimeText();
                    return;
                }

                double raw = _player.PlaybackSession.Position.TotalSeconds;
                SeekSlider.Value = raw;
                Timeline.SetPlayhead(raw, false);
                UpdateTimeText();
            }
            catch { }
            finally
            {
                _suppressSeek = false;
            }
        }

        private void UpdateTimeText()
        {
            double total;
            double pos;
            if (_progressivePreview)
            {
                total = _progressiveTotal;
                pos = _player.PlaybackSession?.Position.TotalSeconds + _progressiveOffset ?? 0;
            }
            else if (_directPreview)
            {
                total = _directTotal;
                pos = CurrentProjectPosition();
            }
            else
            {
                total = _player.PlaybackSession?.NaturalDuration.TotalSeconds ?? _project.Duration;
                pos = _player.PlaybackSession?.Position.TotalSeconds ?? 0;
            }
            if (total <= 0) total = _project.Duration;
            TimeLabel.Text = $"{TimeStr(pos)} / {TimeStr(total)}";
        }

        private static string TimeStr(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        private void SeekSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_suppressSeek || _player.PlaybackSession == null) return;
            if (_directPreview)
            {
                SeekProject(e.NewValue, false);
                Timeline.SetPlayhead(e.NewValue, false);
            }
            else
            {
                try { _player.PlaybackSession.Position = TimeSpan.FromSeconds(e.NewValue); } catch { }
                Timeline.SetPlayhead(e.NewValue, false);
            }
            UpdateTimeText();
        }

        private void VolumeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            _player.Volume = Math.Max(0, Math.Min(1, e.NewValue / 100.0));
            AppSettings.Data.PreviewVolume = _player.Volume;
        }

        private void AutoPreview_Toggled(object sender, RoutedEventArgs e)
        {
            _autoPreview = AutoPreviewToggle.IsOn;
            AppSettings.Data.AutoPreview = _autoPreview;
            AppSettings.Data.FastPreview = !_autoPreview;
            AppSettings.Save();
            if (_autoPreview) SchedulePreview();
        }

        private async void RefreshPreview_Click(object sender, RoutedEventArgs e) => await RefreshPreviewAsync(true);

        private void SchedulePreview()
        {
            if (!HasTimelineContent()) return;

            _previewDirty = true;
            if (_playing)
            {
                _playing = false;
                PlayIcon.Glyph = "\uE768";
                try { _player.Pause(); } catch { }
            }

            // 纯视频、无文字/音乐/滤镜时直接播原片，完全不调用 ffmpeg。
            if (TrySetupDirectPreview()) return;

            PreviewBadge.Visibility = Visibility.Collapsed;
            PreviewBadgeText.Text = "预览待更新";

            // 默认快速模式不后台渲染；只有用户主动打开“自动预览”才启动定时渲染。
            if (_autoPreview)
            {
                _previewTimer.Stop();
                _previewTimer.Start();
            }
        }

        private static bool IsSimpleClip(Clip clip, MediaItem media)
        {
            if (clip == null || media == null) return false;
            if (media.Kind != MediaKind.Video || !File.Exists(media.Path)) return false;
            if (clip.Duration <= 0.05 || clip.TrimStart < 0) return false;
            if (!string.Equals(clip.Filter, "原图", StringComparison.OrdinalIgnoreCase)) return false;
            if (Math.Abs(clip.Speed - 1) > 0.001) return false;
            if (clip.Mute || Math.Abs(clip.Volume - 1) > 0.001) return false;
            if (Math.Abs(clip.Brightness) > 0.001 || Math.Abs(clip.Contrast - 1) > 0.001 ||
                Math.Abs(clip.Saturation - 1) > 0.001 || Math.Abs(clip.Zoom - 1) > 0.001) return false;
            if (clip.FadeIn > 0.001 || clip.FadeOut > 0.001) return false;
            if (!string.Equals(clip.InAnimation, "无", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(clip.OutAnimation, "无", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private void ClearDirectPreview()
        {
            _directPreview = false;
            _directPath = null;
            _directTrim = 0;
            _directDuration = 0;
            _directTotal = 0;
            _directSignature = null;
            try { _player.Pause(); _player.Source = null; } catch { }
        }

        /// <summary>
        /// 只有一个纯视频片段时，直接播原片并手动控制起止点，完全不调用 ffmpeg。
        /// </summary>
        private bool TrySetupDirectPreview()
        {
            var clips = _project.Clips;
            if (clips.Count != 1 || _project.Texts.Count > 0 || _project.Musics.Count > 0)
            {
                if (_directPreview) ClearDirectPreview();
                return false;
            }

            var clip = clips[0];
            var media = _project.MediaOf(clip);
            if (!IsSimpleClip(clip, media))
            {
                if (_directPreview) ClearDirectPreview();
                return false;
            }

            string signature = $"{clip.MediaId}:{clip.TrimStart:F3}:{clip.Duration:F3}";
            bool same = _directPreview && _player.Source != null &&
                        string.Equals(signature, _directSignature, StringComparison.Ordinal);

            _directPath = media.Path;
            _directTrim = clip.TrimStart;
            _directDuration = clip.Duration;
            _directTotal = clip.Duration;
            _directSignature = signature;

            if (!same)
            {
                _previewCts?.Cancel();
                _previewGen++;
                _player.Source = MediaSource.CreateFromUri(
                    new Uri("file:///" + media.Path.Replace("\\", "/")));
            }

            _directPreview = true;
            CancelProgressivePreview();
            _previewDirty = false;

            PreviewProgress.IsActive = false;
            PreviewProgress.Visibility = Visibility.Collapsed;
            PreviewStatusText.Visibility = Visibility.Collapsed;
            PreviewBadge.Visibility = Visibility.Collapsed;
            PreviewBadgeText.Text = $"原片预览 · {TimeText.Short(_directTotal)}";
            ShowWelcome(false);

            try
            {
                if (_player.PlaybackSession != null)
                    SeekSlider.Maximum = Math.Max(0.1, _directTotal);
                SeekProject(Timeline.Playhead, false);
            }
            catch { }
            UpdateTimeText();
            return true;
        }

        private double CurrentProjectPosition()
        {
            if (!_directPreview || _player.PlaybackSession == null) return 0;
            double raw = _player.PlaybackSession.Position.TotalSeconds;
            return Math.Clamp(raw - _directTrim, 0, Math.Max(0, _directDuration));
        }

        private void SeekProject(double seconds, bool updateTimeline)
        {
            if (_player.PlaybackSession == null) return;

            if (_progressivePreview)
            {
                double targetProgressive = Math.Clamp(seconds, 0, Math.Max(0, _progressiveTotal - 0.02));
                int index = _progressiveParts.FindIndex(p => targetProgressive >= p.Start &&
                                                             targetProgressive < p.Start + p.Duration);
                if (index >= 0)
                {
                    var part = _progressiveParts[index];
                    _progressiveIndex = index;
                    _progressiveOffset = part.Start;
                    try { _player.PlaybackSession.Position = TimeSpan.FromSeconds(targetProgressive - part.Start); } catch { }
                }
                else
                {
                    // 拖到还没渲染的位置：以落点为准立即生成这一段，
                    // 不再等前面按顺序一段段渲染完。
                    _ = SeekProgressiveAsync(targetProgressive);
                }
                if (updateTimeline)
                    Timeline.SetPlayhead(targetProgressive, false);
                UpdateTimeText();
                return;
            }

            if (!_directPreview) return;
            double target = Math.Clamp(seconds, 0, Math.Max(0, _directDuration - 0.02));
            try
            {
                _player.PlaybackSession.Position = TimeSpan.FromSeconds(_directTrim + target);
            }
            catch { }
            if (updateTimeline)
                Timeline.SetPlayhead(target, false);
        }

        private async Task SeekProgressiveAsync(double target)
        {
            if (!_progressivePreview || _project == null) return;

            _progressiveCts?.Cancel();
            _progressiveCts?.Dispose();
            _progressiveCts = new CancellationTokenSource();
            var ct = _progressiveCts.Token;
            int gen = ++_progressiveGen;
            var snapshot = _project.Clone();

            _progressiveParts.Clear();
            _progressiveIndex = -1;
            _progressiveOffset = target;
            _progressiveRenderDone = false;
            _previewDirty = true;
            PreviewProgress.Visibility = Visibility.Visible;
            PreviewProgress.IsActive = true;

            try
            {
                try { _player.Pause(); _player.Source = null; } catch { }

                double length = Math.Min(15, Math.Max(0.1, _progressiveTotal - target));
                string path = await RenderPreviewSliceAsync(snapshot, target, target + length, gen, ct,
                    $"正在加载 {TimeText.Short(target)} 起的内容…");
                if (string.IsNullOrEmpty(path) || gen != _progressiveGen || ct.IsCancellationRequested)
                    return;

                _progressiveParts.Add((target, length, path));
                _progressiveIndex = 0;
                _progressiveOffset = target;
                _previewDirty = false;
                _player.Source = MediaSource.CreateFromUri(new Uri("file:///" + path.Replace("\\", "/")));
                UpdateTimeText();

                // 当前落点先能播，其余没播到的部分继续在后台补。
                _ = RenderProgressiveRangesAsync(snapshot, target + length, gen, ct, target);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _previewDirty = true;
                PreviewProgress.IsActive = false;
                PreviewProgress.Visibility = Visibility.Collapsed;
                SetStatus("加载这段预览失败：" + ex.Message, true);
            }
        }

        private async Task RenderProgressiveRangesAsync(Project snapshot, double start, int gen,
            CancellationToken ct, double before)
        {
            try
            {
                while (start < _progressiveTotal - 0.01)
                {
                    ct.ThrowIfCancellationRequested();
                    double length = Math.Min(30, _progressiveTotal - start);
                    string path = await RenderPreviewSliceAsync(snapshot, start, start + length, gen, ct,
                        $"正在加载 {TimeText.Short(start)} 起的内容…");
                    if (string.IsNullOrEmpty(path) || gen != _progressiveGen || ct.IsCancellationRequested)
                        return;
                    _progressiveParts.Add((start, length, path));
                    start += length;
                }

                // 从中间拖过去时，前面没播到的部分也接着加载。
                if (before > 1)
                {
                    start = 0;
                    while (start < before - 0.01)
                    {
                        ct.ThrowIfCancellationRequested();
                        double length = Math.Min(30, before - start);
                        string path = await RenderPreviewSliceAsync(snapshot, start, start + length, gen, ct,
                            $"正在加载 {TimeText.Short(start)} 起的内容…");
                        if (string.IsNullOrEmpty(path) || gen != _progressiveGen || ct.IsCancellationRequested)
                            return;
                        _progressiveParts.Add((start, length, path));
                        start += length;
                    }
                }

                if (gen == _progressiveGen)
                    _progressiveRenderDone = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (gen == _progressiveGen)
                {
                    _progressiveRenderDone = true;
                    SetStatus("后续预览加载失败：" + ex.Message, true);
                }
            }
        }

        private async Task RefreshPreviewAsync(bool force = false)
        {
            if (!HasTimelineContent())
            {
                ClearDirectPreview();
                try { _player.Source = null; } catch { }
                ShowWelcome(true);
                return;
            }

            if (!force && !_previewDirty && _player.Source != null) return;

            // 简单的纯视频项目走原片直出，省掉整段 ffmpeg 渲染。
            if (TrySetupDirectPreview()) return;

            // 长项目不等整段渲染完：先渲染开头，边渲染边播放后续片段。
            if (_project.Duration >= 45 && await StartProgressivePreviewAsync())
                return;

            try
            {
                CancelProgressivePreview();
                _previewCts?.Cancel();
                _previewCts = new CancellationTokenSource();
                var ct = _previewCts.Token;
                int gen = ++_previewGen;
                _previewing = true;

                PreviewProgress.Visibility = Visibility.Visible;
                PreviewProgress.IsActive = true;
                PreviewStatusText.Visibility = Visibility.Collapsed;
                PreviewStatusText.Text = "正在生成预览…";
                PreviewBadge.Visibility = Visibility.Collapsed;
                PreviewBadgeText.Text = "预览";

                string path = Path.Combine(Ffmpeg.CacheDir, $"winui_preview_{gen}.mp4");
                var settings = new RenderSettings
                {
                    Preview = true,
                    Fps = _project.Fps,
                    ShortSide = 360,
                    Quality = "标准"
                };

                var clone = _project.Clone();
                await RenderEngine.RenderAsync(clone, path, settings, (pct, stage) =>
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (gen != _previewGen) return;
                        PreviewStatusText.Text = $"{stage} {pct}%";
                    });
                }, ct);

                if (gen != _previewGen || ct.IsCancellationRequested) return;
                _lastPreviewPath = path;
                _previewDirty = false;
                _player.Source = MediaSource.CreateFromUri(new Uri("file:///" + path.Replace("\\", "/")));
                PreviewBadgeText.Text = $"预览 · {TimeText.Short(_project.Duration)}";
                UpdateTimeText();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _previewDirty = true;
                PreviewProgress.IsActive = false;
                PreviewProgress.Visibility = Visibility.Collapsed;
                PreviewStatusText.Visibility = Visibility.Collapsed;
                PreviewBadge.Visibility = Visibility.Collapsed;
                PreviewBadgeText.Text = "预览待更新";
                SetStatus("预览生成失败：" + ex.Message, true);
            }
            finally
            {
                _previewing = false;
            }
        }

        private void CancelProgressivePreview()
        {
            try { _progressiveCts?.Cancel(); } catch { }
            try { _progressiveCts?.Dispose(); } catch { }
            _progressiveCts = null;
            _progressivePreview = false;
            _progressiveRenderDone = true;
            _progressiveParts.Clear();
            _progressiveIndex = -1;
            _progressiveOffset = 0;
        }

        private async Task<bool> StartProgressivePreviewAsync()
        {
            if (_project == null || _project.Duration < 1) return false;

            CancelProgressivePreview();
            _previewCts?.Cancel();
            _previewGen++;
            _progressiveGen++;
            int gen = _progressiveGen;
            _progressiveCts = new CancellationTokenSource();
            var ct = _progressiveCts.Token;

            _directPreview = false;
            _progressivePreview = true;
            _progressiveTotal = _project.Duration;
            _progressiveParts.Clear();
            _progressiveIndex = -1;
            _progressiveOffset = 0;
            _progressiveRenderDone = false;
            _previewDirty = true;

            PreviewBadge.Visibility = Visibility.Collapsed;
            PreviewBadgeText.Text = "边渲染边播放";
            PreviewProgress.Visibility = Visibility.Visible;
            PreviewProgress.IsActive = true;
            PreviewStatusText.Visibility = Visibility.Collapsed;
            PreviewStatusText.Text = "正在生成开头…";
            ShowWelcome(false);

            var snapshot = _project.Clone();
            double first = Math.Min(15, _progressiveTotal);
            string firstPath = await RenderPreviewSliceAsync(snapshot, 0, first, gen, ct, "正在生成开头…");
            if (string.IsNullOrEmpty(firstPath) || gen != _progressiveGen || ct.IsCancellationRequested)
                return false;

            _progressiveParts.Add((0, first, firstPath));
            _progressiveIndex = 0;
            _progressiveOffset = 0;
            _previewDirty = false;
            _player.Source = MediaSource.CreateFromUri(new Uri("file:///" + firstPath.Replace("\\", "/")));
            PreviewBadgeText.Text = $"边渲染边播放 · {TimeText.Short(_progressiveTotal)}";
            PreviewStatusText.Text = "开头已就绪，后续片段正在后台生成…";
            UpdateTimeText();

            _ = RenderProgressiveRemainderAsync(snapshot, first, gen, ct);
            return true;
        }

        private async Task RenderProgressiveRemainderAsync(Project snapshot, double start, int gen, CancellationToken ct)
        {
            try
            {
                while (start < _progressiveTotal - 0.01)
                {
                    ct.ThrowIfCancellationRequested();
                    double length = Math.Min(30, _progressiveTotal - start);
                    string path = await RenderPreviewSliceAsync(snapshot, start, start + length, gen, ct,
                        $"正在后台生成 {TimeText.Short(start)} 起的片段…");
                    if (string.IsNullOrEmpty(path) || gen != _progressiveGen || ct.IsCancellationRequested)
                        return;

                    _progressiveParts.Add((start, length, path));
                    start += length;
                }

                if (gen == _progressiveGen)
                {
                    _progressiveRenderDone = true;
                    if (_progressiveParts.Count > 1)
                        PreviewStatusText.Text = "全部片段已生成";
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (gen == _progressiveGen)
                {
                    _progressiveRenderDone = true;
                    PreviewStatusText.Visibility = Visibility.Collapsed;
                    PreviewStatusText.Text = "后续片段生成失败，已生成部分仍可播放";
                    SetStatus("边渲染边播放失败：" + ex.Message, true);
                }
            }
        }

        private async Task<string> RenderPreviewSliceAsync(Project snapshot, double start, double end, int gen,
            CancellationToken ct, string stage)
        {
            try
            {
                var slice = SliceProject(snapshot, start, end);
                if (slice.Duration <= 0.05) return null;

                string path = Path.Combine(Ffmpeg.CacheDir, $"winui_play_{gen}_{(int)Math.Round(start):0000}.mp4");
                var settings = new RenderSettings
                {
                    Preview = true,
                    Fps = snapshot.Fps,
                    ShortSide = 360,
                    Quality = "标准"
                };

                await RenderEngine.RenderAsync(slice, path, settings, (pct, detail) =>
                {
                    if (gen != _progressiveGen) return;
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (gen != _progressiveGen) return;
                        PreviewStatusText.Visibility = Visibility.Collapsed;
                        PreviewStatusText.Text = $"{stage} {pct}%";
                    });
                }, ct);

                if (gen != _progressiveGen || ct.IsCancellationRequested) return null;
                if (!File.Exists(path) || new FileInfo(path).Length == 0) return null;
                return path;
            }
            catch (OperationCanceledException) { return null; }
            catch
            {
                throw;
            }
        }

        private async Task PlayNextProgressivePartAsync()
        {
            if (!_progressivePreview || _progressiveAdvancing) return;
            _progressiveAdvancing = true;
            try
            {
                int next = _progressiveIndex + 1;
                while (next >= _progressiveParts.Count)
                {
                    if (_progressiveRenderDone || !_progressivePreview)
                    {
                        _playing = false;
                        PlayIcon.Glyph = "\uE768";
                        try { _player.Pause(); } catch { }
                        Timeline.SetPlayhead(_progressiveTotal, false);
                        UpdateTimeText();
                        return;
                    }

                    PreviewStatusText.Visibility = Visibility.Collapsed;
                    PreviewStatusText.Text = "下一段还在渲染，稍等一下…";
                    await Task.Delay(120);
                }

                var part = _progressiveParts[next];
                _progressiveIndex = next;
                _progressiveOffset = part.Start;
                _playing = true;
                PlayIcon.Glyph = "\uE769";
                _player.Source = MediaSource.CreateFromUri(new Uri("file:///" + part.Path.Replace("\\", "/")));
                try { _player.Play(); } catch { }
            }
            finally
            {
                _progressiveAdvancing = false;
            }
        }

        // 从完整项目里切出 [start,end] 这一段时间线，片段、文字、音乐都跟着平移/裁剪。
        private static Project SliceProject(Project source, double start, double end)
        {
            var p = source.Clone();

            var clips = new List<Clip>();
            for (int i = 0; i < source.Clips.Count && i < p.Clips.Count; i++)
            {
                var original = source.Clips[i];
                var clone = p.Clips[i];
                double s = Math.Max(original.TimelineStart, start);
                double e = Math.Min(original.TimelineEnd, end);
                if (e <= s + 0.01) continue;

                clone.TrimStart = Math.Max(0, original.TrimStart + (s - original.TimelineStart) * Math.Max(0.25, original.Speed));
                clone.Duration = e - s;
                if (s > original.TimelineStart + 0.01)
                {
                    clone.FadeIn = 0;
                    clone.InAnimation = "无";
                }
                if (e < original.TimelineEnd - 0.01)
                {
                    clone.FadeOut = 0;
                    clone.OutAnimation = "无";
                }
                clips.Add(clone);
            }
            p.Clips = clips;

            var texts = new List<TextItem>();
            for (int i = 0; i < source.Texts.Count && i < p.Texts.Count; i++)
            {
                var original = source.Texts[i];
                var clone = p.Texts[i];
                double s = Math.Max(original.Start, start);
                double e = Math.Min(original.End, end);
                if (e <= s + 0.01) continue;
                clone.Start = s - start;
                clone.Duration = e - s;
                texts.Add(clone);
            }
            p.Texts = texts;

            var musics = new List<MusicItem>();
            for (int i = 0; i < source.Musics.Count && i < p.Musics.Count; i++)
            {
                var original = source.Musics[i];
                var clone = p.Musics[i];
                double s = Math.Max(original.Start, start);
                double e = Math.Min(original.End, end);
                if (e <= s + 0.01) continue;
                clone.TrimStart = Math.Max(0, original.TrimStart + (s - original.Start));
                clone.Start = s - start;
                clone.Duration = e - s;
                musics.Add(clone);
            }
            p.Musics = musics;

            p.Layout();
            return p;
        }

        private bool HasTimelineContent() =>
            _project.Clips.Count > 0 || _project.Texts.Count > 0 || _project.Musics.Count > 0;

        private void ShowWelcome(bool show)
        {
            WelcomeOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                PreviewProgress.IsActive = false;
                PreviewProgress.Visibility = Visibility.Collapsed;
                PreviewStatusText.Visibility = Visibility.Collapsed;
            }
        }

        // ---------- 项目 ----------

        private async Task<bool> ConfirmLeaveProjectAsync(string title, string message)
        {
            if (!_dirty) return true;
            var result = await new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.RequestedTheme,
                Title = title,
                Content = message,
                PrimaryButtonText = "保存",
                SecondaryButtonText = "不保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            }.ShowAsync();
            if (result == ContentDialogResult.Primary)
                return await SaveProjectAsync();
            if (result == ContentDialogResult.Secondary)
                return true;
            return false;
        }

        private async void New_Click(object sender, RoutedEventArgs e) => await NewProjectAsync();

        private async Task NewProjectAsync()
        {
            if (!await ConfirmLeaveProjectAsync("新建项目", "当前项目还没保存，要先保存再新建吗？")) return;

            ShowHome(false);
            _project = new Project();
            _projectPath = null;
            _dirty = false;
            _selKind = TimelineItemKind.None;
            _selId = null;
            _undo.Clear();
            _redo.Clear();
            _playing = false;
            CancelProgressivePreview();
            try { _player.Source = null; } catch { }
            PlayIcon.Glyph = "\uE768";
            RefreshLibrary();
            RefreshTimeline();
            RefreshProperties();
            ShowWelcome(true);
            UpdateUndoButtons();
            UpdateStats();
            SetStatus("新项目已准备好，把素材拖进来吧", false);
        }

        private async void Open_Click(object sender, RoutedEventArgs e) => await OpenProjectAsync();

        private async Task OpenProjectAsync()
        {
            try
            {
                if (!await ConfirmLeaveProjectAsync("打开项目", "当前项目还没保存，要先保存再打开别的项目吗？")) return;

                var picker = new FileOpenPicker { ViewMode = PickerViewMode.List };
                picker.FileTypeFilter.Add(".doujian");
                picker.FileTypeFilter.Add(".json");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;

                await LoadProjectFromPathAsync(file.Path);
            }
            catch (Exception ex)
            {
                await ShowMessage("打开失败", ex.Message);
            }
        }

        private async Task LoadProjectFromPathAsync(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    await ShowMessage("打开失败", "项目文件已经不在原来的位置了。");
                    return;
                }

                var json = File.ReadAllText(path);
                var project = ProjectJson.Deserialize(json);
                if (project == null)
                {
                    await ShowMessage("打开失败", "项目文件内容不完整。");
                    return;
                }

                _project = project;
                _projectPath = path;
                _dirty = false;
                _selKind = TimelineItemKind.None;
                _selId = null;
                _undo.Clear();
                _redo.Clear();
                _playing = false;
                CancelProgressivePreview();
                try { _player.Source = null; } catch { }

                ApplyCachedMediaPaths();
                RefreshLibrary();
                RefreshTimeline();
                RefreshProperties();
                ShowWelcome(!HasTimelineContent());
                ShowHome(false);
                UpdateUndoButtons();
                UpdateStats();
                MarkDirty(false);
                _dirty = false;
                UpdateStats();
                RememberRecent(path);
                SetStatus("项目已打开：" + Path.GetFileName(path), false);
                // 先生成界面，缺缩略图/波形的素材在后台补齐，不再卡住打开项目。
                _ = EnsureMediaThumbsAsync();
                if (_project.Clips.Count > 0)
                    await RefreshPreviewAsync();
            }
            catch (Exception ex)
            {
                await ShowMessage("打开失败", ex.Message);
            }
        }

        private static string WaveCachePath(MediaItem media)
        {
            return Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(media.Path, ".wave2.png"));
        }

        private static string ThumbCachePath(MediaItem media)
        {
            return Path.Combine(Ffmpeg.CacheDir, Ffmpeg.CacheKey(media.Path, ".jpg"));
        }

        private static bool HasFile(string path)
        {
            try
            {
                return !string.IsNullOrWhiteSpace(path) && File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        // 打开项目时先认领已有缓存，避免每次打开都把整段 15 分钟音频重新解码一遍。
        private void ApplyCachedMediaPaths()
        {
            if (_project == null) return;
            foreach (var media in _project.Media)
            {
                try
                {
                    string thumb = ThumbCachePath(media);
                    string wave = WaveCachePath(media);

                    if (media.Kind == MediaKind.Audio)
                    {
                        if (HasFile(wave))
                        {
                            media.WavePath = wave;
                            media.ThumbPath = wave;
                        }
                    }
                    else
                    {
                        if (HasFile(thumb)) media.ThumbPath = thumb;
                        if (media.Kind == MediaKind.Video && media.HasAudio && HasFile(wave))
                            media.WavePath = wave;
                    }
                }
                catch { }
            }
        }

        private async Task EnsureMediaThumbsAsync()
        {
            var project = _project;
            if (project == null) return;
            bool changed = false;

            foreach (var media in project.Media)
            {
                try
                {
                    if (media.Kind == MediaKind.Audio)
                    {
                        string wave = WaveCachePath(media);
                        if (!HasFile(wave))
                        {
                            if (await Ffmpeg.MakeWaveAsync(media.Path, wave)) changed = true;
                        }
                        if (HasFile(wave))
                        {
                            media.WavePath = wave;
                            media.ThumbPath = wave;
                            changed = true;
                        }
                    }
                    else
                    {
                        if (!HasFile(media.ThumbPath))
                        {
                            string thumb = ThumbCachePath(media);
                            if (HasFile(thumb))
                            {
                                media.ThumbPath = thumb;
                                changed = true;
                            }
                            else if (await Ffmpeg.MakeThumbAsync(media.Path, media.Kind, media.Duration, thumb))
                            {
                                media.ThumbPath = thumb;
                                changed = true;
                            }
                        }

                        // 带音频的视频也只需要生成一次波形，之后直接复用缓存。
                        if (media.Kind == MediaKind.Video && media.HasAudio && !HasFile(media.WavePath))
                        {
                            string wave = WaveCachePath(media);
                            if (HasFile(wave))
                            {
                                media.WavePath = wave;
                                changed = true;
                            }
                            else if (await Ffmpeg.MakeWaveAsync(media.Path, wave))
                            {
                                media.WavePath = wave;
                                changed = true;
                            }
                        }
                    }
                }
                catch { }
            }

            if (changed && ReferenceEquals(_project, project))
            {
                RefreshLibrary();
                RefreshTimeline();
            }
        }

        private async void Save_Click(object sender, RoutedEventArgs e) => await SaveProjectAsync();

        private async Task<bool> SaveProjectAsync()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_projectPath))
                {
                    var picker = new FileSavePicker
                    {
                        SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                        SuggestedFileName = SafeFileName(_project.Name)
                    };
                    picker.FileTypeChoices.Add("聚合剪辑项目", new List<string> { ".doujian" });
                    InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                    var file = await picker.PickSaveFileAsync();
                    if (file == null) return false;
                    _projectPath = file.Path;
                }

                File.WriteAllText(_projectPath, ProjectJson.Serialize(_project));
                _dirty = false;
                RememberRecent(_projectPath);
                UpdateStats();
                SetStatus("项目已保存：" + Path.GetFileName(_projectPath), false);
                return true;
            }
            catch (Exception ex)
            {
                await ShowMessage("保存失败", ex.Message);
                return false;
            }
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "我的聚合剪辑项目";
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        private async void Sample_Click(object sender, RoutedEventArgs e) => await LoadSampleProjectAsync();

        private async Task LoadSampleProjectAsync()
        {
            try
            {
                if (!await ConfirmLeaveProjectAsync("载入示例", "当前项目还没保存，要先保存再载入示例吗？")) return;

                ShowHome(false);
                string dir = Path.Combine(AppContext.BaseDirectory, "samples");
                string video = Path.Combine(dir, "sample.mp4");
                string image = Path.Combine(dir, "sample.png");
                string music = Path.Combine(dir, "sample.m4a");
                if (!File.Exists(video))
                {
                    await ShowMessage("示例素材不见了", "请确认 samples 文件夹和聚合剪辑.exe 在同一个目录。");
                    return;
                }

                _project = new Project { Name = "我的第一支视频", Aspect = "16:9", Fps = 30 };
                _projectPath = null;
                _selKind = TimelineItemKind.None;
                _selId = null;

                var vm = await ImportPathAsync(video);
                if (File.Exists(image)) await ImportPathAsync(image);
                if (File.Exists(music)) await ImportPathAsync(music);

                if (vm != null)
                {
                    var clip = new Clip { MediaId = vm.Id, Duration = Math.Min(Math.Max(3, vm.Duration), 8), Filter = "原图" };
                    _project.Clips.Add(clip);
                    _project.Layout();
                    _project.Texts.Add(new TextItem
                    {
                        Text = "聚合剪辑 · 新手也能剪视频",
                        Start = 0,
                        Duration = 3.2,
                        FontSize = 76,
                        VAlign = TextVAlign.Middle,
                        Anim = TextAnim.Fade
                    });
                    _project.Texts.Add(new TextItem
                    {
                        Text = "把素材拖进来，三步就能导出",
                        Start = 3.2,
                        Duration = 3,
                        FontSize = 46,
                        VAlign = TextVAlign.Bottom,
                        Anim = TextAnim.SlideUp
                    });

                    var audio = _project.Media.FirstOrDefault(m => m.Kind == MediaKind.Audio);
                    if (audio != null)
                    {
                        _project.Musics.Add(new MusicItem
                        {
                            MediaId = audio.Id,
                            Start = 0,
                            Duration = Math.Min(8, Math.Max(3, audio.Duration)),
                            Volume = 0.28
                        });
                    }
                }

                _undo.Clear();
                _redo.Clear();
                _dirty = true;
                RefreshLibrary();
                RefreshTimeline();
                RefreshProperties();
                ShowWelcome(false);
                UpdateUndoButtons();
                UpdateStats();
                await RefreshPreviewAsync();
                SetStatus("示例项目已载入，可以直接播放或导出", false);
            }
            catch (Exception ex)
            {
                await ShowMessage("示例载入失败", ex.Message);
            }
        }

        private async void OneClick_Click(object sender, RoutedEventArgs e)
        {
            if (_project.Clips.Count == 0)
            {
                await LoadSampleProjectAsync();
                return;
            }

            PushUndo();
            if (_project.Texts.Count == 0)
            {
                _project.Texts.Add(new TextItem
                {
                    Text = _project.Name,
                    Start = 0,
                    Duration = 3,
                    FontSize = 70,
                    VAlign = TextVAlign.Middle,
                    Anim = TextAnim.Fade
                });
            }
            var audio = _project.Media.FirstOrDefault(m => m.Kind == MediaKind.Audio);
            if (_project.Musics.Count == 0 && audio != null)
            {
                _project.Musics.Add(new MusicItem
                {
                    MediaId = audio.Id,
                    Start = 0,
                    Duration = Math.Min(15, Math.Max(3, _project.Duration)),
                    Volume = 0.28
                });
            }
            RefreshTimeline();
            RefreshProperties();
            MarkDirty();
            await RefreshPreviewAsync();
            SetStatus("一键成片完成，可以导出啦", false);
        }

        // ---------- 导出 ----------

        private async void Export_Click(object sender, RoutedEventArgs e) => await ExportAsync();

        private async Task ExportAsync()
        {
            if (!HasTimelineContent())
            {
                await ShowMessage("还没有内容", "先把视频、图片或音乐放到时间线，再导出。");
                return;
            }

            var qualityCombo = new ComboBox
            {
                Header = "清晰度",
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            qualityCombo.Items.Add("高清 1080P");
            qualityCombo.Items.Add("标准 720P");
            qualityCombo.Items.Add("压缩 小文件");
            qualityCombo.SelectedIndex = 1;
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(qualityCombo);
            panel.Children.Add(new TextBlock
            {
                Text = "高清适合收藏，标准适合发群，压缩适合网络传输。",
                FontSize = 11,
                Foreground = GetBrush("MutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });

            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.RequestedTheme,
                Title = "导出视频",
                Content = panel,
                PrimaryButtonText = "选择位置并导出",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            try
            {
                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.VideosLibrary,
                    SuggestedFileName = SafeFileName(_project.Name)
                };
                picker.FileTypeChoices.Add("MP4 视频", new List<string> { ".mp4" });
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                var file = await picker.PickSaveFileAsync();
                if (file == null) return;

                int quality = qualityCombo.SelectedIndex;
                await RunExportAsync(file.Path, quality);
            }
            catch (Exception ex)
            {
                await ShowMessage("导出失败", ex.Message);
            }
        }

        private async Task RunExportAsync(string path, int quality)
        {
            ExportOverlay.Visibility = Visibility.Visible;
            ExportTitle.Text = "正在导出视频";
            ExportStage.Text = "准备开始…";
            ExportProgress.Value = 0;
            ExportPercent.Text = "0%";
            ExportCancelButton.Visibility = Visibility.Visible;
            ExportCloseButton.Visibility = Visibility.Collapsed;
            _exporting = true;
            _exportCts = new CancellationTokenSource();
            var ct = _exportCts.Token;

            try
            {
                var settings = new RenderSettings
                {
                    ShortSide = quality == 0 ? 1080 : quality == 2 ? 540 : 720,
                    Fps = _project.Fps,
                    Quality = quality == 0 ? "高清" : quality == 2 ? "压缩" : "标准",
                    Preview = false
                };

                await RenderEngine.RenderAsync(_project.Clone(), path, settings, (pct, stage) =>
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        ExportProgress.Value = pct;
                        ExportPercent.Text = $"{pct}%";
                        ExportStage.Text = stage;
                    });
                }, ct);

                _lastExportPath = path;
                ExportTitle.Text = "导出完成";
                ExportStage.Text = path;
                ExportProgress.Value = 100;
                ExportPercent.Text = "100%";
                ExportCancelButton.Visibility = Visibility.Collapsed;
                ExportCloseButton.Visibility = Visibility.Visible;
                SetStatus("导出完成：" + Path.GetFileName(path), false);
            }
            catch (OperationCanceledException)
            {
                ExportTitle.Text = "已取消导出";
                ExportStage.Text = "没有生成完整视频。";
                ExportProgress.Value = 0;
                ExportPercent.Text = "";
                ExportCancelButton.Visibility = Visibility.Collapsed;
                ExportCloseButton.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                ExportTitle.Text = "导出失败";
                ExportStage.Text = ex.Message;
                ExportCancelButton.Visibility = Visibility.Collapsed;
                ExportCloseButton.Visibility = Visibility.Visible;
            }
            finally
            {
                _exporting = false;
            }
        }

        private void ExportCancel_Click(object sender, RoutedEventArgs e)
        {
            if (!_exporting) return;
            try { _exportCts?.Cancel(); } catch { }
            ExportStage.Text = "正在取消…";
        }

        private void ExportClose_Click(object sender, RoutedEventArgs e)
        {
            ExportOverlay.Visibility = Visibility.Collapsed;
        }

        // ---------- 工具 / 教程 ----------

        private async void Tutorial_Click(object sender, RoutedEventArgs e)
        {
            var text = new TextBlock
            {
                Text = "三步剪出第一支片子\n\n" +
                       "1. 导入：点左边“视频/图片”或“导入音乐”，也可以把文件直接拖进窗口。\n" +
                       "2. 添加：双击素材卡片，或者把视频拖进窗口，素材会加到下面的时间线。\n" +
                       "3. 导出：点右上角“导出视频”，选清晰度和保存位置。\n\n" +
                       "时间线小技巧\n" +
                       "· 点片段选中，右边可以改滤镜、音量、文字样式。\n" +
                       "· 文字和音乐可以直接拖动，改变出现时间。\n" +
                       "· 把播放头移到片段中间，点“分割”可以切成两段。\n" +
                       "· 鼠标滚轮按住 Ctrl 可以缩放时间线。\n\n" +
                       "快捷键\n" +
                       "空格 播放/暂停　Delete 删除　Ctrl+Z 撤销　Ctrl+Y 重做\n" +
                       "Ctrl+N 新建　Ctrl+O 打开　Ctrl+S 保存　Ctrl+E 导出",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 23,
                Foreground = GetBrush("TextBrush")
            };
            var scroll = new ScrollViewer
            {
                Content = text,
                MaxHeight = 460,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            await new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.RequestedTheme,
                Title = "聚合剪辑新手教程",
                Content = scroll,
                CloseButtonText = "开始剪辑"
            }.ShowAsync();
        }

        private async void Toolbox_Click(object sender, RoutedEventArgs e)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(new TextBlock
            {
                Text = "不用打开别的软件，常用小工具都在这里。",
                FontSize = 12,
                Foreground = GetBrush("MutedBrush"),
                TextWrapping = TextWrapping.Wrap
            });

            var tools = new (string Title, string Desc, string Action)[]
            {
                ("提取音频", "把视频里的声音存成 m4a", "extract"),
                ("压缩视频", "把大视频压小，方便发送", "compress"),
                ("视频转 GIF", "取前 5 秒做成动图", "gif")
            };
            foreach (var tool in tools)
            {
                var button = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(14, 10, 14, 10)
                };
                button.Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = tool.Title, FontSize = 13, FontWeight = FontWeights.SemiBold },
                        new TextBlock { Text = tool.Desc, FontSize = 10, Foreground = GetBrush("MutedBrush") }
                    }
                };
                string action = tool.Action;
                button.Click += async (_, __) => await RunToolAsync(action);
                panel.Children.Add(button);
            }

            await new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.RequestedTheme,
                Title = "百宝箱",
                Content = panel,
                CloseButtonText = "关闭"
            }.ShowAsync();
        }

        private async Task RunToolAsync(string action)
        {
            try
            {
                var inputPicker = new FileOpenPicker { ViewMode = PickerViewMode.List };
                inputPicker.FileTypeFilter.Add(".mp4");
                inputPicker.FileTypeFilter.Add(".mov");
                inputPicker.FileTypeFilter.Add(".mkv");
                inputPicker.FileTypeFilter.Add(".avi");
                InitializeWithWindow.Initialize(inputPicker, WindowNative.GetWindowHandle(this));
                var input = await inputPicker.PickSingleFileAsync();
                if (input == null) return;

                var savePicker = new FileSavePicker
                {
                    SuggestedFileName = Path.GetFileNameWithoutExtension(input.Name) + "_" + action
                };
                if (action == "extract")
                    savePicker.FileTypeChoices.Add("M4A 音频", new List<string> { ".m4a" });
                else if (action == "gif")
                    savePicker.FileTypeChoices.Add("GIF 动图", new List<string> { ".gif" });
                else
                    savePicker.FileTypeChoices.Add("MP4 视频", new List<string> { ".mp4" });
                InitializeWithWindow.Initialize(savePicker, WindowNative.GetWindowHandle(this));
                var output = await savePicker.PickSaveFileAsync();
                if (output == null) return;

                var args = new List<string> { "-y", "-hide_banner", "-i", input.Path };
                if (action == "extract")
                {
                    args.AddRange(new[] { "-vn", "-c:a", "aac", "-b:a", "192k", output.Path });
                }
                else if (action == "gif")
                {
                    args.AddRange(new[] { "-t", "5", "-vf", "fps=12,scale=640:-1:flags=lanczos", output.Path });
                }
                else
                {
                    args.AddRange(new[] { "-vf", "scale=-2:720", "-c:v", "libx264", "-crf", "26", "-preset", "veryfast", "-c:a", "aac", "-b:a", "128k", output.Path });
                }

                SetStatus("正在处理：" + input.Name, false);
                var result = await Ffmpeg.RunAsync(args);
                if (result.Ok)
                    SetStatus("处理完成：" + Path.GetFileName(output.Path), false);
                else
                    await ShowMessage("处理失败", result.Tail());
            }
            catch (Exception ex)
            {
                await ShowMessage("工具运行失败", ex.Message);
            }
        }

        // ---------- 撤销 / 脏状态 ----------

        private void MarkDirty(bool preview = true)
        {
            _dirty = true;
            SaveStateText.Text = "未保存";
            UpdateUndoButtons();
            if (preview) SchedulePreview();
        }

        private void PushUndo()
        {
            try
            {
                _undo.Push(ProjectJson.Serialize(_project));
                while (_undo.Count > 30)
                {
                    var arr = _undo.ToArray();
                    _undo.Clear();
                    for (int i = 0; i < arr.Length - 1; i++) _undo.Push(arr[arr.Length - 2 - i]);
                }
            }
            catch { }
            _redo.Clear();
            UpdateUndoButtons();
        }

        private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
        private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

        private void Undo()
        {
            if (_undo.Count == 0) return;
            try
            {
                _redo.Push(ProjectJson.Serialize(_project));
                _project = ProjectJson.Deserialize(_undo.Pop());
                _selKind = TimelineItemKind.None;
                _selId = null;
                RefreshLibrary();
                RefreshTimeline();
                RefreshProperties();
                ShowWelcome(!HasTimelineContent());
                MarkDirty();
                UpdateUndoButtons();
            }
            catch { }
        }

        private void Redo()
        {
            if (_redo.Count == 0) return;
            try
            {
                _undo.Push(ProjectJson.Serialize(_project));
                _project = ProjectJson.Deserialize(_redo.Pop());
                _selKind = TimelineItemKind.None;
                _selId = null;
                RefreshLibrary();
                RefreshTimeline();
                RefreshProperties();
                ShowWelcome(!HasTimelineContent());
                MarkDirty();
                UpdateUndoButtons();
            }
            catch { }
        }

        private void UpdateUndoButtons()
        {
            bool canUndo = _undo.Count > 0;
            bool canRedo = _redo.Count > 0;
            if (UndoMenuItem != null) UndoMenuItem.IsEnabled = canUndo;
            if (RedoMenuItem != null) RedoMenuItem.IsEnabled = canRedo;
            if (UndoButton != null) UndoButton.IsEnabled = canUndo;
            if (RedoButton != null) RedoButton.IsEnabled = canRedo;
        }

        private async Task ShowMessage(string title, string message)
        {
            try
            {
                await new ContentDialog
                {
                    XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.RequestedTheme,
                    Title = title,
                    Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    CloseButtonText = "知道了"
                }.ShowAsync();
            }
            catch { }
        }
    }
}








