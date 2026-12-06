using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DouJian
{
    /// <summary>
    /// Windows 11 风格云母背景：原生 DWM 云母（标题栏）+ 自绘云母质感（客户区）。
    /// 全部用 WinForms / GDI+ 元素实现，不依赖 HTML。
    /// </summary>
    public static class Mica
    {
        private static readonly object Sync = new object();
        private static Bitmap _cache;
        private static Size _cacheSize;
        private static Bitmap _noise;

        public static bool Enabled { get; set; } = true;

        public static void Invalidate()
        {
            lock (Sync)
            {
                _cache?.Dispose();
                _cache = null;
                _cacheSize = Size.Empty;
            }
        }

        public static void ApplyNative(Form form, bool? enabled = null)
        {
            if (form == null || form.Handle == IntPtr.Zero) return;
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int));
                int corner = 2;
                DwmSetWindowAttribute(form.Handle, 33, ref corner, sizeof(int));
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                {
                    int type = (enabled ?? Enabled) ? 2 : 1; // 2 = Mica, 1 = None
                    DwmSetWindowAttribute(form.Handle, 38, ref type, sizeof(int));
                }
            }
            catch { }
        }

        public static bool PaintSurfaceBehind(Control control, Graphics g, Rectangle rect)
        {
            if (control == null) return false;
            Control p = control.Parent;
            int alpha = 0;
            while (p != null)
            {
                if (p is MicaPanel mp) { alpha = mp.GlassAlpha; break; }
                if (p is MicaFlowPanel fp) { alpha = fp.GlassAlpha; break; }
                if (p is MicaTablePanel tp) { alpha = tp.GlassAlpha; break; }
                if (p.BackColor.A >= 255) return false;
                p = p.Parent;
            }
            if (p == null) return false;
            PaintFor(control, g, rect, alpha);
            return true;
        }

        public static void PaintFor(Control control, Graphics g, Rectangle rect, int scrimAlpha = 0)
        {
            if (control == null || g == null || rect.Width <= 0 || rect.Height <= 0) return;

            if (!Enabled)
            {
                using var solid = new SolidBrush(Theme.Bg);
                g.FillRectangle(solid, rect);
                return;
            }

            var form = control.FindForm();
            if (form == null)
            {
                using var solid = new SolidBrush(Theme.Bg);
                g.FillRectangle(solid, rect);
                return;
            }

            Bitmap img;
            try { img = GetBitmap(form.ClientSize); }
            catch
            {
                using var solid = new SolidBrush(Theme.Bg);
                g.FillRectangle(solid, rect);
                return;
            }

            Point origin;
            try { origin = form.PointToClient(control.PointToScreen(Point.Empty)); }
            catch { origin = Point.Empty; }

            var want = new Rectangle(origin.X, origin.Y, rect.Width, rect.Height);
            var src = Rectangle.Intersect(new Rectangle(Point.Empty, img.Size), want);
            if (src.Width > 0 && src.Height > 0)
            {
                var dest = new Rectangle(rect.X + src.X - want.X, rect.Y + src.Y - want.Y, src.Width, src.Height);
                g.DrawImage(img, dest, src, GraphicsUnit.Pixel);
            }

            if (scrimAlpha > 0)
            {
                using var scrim = new SolidBrush(Color.FromArgb(Math.Max(0, Math.Min(255, scrimAlpha)), 12, 16, 24));
                g.FillRectangle(scrim, rect);
            }
        }

        private static Bitmap GetBitmap(Size size)
        {
            if (size.Width <= 0 || size.Height <= 0)
                size = new Size(1460, 920);

            lock (Sync)
            {
                if (_cache != null && _cacheSize == size) return _cache;
                _cache?.Dispose();
                _cache = Build(size);
                _cacheSize = size;
                return _cache;
            }
        }

        private static Bitmap Build(Size size)
        {
            int w = Math.Max(1, size.Width);
            int h = Math.Max(1, size.Height);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var rect = new Rectangle(0, 0, w, h);

            // 深色云母底色：左上偏蓝灰，右下更深
            using (var bg = new LinearGradientBrush(rect,
                Color.FromArgb(31, 37, 50),
                Color.FromArgb(7, 10, 16), 38f))
            {
                g.FillRectangle(bg, rect);
            }

            // 柔和色晕，模拟云母背后被模糊的壁纸
            Glow(g, w * 0.17f, h * 0.04f, w * 0.62f, Color.FromArgb(76, 122, 214), 98);
            Glow(g, w * 0.90f, h * 0.78f, w * 0.62f, Color.FromArgb(98, 82, 206), 74);
            Glow(g, w * 0.74f, h * 0.05f, w * 0.42f, Color.FromArgb(34, 190, 214), 38);
            Glow(g, w * 0.44f, h * 0.52f, w * 0.36f, Color.FromArgb(251, 191, 36), 14);

            // 四周轻微压暗，让中间内容更清楚
            using (var path = new GraphicsPath())
            {
                path.AddRectangle(rect);
                using var vig = new PathGradientBrush(path)
                {
                    CenterColor = Color.FromArgb(0, 0, 0, 0),
                    SurroundColors = new[] { Color.FromArgb(96, 2, 4, 9) }
                };
                vig.CenterPoint = new PointF(w / 2f, h / 2f);
                g.FillPath(vig, path);
            }

            // 顶部轻微高光
            int sheenH = Math.Max(2, h / 3);
            using (var sheen = new LinearGradientBrush(new Rectangle(0, 0, w, sheenH),
                Color.FromArgb(18, 255, 255, 255),
                Color.FromArgb(0, 255, 255, 255), 90f))
            {
                g.FillRectangle(sheen, 0, 0, w, sheenH);
            }

            // 极细颗粒，避免大面积渐变出现色带
            using (var noise = new TextureBrush(GetNoise(), WrapMode.Tile))
                g.FillRectangle(noise, rect);

            return bmp;
        }

        private static void Glow(Graphics g, float cx, float cy, float radius, Color color, int alpha)
        {
            float r = Math.Max(2, radius);
            var box = new RectangleF(cx - r, cy - r, r * 2, r * 2);
            using var path = new GraphicsPath();
            path.AddEllipse(box);
            using var brush = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), color),
                SurroundColors = new[] { Color.FromArgb(0, color) }
            };
            brush.CenterPoint = new PointF(cx, cy);
            g.FillPath(brush, path);
        }

        private static Bitmap GetNoise()
        {
            if (_noise != null) return _noise;
            var bmp = new Bitmap(96, 96, PixelFormat.Format32bppPArgb);
            var rnd = new Random(20261205);
            for (int y = 0; y < bmp.Height; y++)
            {
                for (int x = 0; x < bmp.Width; x++)
                {
                    int a = rnd.Next(0, 9);
                    bmp.SetPixel(x, y, Color.FromArgb(a, 235, 242, 255));
                }
            }
            _noise = bmp;
            return _noise;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }

    /// <summary>带云母底色的面板。</summary>
    public class MicaPanel : Panel
    {
        public int GlassAlpha { get; set; } = 190;

        public MicaPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Mica.PaintFor(this, e.Graphics, ClientRectangle, GlassAlpha);
        }
    }

    /// <summary>带云母底色的流式布局面板。</summary>
    public class MicaFlowPanel : FlowLayoutPanel
    {
        public int GlassAlpha { get; set; } = 40;

        public MicaFlowPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Mica.PaintFor(this, e.Graphics, ClientRectangle, GlassAlpha);
        }
    }

    /// <summary>带云母底色的表格布局面板。</summary>
    public class MicaTablePanel : TableLayoutPanel
    {
        public int GlassAlpha { get; set; } = 40;

        public MicaTablePanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Mica.PaintFor(this, e.Graphics, ClientRectangle, GlassAlpha);
        }
    }
}
