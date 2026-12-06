using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DouJian
{
    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(10, 13, 19);
        public static readonly Color Bg2 = Color.FromArgb(14, 18, 26);
        public static readonly Color Panel = Color.FromArgb(19, 24, 35);
        public static readonly Color Panel2 = Color.FromArgb(24, 30, 43);
        public static readonly Color PanelHover = Color.FromArgb(31, 39, 55);
        public static readonly Color Border = Color.FromArgb(39, 48, 64);
        public static readonly Color BorderSoft = Color.FromArgb(30, 38, 52);
        public static readonly Color Text = Color.FromArgb(232, 237, 247);
        public static readonly Color Muted = Color.FromArgb(139, 151, 173);
        public static readonly Color Muted2 = Color.FromArgb(96, 108, 128);
        public static readonly Color Accent = Color.FromArgb(91, 140, 255);
        public static readonly Color AccentDeep = Color.FromArgb(118, 92, 255);
        public static readonly Color Accent2 = Color.FromArgb(34, 211, 238);
        public static readonly Color Green = Color.FromArgb(52, 211, 153);
        public static readonly Color Purple = Color.FromArgb(167, 139, 250);
        public static readonly Color Pink = Color.FromArgb(255, 92, 122);
        public static readonly Color Gold = Color.FromArgb(251, 191, 36);
        public static readonly Color Danger = Color.FromArgb(248, 113, 113);

        private static readonly Dictionary<string, Font> FontCache = new Dictionary<string, Font>();

        public static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            string key = size.ToString("0.##") + "|" + (int)style;
            if (!FontCache.TryGetValue(key, out var f))
            {
                f = new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
                FontCache[key] = f;
            }
            return f;
        }

        public static Color Alpha(Color c, int a) => Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);

        /// <summary>先铺云母底，再清成父容器颜色；避免透明父级被清成黑块。</summary>
        public static void ClearBackground(Control control, Graphics g, Color fallback)
        {
            if (control == null || g == null) return;
            if (Mica.PaintSurfaceBehind(control, g, control.ClientRectangle)) return;
            g.Clear(control.Parent?.BackColor ?? fallback);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            if (r.Width <= 2 || r.Height <= 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color color, Rectangle r, int radius)
        {
            using var path = Round(r, radius);
            using var b = new SolidBrush(color);
            g.FillPath(b, path);
        }

        public static void DrawRound(Graphics g, Color color, Rectangle r, int radius, float width = 1f)
        {
            using var path = Round(r, radius);
            using var p = new Pen(color, width);
            g.DrawPath(p, path);
        }

        public static void EnableDarkTitleBar(Form form)
        {
            try
            {
                int useDark = 1;
                DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int));
                int corner = 2;
                DwmSetWindowAttribute(form.Handle, 33, ref corner, sizeof(int));
            }
            catch { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    }

    public enum UiButtonKind { Primary, Soft, Ghost, Danger, Success }

    public class UiButton : Button
    {
        private bool _hover;
        private bool _down;
        public UiButtonKind Kind { get; set; } = UiButtonKind.Soft;
        public int Radius { get; set; } = 10;

        public UiButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f);
            Cursor = Cursors.Hand;
            Size = new Size(100, 36);
            TabStop = false;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.ClearBackground(this, g, Theme.Bg);

            Color fill, text, border;
            switch (Kind)
            {
                case UiButtonKind.Primary:
                    fill = _down ? Color.FromArgb(73, 112, 214) : _hover ? Color.FromArgb(105, 153, 255) : Theme.Accent;
                    text = Color.White;
                    border = Color.Transparent;
                    break;
                case UiButtonKind.Danger:
                    fill = _down ? Color.FromArgb(70, 30, 38) : _hover ? Color.FromArgb(84, 36, 45) : Color.FromArgb(52, 26, 34);
                    text = Theme.Danger;
                    border = Color.FromArgb(96, 45, 55);
                    break;
                case UiButtonKind.Success:
                    fill = _down ? Color.FromArgb(35, 150, 110) : _hover ? Color.FromArgb(52, 211, 153) : Color.FromArgb(40, 170, 126);
                    text = Color.White;
                    border = Color.Transparent;
                    break;
                case UiButtonKind.Ghost:
                    fill = _hover ? Theme.PanelHover : Color.Transparent;
                    text = _hover ? Theme.Text : Theme.Muted;
                    border = Color.Transparent;
                    break;
                default:
                    fill = _down ? Theme.Panel : _hover ? Theme.PanelHover : Theme.Panel2;
                    text = Theme.Text;
                    border = _hover ? Color.FromArgb(58, 70, 92) : Theme.Border;
                    break;
            }

            if (!Enabled)
            {
                fill = Color.FromArgb(24, 28, 38);
                text = Theme.Muted2;
                border = Theme.BorderSoft;
            }

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            if (Kind == UiButtonKind.Primary && Enabled)
            {
                using var path = Theme.Round(rect, Radius);
                using var grad = new LinearGradientBrush(ClientRectangle, fill, Theme.AccentDeep, 0f);
                g.FillPath(grad, path);
            }
            else
            {
                Theme.FillRound(g, fill, rect, Radius);
            }
            if (border.A > 0 && border != Color.Transparent)
                Theme.DrawRound(g, border, rect, Radius);

            var textRect = new Rectangle(4, 0, Width - 8, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    public class SliderEx : Control
    {
        private double _min = 0;
        private double _max = 100;
        private double _value = 0;
        private bool _drag;
        public bool Integer { get; set; }
        public double Step { get; set; } = 0;

        public event EventHandler ValueChanged;
        public event EventHandler DragCompleted;

        public double Minimum { get => _min; set { _min = value; Invalidate(); } }
        public double Maximum { get => _max; set { _max = value; Invalidate(); } }

        public double Value
        {
            get => _value;
            set
            {
                double v = Math.Max(_min, Math.Min(_max, value));
                if (Integer) v = Math.Round(v);
                if (Step > 0) v = Math.Round((v - _min) / Step) * Step + _min;
                if (Math.Abs(v - _value) < 0.00001) return;
                _value = v;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public SliderEx()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Height = 24;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
        }

        private double ValueFromX(int x)
        {
            int pad = 8;
            double ratio = (double)(x - pad) / Math.Max(1, Width - pad * 2);
            ratio = Math.Max(0, Math.Min(1, ratio));
            return _min + ratio * (_max - _min);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _drag = true;
                Capture = true;
                Value = ValueFromX(e.X);
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_drag)
            {
                Value = ValueFromX(e.X);
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_drag)
            {
                _drag = false;
                Capture = false;
                DragCompleted?.Invoke(this, EventArgs.Empty);
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            double step = Step > 0 ? Step : (_max - _min) / 50.0;
            Value += e.Delta > 0 ? step : -step;
            DragCompleted?.Invoke(this, EventArgs.Empty);
            base.OnMouseWheel(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double step = Step > 0 ? Step : (_max - _min) / 50.0;
            if (e.KeyCode == Keys.Left) { Value -= step; DragCompleted?.Invoke(this, EventArgs.Empty); e.Handled = true; }
            if (e.KeyCode == Keys.Right) { Value += step; DragCompleted?.Invoke(this, EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.ClearBackground(this, g, Theme.Panel);
            int pad = 8;
            int cy = Height / 2;
            int w = Math.Max(1, Width - pad * 2);
            var track = new Rectangle(pad, cy - 2, w, 4);
            Theme.FillRound(g, Theme.Border, track, 2);
            double ratio = _max > _min ? (_value - _min) / (_max - _min) : 0;
            ratio = Math.Max(0, Math.Min(1, ratio));
            int filled = (int)Math.Round(w * ratio);
            if (filled > 1)
                Theme.FillRound(g, Theme.Accent, new Rectangle(pad, cy - 2, filled, 4), 2);
            int tx = pad + filled;
            using var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
            g.FillEllipse(shadow, tx - 8, cy - 8, 16, 16);
            g.FillEllipse(Brushes.White, tx - 7, cy - 7, 14, 14);
            using var pen = new Pen(Theme.Accent, 2f);
            g.DrawEllipse(pen, tx - 7, cy - 7, 14, 14);
        }
    }

    public class LabeledSlider : Control
    {
        private readonly SliderEx _slider;
        private string _caption = "";
        private string _suffix = "";
        private bool _setting;

        public event EventHandler ValueChanged;
        public event EventHandler DragCompleted;

        public string Caption { get => _caption; set { _caption = value; Invalidate(); } }
        public string Suffix { get => _suffix; set { _suffix = value; Invalidate(); } }
        public bool Integer { get => _slider.Integer; set => _slider.Integer = value; }
        public double Minimum { get => _slider.Minimum; set => _slider.Minimum = value; }
        public double Maximum { get => _slider.Maximum; set => _slider.Maximum = value; }
        public double Step { get => _slider.Step; set => _slider.Step = value; }

        public double Value
        {
            get => _slider.Value;
            set
            {
                _setting = true;
                _slider.Value = value;
                _setting = false;
                Invalidate();
            }
        }

        public LabeledSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Height = 52;
            BackColor = Color.Transparent;
            _slider = new SliderEx { Location = new Point(0, 26), Height = 24, Width = Width };
            _slider.ValueChanged += (s, e) =>
            {
                Invalidate();
                if (!_setting) ValueChanged?.Invoke(this, EventArgs.Empty);
            };
            _slider.DragCompleted += (s, e) => DragCompleted?.Invoke(this, EventArgs.Empty);
            Controls.Add(_slider);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _slider.Width = Width;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.ClearBackground(this, g, Theme.Panel);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            TextRenderer.DrawText(g, _caption, Theme.Font(9f), new Rectangle(0, 0, Width - 80, 22), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            string val = Integer ? $"{Value:0}{Suffix}" : $"{Value:0.##}{Suffix}";
            TextRenderer.DrawText(g, val, Theme.Font(9f, FontStyle.Bold), new Rectangle(Width - 90, 0, 90, 22), Theme.Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    public class ToggleSwitch : Control
    {
        private bool _checked;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get => _checked;
            set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
        }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.ClearBackground(this, g, Theme.Panel);
            var track = new Rectangle(2, 3, Width - 4, Height - 6);
            Theme.FillRound(g, _checked ? Theme.Accent : Theme.Border, track, track.Height / 2);
            int d = Height - 8;
            int x = _checked ? Width - d - 4 : 4;
            g.FillEllipse(Brushes.White, x, 4, d, d);
        }
    }

    public class DarkComboBox : ComboBox
    {
        public DarkComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            BackColor = Theme.Panel2;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f);
            ItemHeight = 26;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            var back = selected ? Theme.Accent : Theme.Panel2;
            using var b = new SolidBrush(back);
            g.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(g, Items[e.Index].ToString(), Font,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 10, e.Bounds.Height),
                selected ? Color.White : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    public class UiTextBox : UserControl
    {
        private readonly TextBox _inner;
        private bool _focused;

        public new event EventHandler TextChanged;

        public TextBox Inner => _inner;

        public new string Text
        {
            get => _inner.Text;
            set => _inner.Text = value;
        }

        public string PlaceholderText { get => _inner.PlaceholderText; set => _inner.PlaceholderText = value; }
        public bool Multiline { get => _inner.Multiline; set { _inner.Multiline = value; } }
        public bool ReadOnly { get => _inner.ReadOnly; set => _inner.ReadOnly = value; }
        public HorizontalAlignment TextAlign { get => _inner.TextAlign; set => _inner.TextAlign = value; }

        public UiTextBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
            _inner = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = Theme.Font(9.5f),
                Location = new Point(9, 8),
                Width = 132
            };
            _inner.TextChanged += (s, e) => TextChanged?.Invoke(this, e);
            _inner.GotFocus += (s, e) => { _focused = true; Invalidate(); };
            _inner.LostFocus += (s, e) => { _focused = false; Invalidate(); };
            Controls.Add(_inner);
            Height = 38;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int top = Multiline ? 7 : Math.Max(4, (Height - _inner.PreferredHeight) / 2);
            _inner.SetBounds(9, top, Math.Max(10, Width - 18), Math.Max(20, Height - top - 6));
        }

        public void SelectAllText()
        {
            _inner.Focus();
            _inner.SelectAll();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.ClearBackground(this, g, Theme.Panel);
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, Theme.Panel, rect, 8);
            Theme.DrawRound(g, _focused ? Theme.Accent : Theme.Border, rect, 8);
        }
    }

    public class ProgressBarEx : Control
    {
        private int _value;
        public int Value
        {
            get => _value;
            set { _value = Math.Max(0, Math.Min(100, value)); Invalidate(); }
        }

        public ProgressBarEx()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Height = 10;
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.ClearBackground(this, g, Theme.Panel);
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, Theme.Border, rect, Height / 2);
            int w = (int)((Width - 2) * _value / 100.0);
            if (w > 1)
            {
                using var path = Theme.Round(new Rectangle(1, 1, Math.Max(2, w), Height - 2), (Height - 2) / 2);
                using var grad = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(2, Width), Height), Theme.Accent, Theme.Accent2, 0f);
                g.FillPath(grad, path);
            }
        }
    }

    public class LogoBox : Control
    {
        public LogoBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(38, 38);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.ClearBackground(this, g, Theme.Bg);
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using var path = Theme.Round(r, 11);
            using var grad = new LinearGradientBrush(r, Theme.Accent, Theme.AccentDeep, 45f);
            g.FillPath(grad, path);
            TextRenderer.DrawText(g, "剪", Theme.Font(16f, FontStyle.Bold), r, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}

