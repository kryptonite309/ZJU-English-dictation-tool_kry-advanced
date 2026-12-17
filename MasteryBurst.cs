using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace EnglishDictationTool
{
    // A single reversible timeline. The next question is already live underneath;
    // no focusable overlay, sleeps, frame images or changes to the study ledger.
    internal sealed class MasteryBurst : IDisposable
    {
        internal const int End = 970;
        private const int Launch = 492;
        private static readonly Color Snow = Color.FromArgb(245, 250, 255);
        private static readonly Color Edge = Color.FromArgb(147, 217, 255);
        private static readonly Color Shade = Color.FromArgb(3, 6, 12);
        private readonly string word;
        private readonly int reverseFrom;
        private SlicedWord shape;
        internal readonly bool Still;
        internal bool Restoring { get { return reverseFrom >= 0; } }
        internal int Duration { get { return Still ? 540 : Restoring ? reverseFrom * 2 / 3 + 245 : End; } }

        internal MasteryBurst(string text, bool still, int restoreAt = -1)
        {
            word = (text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            Still = still;
            reverseFrom = Math.Min(End, restoreAt);
        }

        public void Dispose()
        {
            if (shape != null) { shape.Dispose(); shape = null; }
        }

        private static float Unit(float t) { return Math.Max(0, Math.Min(1, t)); }
        private static float Ease(float t) { t = 1 - Unit(t); return 1 - t * t * t; }
        private static Color Fade(Color color, float opacity)
        {
            return Color.FromArgb((int)(255 * Unit(opacity)), color);
        }

        // Stable per-piece variation. Undo can replay the same geometry after
        // the original animation, window, or process has already gone away.
        private static float Noise(int i)
        {
            uint x = unchecked((uint)i * 2654435761u);
            x ^= x >> 16;
            x = unchecked(x * 2246822519u);
            return (x >> 16) / 32767.5f - 1;
        }

        internal int Frame(int elapsed)
        {
            return Still ? 0 : Restoring ? Math.Max(0, reverseFrom - elapsed * 3 / 2) : elapsed;
        }

        internal void Draw(Graphics g, Size viewport, int elapsed)
        {
            if (elapsed >= Duration || viewport.Width < 60 || viewport.Height < 32) return;
            if (shape == null) shape = new SlicedWord(word);
            int time = Frame(elapsed);
            float alpha = Still || !Restoring ? 1 : Unit((Duration - elapsed) / 115f);
            float reveal = Unit((time - Launch) / 395f);
            float w = viewport.Width, h = viewport.Height;
            float scale = Math.Min(w / 895f, h / 251f);
            var saved = g.Save();
            try
            {
                float veil = (1 - reveal) * alpha;
                if (veil > 0)
                    using (var ink = new SolidBrush(Fade(Shade, veil)))
                        g.FillRectangle(ink, 0, 0, w, h);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TranslateTransform(w / 2, h / 2);
                g.ScaleTransform(scale, scale);
                if (Still)
                {
                    g.TranslateTransform(0, -16);
                    DrawPieces(g, 0, 1);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (var label = new Font("Microsoft YaHei UI", 19, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var center = new StringFormat { Alignment = StringAlignment.Center })
                    using (var brush = new SolidBrush(Edge))
                        g.DrawString(Restoring ? "已还原" : "已掌握", label, brush, 0, shape.Height / 2 + 10, center);
                    return;
                }

                float focus = 1 - .075f * (1 - Ease(time / 64f));
                if (Restoring) focus = 1;
                g.ScaleTransform(focus, focus);
                DrawPieces(g, time, alpha);
                for (int i = 0; i < shape.Cuts.Length; i++)
                    DrawCut(g, shape.Cuts[i], time, i == shape.Cuts.Length - 1, w / scale);
                if (time >= Launch && time < End) DrawFilings(g, time);
                if (Restoring && time == 0)
                    DrawJoinLight(g, elapsed - reverseFrom * 2 / 3, alpha);
            }
            finally { g.Restore(saved); }
        }

        private void DrawPieces(Graphics g, int time, float alpha)
        {
            int count = 0;
            while (count < shape.Cuts.Length && time >= shape.Cuts[count].Time) count++;
            var parts = shape.Stage(count);
            float flight = Unit((time - Launch) / (float)(End - Launch));
            using (var fill = new SolidBrush(Fade(Snow, alpha)))
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    var piece = parts[i];
                    var path = piece.Ink;
                    var box = piece.Bounds;
                    float x = 0, y = 0;
                    // Slide the two halves apart along the blade and its normal.
                    // All descendants inherit their parent's displacement.
                    for (int j = 0; j < count; j++)
                    {
                        var blade = shape.Cuts[j];
                        float sign = (piece.Mask & (1 << j)) == 0 ? -1 : 1;
                        float amount = sign * Ease((time - blade.Time) / 63f);
                        float gap = j == shape.Cuts.Length - 1 ? 5 : 1.9f;
                        x += amount * (blade.U * 2.8f - blade.V * gap);
                        y += amount * (blade.V * 2.8f + blade.U * gap);
                    }
                    var frame = g.Save();
                    if (flight > 0)
                    {
                        int seed = i + piece.Mask * 31 + 1;
                        float cx = box.Left + box.Width / 2, cy = box.Top + box.Height / 2;
                        float vx = 324 * cx / shape.Width + 147 * Noise(seed);
                        float vy = 226 * cy / shape.Height + 120 * Noise(seed + 7) - 72;
                        x += vx * flight;
                        y += (vy + 152 * flight) * flight;
                        // The linear and angular impulses are constant. Gravity
                        // accelerates the shards downwards as they leave the word.
                        g.TranslateTransform(x + cx, y + cy);
                        g.RotateTransform(214 * Noise(seed + 53) * flight);
                        g.TranslateTransform(-cx, -cy);
                        float fade = Unit((1 - flight) / (.63f + .20f * Noise(seed + 13)));
                        fill.Color = Fade(Snow, alpha * fade * fade);
                    }
                    else g.TranslateTransform(x, y);
                    g.FillPath(fill, path);
                    g.Restore(frame);
                }
            }
        }

        private void DrawCut(Graphics g, SlicedWord.Cut cut, int time, bool last, float width)
        {
            int dt = time - cut.Time;
            float life = last ? 162 : 116;
            if (dt < -22 || dt > life) return;
            float power = Unit(1 - Math.Max(0, dt) / life);
            float length = Math.Min(width * .83f, 285 + 332 * Math.Abs(cut.U));
            float start = -length + .38f * length * Ease((dt - 28) / life);
            float end = length * (2 * Unit((dt + 22) / 44f) - 1);
            if (end - start < 1) return;
            var saved = g.Save();
            g.TranslateTransform(cut.X, cut.Y);
            g.RotateTransform((float)(Math.Atan2(cut.V, cut.U) * 180 / Math.PI));
            if (Restoring)
            {
                // During rewind the fracture closes inward to a fine seam.
                float radius = Math.Min(238, length) * Unit((dt + 22) / 69f);
                Streak(g, -radius, radius, .85f * power, .68f * power);
            }
            else
            {
                float r = (last ? 3.6f : 1.8f) * power;
                Streak(g, start, end, r, power);
                if (dt > -20 && dt < 26)
                {
                    // A short, pointed glint rides the leading edge of the cut.
                    float tip = end - 42;
                    Streak(g, tip - 114, tip + 53, r * 1.12f, power);
                    var cross = g.Save();
                    g.TranslateTransform(tip, 0);
                    g.RotateTransform(83);
                    Streak(g, -19, 19, .96f, power);
                    g.Restore(cross);
                }
                if (dt > -7 && dt < 69)
                {
                    g.TranslateTransform(0, 4 + 6 * (1 - power));
                    Streak(g, start * .66f, end * .95f, .45f, .55f * power);
                }
            }
            g.Restore(saved);
        }

        private static void Streak(Graphics g, float start, float end, float radius, float strength)
        {
            if (radius <= 0 || strength <= 0 || end - start < 1) return;
            float center = (start + end) / 2;
            var points = new[] { new PointF(start, 0), new PointF(), new PointF(end, 0), new PointF() };
            using (var ink = new SolidBrush(Edge))
            {
                for (int i = 3; i >= 0; i--)
                {
                    float size = radius * (1 + i * i * .84f);
                    points[1] = new PointF(center, -size);
                    points[3] = new PointF(center, size);
                    ink.Color = i == 0 ? Fade(Color.White, strength)
                        : Fade(Edge, strength * .57f / (i * i));
                    g.FillPolygon(ink, points);
                }
            }
        }

        private void DrawFilings(Graphics g, int time)
        {
            float t = Unit((time - Launch) / 428f);
            if (t >= 1) return;
            using (var pen = new Pen(Fade(Edge, (1 - t) * .92f), 1))
            {
                for (int i = 0; i < 40; i++)
                {
                    float ox = shape.Width * .47f * Noise(i + 19), oy = shape.Height * .39f * Noise(i + 2);
                    float dx = 120 * Noise(i + 9) + ox * .73f;
                    float dy = 160 * Noise(i + 82) + oy - 31;
                    float x = ox + dx * t, y = oy + (dy + 78 * t) * t;
                    float tail = (1 - t) * (1 + Noise(i + 29)) * .065f;
                    pen.Width = 1.15f + Noise(i + 67) * .58f;
                    g.DrawLine(pen, x, y, x + dx * tail, y + dy * tail);
                }
            }
        }

        private void DrawJoinLight(Graphics g, int ms, float alpha)
        {
            // A single soft reflection runs across the reassembled letters.
            if (ms >= 168) return;
            float t = Unit(ms / 168f);
            float x = (shape.Width + 128) * (t - .5f);
            float height = shape.Height + 18;
            var saved = g.Save();
            g.SetClip(shape.Stage(0)[0].Ink, CombineMode.Intersect);
            using (var brush = new LinearGradientBrush(new PointF(x - 55, 0), new PointF(x + 55, 24),
                Fade(Edge, 0), Fade(Edge, alpha)))
            {
                brush.SetBlendTriangularShape(.5f);
                g.FillRectangle(brush, x - 55, -height / 2, 110, height);
            }
            g.Restore(saved);
        }
    }
}
