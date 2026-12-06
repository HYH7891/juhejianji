using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace DouJian
{
    /// <summary>
    /// WinUI 3 的下拉框 / 右键菜单打开时，系统偶尔会把光标卡在“转圈”状态，
    /// 这里只把忙碌光标（等待 / 后台启动）重置成普通箭头，不影响拖拽边缘的左右箭头。
    /// </summary>
    internal static class CursorGuard
    {
        private const int IDC_ARROW = 32512;
        private const int IDC_WAIT = 32514;
        private const int IDC_APPSTARTING = 32650;

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public int x;
            public int y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(ref CURSORINFO info);

        [DllImport("user32.dll")]
        private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

        [DllImport("user32.dll")]
        private static extern IntPtr SetCursor(IntPtr cursor);

        private static DispatcherQueueTimer _timer;
        private static DateTime _holdUntil;

        public static void Hold(double seconds = 2.5)
        {
            try
            {
                var queue = DispatcherQueue.GetForCurrentThread();
                if (queue == null) return;
                _holdUntil = DateTime.UtcNow.AddSeconds(seconds);
                if (_timer == null)
                {
                    _timer = queue.CreateTimer();
                    _timer.Interval = TimeSpan.FromMilliseconds(80);
                    _timer.IsRepeating = true;
                    _timer.Tick += (_, __) => Tick();
                }
                if (!_timer.IsRunning) _timer.Start();
                ResetBusyToArrow();
            }
            catch { }
        }

        private static void Tick()
        {
            if (DateTime.UtcNow > _holdUntil)
            {
                try { _timer?.Stop(); } catch { }
                return;
            }
            ResetBusyToArrow();
        }

        public static void ResetBusyToArrow()
        {
            try
            {
                var info = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
                if (!GetCursorInfo(ref info)) return;
                IntPtr wait = LoadCursor(IntPtr.Zero, (IntPtr)IDC_WAIT);
                IntPtr starting = LoadCursor(IntPtr.Zero, (IntPtr)IDC_APPSTARTING);
                if (info.hCursor != wait && info.hCursor != starting) return;
                SetCursor(LoadCursor(IntPtr.Zero, (IntPtr)IDC_ARROW));
            }
            catch { }
        }
    }
}
