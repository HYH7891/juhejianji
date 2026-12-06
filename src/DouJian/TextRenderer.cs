using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Text;

namespace DouJian
{
    public class TextLayout
    {
        public string PngPath { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public TextItem Item { get; set; }
    }

    public static class TextPainter
    {
        private static readonly string[] FontFallbacks = { "Microsoft YaHei UI", "Microsoft YaHei", "微软雅黑", "SimHei", "Arial" };

        public static Color ParseColor(string hex, Color fallback)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(hex)) return fallback;
                if (!hex.StartsWith("#")) hex = "#" + hex;
                return ColorTranslator.FromHtml(hex);
            }
            catch { return fallback; }
        }

        private static string PickFamily(string requested, out FontStyle styleAvailable)
        {
            styleAvailable = FontStyle.Regular;
            var installed = new InstalledFontCollection().Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(requested) && installed.Contains(requested)) return requested;
            foreach (var f in FontFallbacks)
                if (installed.Contains(f)) return f;
            return SystemFonts.DefaultFont.FontFamily.Name;
        }

        public static TextLayout Render(TextItem t, int canvasW, int canvasH, string outPath)
        {
            string text = string.IsNullOrEmpty(t.Text) ? " " : t.Text.Replace("\r", "");
            var lines = text.Split('\n');
            if (lines.Length == 0) lines = new[] { " " };

            double scale = canvasH / 1080.0;
            float fontPx = (float)Math.Max(10, t.FontSize * scale);
            string family = PickFamily(t.FontFamily, out _);
            var style = t.Bold ? FontStyle.Bold : FontStyle.Regular;
            var fillColor = ParseColor(t.Color, Color.White);
            var outlineColor = ParseColor(t.OutlineColor, Color.Black);
            float outline = (float)Math.Max(0, t.OutlineWidth * scale);
            float shadowOff = t.Shadow ? (float)Math.Max(2, 5 * scale) : 0;

            float maxAllowed = canvasW * 0.88f;
            Font font = new Font(family, fontPx, style, GraphicsUnit.Pixel);
            SizeF[] measured;
            float lineH;
            StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            sf.Alignment = StringAlignment.Near;
            sf.LineAlignment = StringAlignment.Near;

            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    measured = lines.Select(l => g.MeasureString(string.IsNullOrEmpty(l) ? " " : l, font, new PointF(0, 0), sf)).ToArray();
                    float widest = measured.Max(m => m.Width);
                    if (widest <= maxAllowed || fontPx <= 14) break;
                    font.Dispose();
                    fontPx = Math.Max(14, fontPx * 0.9f);
                    font = new Font(family, fontPx, style, GraphicsUnit.Pixel);
                }
                measured = lines.Select(l => g.MeasureString(string.IsNullOrEmpty(l) ? " " : l, font, new PointF(0, 0), sf)).ToArray();
                lineH = font.GetHeight(g) * 1.16f;
            }

            float widestFinal = measured.Max(m => m.Width);
            float pad = outline * 2 + 10 * (float)scale + shadowOff + 2;
            int bw = Math.Max(4, (int)Math.Ceiling(widestFinal + pad * 2));
            int bh = Math.Max(4, (int)Math.Ceiling(lineH * lines.Length + pad * 2));
            bw = Math.Min(bw, Math.Max(8, canvasW - 4));
            bh = Math.Min(bh, Math.Max(8, canvasH - 4));

            using var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                using var fillBrush = new SolidBrush(fillColor);
                using var outlinePen = new Pen(outlineColor, Math.Max(0.1f, outline * 2f)) { LineJoin = LineJoin.Round };
                using var shadowBrush = new SolidBrush(Color.FromArgb(130, 0, 0, 0));

                float y = pad;
                foreach (var line in lines)
                {
                    string drawLine = string.IsNullOrEmpty(line) ? " " : line;
                    using var path = new GraphicsPath();
                    path.AddString(drawLine, font.FontFamily, (int)font.Style, font.Size, new PointF(pad, y), sf);

                    if (shadowOff > 0)
                    {
                        g.TranslateTransform(shadowOff, shadowOff);
                        g.FillPath(shadowBrush, path);
                        g.ResetTransform();
                    }
                    if (outline > 0.05f)
                        g.DrawPath(outlinePen, path);
                    g.FillPath(fillBrush, path);
                    y += lineH;
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? Ffmpeg.CacheDir);
            bmp.Save(outPath, ImageFormat.Png);

            int lw = bw, lh = bh;
            float marginX = canvasW * 0.055f;
            float marginY = canvasH * 0.06f;
            float x = t.HAlign == TextHAlign.Left ? marginX
                    : t.HAlign == TextHAlign.Center ? (canvasW - lw) / 2f
                    : canvasW - lw - marginX;
            float yy = t.VAlign == TextVAlign.Top ? marginY
                     : t.VAlign == TextVAlign.Middle ? (canvasH - lh) / 2f
                     : canvasH - lh - canvasH * 0.09f;

            return new TextLayout
            {
                PngPath = outPath,
                Width = lw,
                Height = lh,
                X = (int)Math.Round(Math.Max(0, Math.Min(canvasW - lw, x))),
                Y = (int)Math.Round(Math.Max(0, Math.Min(canvasH - lh, yy))),
                Item = t
            };
        }

        public static TextLayout RenderSimple(string text, string fontFamily, float fontPx, Color fill, Color outline, int canvasW, int canvasH, string outPath)
        {
            var t = new TextItem
            {
                Text = text,
                FontFamily = fontFamily,
                FontSize = fontPx,
                Bold = true,
                Color = $"#{fill.R:X2}{fill.G:X2}{fill.B:X2}",
                OutlineColor = $"#{outline.R:X2}{outline.G:X2}{outline.B:X2}",
                OutlineWidth = 2,
                HAlign = TextHAlign.Right,
                VAlign = TextVAlign.Bottom
            };
            return Render(t, canvasW, canvasH, outPath);
        }
    }
}

