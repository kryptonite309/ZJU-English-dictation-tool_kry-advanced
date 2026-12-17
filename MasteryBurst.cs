using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace EnglishDictationTool
{
    // Painted last on the question canvas. Only the small, transparent badge is cached.
    // The next question and its input are already live throughout the effect.
    internal sealed class MasteryBurst : IDisposable
    {
        private const int Width = 464, Height = 164;
        private static readonly Color Gold = Color.FromArgb(255, 205, 96);
        private static readonly Color Light = Color.FromArgb(255, 244, 195);
        private static readonly Color Ink = Color.FromArgb(30, 23, 15);
        private readonly string word;
        private Bitmap badge;
        internal readonly bool Still;
        internal int Duration { get; private set; }

        internal MasteryBurst(string text, bool still)
        {
            word = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            Still = still;
            Duration = still ? 760 : 920;
        }

        public void Dispose()
        {
            if (badge != null) { badge.Dispose(); badge = null; }
        }

        private static float Unit(float t) { return Math.Max(0, Math.Min(1, t)); }
        private static float Ease(float t) { t = 1 - Unit(t); return 1 - t * t * t; }
        private static Color Fade(Color color, float opacity)
        {
            return Color.FromArgb((int)(255 * Unit(opacity)), color);
        }

        internal void Draw(Graphics g, Size viewport, RectangleF prompt, int ms)
        {
            if (ms >= Duration || viewport.Width < 80 || viewport.Height < 36) return;
            float w = viewport.Width, h = viewport.Height;
            // Use the existing text measurements. A short word leaves room beside it.
            // For multi-line prompts fit the seal below the last line when possible.
            float scale = Math.Min(Math.Min(w / 534, h / 221), Math.Min(2.6f, Math.Max(.86f, w / 870)));
            float x = w / 2, contentBottom = prompt.Bottom;
            float side = Math.Min((w - prompt.Right - 22) / 472, (h - prompt.Top - 6) / 156);
            if (prompt.Right < .36f * w && side >= scale * .76f)
            {
                scale = Math.Min(scale, side);
                x = Math.Max(x, prompt.Right + 10 + 225 * scale);
                contentBottom = prompt.Top;
            }
            float fit = (h - contentBottom - 6) / 156;
            bool crowded = fit < scale * .53f;
            if (crowded && !Still) Duration = 570;
            if (ms >= Duration) return;
            if (!crowded) scale = Math.Min(scale, fit);
            float y = crowded ? h * .64f : Math.Max(h * .54f, contentBottom + 3 + 78 * scale);
            float spaceAbove = (y - contentBottom) / scale;
            var saved = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform((float)Math.Round(x), (float)Math.Round(y));
                float opacity = Still ? 1 : Unit((Duration - ms) / 235f);
                float pop = Still ? 1 : .72f + .36f * Ease(ms / 95f) - .08f * Ease((ms - 95) / 145f);
                if (!Still)
                {
                    var layer = g.Save();
                    if (!crowded && prompt.Right > 0 && prompt.Height > 0)
                    {
                        prompt.Offset(-x, -y);
                        prompt.Inflate(5, 2);
                        g.ExcludeClip(Rectangle.Ceiling(prompt));
                    }
                    g.ScaleTransform(scale, scale);
                    if (ms < 360)
                    {
                        var blade = g.Save();
                        DrawBlade(g, w / scale, crowded ? h / scale : Math.Min(h / scale, 2.9f * spaceAbove), ms);
                        g.Restore(blade);
                    }
                    if (ms < 615) DrawSparks(g, ms, crowded ? h / scale : spaceAbove);
                    g.Restore(layer);
                }

                int width = (int)Math.Round(Width * scale), height = (int)Math.Round(Height * scale);
                // Enlarging a bitmap with GDI+ can take a full frame on a 4K desktop.
                // Draw the moving badge as vectors, then cache it once at its settled size.
                int bw = (int)Math.Round(width * pop), bh = (int)Math.Round(height * pop);
                int top = -bh / 2 - (int)Math.Round(9 * scale * (1 - opacity));
                if (bw != width || bh != height)
                {
                    var stamp = g.Save();
                    g.TranslateTransform(-bw / 2, top);
                    PaintBadge(g, bw, bh);
                    g.Restore(stamp);
                }
                else
                {
                    if (badge == null || badge.Width != width || badge.Height != height)
                        MakeBadge(width, height);
                    if (opacity < 1)
                    {
                        using (var alpha = new ImageAttributes())
                        {
                            alpha.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
                            g.DrawImage(badge, new Rectangle(-bw / 2, top, bw, bh),
                                0, 0, width, height, GraphicsUnit.Pixel, alpha);
                        }
                    }
                    else g.DrawImageUnscaled(badge, -bw / 2, top);
                }

                if (!Still && ms < 655)
                {
                    g.ScaleTransform(scale * pop, scale * pop);
                    Glint(g, -101, -63, 25 * (1 - Unit(Math.Abs(ms - 136) / 135f)));
                    Glint(g, 179, -48, 15 * (1 - Unit(Math.Abs(ms - 355) / 170f)));
                    Glint(g, -182, 60, 12 * (1 - Unit(Math.Abs(ms - 495) / 160f)));
                }
            }
            finally { g.Restore(saved); }
        }

        private static void DrawBlade(Graphics g, float w, float h, int ms)
        {
            // A tapered, warm-white cut travels from lower left to upper right.
            float t = Ease(ms / 190f);
            float end = w * (.04f + .58f * t), start = w * (-.62f + .77f * Ease((ms - 132) / 260f));
            float strength = 1 - Unit((ms - 100) / 260f);
            float slope = Math.Min(.32f, h * .53f / w);
            g.RotateTransform(-(float)(Math.Atan(slope) * 180 / Math.PI));
            using (var brush = new SolidBrush(Gold))
            {
                float center = start + .54f * (end - start);
                for (int i = 4; i >= 0; i--)
                {
                    float thickness = strength * (2.6f + i * i * 1.45f);
                    brush.Color = Fade(i == 0 ? Light : Gold, strength * (i < 2 ? 1 : .3f / (i - 1)));
                    g.FillPolygon(brush, new[] { new PointF(start, 0), new PointF(center, -thickness),
                        new PointF(end, 0), new PointF(center, thickness) });
                }
                brush.Color = Fade(Gold, strength);
                g.FillPolygon(brush, new[] { new PointF(start + 20, 15), new PointF(center, 5),
                    new PointF(start + 76, 15) });
                g.FillPolygon(brush, new[] { new PointF(end - 32, -11), new PointF(center, -7),
                    new PointF(end - 97, -13) });
            }
            Glint(g, end, 0, 24 * strength);
        }

        private static void DrawSparks(Graphics g, int ms, float spaceAbove)
        {
            float t = Unit((ms - 30) / 585f), travel = Ease(t);
            if (t <= 0) return;
            using (var pen = new Pen(Gold))
            {
                float r = Math.Min(44 + 84 * travel, spaceAbove - 3);
                pen.Color = Fade(Gold, .72f * (1 - Unit(t * 1.8f)));
                pen.Width = 1 + 4 * (1 - travel);
                g.DrawEllipse(pen, -142 - r, -r, 2 * r, 2 * r);
                for (int i = 0; i < 30; i++)
                {
                    // Deterministic trajectories, so no per-frame randomness or particle state.
                    float angle = i * 2.4f, x = (float)Math.Cos(angle), y = (float)Math.Sin(angle);
                    float distance = 54 + (64 + i * 53 % 136) * travel;
                    float length = (9 + i * 23 % 45) * (1 - t);
                    float sx = (i % 3 == 0 ? 126 : -142) + x * distance;
                    float sy = y * distance * .76f + 15 * t * t;
                    float edge = Unit((spaceAbove + sy + Math.Min(0, y * length * .76f) - 2) / 20);
                    if (edge <= 0) continue;
                    pen.Width = 1 + i % 3;
                    pen.Color = Fade(i % 4 == 0 ? Light : Gold, edge * (1 - t * t));
                    g.DrawLine(pen, sx, sy, sx + x * length, sy + y * length * .76f);
                }
            }
        }

        private static void Glint(Graphics g, float x, float y, float r)
        {
            if (r < .5f) return;
            float d = r * .135f;
            using (var fill = new SolidBrush(Light))
                g.FillPolygon(fill, new[] { new PointF(x - r * 1.4f, y), new PointF(x - d, y - d),
                    new PointF(x, y - r), new PointF(x + d, y - d), new PointF(x + r * 1.4f, y),
                    new PointF(x + d, y + d), new PointF(x, y + r), new PointF(x - d, y + d) });
        }

        private void MakeBadge(int width, int height)
        {
            if (badge != null) badge.Dispose();
            badge = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(badge)) PaintBadge(g, width, height);
        }

        private void PaintBadge(Graphics g, int width, int height)
        {
            using (var foil = new LinearGradientBrush(new Point(0, -73), new Point(0, 73),
                Light, Color.FromArgb(230, 150, 42)))
            using (var body = new LinearGradientBrush(new Point(-201, -55), new Point(214, 52),
                Color.FromArgb(69, 49, 25), Color.FromArgb(19, 18, 18)))
            using (var trim = new Pen(foil, 2))
            using (var shadow = new SolidBrush(Color.FromArgb(96, 0, 0, 0)))
            using (var title = new SolidBrush(Gold))
            using (var center = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap,
                Trimming = StringTrimming.EllipsisCharacter })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(width / (float)Width, height / (float)Height);
                g.TranslateTransform(Width / 2, Height / 2);
                var plate = new[] { new Point(-163, -48), new Point(205, -48),
                    new Point(167, 48), new Point(-184, 48) };
                g.TranslateTransform(0, 5);
                g.FillPolygon(shadow, plate);
                g.TranslateTransform(0, -5);
                g.FillPolygon(body, plate);
                g.DrawPolygon(trim, plate);
                g.FillPolygon(foil, new[] { new Point(214, -48), new Point(223, -48),
                    new Point(179, 48), new Point(176, 48) });
                using (var line = new Pen(Fade(Gold, .65f), 1f))
                {
                    g.DrawLine(line, -53, -21, 2, -21);
                    g.DrawLine(line, 96, -21, 151, -21);
                }
                using (var label = new Font("Microsoft YaHei UI", 17, FontStyle.Bold, GraphicsUnit.Pixel))
                    g.DrawString("已 掌 握", label, title, 49, -22, center);

                using (var name = new Font("Microsoft YaHei UI", 32, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    float natural = g.MeasureString(word, name).Width;
                    float size = Math.Min(32, 32 * 243 / Math.Max(1, natural));
                    using (var format = new StringFormat(center))
                    using (var fit = new Font(name.FontFamily, Math.Max(17, size), name.Style, GraphicsUnit.Pixel))
                    {
                        if (size < 17) format.FormatFlags = StringFormatFlags.LineLimit;
                        g.DrawString(word, fit, Brushes.White, new RectangleF(-75, -10, 248, 52), format);
                    }
                }

                // Tilt only the seal. The English word stays horizontal and easy to scan.
                g.TranslateTransform(-142, 0);
                g.RotateTransform(-9);
                using (var outside = ModernUI.Round(new Rectangle(-60, -60, 120, 120), 15))
                using (var inside = ModernUI.Round(new Rectangle(-51, -51, 102, 102), 9))
                using (var border = new Pen(Ink, 2))
                using (var letter = new SolidBrush(Ink))
                using (var glyph = new Font("Microsoft YaHei UI", 78, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    g.TranslateTransform(1, 5);
                    g.FillPath(shadow, outside);
                    g.TranslateTransform(-1, -5);
                    g.FillPath(foil, outside);
                    g.DrawPath(border, inside);
                    g.DrawString("斩", glyph, letter, 0, 0, center);
                }
            }
        }
    }
}
