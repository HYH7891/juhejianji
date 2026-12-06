using System.Diagnostics;

namespace DouJian.Setup;

internal sealed class InstallerForm : Form
{
    private static readonly Color Purple = Color.FromArgb(124, 58, 237);
    private static readonly Color PurpleDark = Color.FromArgb(91, 33, 182);
    private static readonly Color Ink = Color.FromArgb(33, 31, 43);
    private static readonly Color Muted = Color.FromArgb(108, 105, 122);

    private readonly TextBox _pathBox = new();
    private readonly Button _browseButton = new();
    private readonly Button _installButton = new();
    private readonly Button _cancelButton = new();
    private readonly LinkLabel _defaultLink = new();
    private readonly Label _existingLabel = new();
    private readonly Label _statusLabel = new();
    private readonly ProgressBar _progress = new();

    private InstallInfo? _existingInfo;
    private bool _busy;

    public InstallerForm()
    {
        Text = "聚合剪辑 安装程序";
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        ClientSize = new Size(700, 560);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(248, 247, 252);
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildHeader();
        BuildBody();
        LoadExisting();
        FormClosing += (_, e) => { if (_busy) e.Cancel = true; };
        Shown += (_, _) =>
        {
            _pathBox.Focus();
            _pathBox.SelectionStart = 0;
            _pathBox.SelectionLength = 0;
        };
    }

    private void BuildHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 130,
            BackColor = Purple
        };
        header.Paint += (_, e) =>
        {
            using var brush = new SolidBrush(PurpleDark);
            e.Graphics.FillRectangle(brush, 0, 112, header.Width, 18);
        };

        var title = new Label
        {
            Text = "聚合剪辑",
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 23F, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(32, 22),
            BackColor = Color.Transparent
        };
        var subtitle = new Label
        {
            Text = "新手也能剪视频 · 安装程序",
            ForeColor = Color.FromArgb(235, 226, 255),
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(38, 90),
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
            Location = new Point(24, 148),
            Size = new Size(652, 300),
            BackColor = Color.White
        };
        Controls.Add(card);

        var pathTitle = new Label
        {
            Text = "安装位置",
            ForeColor = Ink,
            Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point),
            AutoSize = true,
            Location = new Point(22, 18)
        };
        card.Controls.Add(pathTitle);

        _pathBox.Location = new Point(22, 46);
        _pathBox.Size = new Size(510, 32);
        _pathBox.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        _pathBox.BorderStyle = BorderStyle.FixedSingle;
        card.Controls.Add(_pathBox);

        _browseButton.Text = "浏览…";
        _browseButton.Location = new Point(540, 45);
        _browseButton.Size = new Size(104, 33);
        _browseButton.FlatStyle = FlatStyle.Flat;
        _browseButton.FlatAppearance.BorderColor = Color.FromArgb(196, 181, 253);
        _browseButton.BackColor = Color.FromArgb(250, 248, 255);
        _browseButton.ForeColor = PurpleDark;
        _browseButton.Click += Browse_Click;
        card.Controls.Add(_browseButton);

        var hint = new Label
        {
            Text = "默认位置：" + SetupStore.DefaultPath,
            ForeColor = Muted,
            AutoSize = false,
            AutoEllipsis = true,
            Location = new Point(22, 85),
            Size = new Size(545, 22)
        };
        card.Controls.Add(hint);

        _defaultLink.Text = "恢复默认";
        _defaultLink.AutoSize = true;
        _defaultLink.Location = new Point(574, 84);
        _defaultLink.LinkColor = Purple;
        _defaultLink.ActiveLinkColor = PurpleDark;
        _defaultLink.LinkClicked += (_, _) => _pathBox.Text = SetupStore.DefaultPath;
        card.Controls.Add(_defaultLink);

        _existingLabel.AutoSize = false;
        _existingLabel.Location = new Point(22, 112);
        _existingLabel.Size = new Size(608, 54);
        _existingLabel.ForeColor = Color.FromArgb(180, 83, 9);
        _existingLabel.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        card.Controls.Add(_existingLabel);

        var tip = new Label
        {
            Text = "安装会写入当前用户的注册表（HKCU\\Software\\DouJian），不需要管理员权限；所有文件都在本机，不上传。",
            ForeColor = Muted,
            AutoSize = false,
            Location = new Point(22, 174),
            Size = new Size(608, 40)
        };
        card.Controls.Add(tip);

        _progress.Location = new Point(22, 224);
        _progress.Size = new Size(608, 8);
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Visible = false;
        card.Controls.Add(_progress);

        _statusLabel.AutoSize = false;
        _statusLabel.Location = new Point(22, 238);
        _statusLabel.Size = new Size(608, 44);
        _statusLabel.ForeColor = Muted;
        _statusLabel.Text = "当前状态：等待开始安装。";
        card.Controls.Add(_statusLabel);

        _installButton.Text = "开始安装";
        _installButton.Location = new Point(24, 478);
        _installButton.Size = new Size(150, 42);
        _installButton.FlatStyle = FlatStyle.Flat;
        _installButton.FlatAppearance.BorderSize = 0;
        _installButton.BackColor = Purple;
        _installButton.ForeColor = Color.White;
        _installButton.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
        _installButton.Click += Install_Click;
        Controls.Add(_installButton);

        _cancelButton.Text = "取消";
        _cancelButton.Location = new Point(186, 478);
        _cancelButton.Size = new Size(96, 42);
        _cancelButton.FlatStyle = FlatStyle.Flat;
        _cancelButton.FlatAppearance.BorderColor = Color.FromArgb(210, 206, 222);
        _cancelButton.BackColor = Color.White;
        _cancelButton.ForeColor = Ink;
        _cancelButton.Click += (_, _) => Close();
        Controls.Add(_cancelButton);

        AcceptButton = _installButton;
        CancelButton = _cancelButton;
    }

    private void LoadExisting()
    {
        _existingInfo = SetupStore.Read();
        if (_existingInfo == null && SetupStore.LooksLikeInstall(SetupStore.DefaultPath))
        {
            string version = "未知";
            try
            {
                string exe = Path.Combine(SetupStore.DefaultPath, "app", "聚合剪辑.exe");
                version = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "未知";
            }
            catch { }
            _existingInfo = new InstallInfo(version, SetupStore.DefaultPath);
        }

        if (_existingInfo == null)
        {
            _pathBox.Text = SetupStore.DefaultPath;
            _existingLabel.Text = $"首次安装，将安装聚合剪辑 {SetupStore.AppVersion}。";
            _existingLabel.ForeColor = Muted;
            return;
        }

        _pathBox.Text = _existingInfo.Path;
        _existingLabel.Text = $"检测到已安装聚合剪辑 {_existingInfo.Version}：\n{_existingInfo.Path}\n点“开始安装”会询问是否替换。";
    }

    private void Browse_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择聚合剪辑的安装文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = Directory.Exists(_pathBox.Text) ? _pathBox.Text : SetupStore.DefaultPath
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _pathBox.Text = dialog.SelectedPath;
    }

    private async void Install_Click(object? sender, EventArgs e)
    {
        if (_busy) return;

        string target;
        try
        {
            target = NormalizePath(_pathBox.Text);
        }
        catch (Exception ex)
        {
            MessageBox.Show("安装位置无效：" + ex.Message, "聚合剪辑", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!ValidateTarget(target)) return;

        var old = _existingInfo;
        if (old != null)
        {
            string question = SetupStore.SamePath(old.Path, target)
                ? $"已安装聚合剪辑 {old.Version}。\n\n是否替换为 {SetupStore.AppVersion}？"
                : $"已安装聚合剪辑 {old.Version}：\n{old.Path}\n\n是否删除旧版本，并安装到新位置：\n{target}？";
            if (MessageBox.Show(question, "替换安装", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
        }

        if (Directory.Exists(target) &&
            !SetupStore.LooksLikeInstall(target) &&
            Directory.EnumerateFileSystemEntries(target).Any())
        {
            if (MessageBox.Show("目标文件夹里已经有其他文件。\n继续会把聚合剪辑的文件写进去，同名文件会被覆盖。\n\n是否继续？",
                    "文件夹不是空的", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
        }

        if (!AppControl.CloseRunningApp())
        {
            MessageBox.Show("聚合剪辑还在运行，安装没有开始。请先关闭聚合剪辑再试。", "聚合剪辑",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetBusy(true);
        try
        {
            var progress = new Progress<ProgressInfo>(p =>
            {
                _progress.Value = Math.Clamp(p.Percent, 0, 100);
                _statusLabel.Text = p.Text;
            });

            string? warning = await Task.Run(() => SetupInstaller.Install(target, old, progress));
            SetBusy(false);
            _existingInfo = SetupStore.Read();

            string message = $"聚合剪辑 {SetupStore.AppVersion} 安装成功。\n\n安装位置：\n{target}";
            if (!string.IsNullOrWhiteSpace(warning)) message += "\n\n注意：" + warning;
            message += "\n\n是否现在启动聚合剪辑？";

            var run = MessageBox.Show(message, "安装成功", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (run == DialogResult.Yes)
            {
                string exe = Path.Combine(target, "聚合剪辑.exe");
                if (File.Exists(exe))
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = target });
            }
            Close();
        }
        catch (Exception ex)
        {
            SetBusy(false);
            MessageBox.Show("安装失败：\n" + ex.Message + "\n\n如果聚合剪辑正在运行，请先关闭再试。",
                "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string NormalizePath(string text)
    {
        string value = (text ?? "").Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("安装位置不能为空。");
        value = Environment.ExpandEnvironmentVariables(value);
        return Path.GetFullPath(value).TrimEnd('\\');
    }

    private bool ValidateTarget(string path)
    {
        string root = (Path.GetPathRoot(path) ?? "").TrimEnd('\\');
        if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase) || path.Length <= 3)
        {
            MessageBox.Show("不能直接安装到磁盘根目录，请选一个文件夹，例如 D:\\聚合剪辑。",
                "安装位置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system = Environment.SystemDirectory;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (SetupStore.SamePath(path, windows) || SetupStore.SamePath(path, system) ||
            SetupStore.SamePath(path, profile) || SetupStore.IsInside(path, windows))
        {
            MessageBox.Show("这个位置是系统目录，不能安装到这里。请换一个普通文件夹。",
                "安装位置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        return true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _pathBox.Enabled = !busy;
        _browseButton.Enabled = !busy;
        _installButton.Enabled = !busy;
        _cancelButton.Enabled = !busy;
        _progress.Visible = busy;
        _progress.Value = 0;
        _installButton.Text = busy ? "正在安装…" : "开始安装";
        if (busy) _statusLabel.Text = "当前状态：准备安装…";
    }
}

