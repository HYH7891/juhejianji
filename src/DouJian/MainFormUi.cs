using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace DouJian
{
    public partial class MainForm
    {
        private void BuildUi()
        {
            var root = new MicaTablePanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = Color.Transparent,
                GlassAlpha = 0,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 284));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

            root.Controls.Add(BuildHeader(), 0, 0);
            root.Controls.Add(BuildBody(), 0, 1);
            root.Controls.Add(BuildTimeline(), 0, 2);
            root.Controls.Add(BuildStatusBar(), 0, 3);
            Controls.Add(root);

            _toast = new Label
            {
                Visible = false,
                BackColor = Color.FromArgb(242, 30, 38, 55),
                ForeColor = Color.White,
                Font = Theme.Font(9f),
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(220, 36)
            };
            Controls.Add(_toast);
            _toast.BringToFront();
        }

        private Panel BuildHeader()
        {
            var header = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 118 };
            header.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            var logo = new LogoBox { Location = new Point(18, 13) };
            var title = new Label
            {
                Text = "聚合剪辑",
                Font = Theme.Font(15f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(66, 8)
            };
            var sub = new Label
            {
                Text = "新手也能剪出视频",
                Font = Theme.Font(8.2f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(67, 34)
            };
            var divider = new Panel { BackColor = Theme.Border, Location = new Point(192, 18), Size = new Size(1, 28) };
            _projectNameLabel = new Label
            {
                Text = "我的第一支视频",
                Font = Theme.Font(9.5f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(208, 16),
                Size = new Size(340, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            _saveStateLabel = new Label
            {
                Text = "新项目",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(210, 38)
            };

            var right = new MicaFlowPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent,
                GlassAlpha = 118,
                Padding = new Padding(0, 13, 18, 0)
            };

            _exportBtn = new UiButton { Kind = UiButtonKind.Primary, Text = "导出视频", Size = new Size(108, 38), Font = Theme.Font(9.8f, FontStyle.Bold), Margin = new Padding(4, 0, 0, 0) };
            _exportBtn.Click += (s, e) => OpenExportDialog();
            var quick = new UiButton { Kind = UiButtonKind.Soft, Text = "✨ 一键成片", Size = new Size(108, 38), ForeColor = Theme.Gold, Margin = new Padding(4, 0, 0, 0) };
            quick.Click += (s, e) => QuickMovie();
            var tools = new UiButton { Kind = UiButtonKind.Ghost, Text = "百宝箱", Size = new Size(74, 34), Margin = new Padding(4, 2, 0, 0) };
            tools.Click += (s, e) => OpenTools();
            var help = new UiButton { Kind = UiButtonKind.Ghost, Text = "教程", Size = new Size(60, 34), Margin = new Padding(4, 2, 0, 0) };
            help.Click += (s, e) => OpenHelp();
            var save = new UiButton { Kind = UiButtonKind.Ghost, Text = "保存", Size = new Size(60, 34), Margin = new Padding(4, 2, 0, 0) };
            save.Click += (s, e) => SaveProject();
            var open = new UiButton { Kind = UiButtonKind.Ghost, Text = "打开", Size = new Size(60, 34), Margin = new Padding(4, 2, 0, 0) };
            open.Click += (s, e) => OpenProject();
            var create = new UiButton { Kind = UiButtonKind.Ghost, Text = "新建", Size = new Size(60, 34), Margin = new Padding(4, 2, 0, 0) };
            create.Click += (s, e) => NewProject();
            _redoBtn = new UiButton { Kind = UiButtonKind.Ghost, Text = "↷", Size = new Size(32, 32), Font = Theme.Font(12f), Margin = new Padding(2, 3, 0, 0) };
            _redoBtn.Click += (s, e) => Redo();
            _undoBtn = new UiButton { Kind = UiButtonKind.Ghost, Text = "↶", Size = new Size(32, 32), Font = Theme.Font(12f), Margin = new Padding(8, 3, 0, 0) };
            _undoBtn.Click += (s, e) => Undo();

            right.Controls.Add(_exportBtn);
            right.Controls.Add(quick);
            right.Controls.Add(tools);
            right.Controls.Add(help);
            right.Controls.Add(save);
            right.Controls.Add(open);
            right.Controls.Add(create);
            right.Controls.Add(_redoBtn);
            right.Controls.Add(_undoBtn);

            header.Controls.Add(logo);
            header.Controls.Add(title);
            header.Controls.Add(sub);
            header.Controls.Add(divider);
            header.Controls.Add(_projectNameLabel);
            header.Controls.Add(_saveStateLabel);
            header.Controls.Add(right);

            header.Resize += (s, e) =>
            {
                bool wide = header.Width >= 1320;
                _projectNameLabel.Visible = wide;
                _saveStateLabel.Visible = wide;
            };

            var tip = new ToolTip();
            tip.SetToolTip(_undoBtn, "撤销 (Ctrl+Z)");
            tip.SetToolTip(_redoBtn, "重做 (Ctrl+Y)");
            tip.SetToolTip(save, "保存项目 (Ctrl+S)");
            tip.SetToolTip(open, "打开项目 (Ctrl+O)");
            tip.SetToolTip(create, "新建项目 (Ctrl+N)");
            tip.SetToolTip(_exportBtn, "导出视频 (Ctrl+E)");
            tip.SetToolTip(quick, "用素材库自动生成一支成片");
            return header;
        }

        private Control BuildBody()
        {
            var body = new MicaTablePanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent,
                GlassAlpha = 32,
                Padding = new Padding(10, 10, 10, 8),
                Margin = new Padding(0)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 318));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            _leftPanel = BuildLeftPanel();
            _leftPanel.Margin = new Padding(0, 0, 8, 0);
            _centerPanel = BuildCenterPanel();
            _centerPanel.Margin = new Padding(0);
            var right = BuildRightPanel();
            right.Margin = new Padding(8, 0, 0, 0);

            body.Controls.Add(_leftPanel, 0, 0);
            body.Controls.Add(_centerPanel, 1, 0);
            body.Controls.Add(right, 2, 0);
            return body;
        }

        private Panel BuildLeftPanel()
        {
            var panel = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 206 };
            var title = new Label
            {
                Text = "素材库",
                Font = Theme.Font(10.5f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(14, 14)
            };
            _libCountLabel = new Label
            {
                Text = "0 个素材",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(190, 16),
                Size = new Size(94, 18)
            };
            _importVisualBtn = new UiButton { Kind = UiButtonKind.Soft, Text = "＋ 视频/图片", Size = new Size(132, 36), Location = new Point(12, 44), Font = Theme.Font(8.5f) };
            _importVisualBtn.Click += (s, e) => ImportFilesDialog("视频和图片|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif");
            _importAudioBtn = new UiButton { Kind = UiButtonKind.Ghost, Text = "♫ 导入音乐", Size = new Size(130, 36), Location = new Point(150, 44), Font = Theme.Font(8.5f) };
            _importAudioBtn.Click += (s, e) => ImportFilesDialog("音频文件|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg");
            var hint = new Label
            {
                Text = "支持 MP4 / MOV / 图片 / MP3",
                Font = Theme.Font(7.5f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(14, 86)
            };
            _libraryFlow = new MicaFlowPanel
            {
                Location = new Point(8, 108),
                Size = new Size(284, 360),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
                BackColor = Color.Transparent,
                GlassAlpha = 206,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(4, 2, 4, 4),
                Margin = new Padding(0)
            };

            panel.Controls.Add(title);
            panel.Controls.Add(_libCountLabel);
            panel.Controls.Add(_importVisualBtn);
            panel.Controls.Add(_importAudioBtn);
            panel.Controls.Add(hint);
            panel.Controls.Add(_libraryFlow);
            panel.Resize += (s, e) =>
            {
                int inner = panel.ClientSize.Width - 24;
                _importVisualBtn.Width = (inner - 8) / 2;
                _importAudioBtn.Left = 12 + _importVisualBtn.Width + 8;
                _importAudioBtn.Width = inner - _importVisualBtn.Width - 8;
                _libCountLabel.Left = panel.ClientSize.Width - 106;
                _libraryFlow.SetBounds(8, 108, panel.ClientSize.Width - 16, Math.Max(60, panel.ClientSize.Height - 116));
            };
            return panel;
        }

        private Panel BuildCenterPanel()
        {
            var panel = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 26, Padding = new Padding(12, 8, 12, 0) };
            _centerArea = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 26 };
            _transport = BuildTransport();
            _transport.Dock = DockStyle.Bottom;

            _stageFrame = new Panel
            {
                BackColor = Color.FromArgb(36, 44, 60),
                Padding = new Padding(1),
                Size = new Size(640, 360)
            };
            _stageHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.Black };
            _preview = new PreviewPlayer { Dock = DockStyle.Fill };
            _stageHost.Controls.Add(_preview);
            _stageFrame.Controls.Add(_stageHost);

            BuildWelcome();
            BuildLoading();
            BuildError();
            _previewBadge = new UiButton
            {
                Kind = UiButtonKind.Soft,
                Text = "● 预览待更新",
                Size = new Size(126, 26),
                Font = Theme.Font(7.8f, FontStyle.Bold),
                Visible = false,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _previewBadge.Click += async (s, e) => await RefreshPreviewAsync(true);
            _stageFrame.Controls.Add(_previewBadge);
            _previewBadge.BringToFront();

            _centerArea.Controls.Add(_stageFrame);
            panel.Controls.Add(_centerArea);
            panel.Controls.Add(_transport);
            panel.Resize += (s, e) => { LayoutStage(); LayoutWelcome(); LayoutLoading(); };
            return panel;
        }

        private void BuildWelcome()
        {
            _welcome = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg2 };
            _welcome.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new LinearGradientBrush(_welcome.ClientRectangle,
                    Color.FromArgb(11, 14, 21), Color.FromArgb(17, 24, 39), 90f))
                    g.FillRectangle(b, _welcome.ClientRectangle);
                using (var glow = new SolidBrush(Color.FromArgb(22, 91, 140, 255)))
                    g.FillEllipse(glow, _welcome.Width / 2 - 220, -120, 440, 300);
                using (var glow2 = new SolidBrush(Color.FromArgb(12, 118, 92, 255)))
                    g.FillEllipse(glow2, _welcome.Width / 2 - 80, _welcome.Height - 170, 380, 260);
            };
            _welcomeEmoji = new Label
            {
                Text = "🎬",
                Font = new Font("Segoe UI Emoji", 30f),
                ForeColor = Color.White,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(620, 54)
            };
            _welcomeTitle = new Label
            {
                Text = "把素材拖进来，开始剪辑",
                Font = Theme.Font(20f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(700, 38)
            };
            _welcomeSub = new Label
            {
                Text = "不用学教程，三步就能做出第一支视频",
                Font = Theme.Font(9f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(700, 24)
            };
            _step1 = new UiButton { Kind = UiButtonKind.Soft, Text = "① 导入素材", Size = new Size(164, 36), Font = Theme.Font(8.5f) };
            _step1.Click += (s, e) => ImportFilesDialog();
            _step2 = new UiButton { Kind = UiButtonKind.Soft, Text = "② 放到时间线", Size = new Size(164, 36), Font = Theme.Font(8.5f) };
            _step2.Click += (s, e) =>
            {
                var media = _project.Media.FirstOrDefault(m => m.Kind == MediaKind.Video || m.Kind == MediaKind.Image);
                if (media == null) { ImportFilesDialog(); return; }
                AddMediaToTimeline(media);
            };
            _step3 = new UiButton { Kind = UiButtonKind.Soft, Text = "③ 导出视频", Size = new Size(164, 36), Font = Theme.Font(8.5f) };
            _step3.Click += (s, e) => OpenExportDialog();
            _welcomeImport = new UiButton { Kind = UiButtonKind.Primary, Text = "＋ 导入视频 / 图片", Size = new Size(178, 42), Font = Theme.Font(9.5f, FontStyle.Bold) };
            _welcomeImport.Click += (s, e) => ImportFilesDialog();
            _welcomeSample = new UiButton { Kind = UiButtonKind.Soft, Text = "载入示例", Size = new Size(116, 42), Font = Theme.Font(9f) };
            _welcomeSample.Click += async (s, e) => await LoadSamplesAsync();
            _welcomeHelp = new UiButton { Kind = UiButtonKind.Ghost, Text = "看教程", Size = new Size(100, 42), Font = Theme.Font(9f) };
            _welcomeHelp.Click += (s, e) => OpenHelp();
            _welcomeHint = new Label
            {
                Text = "也可以直接把文件拖进窗口 · 所有处理都在你的电脑上完成",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(700, 20)
            };
            _welcome.Controls.AddRange(new Control[]
            {
                _welcomeEmoji, _welcomeTitle, _welcomeSub, _step1, _step2, _step3,
                _welcomeImport, _welcomeSample, _welcomeHelp, _welcomeHint
            });
            _stageFrame.Controls.Add(_welcome);
            _welcome.BringToFront();
        }

        private void BuildLoading()
        {
            _loadingPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(11, 14, 20), Visible = false };
            _loadingTitle = new Label
            {
                Text = "正在生成预览…",
                Font = Theme.Font(14f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(400, 30)
            };
            _loadingStage = new Label
            {
                Text = "准备开始",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(400, 22)
            };
            _loadingProgress = new ProgressBarEx { Size = new Size(300, 8) };
            _loadingPercent = new Label
            {
                Text = "0%",
                Font = Theme.Font(11f, FontStyle.Bold),
                ForeColor = Theme.Accent,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(400, 22)
            };
            _loadingPanel.Controls.Add(_loadingTitle);
            _loadingPanel.Controls.Add(_loadingStage);
            _loadingPanel.Controls.Add(_loadingProgress);
            _loadingPanel.Controls.Add(_loadingPercent);
            _stageFrame.Controls.Add(_loadingPanel);
        }

        private void BuildError()
        {
            _errorPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(11, 14, 20), Visible = false };
            _errorLabel = new Label
            {
                Text = "预览生成失败",
                Font = Theme.Font(9f),
                ForeColor = Theme.Danger,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoSize = false,
                Size = new Size(520, 80)
            };
            var retry = new UiButton { Kind = UiButtonKind.Soft, Text = "重试一次", Size = new Size(110, 36) };
            retry.Click += async (s, e) => await RefreshPreviewAsync(true);
            var help = new UiButton { Kind = UiButtonKind.Ghost, Text = "查看教程", Size = new Size(100, 36) };
            help.Click += (s, e) => OpenHelp();
            _errorPanel.Controls.Add(_errorLabel);
            _errorPanel.Controls.Add(retry);
            _errorPanel.Controls.Add(help);
            _errorPanel.Tag = new[] { retry, help };
            _stageFrame.Controls.Add(_errorPanel);
        }

        private Panel BuildTransport()
        {
            var bar = new MicaPanel { Height = 56, BackColor = Color.Transparent, GlassAlpha = 26, Padding = new Padding(2, 6, 2, 4) };
            var table = new MicaTablePanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 6,
                RowCount = 1,
                BackColor = Color.Transparent,
                GlassAlpha = 26,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            _playBtn = new UiButton { Kind = UiButtonKind.Primary, Text = "▶", Size = new Size(40, 40), Radius = 20, Font = Theme.Font(12f, FontStyle.Bold), Anchor = AnchorStyles.Left };
            _playBtn.Click += (s, e) => TogglePlay();
            _timeLabel = new Label
            {
                Text = "00:00 / 00:00",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft,
                Dock = DockStyle.Fill,
                AutoEllipsis = true
            };
            _seekSlider = new SliderEx { Minimum = 0, Maximum = 1000, Value = 0, Dock = DockStyle.Fill, Margin = new Padding(4, 14, 4, 8) };
            _seekSlider.ValueChanged += (s, e) =>
            {
                if (_suppressSeek) return;
                double total = _project.Duration;
                if (total <= 0.01) return;
                double t = _seekSlider.Value / 1000.0 * total;
                _timeline.SetPlayhead(t, false);
                if (_preview.HasMedia && !_previewDirty)
                    _preview.Seek(Math.Min(t, Math.Max(0, _preview.Duration - 0.05)));
                UpdateTimeLabels();
            };

            var volPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Margin = new Padding(0, 5, 0, 4) };
            _volumeIcon = new Label
            {
                Text = "🔊",
                Font = new Font("Segoe UI Emoji", 9f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(0, 8),
                Size = new Size(22, 20),
                TextAlign = ContentAlignment.MiddleCenter
            };
            _volumeSlider = new SliderEx { Minimum = 0, Maximum = 100, Value = 100, Location = new Point(22, 6), Size = new Size(104, 24) };
            _volumeSlider.ValueChanged += (s, e) =>
            {
                _preview.Volume = _volumeSlider.Value / 100.0;
                AppSettings.Data.PreviewVolume = _preview.Volume;
                AppSettings.Save();
            };
            volPanel.Controls.Add(_volumeIcon);
            volPanel.Controls.Add(_volumeSlider);

            _refreshBtn = new UiButton { Kind = UiButtonKind.Ghost, Text = "刷新预览", Size = new Size(78, 30), Font = Theme.Font(8f), Anchor = AnchorStyles.Left };
            _refreshBtn.Click += async (s, e) => await RefreshPreviewAsync(true);

            var autoPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 4) };
            var autoLabel = new Label
            {
                Text = "自动预览",
                Font = Theme.Font(7.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(0, 8),
                Size = new Size(56, 18)
            };
            _autoToggle = new ToggleSwitch { Location = new Point(54, 5), Size = new Size(38, 20) };
            _autoToggle.CheckedChanged += (s, e) =>
            {
                _autoPreview = _autoToggle.Checked;
                AppSettings.Data.AutoPreview = _autoPreview;
                AppSettings.Save();
                if (_autoPreview && _previewDirty) SchedulePreview(false);
            };
            autoPanel.Controls.Add(autoLabel);
            autoPanel.Controls.Add(_autoToggle);

            table.Controls.Add(_playBtn, 0, 0);
            table.Controls.Add(_timeLabel, 1, 0);
            table.Controls.Add(_seekSlider, 2, 0);
            table.Controls.Add(volPanel, 3, 0);
            table.Controls.Add(_refreshBtn, 4, 0);
            table.Controls.Add(autoPanel, 5, 0);
            bar.Controls.Add(table);
            return bar;
        }

        private Panel BuildRightPanel()
        {
            var panel = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 206 };
            var head = new MicaPanel { Dock = DockStyle.Top, Height = 46, BackColor = Color.Transparent, GlassAlpha = 206 };
            head.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, head.Height - 1, head.Width, head.Height - 1);
            };
            var title = new Label
            {
                Text = "属性",
                Font = Theme.Font(10.5f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(14, 13)
            };
            _propsTypeLabel = new Label
            {
                Text = "项目",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(210, 15),
                Size = new Size(94, 18)
            };
            head.Controls.Add(title);
            head.Controls.Add(_propsTypeLabel);

            _propsFlow = new MicaFlowPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                GlassAlpha = 206,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(12, 10, 6, 12)
            };
            panel.Controls.Add(_propsFlow);
            panel.Controls.Add(head);
            return panel;
        }

        private Panel BuildTimeline()
        {
            var wrap = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 168 };
            wrap.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, 0, wrap.Width, 0);
            };
            var toolbar = new MicaPanel { Dock = DockStyle.Top, Height = 42, BackColor = Color.Transparent, GlassAlpha = 168 };
            toolbar.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, toolbar.Height - 1, toolbar.Width, toolbar.Height - 1);
            };
            var left = new MicaFlowPanel
            {
                Dock = DockStyle.Left,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                GlassAlpha = 168,
                Padding = new Padding(8, 7, 0, 0)
            };
            var split = new UiButton { Kind = UiButtonKind.Ghost, Text = "✂ 分割", Size = new Size(70, 28), Font = Theme.Font(8.2f), Margin = new Padding(0, 0, 2, 0) };
            split.Click += (s, e) => SplitSelected();
            var del = new UiButton { Kind = UiButtonKind.Ghost, Text = "删除", Size = new Size(56, 28), Font = Theme.Font(8.2f), Margin = new Padding(0, 0, 2, 0) };
            del.Click += (s, e) => DeleteSelected();
            var dup = new UiButton { Kind = UiButtonKind.Ghost, Text = "复制", Size = new Size(56, 28), Font = Theme.Font(8.2f), Margin = new Padding(0, 0, 10, 0) };
            dup.Click += (s, e) => DuplicateSelected();
            var addText = new UiButton { Kind = UiButtonKind.Soft, Text = "＋ 文字", Size = new Size(74, 28), Font = Theme.Font(8.2f), Margin = new Padding(0, 0, 2, 0) };
            addText.Click += (s, e) => AddTextAtPlayhead();
            var addMusic = new UiButton { Kind = UiButtonKind.Soft, Text = "♫ 音乐", Size = new Size(74, 28), Font = Theme.Font(8.2f), Margin = new Padding(0, 0, 10, 0) };
            addMusic.Click += (s, e) => AddMusicFromLibrary();
            var fade = new UiButton { Kind = UiButtonKind.Ghost, Text = "淡入淡出", Size = new Size(76, 28), Font = Theme.Font(8.2f) };
            fade.Click += (s, e) => ApplyAutoFade();
            left.Controls.Add(split);
            left.Controls.Add(del);
            left.Controls.Add(dup);
            left.Controls.Add(addText);
            left.Controls.Add(addMusic);
            left.Controls.Add(fade);

            var right = new MicaFlowPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                GlassAlpha = 168,
                Padding = new Padding(0, 8, 8, 0)
            };
            _zoomLabel = new Label
            {
                Text = "100%",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(42, 26),
                Margin = new Padding(2, 1, 2, 0)
            };
            var zoomOut = new UiButton { Kind = UiButtonKind.Ghost, Text = "－", Size = new Size(28, 26), Font = Theme.Font(10f), Margin = new Padding(0, 1, 0, 0) };
            var fit = new UiButton { Kind = UiButtonKind.Ghost, Text = "适应", Size = new Size(46, 26), Font = Theme.Font(7.8f), Margin = new Padding(2, 1, 0, 0) };
            var zoomIn = new UiButton { Kind = UiButtonKind.Ghost, Text = "＋", Size = new Size(28, 26), Font = Theme.Font(10f), Margin = new Padding(2, 1, 0, 0) };
            zoomIn.Click += (s, e) => { _timeline.ZoomIn(); UpdateZoomLabel(); };
            zoomOut.Click += (s, e) => { _timeline.ZoomOut(); UpdateZoomLabel(); };
            fit.Click += (s, e) => { _timeline.ZoomFit(); UpdateZoomLabel(); };
            right.Controls.Add(_zoomLabel);
            right.Controls.Add(zoomOut);
            right.Controls.Add(fit);
            right.Controls.Add(zoomIn);

            toolbar.Controls.Add(left);
            toolbar.Controls.Add(right);

            _timeline = new TimelinePanel { Dock = DockStyle.Fill };
            var body = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 168, Padding = new Padding(6, 2, 6, 4) };
            body.Controls.Add(_timeline);
            wrap.Controls.Add(body);
            wrap.Controls.Add(toolbar);
            return wrap;
        }

        private void UpdateZoomLabel()
        {
            if (_zoomLabel != null) _zoomLabel.Text = (int)Math.Round(_timeline.Zoom * 100) + "%";
        }

        private Panel BuildStatusBar()
        {
            var panel = new MicaPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, GlassAlpha = 96 };
            panel.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, 0, panel.Width, 0);
            };
            _statusLeft = new Label
            {
                Text = "正在准备…",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Dock = DockStyle.Left,
                Width = 620,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(14, 0, 0, 0)
            };
            _statusRight = new Label
            {
                Text = "",
                Font = Theme.Font(7.8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(0, 0, 14, 0)
            };
            panel.Controls.Add(_statusRight);
            panel.Controls.Add(_statusLeft);
            return panel;
        }

        private void LayoutStage()
        {
            if (_stageFrame == null || _centerArea == null) return;
            int availW = Math.Max(220, _centerArea.ClientSize.Width - 30);
            int availH = Math.Max(140, _centerArea.ClientSize.Height - 22);
            double r = _project.AspectRatio;
            int w = availW;
            int h = (int)Math.Round(w / r);
            if (h > availH)
            {
                h = availH;
                w = (int)Math.Round(h * r);
            }
            w = Math.Max(240, w);
            h = Math.Max(135, h);
            _stageFrame.Size = new Size(w, h);
            _stageFrame.Location = new Point((_centerArea.ClientSize.Width - w) / 2, Math.Max(6, (_centerArea.ClientSize.Height - h) / 2));
            if (_previewBadge != null)
                _previewBadge.Location = new Point(_stageFrame.ClientSize.Width - _previewBadge.Width - 10, 10);
            LayoutWelcome();
            LayoutLoading();
        }

        private void LayoutWelcome()
        {
            if (_welcome == null) return;
            int w = _welcome.ClientSize.Width;
            int h = _welcome.ClientSize.Height;
            if (w <= 20 || h <= 20) return;
            bool compact = h < 360;
            int top = compact ? 16 : Math.Max(24, h / 2 - 150);
            _welcomeEmoji.Visible = !compact;
            _welcomeEmoji.SetBounds((w - 620) / 2, top, 620, compact ? 0 : 52);
            int titleY = compact ? top : top + 52;
            _welcomeTitle.SetBounds((w - 700) / 2, titleY, 700, 36);
            _welcomeSub.SetBounds((w - 700) / 2, titleY + 36, 700, 22);
            int stepY = titleY + 68;
            int stepsW = 164 * 3 + 16 * 2;
            _step1.SetBounds((w - stepsW) / 2, stepY, 164, 34);
            _step2.SetBounds((w - stepsW) / 2 + 180, stepY, 164, 34);
            _step3.SetBounds((w - stepsW) / 2 + 360, stepY, 164, 34);
            int btnY = stepY + 48;
            int buttonsW = 178 + 12 + 116 + 10 + 100;
            int bx = (w - buttonsW) / 2;
            _welcomeImport.SetBounds(bx, btnY, 178, 40);
            _welcomeSample.SetBounds(bx + 190, btnY, 116, 40);
            _welcomeHelp.SetBounds(bx + 316, btnY, 100, 40);
            _welcomeHint.SetBounds((w - 700) / 2, btnY + 48, 700, 20);
        }

        private void LayoutLoading()
        {
            if (_loadingPanel != null)
            {
                int w = _loadingPanel.ClientSize.Width;
                int h = _loadingPanel.ClientSize.Height;
                _loadingTitle.SetBounds((w - 420) / 2, h / 2 - 92, 420, 30);
                _loadingStage.SetBounds((w - 420) / 2, h / 2 - 56, 420, 22);
                _loadingProgress.SetBounds((w - 300) / 2, h / 2 - 14, 300, 8);
                _loadingPercent.SetBounds((w - 420) / 2, h / 2 + 4, 420, 22);
            }
            if (_errorPanel != null)
            {
                int w = _errorPanel.ClientSize.Width;
                int h = _errorPanel.ClientSize.Height;
                _errorLabel.SetBounds((w - 540) / 2, h / 2 - 80, 540, 76);
                if (_errorPanel.Tag is Control[] controls)
                {
                    controls[0].Location = new Point(w / 2 - 115, h / 2 + 8);
                    controls[1].Location = new Point(w / 2 + 10, h / 2 + 8);
                }
            }
        }

        private void ShowWelcome(bool show)
        {
            if (_welcome == null) return;
            _welcome.Visible = show;
            if (show)
            {
                if (_loadingPanel != null) _loadingPanel.Visible = false;
                if (_errorPanel != null) _errorPanel.Visible = false;
                if (_stageHost != null) _stageHost.Visible = false;
                _welcome.BringToFront();
                _previewBadge.Visible = false;
            }
            else
            {
                bool blocked = (_loadingPanel != null && _loadingPanel.Visible)
                            || (_errorPanel != null && _errorPanel.Visible);
                if (!blocked && _stageHost != null) _stageHost.Visible = true;
            }
        }
    }
}
