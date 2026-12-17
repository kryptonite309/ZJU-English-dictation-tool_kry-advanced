using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using MediaPlayer = System.Windows.Media.MediaPlayer;
using DrawingVisual = System.Windows.Media.DrawingVisual;
using DrawingContext = System.Windows.Media.DrawingContext;
using PixelFormats = System.Windows.Media.PixelFormats;
using System.Windows.Media.Imaging;

namespace EnglishDictationTool
{
    // Lightweight video frames for the owner-drawn learning canvases.  The main
    // page uses direct WPF composition (HomeDashboard) and never passes through
    // this bitmap bridge.  Only the foreground window decodes frames.
    internal sealed class VideoBackground : IDisposable
    {
        private static readonly List<VideoBackground> instances = new List<VideoBackground>();
        private static readonly Timer clock = new Timer { Interval = 50 };
        internal static Func<Form> TestForeground = null;
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

        private readonly Control owner;
        private readonly string path;
        private readonly BackgroundAppearance style;
        private readonly int priority;
        private MediaPlayer player;
        private Bitmap frame;
        private Bitmap staging, spare;
        private Task prepare;
        private bool prepared, directOnly;
        private DrawingVisual visual;
        private RenderTargetBitmap rendered;
        private bool playing;
        private bool failed;
        private bool opened;
        private bool disposed;
        private string error;
        private int openingTicks;

        public int Frames { get; private set; }
        public int Loops { get; private set; }
        public bool Playing { get { return playing; } }
        public string Error { get { return error; } }

        static VideoBackground()
        {
            clock.Tick += delegate { TickAll(); };
        }

        public VideoBackground(Control owner, string path,
            BackgroundAppearance style, int priority)
        {
            this.owner = owner;
            this.path = path;
            this.style = style;
            this.priority = priority;
            instances.Add(this);
            owner.Disposed += OwnerDisposed;
            clock.Start();
        }

        private void OwnerDisposed(object sender, EventArgs e) { Dispose(); }

        private static void TickAll()
        {
            IntPtr foreground = GetForegroundWindow();
            Form active = Application.OpenForms.Cast<Form>().FirstOrDefault(
                form => form.Visible && form.WindowState != FormWindowState.Minimized
                    && form.Handle == foreground);
            if (TestForeground != null) active = TestForeground();
            VideoBackground winner = instances.Where(video => !video.disposed
                    && !video.failed && video.owner.Visible && active != null
                    && video.owner.FindForm() == active)
                .OrderBy(video => video.priority).LastOrDefault();

            foreach (VideoBackground video in instances.ToArray())
            {
                try { video.Tick(video == winner); }
                catch (Exception exception) { video.Fail(exception.Message); }
            }
        }

        private void EnsurePlayer()
        {
            if (player != null) return;
            player = new MediaPlayer { Volume = 0d, IsMuted = true, ScrubbingEnabled = true };
            MediaPlayer openedPlayer = player;
            player.MediaOpened += delegate
            {
                if (disposed || player != openedPlayer) return;
                if (player.NaturalVideoWidth < 1 || player.NaturalVideoHeight < 1)
                {
                    Fail("视频中没有可播放的画面。");
                    return;
                }
                opened = true;
                openingTicks = 0;
            };
            player.MediaFailed += delegate(object sender,
                System.Windows.Media.ExceptionEventArgs args)
            {
                if (disposed || player != openedPlayer) return;
                Fail(args.ErrorException == null ? "解码失败" : args.ErrorException.Message);
            };
            player.MediaEnded += delegate
            {
                if (disposed || player != openedPlayer) return;
                Loops++;
                player.Position = TimeSpan.Zero;
                if (playing) player.Play();
            };
            player.Open(new Uri(path));
        }

        private void Tick(bool run)
        {
            if (disposed || failed) return;
            if (!run)
            {
                if (playing && player != null) player.Pause();
                if (playing) ReleaseStaging();
                playing = false;
                return;
            }

            EnsurePlayer();
            if (!playing)
            {
                player.Play();
                playing = true;
            }
            if (!opened)
            {
                if (++openingTicks > 200) Fail("视频解码等待超时。");
                return;
            }

            // Keep the media clock running, but do not read back pixels that
            // are completely hidden behind the slash. Resume before the reveal.
            var prompt = owner as StyledCanvas;
            if (prompt != null && prompt.WallpaperCovered) return;
            if (prepare != null)
            {
                if (!prepare.IsCompleted) return;
                if (prepare.IsFaulted)
                {
                    // A large buffer may be unavailable on a low-memory device.
                    // Fall back to the original bounded path for this video.
                    directOnly = true;
                    ReleaseStaging();
                }
                else
                {
                    prepare = null;
                    Bitmap previous = frame;
                    frame = spare;
                    spare = previous;
                    prepared = true;
                    Frames++;
                    owner.Invalidate();
                }
            }

            // Decode a bounded frame.  The owner is double buffered and only its
            // own surface is invalidated; no child tree or whole window repaint is
            // requested, which is the key difference from the abandoned v1.3.3.
            int naturalWidth = Math.Max(1, player.NaturalVideoWidth);
            int naturalHeight = Math.Max(1, player.NaturalVideoHeight);
            int requestedWidth = Math.Max(320, Math.Min(1280, owner.ClientSize.Width));
            // Bound portrait and extremely tall inputs as well as landscape video.
            double scale = Math.Min(1d, Math.Min((double)requestedWidth / naturalWidth,
                1280d / naturalHeight));
            int width = Math.Max(1, (int)Math.Round(naturalWidth * scale));
            int height = Math.Max(1, (int)Math.Round(naturalHeight * scale));
            // WPF keeps the drawing linked to the player. Reuse both native surfaces
            // until the render size changes, instead of allocating one per frame.
            if (rendered == null || rendered.PixelWidth != width || rendered.PixelHeight != height)
            {
                visual = new DrawingVisual();
                using (DrawingContext drawing = visual.RenderOpen())
                    drawing.DrawVideo(player, new System.Windows.Rect(0, 0, width, height));
                rendered = new RenderTargetBitmap(width, height, 96d, 96d, PixelFormats.Pbgra32);
            }
            Size size = owner.ClientSize;
            long pixels = (long)size.Width * size.Height;
            bool offload = prompt != null && !directOnly && pixels >= 1000000 && pixels <= 4096 * 2160
                && (style.fit == "cover" || style.fit == "stretch");
            if (offload)
            {
                EnsureBitmap(ref staging, width, height);
                EnsureBitmap(ref spare, size.Width, size.Height);
                CopyVideo(staging);
                Bitmap source = staging, destination = spare;
                Rectangle target = Fit(new Rectangle(Point.Empty, size), source.Size, style.fit);
                int shade = style.shade;
                // At most one frame in flight. Never touch the displayed bitmap
                // on a worker, and never enqueue a backlog behind a slow resize.
                prepare = Task.Run(delegate
                {
                    using (var g = Graphics.FromImage(source)) Shade(g, new Rectangle(Point.Empty, source.Size), shade);
                    ScaleFrame(source, destination, target);
                });
                return;
            }

            if (staging != null || spare != null) ReleaseStaging();
            prepared = false;
            EnsureBitmap(ref frame, width, height);
            CopyVideo(frame);
            Frames++;
            owner.Invalidate();
        }

        // IWICImagingFactory and IWICBitmapScaler (wincodec.h). Scale only
        // the visible crop into our reusable buffer. WPF TransformedBitmap
        // held each large temporary frame for finalization, which could trigger
        // blocking full collections in the middle of a cut.
        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int CoInitializeEx(IntPtr reserved, int flags);
        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern void CoUninitialize();
        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int CoCreateInstance(ref Guid cls, IntPtr outer, int flags, ref Guid iid, out IntPtr result);

        private delegate int FromMemory(IntPtr self, int width, int height, ref Guid format, int stride,
            int bytes, IntPtr pixels, out IntPtr result);
        private delegate int InitializeScaler(IntPtr self, IntPtr image, int width, int height, int interpolation);
        private delegate int CopyCrop(IntPtr self, ref Rectangle rectangle, int stride, int bytes, IntPtr pixels);

        internal static void ScaleFrame(Bitmap source, Bitmap destination, Rectangle target)
        {
            Size size = source.Size, output = destination.Size;
            var crop = new Rectangle(-target.X, -target.Y, output.Width, output.Height);
            if (crop.X < 0 || crop.Y < 0 || crop.Right > target.Width || crop.Bottom > target.Height)
                throw new ArgumentOutOfRangeException("target");
            var cls = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
            var iid = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
            var pbgra = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc910");
            IntPtr factory = IntPtr.Zero, bitmap = IntPtr.Zero, scaler = IntPtr.Zero;
            BitmapData input = null, data = null;
            // This method runs only on the MTA worker. Release WIC before
            // returning its source and destination to the video buffers.
            CompositionSurface.Check(CoInitializeEx(IntPtr.Zero, 0));
            try
            {
                CompositionSurface.Check(CoCreateInstance(ref cls, IntPtr.Zero, 1, ref iid, out factory));
                input = source.LockBits(new Rectangle(Point.Empty, size),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                data = destination.LockBits(new Rectangle(Point.Empty, output),
                    ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                if (input.Stride <= 0 || data.Stride <= 0) throw new NotSupportedException("Bitmap stride");
                CompositionSurface.Check(CompositionSurface.Bind<FromMemory>(factory, 20)(factory,
                    size.Width, size.Height, ref pbgra, input.Stride, checked(input.Stride * size.Height),
                    input.Scan0, out bitmap));
                CompositionSurface.Check(CompositionSurface.Bind<CompositionSurface.Create>(factory, 11)(factory, out scaler));
                CompositionSurface.Check(CompositionSurface.Bind<InitializeScaler>(scaler, 8)(
                    scaler, bitmap, target.Width, target.Height, 1)); // WICBitmapInterpolationModeLinear
                CompositionSurface.Check(CompositionSurface.Bind<CopyCrop>(scaler, 7)(
                    scaler, ref crop, data.Stride, checked(data.Stride * output.Height), data.Scan0));
            }
            finally
            {
                CompositionSurface.Release(ref scaler);
                CompositionSurface.Release(ref bitmap);
                CompositionSurface.Release(ref factory);
                CoUninitialize();
                if (data != null) destination.UnlockBits(data);
                if (input != null) source.UnlockBits(input);
            }
        }

        private static void EnsureBitmap(ref Bitmap image, int width, int height)
        {
            if (image != null && image.Width == width && image.Height == height) return;
            var replacement = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            if (image != null) image.Dispose();
            image = replacement;
        }

        private void CopyVideo(Bitmap destination)
        {
            rendered.Render(visual);
            BitmapData data = destination.LockBits(new Rectangle(Point.Empty, destination.Size),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                rendered.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0,
                    data.Stride * destination.Height, data.Stride);
            }
            finally { destination.UnlockBits(data); }
        }

        private void ReleaseStaging()
        {
            var task = prepare;
            Bitmap source = staging, destination = spare;
            prepare = null;
            staging = spare = null;
            Action release = delegate
            {
                if (task != null && task.IsFaulted) System.Diagnostics.Trace.WriteLine(task.Exception.GetType().Name);
                if (source != null) source.Dispose();
                if (destination != null) destination.Dispose();
            };
            if (task == null || task.IsCompleted) release();
            else task.ContinueWith(delegate { release(); }, TaskScheduler.Default);
        }

        private static void Shade(Graphics g, Rectangle bounds, int value)
        {
            if (value <= 0) return;
            using (var shade = new SolidBrush(Color.FromArgb(value * 255 / 100, 0, 0, 0)))
                g.FillRectangle(shade, bounds);
        }

        private void ReleasePlayer()
        {
            ReleaseStaging();
            MediaPlayer old = player;
            player = null;
            playing = opened = false;
            rendered = null;
            visual = null;
            if (old != null) old.Close();
        }

        private void Fail(string message)
        {
            failed = true;
            playing = false;
            error = "视频背景无法播放，请换用 H.264 MP4 或 WMV。";
            ReleasePlayer();
            owner.Invalidate();
        }

        internal bool Fills(Size size)
        {
            return prepared && frame != null && frame.Size == size;
        }

        // Prepared images already contain an opaque, shaded background. Avoid
        // blending every pixel with a second full-window fill on every paint.
        internal static void Blit(Graphics graphics, Bitmap image, Point origin)
        {
            var saved = graphics.Save();
            try
            {
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SystemDefault;
                graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(image, origin);
            }
            finally { graphics.Restore(saved); }
        }

        public void Draw(Graphics graphics, Rectangle bounds)
        {
            if (frame != null)
            {
                if (Fills(bounds.Size))
                    Blit(graphics, frame, bounds.Location);
                else
                {
                    Rectangle target = Fit(bounds, frame.Size, style.fit);
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    graphics.DrawImage(frame, target);
                    if (!prepared) Shade(graphics, bounds, style.shade);
                }
            }
            if (failed)
                TextRenderer.DrawText(graphics, error, SystemFonts.MessageBoxFont,
                    new Rectangle(bounds.X + 12, bounds.Bottom - 55,
                        Math.Max(1, bounds.Width - 24), 50), Color.White,
                    Color.FromArgb(35, 35, 35), TextFormatFlags.WordBreak);
        }

        private static Rectangle Fit(Rectangle bounds, Size source, string mode)
        {
            if (mode == "stretch") return bounds;
            if (mode == "center")
                return new Rectangle(bounds.X + (bounds.Width - source.Width) / 2,
                    bounds.Y + (bounds.Height - source.Height) / 2,
                    source.Width, source.Height);
            float scale = mode == "contain"
                ? Math.Min((float)bounds.Width / source.Width,
                    (float)bounds.Height / source.Height)
                : Math.Max((float)bounds.Width / source.Width,
                    (float)bounds.Height / source.Height);
            int width = (int)Math.Ceiling(source.Width * scale);
            int height = (int)Math.Ceiling(source.Height * scale);
            return new Rectangle(bounds.X + (bounds.Width - width) / 2,
                bounds.Y + (bounds.Height - height) / 2, width, height);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            instances.Remove(this);
            owner.Disposed -= OwnerDisposed;
            ReleasePlayer();
            if (frame != null) { frame.Dispose(); frame = null; }
            if (instances.Count == 0) clock.Stop();
        }
    }
}
