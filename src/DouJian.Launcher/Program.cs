using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DouJian.Launcher;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [STAThread]
    private static void Main()
    {
        string baseDir = AppContext.BaseDirectory;
        string appDir = Path.Combine(baseDir, "app");
        string appExe = Path.Combine(appDir, "聚合剪辑.exe");

        if (!File.Exists(appExe))
        {
            MessageBoxW(IntPtr.Zero,
                "找不到程序文件。\n\n请把压缩包完整解压后再双击“聚合剪辑.exe”，不要只复制外层这个文件。",
                "聚合剪辑", 0x10);
            return;
        }

        try
        {
            var child = Process.Start(new ProcessStartInfo
            {
                FileName = appExe,
                WorkingDirectory = appDir,
                UseShellExecute = true
            });

            // 启动器退出前把前台权限交给子进程，避免主窗口出现后第一次点击
            // 只被用来激活窗口，导致首页卡片、关闭按钮都要点两次。
            if (child != null)
            {
                try { AllowSetForegroundWindow(child.Id); } catch { }
                for (int i = 0; i < 60; i++)
                {
                    child.Refresh();
                    if (child.MainWindowHandle != IntPtr.Zero)
                    {
                        SetForegroundWindow(child.MainWindowHandle);
                        break;
                    }
                    Thread.Sleep(100);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBoxW(IntPtr.Zero, "启动失败：" + ex.Message, "聚合剪辑", 0x10);
        }
    }
}
