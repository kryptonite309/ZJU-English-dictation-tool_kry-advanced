using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace EnglishDictationTool
{
    // One geometry for cutting and reassembly. All distances are in word-local units.
    internal sealed class SlicedWord : IDisposable
    {
        internal struct Cut
        {
            internal readonly int Time;
            internal readonly float X, Y, U, V;
            internal Cut(int time, float x, float y, float degrees)
            {
                Time = time; X = x; Y = y;
                U = (float)Math.Cos(degrees * Math.PI / 180);
                V = (float)Math.Sin(degrees * Math.PI / 180);
            }

            // Signed distance to the actual line used to draw the moving blade.
            internal float Distance(PointF p) { return (p.Y - Y) * U - (p.X - X) * V; }
        }

        internal sealed class Piece
        {
            internal readonly int Mask;
            internal readonly List<PointF[]> Rings;
            private GraphicsPath ink;
            internal RectangleF Bounds { get; private set; }
            internal GraphicsPath Ink
            {
                get
                {
                    if (ink == null)
                    {
                        ink = new GraphicsPath(FillMode.Winding);
                        foreach (var points in Rings) ink.AddPolygon(points);
                    }
                    return ink;
                }
            }

            internal Piece(int mask, List<PointF[]> rings)
            {
                Mask = mask; Rings = rings;
                // The GPU never needs a GDI+ path. Compute the rotation centre
                // directly from these flattened contours for both backends.
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = x0, y1 = x1;
                foreach (var ring in rings)
                    foreach (PointF p in ring)
                    {
                        if (p.X < x0) x0 = p.X;
                        if (p.X > x1) x1 = p.X;
                        if (p.Y < y0) y0 = p.Y;
                        if (p.Y > y1) y1 = p.Y;
                    }
                Bounds = RectangleF.FromLTRB(x0, y0, x1, y1);
            }
            internal void Release() { if (ink != null) ink.Dispose(); }
        }

        internal readonly Cut[] Cuts;
        internal readonly float Width, Height;
        private readonly List<List<Piece>> stages = new List<List<Piece>>();

        internal SlicedWord(string word)
        {
            var rings = new List<PointF[]>();
            using (var outline = new GraphicsPath(FillMode.Winding))
            using (var family = new FontFamily("Segoe UI"))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = StringAlignment.Center;
                format.LineAlignment = StringAlignment.Center;
                string display = Wrap(word);
                outline.AddString(display, family, (int)FontStyle.Bold, 152, PointF.Empty, format);
                // An imported entry may consist entirely of zero-width characters.
                // GraphicsPath.PathPoints throws for a path with no drawable glyphs.
                if (outline.PointCount == 0)
                    outline.AddString("✓", family, (int)FontStyle.Bold, 152, PointF.Empty, format);
                var box = outline.GetBounds();
                float target = display.Contains("\n") ? 142 : 108;
                float scale = Math.Min(1.25f, Math.Min(570 / Math.Max(1, box.Width), target / Math.Max(1, box.Height)));
                Width = Math.Max(8, box.Width * scale);
                Height = Math.Max(8, box.Height * scale);
                using (var transform = new Matrix())
                {
                    transform.Scale(scale, scale);
                    transform.Translate(-box.Left - box.Width / 2, -box.Top - box.Height / 2);
                    outline.Flatten(transform, .28f);
                }
                var points = outline.PathPoints;
                var types = outline.PathTypes;
                // Keep winding intact, including the holes in letters like a, o and g.
                for (int i = 0; i < points.Length; )
                {
                    int end = i + 1;
                    while (end < points.Length && (types[end] & 7) != (byte)PathPointType.Start) end++;
                    if (end - i >= 3)
                    {
                        var ring = new PointF[end - i];
                        Array.Copy(points, i, ring, 0, ring.Length);
                        rings.Add(ring);
                    }
                    i = end;
                }
            }
            stages.Add(new List<Piece> { new Piece(0, rings) });
            Cuts = new[] {
                new Cut( 62, -.12f * Width,  .01f * Height, -21),
                new Cut(130,  .21f * Width, -.06f * Height,  56),
                new Cut(181, -.28f * Width,  .05f * Height, -62),
                new Cut(223,  .04f * Width,  .11f * Height, 192),
                new Cut(267,  .34f * Width,  .04f * Height, 124),
                new Cut(304, -.38f * Width, -.02f * Height,  53),
                new Cut(338,  .05f * Width, -.03f * Height, -73),
                new Cut(362, -.13f * Width, -.05f * Height,  65),
                new Cut(384,  .445f * Width, -.05f * Height,  39),
                new Cut(403, -.447f * Width,  .02f * Height, 142),
                new Cut(459,  .02f * Width, -.04f * Height,  -4)
            };
        }

        private static string Wrap(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return "✓";
            // Bound work for imported paragraphs accidentally used as a headword.
            if (word.Length > 108)
                word = word.Substring(0, char.IsHighSurrogate(word[106]) ? 106 : 107) + "…";
            if (word.Length < 20) return word;
            int middle = word.Length / 2;
            for (int i = 0; i < word.Length / 4; i++)
            {
                int split = word[middle - i] == ' ' ? middle - i : middle + i;
                if (word[split] == ' ') return word.Substring(0, split) + "\n" + word.Substring(split + 1);
            }
            return word;
        }

        // Split a closed outline into the two half planes. Share uncut contours
        // between stages, and use exactly the same intersection in both halves.
        private static void Divide(PointF[] polygon, Cut blade, List<PointF[]> left, List<PointF[]> right)
        {
            bool negative = false, positive = false;
            foreach (PointF p in polygon)
            {
                float d = blade.Distance(p);
                if (d > 0) positive = true;
                if (d < 0) negative = true;
            }
            if (!negative) { right.Add(polygon); return; }
            if (!positive) { left.Add(polygon); return; }

            var a = new List<PointF>();
            var b = new List<PointF>();
            PointF previous = polygon[polygon.Length - 1];
            float before = blade.Distance(previous);
            foreach (PointF p in polygon)
            {
                float d = blade.Distance(p);
                if ((d < 0 && before > 0) || (d > 0 && before < 0))
                {
                    float t = before / (before - d);
                    var cross = new PointF(previous.X + (p.X - previous.X) * t, previous.Y + (p.Y - previous.Y) * t);
                    a.Add(cross); b.Add(cross);
                }
                if (d <= 0) a.Add(p);
                if (d >= 0) b.Add(p);
                previous = p; before = d;
            }
            if (a.Count >= 3) left.Add(a.ToArray());
            if (b.Count >= 3) right.Add(b.ToArray());
        }

        internal List<Piece> Stage(int count)
        {
            while (stages.Count <= count)
            {
                int cut = stages.Count - 1;
                var next = new List<Piece>();
                foreach (var part in stages[cut])
                {
                    var left = new List<PointF[]>();
                    var right = new List<PointF[]>();
                    foreach (var ring in part.Rings) Divide(ring, Cuts[cut], left, right);
                    if (left.Count != 0) next.Add(new Piece(part.Mask, left));
                    if (right.Count != 0) next.Add(new Piece(part.Mask | (1 << cut), right));
                }
                stages.Add(cut == Cuts.Length - 1 ? SeparateIslands(next) : next);
            }
            return stages[count];
        }

        // A final cut can leave disconnected letters on the same side. Give them
        // independent flight paths while keeping nested contours together.
        private static List<Piece> SeparateIslands(List<Piece> parts)
        {
            var result = new List<Piece>();
            foreach (var part in parts)
            {
                if (part.Rings.Count == 1) { result.Add(part); continue; }
                var boxes = new List<RectangleF>();
                var groups = new List<List<PointF[]>>();
                foreach (var ring in part.Rings)
                {
                    var box = RectangleF.FromLTRB(ring.Min(p => p.X), ring.Min(p => p.Y),
                        ring.Max(p => p.X), ring.Max(p => p.Y));
                    var group = new List<PointF[]> { ring };
                    for (int i = boxes.Count - 1; i >= 0; i--)
                    {
                        if (!box.IntersectsWith(boxes[i])) continue;
                        group.AddRange(groups[i]);
                        box = RectangleF.Union(box, boxes[i]);
                        groups.RemoveAt(i); boxes.RemoveAt(i);
                    }
                    groups.Add(group); boxes.Add(box);
                }
                foreach (var group in groups) result.Add(new Piece(part.Mask, group));
            }
            return result;
        }

        public void Dispose()
        {
            foreach (var stage in stages)
                foreach (var part in stage) part.Release();
            stages.Clear();
        }
    }
}
