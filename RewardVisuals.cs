using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static class RewardVisuals
    {
        internal static readonly Color Mint = Color.FromArgb(111, 231, 188);
        internal static readonly Color Gold = Color.FromArgb(255, 208, 119);
        internal static readonly Color Ink = Color.FromArgb(10, 25, 26);
        internal static readonly Color Subtle = Color.FromArgb(169, 182, 196);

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
            Fill(g, rect, rect.Height / 2, Color.FromArgb(49, 61, 70));
            rect.Width = (int)Math.Round(rect.Width * Math.Max(0, Math.Min(1, fraction)));
            Fill(g, rect, rect.Height / 2, accent);
        }
    }

    // Live in the existing footer. No popup, new window, delayed navigation or focus change.
    internal sealed class ModernProgressBar : Control
    {
        private readonly Timer timer = new Timer { Interval = 32 };
        private readonly Stopwatch clock = new Stopwatch();
        private int completed, total, run;
        private GoalProgress goal;
        private bool corrected, milestone, justReached;
        private string result = "";
        public int Completed
        {
            get { return completed; }
            set { completed = Math.Max(0, value); Invalidate(); }
        }
        public int Total
        {
            get { return total; }
            set { total = Math.Max(0, value); Invalidate(); }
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
                if (clock.ElapsedMilliseconds >= 900 || !Visible) StopMotion();
                Invalidate();
            };
        }

        public void ResetFeedback(GoalProgress current)
        {
            StopMotion();
            goal = current;
            run = 0; result = "";
            corrected = milestone = justReached = false;
            AccessibleName = "学习进度";
            Invalidate();
        }

        public void ShowResult(GoalProgress prior, GoalProgress current, int streak, bool retry, bool reduceMotion)
        {
            ResetFeedback(current);
            run = Math.Max(1, streak);
            corrected = retry;
            milestone = run % 5 == 0;
            justReached = current.Reached && (prior == null || !prior.Reached || prior.Day != current.Day);
            string first = justReached && corrected ? "订正成功  ·  今日达标"
                : justReached ? "今日目标达成" : corrected ? "订正成功"
                : milestone ? "一鼓作气" : "答对了";
            result = first + (run > 1 ? "   ·   连对 " + run + " 题" : "");
            AccessibleName = result + "，" + current.Label;
            if (!reduceMotion && Visible) { clock.Restart(); timer.Start(); }
            Invalidate();
        }

        private void StopMotion() { timer.Stop(); clock.Reset(); }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) StopMotion();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); clock.Stop(); }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 6 || Height < 6) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? Theme.Background : Parent.BackColor);
            int n = Math.Min(total, completed);
            double fraction = total == 0 ? 0 : n / (double)total;
            int textHeight = Math.Max(20, Height - 14);
            int mid = textHeight / 2;
            int px = Math.Min(18, Math.Max(13, Math.Min(textHeight / 2, Width / 47)));
            float pulse = timer.Enabled ? (float)Math.Max(0, 1 - clock.ElapsedMilliseconds / 900d) : 0;
            Color accent = justReached || milestone ? RewardVisuals.Gold : RewardVisuals.Mint;
            if (run > 0)
            {
                int badgeWidth = Math.Min(Width * 43 / 100, (result.Length + 2) * px + 25);
                RewardVisuals.Fill(g, new Rectangle(0, 1, badgeWidth, textHeight - 2), 10,
                    Color.FromArgb((int)(24 + pulse * 55), accent));
                RewardVisuals.Check(g, 20, mid, Math.Min(11, mid - 2) + 2 * pulse, accent);
                RewardVisuals.DrawText(g, result, new Rectangle(40, 0, badgeWidth - 45, textHeight),
                    px, accent, true, TextFormatFlags.Left);
            }
            else RewardVisuals.DrawText(g, "本轮进度", new Rectangle(0, 0, Width / 3, textHeight),
                px, RewardVisuals.Subtle, false, TextFormatFlags.Left);
            if (goal != null && Width >= 650)
            {
                RewardVisuals.DrawText(g, goal.Label, new Rectangle(Width * 43 / 100, 0, Width * 31 / 100, textHeight),
                    px - 1, goal.Reached ? RewardVisuals.Gold : RewardVisuals.Subtle, goal.Reached);
            }
            RewardVisuals.DrawText(g, n + " / " + total + "     " + (int)(fraction * 100) + "%",
                new Rectangle(Width / 2, 0, Width / 2 - 3, textHeight), px, Theme.Text, true, TextFormatFlags.Right);
            RewardVisuals.Track(g, new Rectangle(1, Height - 10, Width - 2, 8), fraction,
                ModernUI.Blend(RewardVisuals.Mint, accent, pulse));
        }
    }
}
