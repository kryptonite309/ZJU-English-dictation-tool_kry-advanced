using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using Surface = EnglishDictationTool.CompositionSurface;

namespace EnglishDictationTool
{
    // Direct2D paints the actual cut contours, including winding and holes. Path
    // geometry is immutable. Flight changes only a matrix and a brush per shard.
    internal sealed class DirectInk : IMasteryInk, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rgba
        {
            internal float R, G, B, A;
            internal Rgba(Color color)
            {
                R = color.R / 255f; G = color.G / 255f;
                B = color.B / 255f; A = color.A / 255f;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Matrix
        {
            internal float A, B, C, D, X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Stop
        {
            internal float Offset;
            internal Rgba Color;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Span
        {
            internal PointF Start, End;
        }

        // ID2D1RenderTarget and its brushes (d2d1.h).
        private delegate int NewBrush(IntPtr self, ref Rgba color, IntPtr properties, out IntPtr brush);
        private delegate int NewStops(IntPtr self, [In] Stop[] stops, int count, int gamma, int mode, out IntPtr collection);
        private delegate int NewGradient(IntPtr self, ref Span span, IntPtr properties, IntPtr stops, out IntPtr brush);
        private delegate void ColorOp(IntPtr self, ref Rgba color);
        private delegate void GradientPoint(IntPtr self, PointF point);
        private delegate void Opacity(IntPtr self, float value);
        private delegate void BeginDraw(IntPtr self);
        private delegate int EndDraw(IntPtr self, IntPtr firstTag, IntPtr secondTag);
        private delegate void Transform(IntPtr self, ref Matrix value);
        private delegate int Realize(IntPtr self, IntPtr path, float tolerance, out IntPtr result);
        private delegate void DrawRealization(IntPtr self, IntPtr realization, IntPtr brush);
        private delegate void PaintPath(IntPtr self, IntPtr path, IntPtr brush, IntPtr mask);
        private delegate void PaintLine(IntPtr self, PointF start, PointF end, IntPtr brush, float width, IntPtr style);
        // ID2D1PathGeometry and ID2D1SimplifiedGeometrySink.
        private delegate void SetEnum(IntPtr self, int value);
        private delegate void StartFigure(IntPtr self, PointF point, int mode);
        private delegate void Lines(IntPtr self, [In] PointF[] points, int count);

        private readonly IntPtr factory, target;
        private readonly BeginDraw begin;
        private readonly EndDraw end;
        private readonly ColorOp clear, paint;
        private readonly Transform transform;
        private readonly PaintPath fill;
        private IntPtr context;
        private readonly Realize compile;
        private readonly DrawRealization draw;
        private readonly PaintLine line;
        private readonly GradientPoint from, to;
        private readonly Opacity opacity;
        private readonly Surface.Create newPath;
        private Surface.Create open;
        private SetEnum winding, finishRing;
        private StartFigure startRing;
        private Lines add;
        private Surface.Finish close;
        private IntPtr solid, gradient, diamond;
        private float scale, cx, cy;
        private readonly Dictionary<SlicedWord.Piece, IntPtr> paths = new Dictionary<SlicedWord.Piece, IntPtr>();

        internal DirectInk(Surface surface)
        {
            factory = surface.Factory; target = surface.Drawing;
            try
            {
                begin = Surface.Bind<BeginDraw>(target, 48);
                end = Surface.Bind<EndDraw>(target, 49);
                clear = Surface.Bind<ColorOp>(target, 47);
                transform = Surface.Bind<Transform>(target, 30);
                fill = Surface.Bind<PaintPath>(target, 23);
                // ID2D1DeviceContext1 (d2d1_2.h). Reuse triangulated paths on
                // supported devices, retaining direct FillGeometry as a fallback.
                var id = new Guid("d37f57e4-6908-459f-a199-e72f24f79987");
                if (Marshal.QueryInterface(target, ref id, out context) >= 0)
                {
                    compile = Surface.Bind<Realize>(context, 92);
                    draw = Surface.Bind<DrawRealization>(context, 94);
                }
                line = Surface.Bind<PaintLine>(target, 15);
                newPath = Surface.Bind<Surface.Create>(factory, 10);
                var white = new Rgba(Color.White);
                Surface.Check(Surface.Bind<NewBrush>(target, 8)(target, ref white, IntPtr.Zero, out solid));
                paint = Surface.Bind<ColorOp>(solid, 8);
                MakeReflection();
                from = Surface.Bind<GradientPoint>(gradient, 8);
                to = Surface.Bind<GradientPoint>(gradient, 9);
                opacity = Surface.Bind<Opacity>(gradient, 4);
                diamond = Path(new List<PointF[]> { new[] {
                    new PointF(-1, 0), new PointF(0, -1), new PointF(1, 0), new PointF(0, 1)
                } });
            }
            catch { Dispose(); throw; }
        }

        private void MakeReflection()
        {
            var edge = new Rgba(MasteryBurst.Edge);
            var faded = edge; faded.A = 0;
            var stops = new[] { new Stop { Color = faded }, new Stop { Offset = .5f, Color = edge },
                new Stop { Offset = 1, Color = faded } };
            IntPtr collection = IntPtr.Zero;
            try
            {
                Surface.Check(Surface.Bind<NewStops>(target, 9)(target, stops, 3, 0, 0, out collection));
                var span = new Span { End = new PointF(1, 0) };
                Surface.Check(Surface.Bind<NewGradient>(target, 10)(target, ref span, IntPtr.Zero,
                    collection, out gradient));
            }
            finally { Surface.Release(ref collection); }
        }

        private IntPtr Path(List<PointF[]> rings)
        {
            IntPtr path = IntPtr.Zero, sink = IntPtr.Zero;
            try
            {
                Surface.Check(newPath(factory, out path));
                if (open == null) open = Surface.Bind<Surface.Create>(path, 17);
                Surface.Check(open(path, out sink));
                if (winding == null)
                {
                    winding = Surface.Bind<SetEnum>(sink, 3);
                    startRing = Surface.Bind<StartFigure>(sink, 5);
                    add = Surface.Bind<Lines>(sink, 6);
                    finishRing = Surface.Bind<SetEnum>(sink, 8);
                    close = Surface.Bind<Surface.Finish>(sink, 9);
                }
                winding(sink, 1);
                foreach (PointF[] ring in rings)
                {
                    startRing(sink, ring[0], 0);
                    add(sink, ring, ring.Length);
                    finishRing(sink, 1);
                }
                Surface.Check(close(sink));
                return path;
            }
            catch { Surface.Release(ref path); throw; }
            finally { Surface.Release(ref sink); }
        }

        private IntPtr Geometry(SlicedWord.Piece piece)
        {
            IntPtr geometry;
            if (paths.TryGetValue(piece, out geometry)) return geometry;
            IntPtr path = Path(piece.Rings);
            if (compile == null) geometry = path;
            else
            {
                try { Surface.Check(compile(context, path, .1f, out geometry)); }
                finally { Surface.Release(ref path); }
            }
            paths.Add(piece, geometry);
            return geometry;
        }

        private void FillPiece(SlicedWord.Piece piece, IntPtr brush)
        {
            IntPtr geometry = Geometry(piece);
            if (draw == null) fill(target, geometry, brush, IntPtr.Zero);
            else draw(context, geometry, brush);
        }

        internal void Prepare(MasteryBurst scene)
        {
            Geometry(scene.Prepare());
        }

        internal void ForgetWord()
        {
            foreach (IntPtr path in paths.Values) Marshal.Release(path);
            paths.Clear();
        }

        public void Dispose()
        {
            ForgetWord();
            Surface.Release(ref context);
            Surface.Release(ref diamond); Surface.Release(ref gradient); Surface.Release(ref solid);
        }

        internal void Draw(MasteryBurst burst, Size size, float elapsed)
        {
            begin(target);
            try
            {
                if (burst == null)
                {
                    var transparent = new Rgba();
                    clear(target, ref transparent);
                }
                else burst.Draw(this, size, elapsed);
            }
            finally { Surface.Check(end(target, IntPtr.Zero, IntPtr.Zero)); }
        }

        public void Begin(Size size, float zoom, Color background)
        {
            var color = new Rgba(background);
            clear(target, ref color);
            // GDI+ uses integer pixel centres. Match them on Direct2D's half-pixel grid.
            cx = size.Width * .5f + .5f; cy = size.Height * .5f + .5f; scale = zoom;
        }

        private void Place(float a, float b, float c, float d, float x, float y)
        {
            var matrix = new Matrix { A = a * scale, B = b * scale, C = c * scale, D = d * scale,
                X = cx + x * scale, Y = cy + y * scale };
            transform(target, ref matrix);
        }

        public void Piece(SlicedWord.Piece part, float x, float y, float radians, float alpha)
        {
            if (radians == 0) Place(1, 0, 0, 1, x, y);
            else
            {
                var box = part.Bounds;
                float u = box.Left + box.Width * .5f, v = box.Top + box.Height * .5f;
                float c = (float)Math.Cos(radians), s = (float)Math.Sin(radians);
                Place(c, s, -s, c, x + u * (1 - c) + v * s, y + v * (1 - c) - u * s);
            }
            var snow = new Rgba(MasteryBurst.Snow) { A = alpha };
            paint(solid, ref snow);
            FillPiece(part, solid);
        }

        public void Diamond(float x, float y, float u, float v, float half, float radius, Color color)
        {
            Place(u * half, v * half, -v * radius, u * radius, x, y);
            var edge = new Rgba(color);
            paint(solid, ref edge);
            fill(target, diamond, solid, IntPtr.Zero);
        }

        public void Spark(PointF start, PointF finish, float width, Color color)
        {
            Place(1, 0, 0, 1, 0, 0);
            var edge = new Rgba(color);
            paint(solid, ref edge);
            line(target, start, finish, solid, width, IntPtr.Zero);
        }

        public void Reflection(SlicedWord.Piece word, float x, float height, float alpha)
        {
            Place(1, 0, 0, 1, 0, 0);
            from(gradient, new PointF(x - 55, 0));
            to(gradient, new PointF(x + 55, 24));
            opacity(gradient, alpha);
            FillPiece(word, gradient);
        }
    }
}