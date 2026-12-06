using System.Diagnostics;
using Microsoft.Win32;

namespace DouJian.Setup;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        if (args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            Application.Run(new UninstallForm());
            return;
        }

        Application.Run(new InstallerForm());
    }
}

internal sealed record InstallInfo(string Version, string Path);

internal static class SetupStore
{
    public const string AppVersion = "1.10.8";
    public const string AppKey = @"Software\DouJian";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DouJian";

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "聚合剪辑");

    public static InstallInfo? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AppKey);
            var path = key?.GetValue("InstallPath") as string;
            if (string.IsNullOrWhiteSpace(path)) return null;
            var version = key?.GetValue("Version") as string ?? "未知";
            return new InstallInfo(version, path);
        }
        catch
        {
            return null;
        }
    }

    public static void Write(string installPath)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(AppKey, true))
        {
            key.SetValue("InstallPath", installPath);
            key.SetValue("Version", AppVersion);
            key.SetValue("InstalledAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        }

        using var uninstall = Registry.CurrentUser.CreateSubKey(UninstallKey, true);
        uninstall.SetValue("DisplayName", "聚合剪辑");
        uninstall.SetValue("DisplayVersion", AppVersion);
        uninstall.SetValue("Publisher", "聚合剪辑");
        uninstall.SetValue("InstallLocation", installPath);
        uninstall.SetValue("DisplayIcon", Path.Combine(installPath, "app", "聚合剪辑.exe"));
        uninstall.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        uninstall.SetValue("UninstallString", $"\"{Environment.ProcessPath}\" --uninstall");
        uninstall.SetValue("QuietUninstallString", $"\"{Environment.ProcessPath}\" --uninstall");
        uninstall.SetValue("NoModify", 1, RegistryValueKind.DWord);
        uninstall.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static void Remove()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(AppKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
    }

    public static bool LooksLikeInstall(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        return File.Exists(Path.Combine(path, "聚合剪辑.exe"))
            || File.Exists(Path.Combine(path, "app", "聚合剪辑.exe"))
            || File.Exists(Path.Combine(path, ".doujian_install"));
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase);

    public static bool IsInside(string child, string parent)
    {
        var c = Path.GetFullPath(child).TrimEnd('\\') + "\\";
        var p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
        return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class AppControl
{
    public static bool CloseRunningApp(string action = "安装")
    {
        // 兼容旧品牌“豆剪”改名前的进程，避免旧版本还在运行时文件被占用。
        var processes = Process.GetProcessesByName("聚合剪辑")
            .Concat(Process.GetProcessesByName("豆剪"))
            .ToArray();
        if (processes.Length == 0) return true;

        var result = MessageBox.Show(
            $"聚合剪辑正在运行。继续{action}前需要关闭它。\n\n是否现在关闭聚合剪辑？",
            "聚合剪辑正在运行",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (result != DialogResult.Yes) return false;

        foreach (var process in processes)
        {
            try
            {
                process.CloseMainWindow();
                if (!process.WaitForExit(2500)) process.Kill(true);
            }
            catch { }
            finally { process.Dispose(); }
        }
        Thread.Sleep(400);
        return Process.GetProcessesByName("聚合剪辑").Length == 0
            && Process.GetProcessesByName("豆剪").Length == 0;
    }
}

internal static class UninstallService
{
    public static string? Run(InstallInfo info, IProgress<ProgressInfo> progress)
    {
        var warnings = new List<string>();
        progress.Report(new ProgressInfo(6, "当前正在关闭聚合剪辑…"));

        progress.Report(new ProgressInfo(12, "当前正在删除桌面快捷方式…"));
        foreach (var shortcut in new[] { "聚合剪辑.lnk", "豆剪.lnk" })
            TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), shortcut), warnings);

        progress.Report(new ProgressInfo(22, "当前正在清理 AMD 图形记录…"));
        int amdCount = CleanAmdResidue(info.Path, warnings);
        if (amdCount > 0)
            progress.Report(new ProgressInfo(30, $"当前正在清理 AMD 图形记录…（已清理 {amdCount} 项）"));

        progress.Report(new ProgressInfo(40, "当前正在删除安装目录…"));
        if (Directory.Exists(info.Path) && SetupStore.LooksLikeInstall(info.Path))
            DeleteDirectoryWithProgress(info.Path, 40, 78, progress, "当前正在删除安装目录…", warnings);

        progress.Report(new ProgressInfo(82, "当前正在清理设置和缓存…"));
        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DouJian");
        if (Directory.Exists(appData))
            DeleteDirectoryWithProgress(appData, 82, 94, progress, "当前正在清理设置和缓存…", warnings);

        progress.Report(new ProgressInfo(96, "当前正在清理注册表…"));
        SetupStore.Remove();

        progress.Report(new ProgressInfo(100, "卸载完成"));
        return warnings.Count == 0 ? null : string.Join("\n", warnings);
    }

    private static void TryDeleteFile(string path, List<string> warnings)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { warnings.Add("删除文件失败：" + path + "\n" + ex.Message); }
    }

    private static void DeleteDirectoryWithProgress(string path, int start, int end,
        IProgress<ProgressInfo> progress, string label, List<string> warnings)
    {
        try
        {
            var files = Directory.GetFiles(path, "*", SearchOption.AllDirectories);
            long total = 0;
            foreach (var file in files)
            {
                try { total += new FileInfo(file).Length; } catch { }
            }

            long done = 0;
            int lastPercent = -1;
            foreach (var file in files)
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    long length = new FileInfo(file).Length;
                    File.Delete(file);
                    done += length;
                }
                catch (Exception ex)
                {
                    warnings.Add("删除文件失败：" + file + "\n" + ex.Message);
                }

                int percent = total > 0 ? start + (int)((long)(end - start) * done / total) : start;
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress.Report(new ProgressInfo(Math.Clamp(percent, start, end), label));
                }
            }

            try { Directory.Delete(path, true); }
            catch (Exception ex) { warnings.Add("删除目录失败：" + path + "\n" + ex.Message); }
        }
        catch (Exception ex)
        {
            warnings.Add("读取目录失败：" + path + "\n" + ex.Message);
        }
    }

    private static int CleanAmdResidue(string installPath, List<string> warnings)
    {
        int removed = 0;
        try
        {
            using var baseKey = Registry.CurrentUser.OpenSubKey(@"Software\AMD\HKIDs", true);
            if (baseKey == null) return 0;
            CleanAmdKey(baseKey, installPath, warnings, ref removed);
        }
        catch (Exception ex)
        {
            warnings.Add("清理 AMD 图形记录失败：" + ex.Message);
        }
        return removed;
    }

    private static void CleanAmdKey(RegistryKey key, string installPath, List<string> warnings, ref int removed)
    {
        string appExe = Path.Combine(installPath, "app", "聚合剪辑.exe");
        foreach (var name in key.GetValueNames())
        {
            string text = key.GetValue(name) as string ?? "";
            if (name.Contains("聚合剪辑.exe", StringComparison.OrdinalIgnoreCase) ||
                text.Contains(installPath, StringComparison.OrdinalIgnoreCase) ||
                text.Contains(appExe, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    key.DeleteValue(name, false);
                    removed++;
                }
                catch (Exception ex)
                {
                    warnings.Add("删除 AMD 记录失败：" + name + "\n" + ex.Message);
                }
            }
        }

        foreach (var subName in key.GetSubKeyNames())
        {
            try
            {
                using var sub = key.OpenSubKey(subName, true);
                if (sub != null) CleanAmdKey(sub, installPath, warnings, ref removed);
            }
            catch { }
        }
    }
}
