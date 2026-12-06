using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace DouJian.Setup;

internal sealed record ProgressInfo(int Percent, string Text);

internal static class SetupInstaller
{
    private const string PayloadName = "DouJian.Setup.Payload.zip";

    public static string? Install(string targetPath, InstallInfo? old, IProgress<ProgressInfo> progress)
    {
        string? warning = null;
        string temp = Path.Combine(Path.GetTempPath(), "DouJianSetup_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            EnsureVcRuntime(temp, progress);
            progress.Report(new ProgressInfo(1, "当前正在准备解压安装文件…"));
            ExtractPayload(temp, progress);

            if (!File.Exists(Path.Combine(temp, "聚合剪辑.exe")) ||
                !File.Exists(Path.Combine(temp, "app", "聚合剪辑.exe")))
                throw new InvalidOperationException("安装包里缺少聚合剪辑主程序。");

            progress.Report(new ProgressInfo(80, "当前正在写入安装目录…"));
            Directory.CreateDirectory(targetPath);
            CopyDirectory(temp, targetPath, progress);

            if (!File.Exists(Path.Combine(targetPath, "app", "聚合剪辑.exe")))
                throw new InvalidOperationException("安装没有完成，目标目录里找不到聚合剪辑主程序。");

            if (old != null &&
                !SetupStore.SamePath(old.Path, targetPath) &&
                SetupStore.LooksLikeInstall(old.Path) &&
                !SetupStore.IsInside(targetPath, old.Path) &&
                !SetupStore.IsInside(old.Path, targetPath))
            {
                progress.Report(new ProgressInfo(96, "当前正在删除旧版本…"));
                try { Directory.Delete(old.Path, true); }
                catch (Exception ex) { warning = "旧版本目录没有完全删除：" + ex.Message; }
            }

            progress.Report(new ProgressInfo(98, "当前正在写入注册表…"));
            File.WriteAllText(Path.Combine(targetPath, ".doujian_install"), SetupStore.AppVersion);
            SetupStore.Write(targetPath);

            progress.Report(new ProgressInfo(99, "当前正在创建桌面快捷方式…"));
            string? shortcutWarning = CreateDesktopShortcut(targetPath);
            if (!string.IsNullOrWhiteSpace(shortcutWarning))
                warning = string.IsNullOrWhiteSpace(warning) ? shortcutWarning : warning + "\n" + shortcutWarning;

            progress.Report(new ProgressInfo(100, "安装完成"));
            return warning;
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
        }
    }

    private static string? CreateDesktopShortcut(string targetPath)
    {
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            // 品牌改名后清掉旧快捷方式，避免桌面同时出现“豆剪”和“聚合剪辑”。
            try
            {
                string legacy = Path.Combine(desktop, "豆剪.lnk");
                if (File.Exists(legacy)) File.Delete(legacy);
            }
            catch { }
            string shortcutPath = Path.Combine(desktop, "聚合剪辑.lnk");
            string appPath = Path.Combine(targetPath, "聚合剪辑.exe");
            string iconFile = Path.Combine(targetPath, "聚合剪辑.ico");
            string iconPath = File.Exists(iconFile)
                ? iconFile + ",0"
                : Path.Combine(targetPath, "app", "聚合剪辑.exe") + ",0";

            var shellType = Type.GetTypeFromProgID("WScript.Shell")
                ?? throw new InvalidOperationException("系统没有可用的快捷方式组件。");
            dynamic shell = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException("无法创建快捷方式组件。");
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = appPath;
            shortcut.WorkingDirectory = targetPath;
            shortcut.IconLocation = iconPath;
            shortcut.Description = "聚合剪辑 · 新手也能剪视频";
            shortcut.Save();
            return null;
        }
        catch (Exception ex)
        {
            return "桌面快捷方式创建失败：" + ex.Message;
        }
    }

    private static void EnsureVcRuntime(string temp, IProgress<ProgressInfo> progress)
    {
        if (HasVcRuntime()) return;

        progress.Report(new ProgressInfo(0, "当前正在安装 VC++ 运行库…"));
        string exe = Path.Combine(temp, "VC_redist.x64.exe");
        try
        {
            using (var resource = Assembly.GetExecutingAssembly()
                       .GetManifestResourceStream("DouJian.Setup.VC_redist.x64.exe"))
            {
                if (resource == null)
                    throw new InvalidOperationException("安装包里找不到 VC++ 运行库。");
                using var file = File.Create(exe);
                resource.CopyTo(file);
            }

            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = "/install /quiet /norestart",
                UseShellExecute = true,
                Verb = "runas"
            };
            using var process = System.Diagnostics.Process.Start(start);
            if (process == null)
                throw new InvalidOperationException("无法启动 VC++ 运行库安装程序。");
            if (!process.WaitForExit(180000))
                throw new TimeoutException("VC++ 运行库安装超时。");

            // 0=成功，3010=需要重启，1638=系统已有更新版本。
            if (process.ExitCode != 0 && process.ExitCode != 3010 && process.ExitCode != 1638)
                throw new InvalidOperationException("VC++ 运行库安装失败，退出代码 " + process.ExitCode + "。");
            progress.Report(new ProgressInfo(1, "VC++ 运行库已就绪"));
        }
        catch (Exception ex)
        {
            // 不直接中断安装：部分系统已自带运行库，只是注册表没有记录。
            progress.Report(new ProgressInfo(1, "VC++ 运行库未能自动安装，继续安装聚合剪辑…"));
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            try { if (File.Exists(exe)) File.Delete(exe); } catch { }
        }
    }

    private static bool HasVcRuntime()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
            if (key?.GetValue("Installed") is int installed && installed == 1)
                return true;
        }
        catch { }

        string system = Environment.SystemDirectory;
        return File.Exists(Path.Combine(system, "vcruntime140.dll"))
            && File.Exists(Path.Combine(system, "msvcp140.dll"));
    }

    private static void ExtractPayload(string destination, IProgress<ProgressInfo> progress)    {
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadName)
            ?? throw new InvalidOperationException("安装包资源损坏，找不到内置的 zip。");
        using var zip = new ZipArchive(resource, ZipArchiveMode.Read);

        long totalBytes = zip.Entries.Where(e => e.Name.Length > 0).Sum(e => e.Length);
        long doneBytes = 0;
        int index = 0;

        foreach (var entry in zip.Entries)
        {
            index++;
            var full = Path.GetFullPath(Path.Combine(destination, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            var root = Path.GetFullPath(destination).TrimEnd('\\') + "\\";
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !string.Equals(full, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("安装包里有不安全的路径：" + entry.FullName);

            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(full);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            entry.ExtractToFile(full, true);
            doneBytes += entry.Length;
            int percent = totalBytes > 0 ? 2 + (int)(74 * doneBytes / totalBytes) : 40;
            progress.Report(new ProgressInfo(percent, $"当前正在解压文件… ({index}/{zip.Entries.Count})"));
        }
    }

    private static void CopyDirectory(string source, string target, IProgress<ProgressInfo> progress)
    {
        var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
        long totalBytes = files.Sum(f => new FileInfo(f).Length);
        long doneBytes = 0;

        foreach (var file in files)
        {
            string relative = Path.GetRelativePath(source, file);
            string destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
            doneBytes += new FileInfo(file).Length;
            int percent = totalBytes > 0 ? 80 + (int)(16 * doneBytes / totalBytes) : 88;
            progress.Report(new ProgressInfo(percent, "当前正在写入安装目录…"));
        }
    }
}
