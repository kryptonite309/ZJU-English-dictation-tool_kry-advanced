using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // A preference for application chrome only. Wallpaper paths, prompt
    // templates and manually chosen text styles live in the appearance store.
    internal sealed class UiPalette
    {
        internal readonly string Key, Name;
        internal readonly Color Background, Surface, Raised, Border, Text, Muted, Soft,
            Accent, Goal, Warning, AccentSoft, Track, OnAccent, Nav, Input, Hover;
        internal bool Monochrome { get { return Key == "mono"; } }

        private UiPalette(string id, string name, int background, int surface, int raised,
            int border, int text, int muted, int accent, int goal, int warning)
        {
            Key = id;
            Name = name;
            Background = Rgb(background);
            Surface = Rgb(surface);
            Raised = Rgb(raised);
            Border = Rgb(border);
            Text = Rgb(text);
            Muted = Rgb(muted);
            Accent = Rgb(accent);
            Goal = Rgb(goal);
            Warning = Rgb(warning);
            OnAccent = Background;
            Soft = ModernUI.Blend(Muted, Surface, .23f);
            Track = ModernUI.Blend(Raised, Muted, .20f);
            Nav = ModernUI.Blend(Background, Surface, .54f);
            Input = ModernUI.Blend(Surface, Raised, .5f);
            Hover = ModernUI.Blend(Raised, Text, .06f);
            AccentSoft = ModernUI.Blend(Surface, Accent, Monochrome ? .125f : .165f);
        }

        private static Color Rgb(int hex) { return Color.FromArgb(255, hex >> 16, (hex >> 8) & 255, hex & 255); }

        internal static readonly UiPalette[] All = {
            new UiPalette("mono", "经典黑白", 0x0c0c0c, 0x161616, 0x232323, 0x393939,
                0xf7f7f7, 0xbcbcbc, 0xf2f2f2, 0xffffff, 0xd3d3d3),
            new UiPalette("blue", "夜蓝", 0x0b111c, 0x121d2c, 0x1d2b40, 0x354965,
                0xf2f6ff, 0xabbdd6, 0x9cc8ff, 0xc9c3ff, 0xffc594),
            new UiPalette("amber", "暖杏", 0x171310, 0x211c18, 0x302720, 0x4b3c32,
                0xfff7eb, 0xcfbdaf, 0xffcd98, 0xffe8ac, 0xffafa4),
            new UiPalette("mint", "薄荷", 0x0b1011, 0x131c1d, 0x1c2b2c, 0x304644,
                0xf2f9f6, 0xacc2bf, 0x8ce0bf, 0xffd592, 0xffc098)
        };

        internal static UiPalette Resolve(string id)
        {
            foreach (var item in All) if (item.Key == id) return item;
            return All[0];
        }

        private static UiPalette current = All[0];
        internal static UiPalette Current { get { return current; } }

        internal static void Select(string id, params Control[] windows)
        {
            var next = Resolve(id);
            if (current == next) return;
            var previous = current;
            current = next;
            foreach (var window in windows)
                if (window != null && !window.IsDisposed) Refresh(window, previous);
        }

        private static void Refresh(Control control, UiPalette old)
        {
            // Recolour controls that stay alive across settings changes. Avoid
            // Theme.Apply here: it would reset custom fonts, borders and focus.
            Color back = control.BackColor, fore = control.ForeColor;
            if (back == old.Background) control.BackColor = current.Background;
            else if (back == old.Surface) control.BackColor = current.Surface;
            else if (back == old.Raised) control.BackColor = current.Raised;
            else if (back == old.Input) control.BackColor = current.Input;
            else if (back == old.Border) control.BackColor = current.Border;
            if (fore == old.Text && !(control is TextBox)) control.ForeColor = current.Text;
            else if (fore == old.Muted) control.ForeColor = current.Muted;
            else if (fore == old.Soft) control.ForeColor = current.Soft;
            var canvas = control as StyledCanvas;
            if (canvas != null) canvas.PaletteChanged();
            var home = control as HomeDashboardHost;
            if (home != null) home.PaletteChanged();
            foreach (Control child in control.Controls) Refresh(child, old);
            control.Invalidate();
        }
    }

    internal sealed class PalettePicker : Panel
    {
        private readonly Choice[] choices = new Choice[UiPalette.All.Length];
        private UiPalette chosen;
        internal string Value { get { return chosen.Key; } }

        internal PalettePicker(string selected)
        {
            DoubleBuffered = true;
            TabStop = false;
            AccessibleName = "界面配色";
            Width = 720;
            Height = 322;
            for (int i = 0; i < choices.Length; i++)
            {
                var item = new Choice(UiPalette.All[i]);
                item.Click += delegate { SelectColor(item.Scheme.Key); };
                choices[i] = item;
                Controls.Add(item);
            }
            SelectColor(selected);
            Arrange();
        }

        internal void SelectColor(string key)
        {
            chosen = UiPalette.Resolve(key);
            foreach (var item in choices)
            {
                item.Chosen = chosen == item.Scheme;
                item.AccessibleDescription = item.Chosen ? "当前选择" : "选择并预览此配色";
                item.Invalidate();
            }
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        private void Arrange()
        {
            if (choices == null || choices[choices.Length - 1] == null) return;
            int gap = 12;
            for (int i = 0; i < choices.Length; i++)
            {
                int x = (Width + gap) * i / choices.Length;
                int end = (Width + gap) * (i + 1) / choices.Length;
                choices[i].SetBounds(x, 0, Math.Max(10, end - x - gap), 83);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 250 || chosen == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = Width;
            RewardVisuals.Fill(g, new Rectangle(0, 98, w - 1, 222), 16, chosen.Background);
            using (var path = ModernUI.Round(new Rectangle(0, 98, w - 2, 221), 16))
            using (var edge = new Pen(chosen.Border)) g.DrawPath(edge, path);
            RewardVisuals.Fill(g, new Rectangle(23, 117, 117, 30), 14, chosen.AccentSoft);
            RewardVisuals.DrawText(g, "例句填空", new Rectangle(23, 117, 117, 30), 16, chosen.Accent, true);
            RewardVisuals.DrawText(g, "3  /  8", new Rectangle(w - 150, 117, 126, 30), 17,
                chosen.Muted, false, TextFormatFlags.Right);
            RewardVisuals.DrawText(g, "She picked an _____ from the tree.", new Rectangle(24, 150, w - 48, 49),
                24, chosen.Text, false, TextFormatFlags.Left);
            var answer = new Rectangle(24, 207, w - 48, 47);
            RewardVisuals.Fill(g, answer, 10, chosen.Input);
            using (var path = ModernUI.Round(answer, 10))
            using (var edge = new Pen(chosen.Accent, 1.5f)) g.DrawPath(edge, path);
            RewardVisuals.DrawText(g, "apple", new Rectangle(41, 207, 176, 47), 21, chosen.Text, false, TextFormatFlags.Left);
            RewardVisuals.DrawText(g, "Enter", new Rectangle(w - 108, 207, 65, 47), 16, chosen.Accent, true);
            RewardVisuals.DrawText(g, "上题正确    ·    连对 2 题", new Rectangle(25, 260, w - 52, 32),
                16, chosen.Accent, true, TextFormatFlags.Left);
            RewardVisuals.DrawText(g, "今日目标    8 / 20 词", new Rectangle(25, 260, w - 52, 32),
                16, chosen.Muted, false, TextFormatFlags.Right);
            RewardVisuals.Fill(g, new Rectangle(25, 294, w - 50, 6), 3, chosen.Track);
            RewardVisuals.Fill(g, new Rectangle(25, 294, (w - 50) * 8 / 20, 6), 3, chosen.Accent);
        }

        private sealed class Choice : Button
        {
            internal readonly UiPalette Scheme;
            internal bool Chosen;
            internal Choice(UiPalette item)
            {
                Scheme = item;
                Text = item.Name;
                AccessibleName = item.Name;
                Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                DoubleBuffered = true;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                if (Width < 64 || Height < 10) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Parent.BackColor);
                var box = new Rectangle(2, 2, Width - 5, Height - 5);
                RewardVisuals.Fill(g, box, 12, Scheme.Background);
                using (var path = ModernUI.Round(box, 12))
                using (var edge = new Pen(Chosen || Focused ? Scheme.Accent : Scheme.Border, Chosen ? 2f : 1f))
                    g.DrawPath(edge, path);
                var colors = new[] { Scheme.Track, Scheme.Muted, Scheme.Accent };
                for (int i = 0; i < colors.Length; i++)
                    using (var b = new SolidBrush(colors[i])) g.FillEllipse(b, 15 + 23 * i, 14, 16, 16);
                RewardVisuals.DrawText(g, Text, new Rectangle(15, 36, Width - 25, 37),
                    18, Chosen ? Scheme.Accent : Scheme.Text, Chosen, TextFormatFlags.Left);
                if (Chosen) RewardVisuals.Check(g, Width - 23, 22, 10, Scheme.Accent);
            }
        }
    }
}
