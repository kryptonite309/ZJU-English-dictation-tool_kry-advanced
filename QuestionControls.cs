using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // Keep the native edit control alive across questions. The frame owns
    // only decoration and keyboard cues, never the answer or caret.
    internal sealed class AnswerBar : Panel
    {
        private readonly TextBox edit;
        private readonly Font keyFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        private Font answerFont;
        private string message = "";
        private string shortcut = "";
        private static Color FocusInk { get { return UiPalette.Current.Accent; } }
        private static Color Field { get { return UiPalette.Current.Input; } }
        private static Color Soft { get { return UiPalette.Current.Muted; } }
        private int keyWidth;

        public AnswerBar(TextBox input)
        {
            DoubleBuffered = true;
            Dock = DockStyle.Fill;
            TabStop = false;
            edit = input;
            edit.Dock = DockStyle.None;
            edit.BorderStyle = BorderStyle.None;
            edit.AutoSize = true;
            edit.AccessibleName = "英文答案";
            edit.EnabledChanged += delegate { UpdateVisualState(); };
            edit.GotFocus += delegate { Invalidate(); };
            edit.LostFocus += delegate { Invalidate(); };
            edit.FontChanged += delegate { Arrange(); };
            Controls.Add(edit);
            UpdateVisualState();
        }

        public void Apply(TextAppearance style)
        {
            // WinForms can keep the original instance when a newly assigned
            // font compares equal. Never dispose a font still used by the edit.
            Font candidate = AppearanceStore.CreateFont(style);
            if (edit.Font.Equals(candidate)) candidate.Dispose();
            else
            {
                Font previous = answerFont;
                edit.Font = candidate;
                answerFont = candidate;
                if (previous != null) previous.Dispose();
            }
            edit.BackColor = Field;
            edit.ForeColor = Color.FromArgb(style.color);
            edit.BorderStyle = BorderStyle.None;
            Arrange();
        }

        public void Resting(string text, string key)
        {
            message = text ?? "";
            shortcut = key ?? "";
            if (!edit.Enabled) { Arrange(); Invalidate(); }
        }

        private void UpdateVisualState()
        {
            edit.Visible = edit.Enabled;
            Cursor = edit.Enabled ? Cursors.IBeam : Cursors.Default;
            Arrange();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (edit.Enabled) edit.Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange();
        }

        private void Arrange()
        {
            if (edit == null || IsDisposed || Disposing) return;
            string key = edit.Enabled ? "Enter" : shortcut;
            keyWidth = string.IsNullOrEmpty(key) || Width < 280 ? 0 :
                Math.Min(Width / 3, TextRenderer.MeasureText(key, keyFont).Width + 26);
            int height = edit.PreferredHeight;
            edit.SetBounds(40, Math.Max(0, (Height - height) / 2),
                Math.Max(1, Width - 70 - keyWidth), height);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Theme.Background : Parent.BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 32 || Height < 10) return;
            Graphics g = e.Graphics;
            bool focused = edit.Enabled && edit.Focused;
            Color edge = focused ? FocusInk : UiPalette.Current.Border;
            Color accent = focused ? FocusInk : Soft;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = ModernUI.Round(new Rectangle(1, 1, Width - 3, Height - 3), 13))
            using (Brush surface = new SolidBrush(edit.Enabled ? Field : UiPalette.Current.Surface))
            using (var pen = new Pen(edge, focused ? 1.7f : 1f))
            {
                g.FillPath(surface, path);
                g.DrawPath(pen, path);
            }
            int center = Height / 2;
            using (var mark = new Pen(accent, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(mark, new[] { new Point(19, center - 5), new Point(24, center), new Point(19, center + 5) });
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (!edit.Enabled)
                TextRenderer.DrawText(g, message, Theme.UiFont,
                    new Rectangle(36, 0, Math.Max(1, Width - keyWidth - 64), Height), Soft, flags);
            if (keyWidth > 0)
            {
                var badge = new Rectangle(Width - keyWidth - 13, 9, keyWidth, Math.Max(1, Height - 19));
                using (var shape = ModernUI.Round(badge, 7))
                using (Brush fill = new SolidBrush(Color.FromArgb(focused ? 26 : 17, accent)))
                    g.FillPath(fill, shape);
                TextRenderer.DrawText(g, edit.Enabled ? "Enter" : shortcut, keyFont, badge,
                    accent, flags | TextFormatFlags.HorizontalCenter);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                keyFont.Dispose();
                if (answerFont != null) answerFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // A stable grid keeps the action bar from changing height as the current
    // shortcut, favorite folder or retry status changes.
    internal sealed class PracticeActions : Panel
    {
        private readonly RowStyle row;
        private readonly Control[] slots;
        private int columns;
        private int rowHeight;
        private bool sizing, layoutPending;
        public PracticeActions(RowStyle owner, params Control[] controls)
        {
            row = owner;
            slots = controls;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackColor = Theme.Background;
            DoubleBuffered = true;
            foreach (Control item in slots)
            {
                item.Dock = DockStyle.None;
                item.Margin = Padding.Empty;
                Controls.Add(item);
            }
        }

        // Row changes made while the parent is assigning widths can be
        // ignored until the next resize. Finish the layout once it unwinds.
        private void RequestRowLayout()
        {
            if (!IsHandleCreated || layoutPending || IsDisposed || Disposing) return;
            layoutPending = true;
            BeginInvoke((MethodInvoker)delegate
            {
                layoutPending = false;
                if (IsDisposed || Disposing) return;
                Control owner = Parent;
                while (owner != null && !(owner is TableLayoutPanel)) owner = owner.Parent;
                if (owner != null && !owner.IsDisposed) owner.PerformLayout();
            });
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            layoutPending = false;
            RequestRowLayout();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (sizing || Width < 80 || row == null || slots == null) return;
            sizing = true;
            try
            {
                int glyph = slots[1].Font.Height;
                int count = Width >= (glyph * 5 + 26) * slots.Length ? slots.Length : 4;
                int desired = Math.Max(44, glyph + 21);
                int gap = 6;
                if (count != columns || desired != rowHeight)
                {
                    columns = count;
                    rowHeight = desired;
                    row.Height = ((slots.Length + columns - 1) / columns) * (rowHeight + gap) + 6;
                    RequestRowLayout();
                }
                for (int i = 0; i < slots.Length; i++)
                {
                    int left = (Width + gap) * (i % columns) / columns;
                    int right = (Width + gap) * (i % columns + 1) / columns - gap;
                    slots[i].SetBounds(left, 3 + i / columns * (rowHeight + gap),
                        Math.Max(1, right - left), rowHeight);
                }
            }
            finally { sizing = false; }
        }
    }

    internal static class PracticeHeader
    {
        internal static TableLayoutPanel Build(Label title, Label timing)
        {
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                BackColor = Theme.Background, Margin = new Padding(0, 0, 0, 8) };
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 14));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
            var mark = new Panel { Dock = DockStyle.Fill, Margin = new Padding(1, 14, 8, 14) };
            mark.Paint += delegate(object sender, PaintEventArgs e)
            {
                if (mark.Width < 3 || mark.Height < 6) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shape = ModernUI.Round(new Rectangle(0, 0, mark.Width - 1, mark.Height - 1), 2))
                using (Brush ink = new SolidBrush(UiPalette.Current.Accent)) e.Graphics.FillPath(ink, shape);
            };
            header.Controls.Add(mark, 0, 0);
            title.AutoEllipsis = true;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Dock = timing.Dock = DockStyle.Fill;
            timing.TextAlign = ContentAlignment.MiddleRight;
            header.Controls.Add(title, 1, 0);
            header.Controls.Add(timing, 2, 0);
            return header;
        }

        internal static void Style(Label title, Label timing, RowStyle row)
        {
            title.Font = new Font("Microsoft YaHei UI", 17, FontStyle.Bold);
            title.ForeColor = Theme.Text;
            timing.ForeColor = UiPalette.Current.Muted;
            timing.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            timing.AutoSize = false;
            row.Height = Math.Max(70, TextRenderer.MeasureText("本模块用时\r\n00:00:00.000", timing.Font).Height + 24);
        }
    }
}
