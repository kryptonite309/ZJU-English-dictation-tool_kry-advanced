using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static class RewardVisuals
    {
        internal static Color Accent { get { return UiPalette.Current.Accent; } }
        internal static Color Goal { get { return UiPalette.Current.Goal; } }
        internal static Color Ink { get { return UiPalette.Current.OnAccent; } }
        internal static Color Subtle { get { return UiPalette.Current.Muted; } }

        internal static void Fill(Graphics g, Rectangle rect, int radius, Color color)
        {
            if (rect.Width < 1 || rect.Height < 1) return;
            using (var brush = new SolidBrush(color))
            {
                if (rect.Width < 4 || rect.Height < 4) g.FillRectangle(brush, rect);
                else using (GraphicsPath path = ModernUI.Round(rect, radius)) g.FillPath(brush, path);
            }
        }

        internal static void DrawText(Graphics g, string text, Rectangle rect, float size,
            Color color, bool bold = false, TextFormatFlags align = TextFormatFlags.HorizontalCenter)
        {
            if (rect.Width <= 0 || rect.Height <= 0 || string.IsNullOrEmpty(text)) return;
            using (var font = new Font("Microsoft YaHei UI", Math.Max(10, size),
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, text, font, rect, color, align | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                    | TextFormatFlags.NoPadding);
        }

        internal static void Check(Graphics g, int x, int y, float r, Color color)
        {
            using (var fill = new SolidBrush(color)) g.FillEllipse(fill, x - r, y - r, 2 * r, 2 * r);
            using (var pen = new Pen(Ink, Math.Max(2, r * .18f)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] { new PointF(x - .45f*r, y), new PointF(x - .13f*r, y + .32f*r),
                    new PointF(x + .47f*r, y - .34f*r) });
            }
        }

        internal static void Track(Graphics g, Rectangle rect, double fraction, Color accent)
        {
            Fill(g, rect, rect.Height / 2, UiPalette.Current.Track);
            rect.Width = (int)Math.Round(rect.Width * Math.Max(0, Math.Min(1, fraction)));
            Fill(g, rect, rect.Height / 2, accent);
        }
    }

    // Live in the existing footer. No popup, new window, delayed navigation or focus change.
    internal sealed class ModernProgressBar : Control
    {
        private const int TravelMs = 225, HighlightMs = 360, MasteryMs = 640;
        private const TextFormatFlags TextFlags = TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        private readonly Timer timer = new Timer { Interval = 16 };
        private readonly Stopwatch clock = new Stopwatch();
        private int completed, total;
        private double origin;
        private Form motionOwner;
        private GoalProgress goal;
        private string result = "", detail = "";
        private bool incorrect, celebrated, mastered;
        private Font strong, normal;

        public int Completed
        {
            get { return completed; }
            set
            {
                int count = Math.Max(0, value);
                if (completed == count) return;
                completed = count;
                Invalidate();
            }
        }
        public int Total
        {
            get { return total; }
            set
            {
                int count = Math.Max(0, value);
                if (total == count) return;
                total = count;
                Invalidate();
            }
        }

        private double Fraction { get { return total == 0 ? 0 : Math.Min(1d, completed / (double)total); } }
        private double DisplayedFraction
        {
            get
            {
                if (!clock.IsRunning) return Fraction;
                double t = Math.Max(0d, 1d - clock.Elapsed.TotalMilliseconds / TravelMs);
                return Fraction + (origin - Fraction) * t * t * t;
            }
        }

        private bool CanAnimate()
        {
            return Visible && IsHandleCreated && !IsDisposed && motionOwner != null
                && motionOwner.Visible && motionOwner.WindowState != FormWindowState.Minimized;
        }

        private void OwnerChanged(object sender, EventArgs args)
        {
            if (!CanAnimate()) StopMotion();
        }

        public ModernProgressBar()
        {
            Height = 54;
            TabStop = false;
            AccessibleRole = AccessibleRole.ProgressBar;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            timer.Tick += delegate
            {
                if (clock.ElapsedMilliseconds >= (mastered ? MasteryMs : HighlightMs) || !CanAnimate()) StopMotion();
                Invalidate();
            };
        }

        public void ResetFeedback(GoalProgress current)
        {
            StopMotion();
            goal = current;
            result = detail = "";
            mastered = incorrect = celebrated = false;
            AccessibleName = "学习进度";
            Invalidate();
        }

        public void ShowIncorrect(GoalProgress current)
        {
            StopMotion();
            goal = current;
            mastered = false;
            incorrect = true;
            celebrated = false;
            result = "待订正";
            detail = "";
            AccessibleName = "回答有误，待订正" + (goal == null ? "" : "，" + goal.Label);
            Invalidate();
        }

        public void ShowResult(GoalProgress prior, GoalProgress current, int streak, bool retry, bool reduceMotion)
        {
            // The two session views set their new counts immediately after this call.
            // On fast submits, resume from the in-flight position, never queue effects.
            origin = DisplayedFraction;
            goal = current;
            mastered = false;
            incorrect = false;
            bool reached = goal != null && goal.Reached && (prior == null || !prior.Reached || prior.Day != goal.Day);
            celebrated = reached || (streak > 0 && streak % 5 == 0);
            result = retry ? "订正成功" : "上题正确";
            detail = reached ? "今日达标" : streak > 1 ? "连对 " + streak + " 题" : "";
            AccessibleName = result + (detail.Length > 0 ? "，" + detail : "") + (goal == null ? "" : "，" + goal.Label);
            AnimateResult(reduceMotion);
        }

        public void ShowMastered(string word, GoalProgress current, bool reduceMotion)
        {
            origin = DisplayedFraction;
            goal = current;
            mastered = true;
            incorrect = celebrated = false;
            result = "已掌握";
            detail = word ?? string.Empty;
            AccessibleName = result + " " + detail;
            AnimateResult(reduceMotion);
        }

        private void AnimateResult(bool reduceMotion)
        {
            StopMotion();
            if (!reduceMotion)
            {
                motionOwner = FindForm();
                if (CanAnimate())
                {
                    // WinForms can hide the entire window without raising VisibleChanged on a child.
                    motionOwner.VisibleChanged += OwnerChanged;
                    motionOwner.SizeChanged += OwnerChanged;
                    clock.Restart();
                    timer.Start();
                }
                else motionOwner = null;
            }
            Invalidate();
        }

        private void StopMotion()
        {
            timer.Stop();
            clock.Reset();
            if (motionOwner == null) return;
            motionOwner.VisibleChanged -= OwnerChanged;
            motionOwner.SizeChanged -= OwnerChanged;
            motionOwner = null;
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) StopMotion();
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopMotion();
            base.OnHandleDestroyed(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopMotion();
                timer.Dispose();
                if (strong != null) strong.Dispose();
                if (normal != null) normal.Dispose();
            }
            base.Dispose(disposing);
        }

        private void SetFonts(int pixels)
        {
            if (strong != null && strong.Size == pixels) return;
            if (strong != null) strong.Dispose();
            if (normal != null) normal.Dispose();
            strong = new Font("Microsoft YaHei UI", pixels, FontStyle.Bold, GraphicsUnit.Pixel);
            normal = new Font("Microsoft YaHei UI", pixels - 1, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        private static int Measure(Graphics g, string text, Font font)
        {
            return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), TextFlags).Width;
        }

        private static readonly Color Gold = Color.FromArgb(255, 213, 113);
        private static readonly Color Bronze = Color.FromArgb(39, 35, 29);

        // A gold seal, moving blade and a short spark burst all fit within the status row.
        private int DrawMastery(Graphics g, int available, int height)
        {
            if (available <= 0) return 0;
            float t = clock.IsRunning ? Math.Min(1f, (float)clock.Elapsed.TotalMilliseconds / MasteryMs) : 1f;
            int h = height - 2;
            int mid = height / 2;
            int baseWidth = h * 2 + Measure(g, result, strong) + 18;
            int width = Math.Min(available, baseWidth + Math.Min(h * 8, Measure(g, detail, normal) + 28));
            if (width < h * 2 + 32)
            {
                TextRenderer.DrawText(g, result, strong, new Rectangle(0,0,width,height),
                    Gold, TextFlags | TextFormatFlags.EndEllipsis);
                return width;
            }
            float pop = (float)Math.Sin(Math.Min(1, t * 2.4f) * Math.PI);
            int side = Math.Max(12, (int)(h * (.74f + .09f * pop)));
            int seal = h * 2 / 3;
            RewardVisuals.Fill(g, new Rectangle(0,1,width,h), h/2, Bronze);
            var save = g.Save();
            g.TranslateTransform(seal,mid);
            g.RotateTransform(-13 + 12 * pop);
            RewardVisuals.Fill(g,new Rectangle(-side/2,-side/2,side,side),Math.Max(3,side/4),Gold);
            using (var brush = new SolidBrush(Bronze))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("斩", strong, brush, 0f, 0f, fmt);
            g.Restore(save);
            int left = h * 4 / 3;
            int title = Math.Min(width - left - h, Measure(g,result,strong) + 2);
            TextRenderer.DrawText(g, result, strong, new Rectangle(left,0,Math.Max(1,title),height),
                Gold, TextFlags | TextFormatFlags.EndEllipsis);
            int divider = left + title + 11;
            int remaining = width - divider - h - 12;
            if (remaining > 20)
            {
                using (var pen = new Pen(Color.FromArgb(120,Gold)))
                    g.DrawLine(pen, divider, h / 4, divider, h * 3 / 4);
                TextRenderer.DrawText(g, detail, normal, new Rectangle(divider + 9,0,remaining,height),
                    Color.White, TextFlags | TextFormatFlags.EndEllipsis);
            }
            save = g.Save();
            g.SetClip(new Rectangle(1,1,width-2,h), CombineMode.Intersect);
            float strike = Math.Min(1f,t / .34f);
            if (strike < 1)
            {
                float x = -h + (width + 2 * h) * (1 - (1-strike)*(1-strike));
                using (var brush = new SolidBrush(Color.FromArgb(145,Gold)))
                    g.FillPolygon(brush, new [] { new PointF(x - h * 1.5f,h), new PointF(x,0),
                        new PointF(x + .56f*h,0), new PointF(x - 1.16f*h,h) });
                using (var flash = new Pen(Color.White, Math.Max(1,h*.052f)))
                    g.DrawLine(flash, x - 1.16f*h, h, x + .56f*h, 1f);
            }
            float end = width - h * .68f;
            float burst = (t - .09f) / .91f;
            if (burst > 0 && burst < 1)
            {
                float radius = h * (.19f + .46f * (1-(1-burst)*(1-burst)));
                using (var spark = new Pen(Color.FromArgb((int)(255*(1-burst)),Gold), Math.Max(1.4f,h*.056f)))
                {
                    spark.StartCap = spark.EndCap = LineCap.Round;
                    for (int i=0; i<10; i++)
                    {
                        float dx = (float)Math.Cos(i*Math.PI/5), dy = .7f * (float)Math.Sin(i*Math.PI/5);
                        float span = radius + h * (.15f + .11f*(i%2)) * (1-burst);
                        g.DrawLine(spark, end+dx*radius,mid+dy*radius,end+dx*span,mid+dy*span);
                    }
                }
            }
            float size = h * (.21f + .065f * pop);
            using (var check = new Pen(Gold,Math.Max(1.6f,h*.078f)))
            {
                check.StartCap = check.EndCap = LineCap.Round;
                g.DrawLine(check,end-size,mid,end-.35f*size,mid+.58f*size);
                g.DrawLine(check,end-.35f*size,mid+.58f*size,end+size,mid-.65f*size);
            }
            g.Restore(save);
            return width;
        }

        private int DrawResult(Graphics g, int available, int height, int px, Color accent, float pulse)
        {
            if (available <= 0) return 0;
            if (mastered) return DrawMastery(g, available, height);
            if (result.Length == 0)
            {
                int span = Math.Min(available, Measure(g, "本轮进度", normal) + 2);
                TextRenderer.DrawText(g, "本轮进度", normal, new Rectangle(0, 0, span, height),
                    RewardVisuals.Subtle, TextFlags | TextFormatFlags.EndEllipsis);
                return span;
            }
            int mid = height / 2;
            int radius = Math.Min(px * 3 / 5, mid - 3);
            int inset = radius + 2, left = 2 * radius + inset + 8;
            int baseWidth = Measure(g, result, strong) + left + inset;
            int extra = detail.Length > 0 ? Measure(g, detail, normal) + 24 : 0;
            if (baseWidth + extra > available) extra = 0;
            if (baseWidth > available) { baseWidth -= left - 4; left = 4; }
            int width = Math.Min(available, baseWidth + extra);
            RewardVisuals.Fill(g, new Rectangle(0, 1, width, height - 2), 10,
                Color.FromArgb((int)(28 + 38 * pulse), accent));
            if (left > 4)
            {
                int cx = radius + inset;
                if (incorrect)
                {
                    using (var brush = new SolidBrush(accent))
                        g.FillEllipse(brush, cx - radius, mid - radius, radius * 2, radius * 2);
                    using (var pen = new Pen(RewardVisuals.Ink, Math.Max(1.5f, radius * .21f)))
                    {
                        pen.StartCap = pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, cx, mid - radius * .47f, cx, mid + .10f * radius);
                        g.DrawLine(pen, cx, mid + .49f * radius, cx, mid + .51f * radius);
                    }
                }
                else RewardVisuals.Check(g, cx, mid, radius + pulse * 1.5f, accent);
            }
            TextRenderer.DrawText(g, result, strong,
                new Rectangle(left, 0, Math.Max(1, width - left), height), accent,
                TextFlags | TextFormatFlags.EndEllipsis);
            if (extra > 0)
            {
                using (var line = new Pen(Color.FromArgb(92, accent)))
                    g.DrawLine(line, baseWidth, mid - px / 2, baseWidth, mid + px / 2);
                TextRenderer.DrawText(g, detail, normal, new Rectangle(baseWidth + 12, 0, extra - 12, height),
                    accent, TextFlags);
            }
            return width;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 6 || Height < 6) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? Theme.Background : Parent.BackColor);
            int barHeight = Math.Min(8, Math.Max(3, Height / 6));
            int textHeight = Height - barHeight - 6;
            float pulse = clock.IsRunning ? (float)Math.Max(0, 1 - clock.Elapsed.TotalMilliseconds / HighlightMs) : 0;
            Color accent = mastered ? Gold : result.Length == 0 ? RewardVisuals.Accent : Theme.AnswerColor(!incorrect);
            RewardVisuals.Track(g, new Rectangle(1, Height - barHeight - 2, Width - 2, barHeight),
                DisplayedFraction, ModernUI.Blend(RewardVisuals.Accent, accent, pulse));
            if (textHeight < 14) return;

            int px = Math.Min(18, Math.Max(12, Math.Min(textHeight / 2, Width / 39)));
            SetFonts(px);
            // Counts and result are final from the first frame. Only the rail and accent move.
            string percent = (total == 0 ? 0 : Math.Min(total, completed) * 100L / total) + "%";
            string count = Math.Min(total, completed) + " / " + total;
            int percentageWidth = Measure(g, "100%", strong) + 2;
            int right = Width - percentageWidth;
            TextRenderer.DrawText(g, percent, strong, new Rectangle(right, 0, percentageWidth, textHeight),
                Fraction == 1d ? RewardVisuals.Goal : RewardVisuals.Accent, TextFlags | TextFormatFlags.Right);
            int countWidth = Measure(g, count, normal) + 2;
            if (right - countWidth > 145)
            {
                right -= countWidth + 14;
                TextRenderer.DrawText(g, count, normal, new Rectangle(right, 0, countWidth, textHeight),
                    Theme.Text, TextFlags | TextFormatFlags.Right);
            }
            int left = DrawResult(g, right - 12, textHeight, px, accent, pulse);
            if (goal == null) return;
            string label = goal.Reached && celebrated
                ? "今日答对   " + goal.Words + " / " + goal.Target + " 词" : goal.Label;
            int goalWidth = Measure(g, label, normal) + 2;
            if (right - left < goalWidth + 36) return;
            int centerX = Math.Max(left + 18, Math.Min((Width - goalWidth) / 2, right - goalWidth - 18));
            TextRenderer.DrawText(g, label, normal, new Rectangle(centerX, 0, goalWidth, textHeight),
                goal.Reached ? RewardVisuals.Goal : RewardVisuals.Subtle, TextFlags);
        }
    }
}
