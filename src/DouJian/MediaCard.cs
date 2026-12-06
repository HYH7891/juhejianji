using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace DouJian
{
    public class MediaCard : Control
    {
        private bool _hover;
        private bool _pressed;
        private Point _downPoint;
        private bool _dragStarted;

        public MediaItem Item { get; }
        public event EventHandler AddRequested;
        public event EventHandler RemoveRequested;
        public event EventHandler RevealRequested;

        public MediaCard(MediaItem item)
        {
            Item = item;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(248, 178);
            Margin = new Padding(0, 0, 0, 10);
            Cursor = Cursors.Hand;
            BackColor = Theme.Bg2;

            var tip = new ToolTip();
            tip.SetToolTip(this, item.Path);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                _downPoint = e.Location;
                _dragStarted = false;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_pressed && !_dragStarted && e.Button == MouseButtons.Left)
            {
                if (Math.Abs(e.X - _downPoint.X) + Math.Abs(e.Y - _downPoint.Y) > 6)
                {
                    _dragStarted = true;
                    try
                    {
                        var data = new DataObject();
                        data.SetData("DouJianMedia", Item);
                        DoDragDrop(data, DragDropEffects.Copy);
                    }
                    catch { }
                    _pressed = false;
                    Invalidate();
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            AddRequested?.Invoke(this, EventArgs.Empty);
            base.OnDoubleClick(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                var menu = new ContextMenuStrip
                {
                    BackColor = Theme.Panel2,
                    ForeColor = Theme.Text,
                    Renderer = new ToolStripProfessionalRenderer(new DarkMenuColorTable()),
                    Font = Theme.Font(9.5f)
                };
                var add = new ToolStripMenuItem("添加到时间线");
                add.Click += (s, ev) => AddRequested?.Invoke(this, EventArgs.Empty);
                var reveal = new ToolStripMenuItem("在文件夹中显示");
                reveal.Click += (s, ev) => RevealRequested?.Invoke(this, EventArgs.Empty);
                var remove = new ToolStripMenuItem("从素材库移除");
                remove.ForeColor = Theme.Danger;
                remove.Click += (s, ev) => RemoveRequested?.Invoke(this, EventArgs.Empty);
                menu.Items.Add(add);
                menu.Items.Add(reveal);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(remove);
                menu.Show(this, e.Location);
            }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            Theme.ClearBackground(this, g, Theme.Bg2);

            var card = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(card, 12))
            {
                using var bg = new SolidBrush(_hover ? Theme.PanelHover : Theme.Panel2);
                g.FillPath(bg, path);
            }

            var thumbRect = new Rectangle(6, 6, Width - 13, 122);
            using (var path = Theme.Round(thumbRect, 9))
            {
                var old = g.Clip;
                g.SetClip(path);
                using (var bg = new SolidBrush(Color.FromArgb(15, 19, 28)))
                    g.FillRectangle(bg, thumbRect);
                var img = Item.ThumbImage;
                if (img != null)
                {
                    double scale = Math.Max((double)thumbRect.Width / img.Width, (double)thumbRect.Height / img.Height);
                    int dw = (int)Math.Ceiling(img.Width * scale);
                    int dh = (int)Math.Ceiling(img.Height * scale);
                    var dest = new Rectangle(thumbRect.X + (thumbRect.Width - dw) / 2, thumbRect.Y + (thumbRect.Height - dh) / 2, dw, dh);
                    g.DrawImage(img, dest);
                }
                else
                {
                    TextRenderer.DrawText(g, Item.Kind == MediaKind.Audio ? "♪" : "▶", Theme.Font(28f),
                        thumbRect, Theme.Muted2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                using (var shade = new LinearGradientBrush(
                    new Rectangle(thumbRect.X, thumbRect.Bottom - 44, thumbRect.Width, 44),
                    Color.Transparent, Color.FromArgb(170, 0, 0, 0), 90f))
                {
                    g.FillRectangle(shade, new Rectangle(thumbRect.X, thumbRect.Bottom - 44, thumbRect.Width, 44));
                }
                g.Clip = old;
            }

            Color kindColor = Item.Kind == MediaKind.Video ? Theme.Accent
                            : Item.Kind == MediaKind.Image ? Theme.Purple : Theme.Green;
            var badge = new Rectangle(12, 12, 42, 20);
            Theme.FillRound(g, Color.FromArgb(205, 10, 14, 22), badge, 6);
            TextRenderer.DrawText(g, Item.KindLabel, Theme.Font(8f, FontStyle.Bold), badge, kindColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            var durBadge = new Rectangle(thumbRect.Right - 58, thumbRect.Bottom - 26, 50, 19);
            Theme.FillRound(g, Color.FromArgb(210, 10, 14, 22), durBadge, 6);
            TextRenderer.DrawText(g, Item.DurationLabel, Theme.Font(7.5f), durBadge, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            if (_hover)
            {
                var play = new Rectangle(thumbRect.X + thumbRect.Width / 2 - 19, thumbRect.Y + thumbRect.Height / 2 - 19, 38, 38);
                using var b = new SolidBrush(Color.FromArgb(210, 91, 140, 255));
                g.FillEllipse(b, play);
                using var pen = new Pen(Color.White, 2f) { LineJoin = LineJoin.Round };
                var pts = new[] { new PointF(play.X + 14, play.Y + 10), new PointF(play.X + 27, play.Y + 19), new PointF(play.X + 14, play.Y + 28) };
                g.FillPolygon(Brushes.White, pts);
            }

            string name = Item.Name ?? "";
            TextRenderer.DrawText(g, name, Theme.Font(9.3f, FontStyle.Bold),
                new Rectangle(9, 134, Width - 18, 20), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, "双击添加  ·  " + Item.KindLabel, Theme.Font(8f),
                new Rectangle(9, 154, Width - 18, 16), Theme.Muted2,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            using var border = new Pen(_hover ? Theme.Accent : Theme.BorderSoft, _hover ? 1.4f : 1f);
            using var path2 = Theme.Round(card, 12);
            g.DrawPath(border, path2);
        }
    }

    public class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Theme.PanelHover;
        public override Color MenuItemBorder => Theme.Border;
        public override Color ToolStripDropDownBackground => Theme.Panel2;
        public override Color ImageMarginGradientBegin => Theme.Panel2;
        public override Color ImageMarginGradientMiddle => Theme.Panel2;
        public override Color ImageMarginGradientEnd => Theme.Panel2;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
    }
}

