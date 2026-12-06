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
    public partial class ToolsDialog : Form
    {
        private readonly ListBox _list;
        private readonly Panel _content;
        private readonly Label _title;
        private readonly Label _desc;
        private readonly Panel _fileCard;
        private readonly Label _fileLabel;
        private readonly UiButton _chooseBtn;
        private readonly Panel _options;
        private readonly UiButton _runBtn;
        private readonly UiButton _cancelBtn;
        private readonly ProgressBarEx _progress;
        private readonly Label _status;
        private readonly List<string> _files = new List<string>();
        private readonly string[] _tools =
        {
            "视频压缩", "格式转换", "提取音频", "视频转 GIF",
            "去掉声音", "旋转 / 翻转", "视频截图", "合并视频"
        };
        private readonly string[] _descs =
        {
            "把大视频压小，发微信、交作业都更方便。",
            "MP4 / MOV / AVI / MKV / WEBM / GIF / MP3 / WAV 互转。",
            "把视频里的声音单独保存成 MP3 或 WAV。",
            "截取一小段视频，做成会动的表情包。",
            "保留画面，删除所有声音。",
            "画面方向反了？转一下就好。",
            "从视频里截一张高清图片。",
            "把多个视频按顺序接成一个长视频。"
        };

        private readonly DarkComboBox _qualityCombo;
        private readonly DarkComboBox _formatCombo;
        private readonly DarkComboBox _audioCombo;
        private readonly DarkComboBox _directionCombo;
        private readonly UiTextBox _gifStart;
        private readonly UiTextBox _gifDuration;
        private readonly UiTextBox _gifWidth;
        private readonly UiTextBox _gifFps;
        private readonly UiTextBox _shotTime;
        private readonly Label _hintLabel;

        private CancellationTokenSource _cts;
        private bool _busy;
        private int _toolIndex;

        public ToolsDialog()
        {
            Text = "百宝箱 · 聚合剪辑";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(820, 590);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9f);

            var header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = Theme.Bg };
            header.Paint += (s, e) =>
            {
                using var pen = new Pen(Theme.BorderSoft);
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            var hTitle = new Label
            {
                Text = "百宝箱",
                Font = Theme.Font(17f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(24, 15)
            };
            var hSub = new Label
            {
                Text = "8 个常用小工具 · 处理结果自动保存在原视频旁边",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(26, 45)
            };
            header.Controls.Add(hTitle);
            header.Controls.Add(hSub);

            _list = new ListBox
            {
                Dock = DockStyle.Left,
                Width = 196,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 56,
                Font = Theme.Font(9.5f),
                IntegralHeight = false
            };
            _list.DrawItem += DrawToolItem;
            _list.SelectedIndexChanged += (s, e) =>
            {
                if (_list.SelectedIndex >= 0) SelectTool(_list.SelectedIndex);
            };
            foreach (var t in _tools) _list.Items.Add(t);

            _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(22, 14, 22, 0) };
            _title = new Label
            {
                Text = "",
                Font = Theme.Font(13f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(22, 0)
            };
            _desc = new Label
            {
                Text = "",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(22, 28),
                Size = new Size(540, 34)
            };

            _fileCard = new Panel { Location = new Point(22, 68), Size = new Size(540, 64), BackColor = Theme.Panel };
            _fileCard.Paint += (s, e) =>
            {
                Theme.FillRound(e.Graphics, Theme.Panel, new Rectangle(0, 0, _fileCard.Width - 1, _fileCard.Height - 1), 9);
                Theme.DrawRound(e.Graphics, Theme.Border, new Rectangle(0, 0, _fileCard.Width - 1, _fileCard.Height - 1), 9);
            };
            _fileLabel = new Label
            {
                Text = "还没有选择文件",
                Font = Theme.Font(9f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(14, 8),
                Size = new Size(398, 48), AutoEllipsis = true
            };
            _chooseBtn = new UiButton { Kind = UiButtonKind.Soft, Text = "选择文件", Size = new Size(96, 34), Location = new Point(432, 15) };
            _chooseBtn.Click += (s, e) => ChooseFiles();
            _fileCard.Controls.Add(_fileLabel);
            _fileCard.Controls.Add(_chooseBtn);

            _options = new Panel { Location = new Point(22, 146), Size = new Size(540, 200), BackColor = Theme.Bg };

            _qualityCombo = new DarkComboBox { Width = 240 };
            _qualityCombo.Items.AddRange(new object[] { "高清（画质优先）", "标准（推荐）", "小体积（微信优先）" });
            _qualityCombo.SelectedIndex = 1;
            _formatCombo = new DarkComboBox { Width = 240 };
            _formatCombo.Items.AddRange(new object[] { "MP4（最通用）", "MOV（苹果）", "AVI（老电脑）", "MKV（高清）", "WEBM（网页）", "GIF（动图）", "MP3（只要声音）", "WAV（无损声音）" });
            _formatCombo.SelectedIndex = 0;
            _audioCombo = new DarkComboBox { Width = 240 };
            _audioCombo.Items.AddRange(new object[] { "MP3（体积小）", "WAV（无损）" });
            _audioCombo.SelectedIndex = 0;
            _directionCombo = new DarkComboBox { Width = 240 };
            _directionCombo.Items.AddRange(new object[] { "向右转 90°", "向左转 90°", "上下翻转", "左右翻转" });
            _directionCombo.SelectedIndex = 0;
            _gifStart = new UiTextBox { Width = 160, Height = 36, Text = "0" };
            _gifDuration = new UiTextBox { Width = 160, Height = 36, Text = "5" };
            _gifWidth = new UiTextBox { Width = 160, Height = 36, Text = "480" };
            _gifFps = new UiTextBox { Width = 160, Height = 36, Text = "12" };
            _shotTime = new UiTextBox { Width = 160, Height = 36, Text = "1" };
            _hintLabel = new Label
            {
                Text = "",
                Font = Theme.Font(8f),
                ForeColor = Theme.Muted2,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(22, 352),
                Size = new Size(540, 34)
            };

            _status = new Label
            {
                Text = "等待选择文件",
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = false,
                Location = new Point(22, 392),
                Size = new Size(400, 22)
            };
            _progress = new ProgressBarEx { Location = new Point(22, 418), Width = 540, Height = 10 };
            _cancelBtn = new UiButton { Kind = UiButtonKind.Ghost, Text = "取消", Size = new Size(80, 40), Location = new Point(342, 440), Visible = false };
            _cancelBtn.Click += (s, e) => { try { _cts?.Cancel(); } catch { } _status.Text = "正在取消…"; };
            _runBtn = new UiButton { Kind = UiButtonKind.Primary, Text = "开始处理", Size = new Size(130, 40), Location = new Point(432, 440) };
            _runBtn.Click += async (s, e) => await RunAsync();

            _content.Controls.AddRange(new Control[]
            {
                _title, _desc, _fileCard, _options, _hintLabel, _status, _progress, _cancelBtn, _runBtn
            });

            Controls.Add(_content);
            Controls.Add(_list);
            Controls.Add(header);

            Shown += (s, e) =>
            {
                Mica.ApplyNative(this);
                _list.SelectedIndex = 0;
            };
            FormClosing += (s, e) =>
            {
                if (_busy)
                {
                    var r = MessageBox.Show(this, "工具还在处理中，关闭会中断。确定关闭吗？", "正在处理", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes) { e.Cancel = true; return; }
                    try { _cts?.Cancel(); } catch { }
                }
            };
            SelectTool(0);
        }

        private void DrawToolItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var b = new SolidBrush(selected ? Theme.PanelHover : Theme.Panel))
                g.FillRectangle(b, e.Bounds);
            if (selected)
            {
                using var accent = new SolidBrush(Theme.Accent);
                g.FillRectangle(accent, 0, e.Bounds.Y + 8, 3, e.Bounds.Height - 16);
            }
            TextRenderer.DrawText(g, _tools[e.Index], Theme.Font(9.5f), new Rectangle(16, e.Bounds.Y, 170, 28),
                selected ? Theme.Text : Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, ShortDesc(e.Index), Theme.Font(7.2f), new Rectangle(16, e.Bounds.Y + 27, 170, 20),
                Theme.Muted2, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        private static string ShortDesc(int i)
        {
            switch (i)
            {
                case 0: return "体积变小";
                case 1: return "换格式";
                case 2: return "抽声音";
                case 3: return "做表情包";
                case 4: return "静音";
                case 5: return "调方向";
                case 6: return "存图片";
                default: return "接长视频";
            }
        }

        private void SelectTool(int index)
        {
            if (_busy) return;
            _toolIndex = index;
            _title.Text = _tools[index];
            _desc.Text = _descs[index];
            _options.Controls.Clear();
            _files.Clear();
            _fileLabel.Text = "还没有选择文件";
            _status.Text = "等待选择文件";
            _progress.Value = 0;
            _hintLabel.Text = "";

            switch (index)
            {
                case 0:
                    AddOptionLabel("压缩强度", 0, 0);
                    _qualityCombo.Location = new Point(0, 24);
                    _options.Controls.Add(_qualityCombo);
                    _hintLabel.Text = "压缩后仍然是 MP4，画质足够发微信和交作业。";
                    break;
                case 1:
                    AddOptionLabel("目标格式", 0, 0);
                    _formatCombo.Location = new Point(0, 24);
                    _options.Controls.Add(_formatCombo);
                    _hintLabel.Text = "转成 GIF 或 MP3 时不需要额外设置。";
                    break;
                case 2:
                    AddOptionLabel("保存为", 0, 0);
                    _audioCombo.Location = new Point(0, 24);
                    _options.Controls.Add(_audioCombo);
                    _hintLabel.Text = "只会导出声音，画面不会保留。";
                    break;
                case 3:
                    AddOptionLabel("开始时间（秒）", 0, 0);
                    _gifStart.Location = new Point(0, 24);
                    _options.Controls.Add(_gifStart);
                    AddOptionLabel("持续时长（秒）", 190, 0);
                    _gifDuration.Location = new Point(190, 24);
                    _options.Controls.Add(_gifDuration);
                    AddOptionLabel("宽度（像素）", 0, 76);
                    _gifWidth.Location = new Point(0, 100);
                    _options.Controls.Add(_gifWidth);
                    AddOptionLabel("帧率", 190, 76);
                    _gifFps.Location = new Point(190, 100);
                    _options.Controls.Add(_gifFps);
                    _hintLabel.Text = "推荐 480 宽、12 帧，文件小又清楚。";
                    break;
                case 4:
                    _hintLabel.Text = "画面不动，只把声音去掉，速度很快。";
                    break;
                case 5:
                    AddOptionLabel("旋转 / 翻转方式", 0, 0);
                    _directionCombo.Location = new Point(0, 24);
                    _options.Controls.Add(_directionCombo);
                    _hintLabel.Text = "手机竖着拍的视频方向不对时很好用。";
                    break;
                case 6:
                    AddOptionLabel("截图时间（秒）", 0, 0);
                    _shotTime.Location = new Point(0, 24);
                    _options.Controls.Add(_shotTime);
                    _hintLabel.Text = "会导出一张原画质的 PNG 图片。";
                    break;
                default:
                    _chooseBtn.Text = "选择多个";
                    _hintLabel.Text = "请选择相同尺寸和格式的视频，拼接最稳定。";
                    break;
            }
            if (index != 7) _chooseBtn.Text = "选择文件";
            _chooseBtn.Enabled = true;
            _runBtn.Enabled = false;
        }

        private void AddOptionLabel(string text, int x, int y)
        {
            var l = new Label
            {
                Text = text,
                Font = Theme.Font(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(x, y)
            };
            _options.Controls.Add(l);
        }

        private void ChooseFiles()
        {
            if (_busy) return;
            bool multiple = _toolIndex == 7;
            using var dlg = new OpenFileDialog
            {
                Title = multiple ? "选择多个视频" : "选择要处理的文件",
                Multiselect = multiple,
                Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.wmv|音频文件|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.ogg|图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.webp|所有文件|*.*"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            _files.Clear();
            _files.AddRange(dlg.FileNames);
            if (multiple)
                _fileLabel.Text = $"已选择 {_files.Count} 个文件：\n" + string.Join("、", _files.Take(3).Select(Path.GetFileName)) + (_files.Count > 3 ? " …" : "");
            else
                _fileLabel.Text = Path.GetFileName(_files[0]) + "\n" + _files[0];
            _runBtn.Enabled = _files.Count > 0;
            _status.Text = "文件准备好了，点“开始处理”。";
            _progress.Value = 0;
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
    }
}

