using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DouJian
{
    public class ExportDialog : Form
    {
        private readonly Project _project;
        private readonly UiTextBox _nameBox;
        private readonly UiTextBox _dirBox;
        private readonly DarkComboBox _resCombo;
        private readonly DarkComboBox _fpsCombo;
        private readonly DarkComboBox _qualityCombo;
        private readonly ToggleSwitch _openFolder;
        private readonly Label _infoLabel;
        private readonly Panel _settingsPanel;
        private readonly Panel _progressPanel;
        private readonly Panel _successPanel;
        private readonly ProgressBarEx _progress;
        private readonly Label _stageLabel;
        private readonly Label _percentLabel;
        private readonly UiButton _startBtn;
        private readonly UiButton _cancelProgressBtn;
        private readonly Label _pathLabel;
        private CancellationTokenSource _cts;
        private bool _exporting;
        private string _exportedPath;

        public string ExportedPath => _exportedPath;

        public ExportDialog(Project project)
        {
            _project = project.Clone();
            _project.Layout();

            Text = "导出视频 · 聚合剪辑";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            ClientSize = new Size(560, 660);
            Font = Theme.Font(9f);

            var header = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Theme.Bg };
            header.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            var title = new Label
            {
                Text = "导出视频",
                Font = Theme.Font(17f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 16)
            };
            var sub = new Label
            {
                Text = "选好清晰度，点一下就开始合成",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(26, 47)
            };
            header.Controls.Add(title);
            header.Controls.Add(sub);

            _settingsPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(24, 14, 24, 0) };
            _progressPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false };
            _successPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false };

            // settings
            var l1 = MakeLabel("文件名", 14);
            _nameBox = new UiTextBox { Location = new Point(24, 38), Width = 512, Height = 40 };
            _nameBox.Text = SafeFileName(string.IsNullOrWhiteSpace(_project.Name) ? "我的视频" : _project.Name) + "_" + DateTime.Now.ToString("MMdd");
            _nameBox.TextChanged += (s, e) => UpdateInfo();

            var l2 = MakeLabel("保存位置", 96);
            _dirBox = new UiTextBox { Location = new Point(24, 120), Width = 396, Height = 40 };
            _dirBox.Text = AppSettings.DefaultExportDir;
            var browse = new UiButton { Kind = UiButtonKind.Soft, Text = "浏览…", Location = new Point(428, 120), Size = new Size(108, 40) };
            browse.Click += (s, e) => BrowseDir();

            var l3 = MakeLabel("清晰度", 178);
            _resCombo = new DarkComboBox { Location = new Point(24, 200), Width = 240 };
            _resCombo.Items.AddRange(new object[] { "1080P 高清", "720P 流畅", "480P 省空间" });
            _resCombo.SelectedIndex = 0;
            _resCombo.SelectedIndexChanged += (s, e) => UpdateInfo();

            var l4 = MakeLabel("帧率", 178);
            l4.Left = 296;
            _fpsCombo = new DarkComboBox { Location = new Point(296, 200), Width = 240 };
            _fpsCombo.Items.AddRange(new object[] { "30 帧 / 秒", "25 帧 / 秒", "60 帧 / 秒" });
            _fpsCombo.SelectedIndex = 0;

            var l5 = MakeLabel("画质", 246);
            _qualityCombo = new DarkComboBox { Location = new Point(24, 268), Width = 512 };
            _qualityCombo.Items.AddRange(new object[] { "高清（文件较大，推荐）", "标准（体积和画质平衡）", "压缩（文件更小）" });
            _qualityCombo.SelectedIndex = 0;

            var toggleRow = new Panel { Location = new Point(24, 318), Width = 512, Height = 30, BackColor = Theme.Bg };
            var toggleLabel = new Label
            {
                Text = "导出完成后打开文件夹",
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                Font = Theme.Font(9f),
                AutoSize = true,
                Location = new Point(0, 6)
            };
            _openFolder = new ToggleSwitch { Location = new Point(468, 3), Checked = true };
            toggleRow.Controls.Add(toggleLabel);
            toggleRow.Controls.Add(_openFolder);

            _infoLabel = new Label
            {
                Location = new Point(24, 360),
                Size = new Size(512, 24),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                Font = Theme.Font(8.5f),
                Text = ""
            };

            var tip = new Panel { Location = new Point(24, 396), Size = new Size(512, 74), BackColor = Theme.Panel };
            tip.Paint += (s, e) =>
            {
                Theme.FillRound(e.Graphics, Theme.Panel, new Rectangle(0, 0, tip.Width - 1, tip.Height - 1), 8);
                Theme.DrawRound(e.Graphics, Theme.BorderSoft, new Rectangle(0, 0, tip.Width - 1, tip.Height - 1), 8);
            };
            var tipText = new Label
            {
                Text = "小提示：导出时间大约是视频时长的 0.5～2 倍。\n这期间不要关闭窗口，进度条会一直陪着你。",
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                Font = Theme.Font(8.5f),
                Location = new Point(14, 14),
                Size = new Size(484, 46)
            };
            tip.Controls.Add(tipText);

            _settingsPanel.Controls.AddRange(new Control[]
            {
                l1, _nameBox, l2, _dirBox, browse, l3, _resCombo, l4, _fpsCombo, l5, _qualityCombo,
                toggleRow, _infoLabel, tip
            });

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 72, BackColor = Theme.Bg };
            _startBtn = new UiButton
            {
                Kind = UiButtonKind.Primary,
                Text = "开始导出",
                Size = new Size(140, 42),
                Location = new Point(396, 14),
                Font = Theme.Font(10f, FontStyle.Bold)
            };
            _startBtn.Click += async (s, e) => await StartExportAsync();
            var cancel = new UiButton
            {
                Kind = UiButtonKind.Ghost,
                Text = "取消",
                Size = new Size(80, 42),
                Location = new Point(306, 14)
            };
            cancel.Click += (s, e) => Close();
            bottom.Controls.Add(_startBtn);
            bottom.Controls.Add(cancel);

            // progress
            var progTitle = new Label
            {
                Text = "正在合成你的视频…",
                Font = Theme.Font(16f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 60)
            };
            _stageLabel = new Label
            {
                Text = "准备开始",
                Font = Theme.Font(9f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(24, 104),
                Size = new Size(512, 24)
            };
            _percentLabel = new Label
            {
                Text = "0%",
                Font = Theme.Font(30f, FontStyle.Bold),
                ForeColor = Theme.Accent,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 140)
            };
            _progress = new ProgressBarEx { Location = new Point(24, 206), Width = 512, Height = 12 };
            var hint = new Label
            {
                Text = "第一次导出会稍微慢一点，之后会快起来。\n请不要关闭聚合剪辑，也不要拔掉电源。",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(24, 238),
                Size = new Size(512, 50)
            };
            _cancelProgressBtn = new UiButton
            {
                Kind = UiButtonKind.Ghost,
                Text = "取消导出",
                Size = new Size(110, 38),
                Location = new Point(24, 320)
            };
            _cancelProgressBtn.Click += (s, e) =>
            {
                try { _cts?.Cancel(); } catch { }
                _stageLabel.Text = "正在取消…";
            };
            _progressPanel.Controls.AddRange(new Control[] { progTitle, _stageLabel, _percentLabel, _progress, hint, _cancelProgressBtn });

            // success
            var okIcon = new Label
            {
                Text = "✓",
                Font = Theme.Font(36f, FontStyle.Bold),
                ForeColor = Theme.Green,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 38)
            };
            var okTitle = new Label
            {
                Text = "导出成功！",
                Font = Theme.Font(20f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 100)
            };
            _pathLabel = new Label
            {
                Text = "",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(24, 146),
                Size = new Size(512, 44),
                AutoEllipsis = true
            };
            var openVideo = new UiButton { Kind = UiButtonKind.Primary, Text = "打开视频", Size = new Size(130, 42), Location = new Point(24, 220) };
            openVideo.Click += (s, e) => OpenPath(_exportedPath);
            var openDir = new UiButton { Kind = UiButtonKind.Soft, Text = "打开文件夹", Size = new Size(130, 42), Location = new Point(166, 220) };
            openDir.Click += (s, e) => OpenFolder(_exportedPath);
            var done = new UiButton { Kind = UiButtonKind.Ghost, Text = "完成", Size = new Size(100, 42), Location = new Point(308, 220) };
            done.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            _successPanel.Controls.AddRange(new Control[] { okIcon, okTitle, _pathLabel, openVideo, openDir, done });

            Controls.Add(_settingsPanel);
            Controls.Add(_progressPanel);
            Controls.Add(_successPanel);
            Controls.Add(bottom);
            Controls.Add(header);

            Shown += (s, e) => Mica.ApplyNative(this);
            FormClosing += OnClosing;
            UpdateInfo();
        }

        private static Label MakeLabel(string text, int y)
        {
            return new Label
            {
                Text = text,
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                Font = Theme.Font(8.5f),
                AutoSize = true,
                Location = new Point(24, y)
            };
        }

        private void UpdateInfo()
        {
            if (_infoLabel == null || _resCombo == null) return;
            int shortSide = _resCombo.SelectedIndex == 1 ? 720 : _resCombo.SelectedIndex == 2 ? 480 : 1080;
            var (w, h) = _project.CanvasSize(shortSide);
            int fps = _fpsCombo?.SelectedIndex == 2 ? 60 : _fpsCombo?.SelectedIndex == 1 ? 25 : 30;
            _infoLabel.Text = $"输出 {w}×{h} · {fps} 帧/秒 · 总时长 {TimeText.Short(_project.Duration)} · {_project.Clips.Count} 个片段";
        }

        private void BrowseDir()
        {
            using var dlg = new FolderBrowserDialog { Description = "选择导出文件夹", SelectedPath = _dirBox.Text };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                _dirBox.Text = dlg.SelectedPath;
        }

        private static string SafeFileName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "我的视频" : name.Trim();
        }

        private async Task StartExportAsync()
        {
            if (_exporting) return;
            string name = SafeFileName(_nameBox.Text);
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "给视频起个名字吧。", "还差一点点", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string dir = _dirBox.Text.Trim();
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch
            {
                MessageBox.Show(this, "这个文件夹不能用，换一个位置试试。", "保存位置有问题", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string path = Path.Combine(dir, name + ".mp4");
            if (File.Exists(path))
            {
                var r = MessageBox.Show(this, "这个文件已经存在，要覆盖它吗？", "覆盖确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            int shortSide = _resCombo.SelectedIndex == 1 ? 720 : _resCombo.SelectedIndex == 2 ? 480 : 1080;
            int fps = _fpsCombo.SelectedIndex == 2 ? 60 : _fpsCombo.SelectedIndex == 1 ? 25 : 30;
            string quality = _qualityCombo.SelectedIndex == 0 ? "高清" : _qualityCombo.SelectedIndex == 2 ? "压缩" : "标准";
            var settings = new RenderSettings { ShortSide = shortSide, Fps = fps, Quality = quality };

            _exporting = true;
            _startBtn.Enabled = false;
            _settingsPanel.Visible = false;
            _progressPanel.Visible = true;
            _progressPanel.BringToFront();
            _progress.Value = 0;
            _percentLabel.Text = "0%";
            _stageLabel.Text = "准备开始…";
            _cts = new CancellationTokenSource();

            try
            {
                await RenderEngine.RenderAsync(_project, path, settings, (pct, stage) =>
                {
                    SafeUi(() =>
                    {
                        if (!_exporting) return;
                        _progress.Value = pct;
                        _percentLabel.Text = pct + "%";
                        _stageLabel.Text = stage ?? "";
                    });
                }, _cts.Token);

                _exporting = false;
                _exportedPath = path;
                AppSettings.Data.ExportDir = dir;
                AppSettings.Save();
                _progressPanel.Visible = false;
                _successPanel.Visible = true;
                _successPanel.BringToFront();
                _pathLabel.Text = path;
                if (_openFolder.Checked) OpenFolder(path);
            }
            catch (OperationCanceledException)
            {
                _exporting = false;
                _progressPanel.Visible = false;
                _settingsPanel.Visible = true;
                _startBtn.Enabled = true;
                MessageBox.Show(this, "已经取消导出。", "取消", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _exporting = false;
                _progressPanel.Visible = false;
                _settingsPanel.Visible = true;
                _startBtn.Enabled = true;
                Ffmpeg.Log("Export error: " + ex);
                MessageBox.Show(this, "导出没有成功：\n\n" + ShortError(ex.Message), "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string ShortError(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "未知错误";
            return s.Length > 900 ? s.Substring(s.Length - 900) : s;
        }

        private void SafeUi(Action a)
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch { }
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (_exporting)
            {
                var r = MessageBox.Show(this, "视频还在导出，现在关闭会中断。确定要关闭吗？", "正在导出", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                try { _cts?.Cancel(); } catch { }
            }
        }

        private static void OpenPath(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        private static void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                if (File.Exists(path))
                    Process.Start("explorer.exe", $"/select,\"{path}\"");
                else if (Directory.Exists(path))
                    Process.Start("explorer.exe", $"\"{path}\"");
            }
            catch { }
        }
    }
}
