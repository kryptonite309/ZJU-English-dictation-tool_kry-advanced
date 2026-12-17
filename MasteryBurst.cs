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
        internal static readonly Color Snow = Color.FromArgb(245, 250, 255);
        internal static readonly Color Edge = Color.FromArgb(147, 217, 255);
        private static readonly Color Shade = Color.FromArgb(3, 6, 12);
        private readonly string word;
        private readonly int reverseFrom;
        private PointF[] offsets;
        internal string Word { get { return word; } }
        internal int RestoreAt { get { return reverseFrom; } }
        private SlicedWord shape;
        internal readonly bool Still;
        internal volatile int Displayed;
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
        internal static Color Fade(Color color, float opacity)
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

        internal bool Opaque(int elapsed)
        {
            return elapsed < Duration && (Still || (Frame(elapsed) <= Launch
                && (!Restoring || elapsed <= Duration - 115)));
        }

        internal SlicedWord.Piece Prepare()
        {
            if (shape == null)
            {
                shape = new SlicedWord(word);
                offsets = new PointF[shape.Cuts.Length];
            }
            return shape.Stage(0)[0];
        }

        internal void Draw(Graphics g, Size viewport, int elapsed)
        {
            if (elapsed >= Duration || viewport.Width < 60 || viewport.Height < 32) return;
            using (var ink = new SoftwareInk(g)) Draw(ink, viewport, elapsed);
        }

        // Both backends evaluate the same continuous clock. A slow paint or a
        // different display rate changes sampling, never the cuts or their speed.
        internal void Draw(IMasteryInk ink, Size viewport, float elapsed)
        {
            if (shape == null) Prepare();
            float time = Still ? 0 : Restoring ? Math.Max(0, reverseFrom - elapsed * 1.5f) : elapsed;
            float alpha = Still || !Restoring ? 1 : Unit((Duration - elapsed) / 115f);
            float reveal = Unit((time - Launch) / 395f);
            float scale = Math.Min(viewport.Width / 895f, viewport.Height / 251f);
            float focus = Still || Restoring ? 1 : 1 - .075f * (1 - Ease(time / 64f));
            // A late undo used to spend its first refreshes drawing a fully
            // transparent frame. Reveal the distant shards immediately. A live
            // reversal still uses exactly the opacity of the interrupted frame.
            float veil = reverseFrom == End ? Math.Max(.10f, 1 - reveal) : 1 - reveal;
            ink.Begin(viewport, scale * focus, Fade(Shade, veil * alpha));
            if (Still)
            {
                var software = (SoftwareInk)ink;
                software.ShiftForCaption();
                DrawPieces(ink, 0, 1);
                software.Caption(Restoring ? "已还原" : "已掌握", shape.Height);
                return;
            }

            DrawPieces(ink, time, alpha);
            for (int i = 0; i < shape.Cuts.Length; i++)
                DrawCut(ink, shape.Cuts[i], time, i == shape.Cuts.Length - 1, viewport.Width / scale);
            if (time >= Launch && time < End) DrawFilings(ink, time);
            if (Restoring && time == 0)
            {
                float ms = elapsed - reverseFrom * 2 / 3;
                if (ms < 168) ink.Reflection(shape.Stage(0)[0],
                    (shape.Width + 128) * (Unit(ms / 168f) - .5f), shape.Height + 18, alpha);
            }
        }

        private void DrawPieces(IMasteryInk ink, float time, float alpha)
        {
            int count = 0;
            while (count < shape.Cuts.Length && time >= shape.Cuts[count].Time)
            {
                var blade = shape.Cuts[count];
                float amount = Ease((time - blade.Time) / 63f);
                float gap = count == shape.Cuts.Length - 1 ? 5 : 1.9f;
                offsets[count++] = new PointF(amount * (blade.U * 2.8f - blade.V * gap),
                    amount * (blade.V * 2.8f + blade.U * gap));
            }
            var parts = shape.Stage(count);
            float flight = Unit((time - Launch) / (End - Launch));
            for (int i = 0; i < parts.Count; i++)
            {
                var piece = parts[i];
                float x = 0, y = 0, radians = 0, opacity = alpha;
                for (int j = 0; j < count; j++)
                {
                    float sign = (piece.Mask & (1 << j)) == 0 ? -1 : 1;
                    x += sign * offsets[j].X;
                    y += sign * offsets[j].Y;
                }
                if (flight > 0)
                {
                    int seed = i + piece.Mask * 31 + 1;
                    var box = piece.Bounds;
                    float cx = box.Left + box.Width / 2, cy = box.Top + box.Height / 2;
                    float vx = 324 * cx / shape.Width + 147 * Noise(seed);
                    float vy = 226 * cy / shape.Height + 120 * Noise(seed + 7) - 72;
                    x += vx * flight;
                    y += (vy + 152 * flight) * flight;
                    radians = (float)(214 * Math.PI / 180) * Noise(seed + 53) * flight;
                    float fade = Unit((1 - flight) / (.63f + .20f * Noise(seed + 13)));
                    opacity *= reverseFrom == End ? Math.Max(.32f, fade * fade) : fade * fade;
                }
                if (opacity >= 1 / 255f) ink.Piece(piece, x, y, radians, opacity);
            }
        }

        private void DrawCut(IMasteryInk ink, SlicedWord.Cut cut, float time, bool last, float width)
        {
            float dt = time - cut.Time;
            float life = last ? 162 : 116;
            if (dt < -22 || dt > life) return;
            float power = Unit(1 - Math.Max(0, dt) / life);
            float length = Math.Min(width * .83f, 285 + 332 * Math.Abs(cut.U));
            float start = -length + .38f * length * Ease((dt - 28) / life);
            float end = length * (2 * Unit((dt + 22) / 44f) - 1);
            if (end - start < 1) return;
            if (Restoring)
            {
                float radius = Math.Min(238, length) * Unit((dt + 22) / 69f);
                Streak(ink, cut, -radius, radius, .85f * power, .68f * power);
                return;
            }
            float r = (last ? 3.6f : 1.8f) * power;
            Streak(ink, cut, start, end, r, power);
            if (dt > -20 && dt < 26)
            {
                float tip = end - 42;
                Streak(ink, cut, tip - 114, tip + 53, r * 1.12f, power);
                float degrees = (float)(Math.Atan2(cut.V, cut.U) * 180 / Math.PI) + 83;
                var cross = new SlicedWord.Cut(0, cut.X + tip * cut.U, cut.Y + tip * cut.V, degrees);
                Streak(ink, cross, -19, 19, .96f, power);
            }
            if (dt > -7 && dt < 69)
                Streak(ink, cut, start * .66f, end * .95f, .45f, .55f * power, 4 + 6 * (1 - power));
        }

        private static void Streak(IMasteryInk ink, SlicedWord.Cut line, float start, float end,
            float radius, float strength, float side = 0)
        {
            if (radius <= 0 || strength <= 0 || end - start < 1) return;
            float center = (start + end) / 2;
            float x = line.X + center * line.U - side * line.V;
            float y = line.Y + center * line.V + side * line.U;
            for (int i = 3; i >= 0; i--)
            {
                float size = radius * (1 + i * i * .84f);
                Color color = i == 0 ? Fade(Color.White, strength) : Fade(Edge, strength * .57f / (i * i));
                if (color.A > 0) ink.Diamond(x, y, line.U, line.V, (end - start) / 2, size, color);
            }
        }

        private void DrawFilings(IMasteryInk ink, float time)
        {
            float t = Unit((time - Launch) / 428f);
            if (t >= 1) return;
            var color = Fade(Edge, (1 - t) * .92f);
            for (int i = 0; i < 40; i++)
            {
                float ox = shape.Width * .47f * Noise(i + 19), oy = shape.Height * .39f * Noise(i + 2);
                float dx = 120 * Noise(i + 9) + ox * .73f;
                float dy = 160 * Noise(i + 82) + oy - 31;
                float x = ox + dx * t, y = oy + (dy + 78 * t) * t;
                float tail = (1 - t) * (1 + Noise(i + 29)) * .065f;
                ink.Spark(new PointF(x, y), new PointF(x + dx * tail, y + dy * tail),
                    1.15f + Noise(i + 67) * .58f, color);
            }
        }
    }

    internal interface IMasteryInk
    {
        void Begin(Size size, float scale, Color background);
        void Piece(SlicedWord.Piece part, float x, float y, float radians, float alpha);
        void Diamond(float x, float y, float u, float v, float half, float radius, Color color);
        void Spark(PointF start, PointF end, float width, Color color);
        void Reflection(SlicedWord.Piece word, float x, float height, float alpha);
    }

    // Used for reduced motion, printing and machines without hardware composition.
    internal sealed class SoftwareInk : IMasteryInk, IDisposable
    {
        private readonly Graphics g;
        private readonly GraphicsState saved;
        private readonly SolidBrush fill = new SolidBrush(Color.White);
        private readonly Pen pen = new Pen(Color.White);
        private readonly PointF[] points = new PointF[4];

        internal SoftwareInk(Graphics graphics) { g = graphics; saved = g.Save(); }
        public void Dispose() { g.Restore(saved); fill.Dispose(); pen.Dispose(); }

        public void Begin(Size size, float scale, Color background)
        {
            if (background.A != 0)
            {
                fill.Color = background;
                g.FillRectangle(fill, 0, 0, size.Width, size.Height);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(size.Width / 2f, size.Height / 2f);
            g.ScaleTransform(scale, scale);
        }

        internal void ShiftForCaption() { g.TranslateTransform(0, -16); }
        internal void Caption(string text, float height)
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            fill.Color = MasteryBurst.Edge;
            using (var label = new Font("Microsoft YaHei UI", 19, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
                g.DrawString(text, label, fill, 0, height / 2 + 10, center);
        }

        public void Piece(SlicedWord.Piece part, float x, float y, float radians, float alpha)
        {
            var frame = g.Save();
            if (radians != 0)
            {
                var box = part.Bounds;
                float cx = box.Left + box.Width / 2, cy = box.Top + box.Height / 2;
                g.TranslateTransform(x + cx, y + cy);
                g.RotateTransform((float)(radians * 180 / Math.PI));
                g.TranslateTransform(-cx, -cy);
            }
            else g.TranslateTransform(x, y);
            fill.Color = MasteryBurst.Fade(MasteryBurst.Snow, alpha);
            g.FillPath(fill, part.Ink);
            g.Restore(frame);
        }

        public void Diamond(float x, float y, float u, float v, float half, float radius, Color color)
        {
            points[0] = new PointF(x - u * half, y - v * half);
            points[1] = new PointF(x + v * radius, y - u * radius);
            points[2] = new PointF(x + u * half, y + v * half);
            points[3] = new PointF(x - v * radius, y + u * radius);
            fill.Color = color;
            g.FillPolygon(fill, points);
        }

        public void Spark(PointF start, PointF end, float width, Color color)
        {
            pen.Width = width; pen.Color = color;
            g.DrawLine(pen, start, end);
        }

        public void Reflection(SlicedWord.Piece word, float x, float height, float alpha)
        {
            g.SetClip(word.Ink, CombineMode.Intersect);
            using (var brush = new LinearGradientBrush(new PointF(x - 55, 0), new PointF(x + 55, 24),
                MasteryBurst.Fade(MasteryBurst.Edge, 0), MasteryBurst.Fade(MasteryBurst.Edge, alpha)))
            {
                brush.SetBlendTriangularShape(.5f);
                g.FillRectangle(brush, x - 55, -height / 2, 110, height);
            }
        }
    }
}
