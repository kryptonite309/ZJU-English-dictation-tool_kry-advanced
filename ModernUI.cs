using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static class ModernUI
    {
        public static Color Accent { get { return UiPalette.Current.Accent; } }
        public static Color AccentWash { get { return UiPalette.Current.AccentSoft; } }
        public static Color Card { get { return UiPalette.Current.Surface; } }
        public static Color CardRaised { get { return UiPalette.Current.Raised; } }
        public static Color MutedSurface { get { return UiPalette.Current.Hover; } }
        public static Color Muted { get { return UiPalette.Current.Muted; } }
        public static Color MutedSoft { get { return UiPalette.Current.Soft; } }

        public static void ApplyAppIcon(Form form)
        {
            if (form == null) return;
            try
            {
                using (Icon executableIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                {
                    if (executableIcon != null) form.Icon = (Icon)executableIcon.Clone();
                }
            }
            catch
            {
                // A missing shell icon must never prevent a study window from opening.
            }
            form.Load += delegate
            {
                // Keep the top-level window fully opaque.  Fading a video-backed
                // HWND forces the desktop compositor to rebuild layered surfaces
                // and was a visible source of flashing on maximize/restore.
                form.Opacity = 1d;
            };
        }

        public static Color Blend(Color from, Color to, float amount)
        {
            amount = Math.Max(0f, Math.Min(1f, amount));
            return Color.FromArgb(
                (int)Math.Round(from.A + (to.A - from.A) * amount),
                (int)Math.Round(from.R + (to.R - from.R) * amount),
                (int)Math.Round(from.G + (to.G - from.G) * amount),
                (int)Math.Round(from.B + (to.B - from.B) * amount));
        }

        public static Size FitWindow(int width, int height)
        {
            Rectangle available = Screen.FromPoint(Cursor.Position).WorkingArea;
            return new Size(Math.Max(760, Math.Min(width, available.Width - 72)),
                Math.Max(520, Math.Min(height, available.Height - 96)));
        }

        public static GraphicsPath Round(Rectangle bounds, int radius)
        {
            int r = Math.Max(2, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
            GraphicsPath path = new GraphicsPath();
            int diameter = r * 2;
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class ModernButton : Button
    {
        private bool pressed;
        private bool primary;
        private bool subtle;
        private readonly Timer motionTimer;
        private float hoverAmount;
        private float hoverTarget;
        public bool Primary { get { return primary; } set { primary = value; Invalidate(); } }
        internal Color PrimaryFill { get; set; }
        internal void AllowKeyboard()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }
        public bool Subtle { get { return subtle; } set { subtle = value; Invalidate(); } }

        public ModernButton()
        {
            Height = 46;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            ForeColor = Theme.Text;
            BackColor = ModernUI.CardRaised;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Cursor = Cursors.Hand;
            motionTimer = new Timer { Interval = 15 };
            motionTimer.Tick += delegate
            {
                float distance = hoverTarget - hoverAmount;
                hoverAmount += distance * 0.32f;
                if (Math.Abs(distance) < 0.015f)
                {
                    hoverAmount = hoverTarget;
                    motionTimer.Stop();
                }
                Invalidate();
            };
            UpdateRoundedRegion();
        }

        public override void NotifyDefault(bool value)
        {
            base.NotifyDefault(false);
        }

        protected override void OnMouseEnter(EventArgs e) { hoverTarget = 1f; motionTimer.Start(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { pressed = false; hoverTarget = 0f; motionTimer.Start(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateRoundedRegion();
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            Invalidate();
        }

        private void UpdateRoundedRegion()
        {
            if (Width < 2 || Height < 2) return;
            Region previous = Region;
            using (GraphicsPath path = ModernUI.Round(new Rectangle(0, 0, Width, Height), 14))
                Region = new Region(path);
            if (previous != null) previous.Dispose();
        }

        private Color BackdropColor()
        {
            for (Control ancestor = Parent; ancestor != null; ancestor = ancestor.Parent)
            {
                if (ancestor is ModernCard || ancestor is ModernGroupBox) return ModernUI.Card;
                if (ancestor.BackColor.A == 255) return ancestor.BackColor;
            }
            return Theme.Background;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackdropColor());
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // ButtonBase can leave its rectangular native surface visible around a custom
            // rounded path. Clear it here as well as in OnPaintBackground, then constrain
            // the actual control window with Region so the corners always belong to the parent.
            e.Graphics.Clear(BackdropColor());
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int lift = pressed ? 1 : (int)Math.Round(hoverAmount);
            int inset = pressed ? 2 : 1;
            Rectangle rect = new Rectangle(inset, inset - lift,
                Math.Max(1, Width - inset * 2 - 1), Math.Max(1, Height - inset * 2 - 1));
            Color primaryColor = PrimaryFill.IsEmpty ? ModernUI.Accent : PrimaryFill;
            Color fill = primary ? primaryColor : subtle ? ModernUI.Card : ModernUI.CardRaised;
            Color hoverFill = primary ? ModernUI.Blend(primaryColor, Color.White, .22f) : ModernUI.MutedSurface;
            fill = ModernUI.Blend(fill, hoverFill, hoverAmount);
            if (pressed) fill = primary ? ModernUI.Blend(primaryColor, Theme.Background, .12f) : UiPalette.Current.Input;
            if (!Enabled) fill = UiPalette.Current.Raised;
            using (GraphicsPath path = ModernUI.Round(rect, 14))
            {
                using (Brush brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
                bool focused = Focused && ShowFocusCues;
                using (Pen border = new Pen(focused ? UiPalette.Current.Accent : primary ? primaryColor : Theme.Border, focused ? 2f : 1f))
                    e.Graphics.DrawPath(border, path);
            }
            Color ink = !Enabled ? Theme.MutedText : primary ? Theme.Background : Theme.Text;
            Rectangle textRect = Rectangle.Inflate(rect, Text.Length == 1 ? -2 : -10, -3);
            TextRenderer.DrawText(e.Graphics, Text, Font, textRect, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && motionTimer != null) motionTimer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class ModernCard : Panel
    {
        public string Title { get; set; }
        public string Detail { get; set; }
        public string Eyebrow { get; set; }

        public ModernCard()
        {
            DoubleBuffered = true;
            BackColor = ModernUI.Card;
            ForeColor = Theme.Text;
            Padding = new Padding(24);
            Resize += delegate { Invalidate(); };
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? Theme.Background : Parent.BackColor);
            if (Width < 4 || Height < 4) return;
            using (GraphicsPath path = ModernUI.Round(new Rectangle(1, 1, Width - 3, Height - 3), 22))
            {
                using (var face = new SolidBrush(ModernUI.Card)) e.Graphics.FillPath(face, path);
                using (var border = new Pen(Theme.Border)) e.Graphics.DrawPath(border, path);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (string.IsNullOrEmpty(Title) && string.IsNullOrEmpty(Detail)) return;
            int width = Math.Max(10, Width - 50);
            int top = 21;
            if (!string.IsNullOrEmpty(Eyebrow))
                using (Font small = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                {
                    int height = Math.Max(30, TextRenderer.MeasureText(e.Graphics, Eyebrow,
                        small, new Size(width, int.MaxValue), TextFormatFlags.SingleLine).Height + 6);
                    TextRenderer.DrawText(e.Graphics, Eyebrow, small, new Rectangle(25, top, width, height),
                        ModernUI.Muted, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
                    top += height + 5;
                }
            using (Font titleFont = new Font("Segoe UI", 19, FontStyle.Regular))
            {
                int height = Math.Max(52, TextRenderer.MeasureText(e.Graphics, Title ?? "",
                    titleFont, new Size(width, int.MaxValue), TextFormatFlags.WordBreak).Height + 12);
                TextRenderer.DrawText(e.Graphics, Title ?? "", titleFont,
                    new Rectangle(25, top, width, height), Theme.Text,
                    TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter);
                top += height + 5;
            }
            using (Font detailFont = new Font("Segoe UI", 9.5f))
            {
                int height = Math.Max(42, TextRenderer.MeasureText(e.Graphics, Detail ?? "",
                    detailFont, new Size(width, int.MaxValue), TextFormatFlags.WordBreak).Height + 8);
                TextRenderer.DrawText(e.Graphics, Detail ?? "", detailFont,
                    new Rectangle(25, top, width, height), Theme.MutedText,
                    TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter);
            }
        }
    }

    internal sealed class ModernMetric : Control
    {
        private string caption = string.Empty;
        private string value = "0";
        private string detail = string.Empty;
        private bool showDivider;

        public string Caption { get { return caption; } set { caption = value ?? string.Empty; Invalidate(); } }
        public string Value { get { return value; } set { this.value = value ?? string.Empty; Invalidate(); } }
        public string Detail { get { return detail; } set { detail = value ?? string.Empty; Invalidate(); } }
        public bool ShowDivider { get { return showDivider; } set { showDivider = value; Invalidate(); } }

        public ModernMetric()
        {
            DoubleBuffered = true;
            BackColor = ModernUI.Card;
            ForeColor = Theme.Text;
            MinimumSize = new Size(150, 104);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(ModernUI.Card);
            float scale = Math.Max(.92f, Math.Min(1.36f,
                Math.Min(Width / 360f, Height / 112f)));
            if (showDivider)
                using (Pen line = new Pen(Theme.Border))
                    e.Graphics.DrawLine(line, Width - 1, (int)(18 * scale), Width - 1,
                        Math.Max((int)(18 * scale), Height - (int)(18 * scale)));
            int inset = Math.Max(14, (int)Math.Round(18 * scale));
            Rectangle content = new Rectangle(inset, 4, Math.Max(20, Width - inset * 2),
                Math.Max(20, Height - 8));
            using (Font captionFont = new Font("Segoe UI", 9.5f * scale))
            using (Font valueFont = new Font("Segoe UI", 24f * scale, FontStyle.Regular))
            using (Font detailFont = new Font("Segoe UI", 8.5f * scale))
            {
                TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine;
                bool hasDetail = !string.IsNullOrWhiteSpace(detail);
                int captionHeight = Math.Max(24, (int)Math.Round(content.Height *
                    (hasDetail ? .26f : .38f)));
                int valueHeight = hasDetail
                    ? Math.Max(42, (int)Math.Round(content.Height * .44f))
                    : Math.Max(42, content.Height - captionHeight);
                int detailHeight = hasDetail
                    ? Math.Max(22, content.Height - captionHeight - valueHeight) : 0;
                int top = content.Top;
                TextRenderer.DrawText(e.Graphics, caption, captionFont,
                    new Rectangle(content.Left, top, content.Width, captionHeight), ModernUI.Muted, flags);
                top += captionHeight;
                TextRenderer.DrawText(e.Graphics, value, valueFont,
                    new Rectangle(content.Left, top, content.Width, valueHeight), Theme.Text, flags);
                if (hasDetail)
                {
                    top += valueHeight;
                    TextRenderer.DrawText(e.Graphics, detail, detailFont,
                        new Rectangle(content.Left, top, content.Width, detailHeight), ModernUI.MutedSoft, flags);
                }
            }
        }
    }

    internal sealed class ModernGroupBox : GroupBox
    {
        public ModernGroupBox()
        {
            BackColor = ModernUI.Card;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? Theme.Background : Parent.BackColor);
            if (Width < 4 || Height < 18) return;
            int captionHeight = Math.Max(30, TextRenderer.MeasureText(e.Graphics, Text,
                Font, new Size(Math.Max(10, Width - 28), int.MaxValue),
                TextFormatFlags.SingleLine).Height + 8);
            Rectangle frame = new Rectangle(1, captionHeight / 2, Width - 3,
                Height - captionHeight / 2 - 2);
            using (GraphicsPath path = ModernUI.Round(frame, 14))
            {
                using (Brush fill = new SolidBrush(ModernUI.Card)) e.Graphics.FillPath(fill, path);
                using (Pen edge = new Pen(Theme.Border)) e.Graphics.DrawPath(edge, path);
            }
            Rectangle caption = new Rectangle(15, 0, Math.Max(10, Width - 28), captionHeight);
            Size size = TextRenderer.MeasureText(e.Graphics, Text, Font,
                new Size(caption.Width, caption.Height), TextFormatFlags.SingleLine);
            using (Brush fill = new SolidBrush(ModernUI.Card))
                e.Graphics.FillRectangle(fill, caption.Left, caption.Top,
                    Math.Min(caption.Width, size.Width + 12), caption.Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, caption, Theme.MutedText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    internal sealed class ModernTabControl : TabControl
    {
        public ModernTabControl()
        {
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(142, 44);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            BackColor = Theme.Background;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Background);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Theme.Background);
            for (int index = 0; index < TabPages.Count; index++)
                DrawTab(e.Graphics, index);
        }

        protected override void OnSelectedIndexChanged(EventArgs e)
        {
            base.OnSelectedIndexChanged(e);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            for (int index = 0; index < TabPages.Count; index++)
                if (GetTabRect(index).Contains(e.Location))
                {
                    SelectedIndex = index;
                    break;
                }
            base.OnMouseDown(e);
        }

        private void DrawTab(Graphics graphics, int index)
        {
            bool selected = index == SelectedIndex;
            Rectangle rect = Rectangle.Inflate(GetTabRect(index), -3, -3);
            if (rect.Width < 4 || rect.Height < 4) return;
            using (GraphicsPath path = ModernUI.Round(rect, 14))
            {
                using (Brush fill = new SolidBrush(selected ? ModernUI.MutedSurface : Theme.Background))
                    graphics.FillPath(fill, path);
                using (Pen border = new Pen(selected ? UiPalette.Current.Track : Theme.Border))
                    graphics.DrawPath(border, path);
            }
            TextRenderer.DrawText(graphics, TabPages[index].Text, Font, rect,
                selected ? Theme.Text : Theme.MutedText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
        }
    }

    internal sealed class ModernListView : ListView
    {
        public ModernListView()
        {
            OwnerDraw = true;
            FullRowSelect = true;
            HideSelection = false;
            BorderStyle = BorderStyle.None;
            BackColor = ModernUI.Card;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f);
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (Brush fill = new SolidBrush(ModernUI.CardRaised))
                e.Graphics.FillRectangle(fill, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, Font,
                Rectangle.Inflate(e.Bounds, -10, 0), ModernUI.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            using (Pen edge = new Pen(Theme.Border))
                e.Graphics.DrawLine(edge, e.Bounds.Left, e.Bounds.Bottom - 1,
                    e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e)
        {
            if (View != View.Details) DrawRow(e.Graphics, e.Bounds, e.Item.Selected,
                e.Item.Text, e.ItemIndex);
        }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            DrawRow(e.Graphics, e.Bounds, e.Item.Selected, e.SubItem.Text, e.ItemIndex);
        }

        private void DrawRow(Graphics graphics, Rectangle bounds, bool selected,
            string text, int index)
        {
            Color fillColor = selected ? ModernUI.MutedSurface
                : index % 2 == 0 ? ModernUI.Card : UiPalette.Current.Nav;
            using (Brush fill = new SolidBrush(fillColor)) graphics.FillRectangle(fill, bounds);
            TextRenderer.DrawText(graphics, text ?? string.Empty, Font,
                Rectangle.Inflate(bounds, -9, 0), selected ? Theme.Text : Theme.MutedText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }
}
