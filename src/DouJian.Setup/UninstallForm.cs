using System.Diagnostics;

namespace DouJian.Setup;

internal sealed class UninstallForm : Form
{
    private static readonly Color Purple = Color.FromArgb(124, 58, 237);
    private static readonly Color PurpleDark = Color.FromArgb(91, 33, 182);
    private static readonly Color Ink = Color.FromArgb(33, 31, 43);
    private static readonly Color Muted = Color.FromArgb(108, 105, 122);

    private readonly Label _infoLabel = new();
    private readonly Label _statusLabel = new();
    private readonly ProgressBar _progress = new();
    private readonly Button _closeButton = new();
    private bool _busy;

    public UninstallForm()
    {
        Text = "卸载聚合剪辑";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        ClientSize = new Size(620, 360);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(248, 247, 252);
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildHeader();
        BuildBody();
        FormClosing += (_, e) => { if (_busy) e.Cancel = true; };
        Shown += UninstallForm_Shown;
    }

    private void BuildHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 106,
            BackColor = Purple
        };
        header.Paint += (_, e) =>
        {
            using var brush = new SolidBrush(PurpleDark);
            e.Graphics.FillRectangle(brush, 0, 88, header.Width, 18);
        };
        var title = new Label
        {
            Text = "卸载聚合剪辑",
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 22F, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(32, 20),
            BackColor = Color.Transparent
        };
        var subtitle = new Label
        {
            Text = "清理程序、快捷方式、设置和缓存",
            ForeColor = Color.FromArgb(235, 226, 255),
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(38, 73),
            BackColor = Color.Transparent
        };
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        Controls.Add(header);
    }

    private void BuildBody()
    {
        var card = new Panel
        {
            Location = new Point(24, 128),
            Size = new Size(572, 190),
            BackColor = Color.White
        };
        Controls.Add(card);

        var title = new Label
        {
            Text = "正在卸载",
            ForeColor = Ink,
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(22, 18)
        };
        card.Controls.Add(title);

        _infoLabel.AutoSize = false;
        _infoLabel.Location = new Point(22, 45);
        _infoLabel.Size = new Size(528, 42);
        _infoLabel.ForeColor = Muted;
        _infoLabel.AutoEllipsis = true;
        card.Controls.Add(_infoLabel);

        _progress.Location = new Point(22, 98);
        _progress.Size = new Size(528, 10);
        _progress.Style = ProgressBarStyle.Continuous;
        card.Controls.Add(_progress);

        _statusLabel.AutoSize = false;
        _statusLabel.Location = new Point(22, 116);
        _statusLabel.Size = new Size(528, 40);
        _statusLabel.ForeColor = Muted;
        _statusLabel.Text = "当前状态：等待确认。";
        card.Controls.Add(_statusLabel);

        var note = new Label
        {
            Text = "只会删除聚合剪辑自己的程序、设置和缓存；保存的 .doujian 项目文件不会被删除。",
            ForeColor = Color.FromArgb(140, 136, 152),
            AutoSize = false,
            Location = new Point(24, 330),
            Size = new Size(572, 22)
        };
        Controls.Add(note);

        _closeButton.Text = "请稍候…";
        _closeButton.Location = new Point(482, 314);
        _closeButton.Size = new Size(114, 36);
        _closeButton.Enabled = false;
        _closeButton.FlatStyle = FlatStyle.Flat;
        _closeButton.FlatAppearance.BorderColor = Color.FromArgb(210, 206, 222);
        _closeButton.BackColor = Color.White;
        _closeButton.ForeColor = Ink;
        _closeButton.Visible = false;
        Controls.Add(_closeButton);
    }

    private async void UninstallForm_Shown(object? sender, EventArgs e)
    {
        var info = SetupStore.Read();
        if (info == null)
        {
            MessageBox.Show("没有找到聚合剪辑的安装记录，可能已经卸载过了。", "聚合剪辑",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
            return;
        }

        _infoLabel.Text = $"版本：{info.Version}\n{info.Path}";
        if (MessageBox.Show($"确定卸载聚合剪辑吗？\n\n安装位置：{info.Path}\n\n会同时删除桌面快捷方式、设置和缓存。",
                "卸载聚合剪辑", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            Close();
            return;
        }

        if (!AppControl.CloseRunningApp("卸载"))
        {
            MessageBox.Show("聚合剪辑还在运行，卸载没有开始。请先关闭聚合剪辑再试。", "聚合剪辑",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Close();
            return;
        }

        _busy = true;
        try
        {
            var progress = new Progress<ProgressInfo>(p =>
            {
                _progress.Value = Math.Clamp(p.Percent, 0, 100);
                _statusLabel.Text = p.Text;
            });

            string? warning = await Task.Run(() => UninstallService.Run(info, progress));
            _busy = false;
            _progress.Value = 100;
            _statusLabel.Text = "卸载完成";

            if (string.IsNullOrWhiteSpace(warning))
            {
                MessageBox.Show("聚合剪辑已卸载干净。", "卸载完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show("卸载完成，但有几项没有清理掉：\n\n" + warning, "卸载完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Close();
        }
        catch (Exception ex)
        {
            _busy = false;
            MessageBox.Show("卸载失败：\n" + ex.Message, "卸载失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }
}
