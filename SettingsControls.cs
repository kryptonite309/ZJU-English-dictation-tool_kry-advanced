using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // Keep native keyboard, radio grouping and accessibility behaviour.
    // Only paint the glyph and label to avoid system blue on a dark surface.
    internal static class SettingsMark
    {
        internal static void Draw(Graphics g, Rectangle box, bool value, bool round, bool enabled, bool focused)
        {
            var palette = UiPalette.Current;
            var accent = enabled ? palette.Accent : palette.Soft;
            SmoothingMode mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = ModernUI.Round(box, round ? box.Width / 2 : 4))
            using (var pen = new Pen(value || focused ? accent : palette.Soft, 1.5f))
            {
                if (value && !round)
                {
                    using (var fill = new SolidBrush(accent)) g.FillPath(fill, path);
                    using (var tick = new Pen(palette.OnAccent, 2f) { LineJoin = LineJoin.Round })
                        g.DrawLines(tick, new Point[] { new Point(box.Left + 4, box.Top + box.Height/2),
                            new Point(box.Left + 7, box.Bottom - 5), new Point(box.Right - 3, box.Top + 5) });
                }
                else if (value)
                {
                    using (var fill = new SolidBrush(accent)) g.FillEllipse(fill, Rectangle.Inflate(box, -4, -4));
                }
                g.DrawPath(pen, path);
            }
            g.SmoothingMode = mode;
        }

        internal static void Option(Graphics g, ButtonBase control, bool value, bool round, bool focus)
        {
            // ButtonBase normally paints its own background in OnPaint.
            // Our owner-drawn buttons bypass that path. Buffered surfaces
            // can still contain a label from a different control or page.
            g.Clear(control.BackColor);
            int side = 18;
            Draw(g, new Rectangle(3, (control.Height - side) / 2, side, side), value, round, control.Enabled, focus);
            var bounds = new Rectangle(29, 0, Math.Max(1, control.Width - 30), control.Height);
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding;
            int h = TextRenderer.MeasureText(g, control.Text, control.Font, bounds.Size, flags).Height;
            bounds.Y = Math.Max(0, (control.Height - h) / 2);
            TextRenderer.DrawText(g, control.Text, control.Font, bounds,
                control.Enabled ? Theme.Text : Theme.MutedText, flags);
            if (focus) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(control.ClientRectangle, -1, -1),
                Theme.Text, control.BackColor);
        }
    }

    internal sealed class SettingsCheck : CheckBox
    {
        public SettingsCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }
        public override Size GetPreferredSize(Size available)
        {
            var size = base.GetPreferredSize(available);
            return new Size(size.Width + 12, Math.Max(size.Height, 26));
        }
        protected override void OnPaint(PaintEventArgs e)
        { SettingsMark.Option(e.Graphics, this, Checked, false, Focused && ShowFocusCues); }
    }

    internal sealed class SettingsRadio : RadioButton
    {
        public SettingsRadio()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }
        public override Size GetPreferredSize(Size available)
        {
            var size = base.GetPreferredSize(available);
            return new Size(size.Width + 12, Math.Max(size.Height, 26));
        }
        protected override void OnPaint(PaintEventArgs e)
        { SettingsMark.Option(e.Graphics, this, Checked, true, Focused && ShowFocusCues); }
    }

    // Leave the number editor in charge of validation, keyboard shortcuts
    // and accessibility. Add two larger click targets to the same row.
    internal sealed class SettingsNumberRow : Panel
    {
        internal SettingsNumberRow(Label label, NumericUpDown number)
        {
            DoubleBuffered = true;
            BackColor = ModernUI.Card;
            Width = 730;
            Height = Math.Max(49, number.Height + 14);
            number.BorderStyle = BorderStyle.None;
            number.TextAlign = HorizontalAlignment.Center;
            var less = Step("−", "减少" + label.Text);
            var more = Step("+", "增加" + label.Text);
            less.Click += delegate { number.DownButton(); };
            more.Click += delegate { number.UpButton(); };
            // The stock UpDownBase hosts an editor and a spin control.
            // Only hide the spin control when both children are present.
            var edit = number.Controls.OfType<TextBox>().FirstOrDefault();
            if (edit != null && number.Controls.Count == 2)
                foreach (Control child in number.Controls) if (child != edit) child.Visible = false;
            Controls.AddRange(new Control[] { less, number, more, label });
            Action arrange = delegate
            {
                int size = Height - 10;
                int middle = Math.Max(84, TextRenderer.MeasureText("10000", number.Font).Width + 10);
                int right = Width - size;
                int x = right - middle;
                label.SetBounds(0, 0, Math.Max(1, x - size - 12), Height);
                less.SetBounds(x - size, 5, size, size);
                number.SetBounds(x, (Height - number.Height) / 2, middle, number.Height);
                if (edit != null && number.Controls.Count == 2) edit.SetBounds(0, edit.Top, middle, edit.Height);
                more.SetBounds(right, 5, size, size);
            };
            Resize += delegate { arrange(); };
            number.FontChanged += delegate { arrange(); };
            arrange();
        }

        private static Button Step(string text, string name)
        {
            var button = new ModernButton { Text = text, AccessibleName = name };
            button.AllowKeyboard();
            button.TabStop = false; // keyboard control stays on the number editor
            return button;
        }
    }

    // Keep native TabPages for focus traversal and Ctrl+Tab. The navigation
    // column owns the visible page selectors, including their guide bounds.
    internal sealed class SettingsPages : TabControl
    {
        public SettingsPages()
        {
            Appearance = TabAppearance.FlatButtons;
            ItemSize = new Size(1, 1);
            SizeMode = TabSizeMode.Fixed;
            Multiline = true;
            Dock = DockStyle.Fill;
            Margin = System.Windows.Forms.Padding.Empty;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
        }

        public override Rectangle DisplayRectangle { get { return ClientRectangle; } }
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Theme.Background); }
    }

    internal sealed class SettingsRail : Panel
    {
        private readonly TabControl tabs;
        private readonly TextBox search;
        private readonly Label empty;
        private readonly Panel list;
        private readonly List<PageLink> links = new List<PageLink>();
        private readonly List<Label> sections = new List<Label>();
        internal static Color Accent { get { return UiPalette.Current.Accent; } }
        internal static Color Dim { get { return UiPalette.Current.Muted; } }

        private readonly Label placeholder;

        public SettingsRail(TabControl pages)
        {
            tabs = pages;
            BackColor = UiPalette.Current.Nav;
            Dock = DockStyle.Fill;
            Margin = System.Windows.Forms.Padding.Empty;
            DoubleBuffered = true;
            search = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.SurfaceRaised,
                ForeColor = Theme.Text, Font = Theme.UiFont, AccessibleName = "搜索设置", MaxLength = 80 };
            placeholder = new Label { Text = "搜索设置", ForeColor = Dim, Font = Theme.UiFont,
                BackColor = search.BackColor, Cursor = Cursors.IBeam, TextAlign = ContentAlignment.MiddleLeft };
            placeholder.Click += delegate { FindSettings(); };
            search.GotFocus += delegate { placeholder.Hide(); };
            search.LostFocus += delegate { placeholder.Visible = search.TextLength == 0; };
            search.TextChanged += delegate
            {
                placeholder.Visible = !search.Focused && search.TextLength == 0;
                Arrange();
            };
            search.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Down) return;
                PageLink first = links.FirstOrDefault(x => x.Visible);
                if (first != null) { first.Focus(); first.PerformClick(); }
                e.Handled = e.SuppressKeyPress = true;
            };
            Controls.Add(placeholder);
            Controls.Add(search);
            list = new Panel { AutoScroll = true, BackColor = BackColor };
            Controls.Add(list);
            empty = new Label { Text = "没有匹配的设置", TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Dim, Height = 51, Font = Theme.UiFont };
            list.Controls.Add(empty);
            Group("学习");
            Link("每日计划", "数量 新学 数目 列表 复习 每日目标 达标 记时 计时 时间 动效 词数 配额 单元 随机 跨日");
            Link("自由练习", "范围 来源 跨书 跨词书 多本 跨书本 词书 单元 Shift 连选 收藏夹 顺序 题型 错题 自由模式 重试 重练 回放 末尾 列表末尾 延后 循环 首字母 单词 短语");
            Link("答题与归档", "判定 单词本 斩 提示 宽松 词组 短语 错题 例句 听写 拼写 题型 顺序 复习间隔 易错 复现 首字母");
            Link("快捷键", "按键 翻页 预习 上一页 下一页 暂停 撤销 操作 提示 斩 收藏 重播");
            Group("学习资料");
            Link("词书管理", "导入 导出 词库 重命名 文件 单元 CSV TXT XLSX");
            Link("收藏夹", "快捷收藏 收藏词");
            Link("学习统计", "日历 看板 历史 记录 趋势 时长 正确率");
            Group("应用");
            Link("单词朗读", "离线 听写 发音 语音 语速 音量 重播 音色 试听");
            Link("外观", "主题 黑白 夜蓝 暖杏 薄荷 配色 字体 壁纸 背景 动画 视频 颜色 字号 美化 透明度");
            Link("备份", "数据 还原 记录 进度 恢复 保存 自动 手动 存档");
            Link("程序更新", "版本 联网 体验版 隔离 关于 GitHub");
            tabs.SelectedIndexChanged += delegate { SyncSelection(); };
            Arrange();
        }

        private void Group(string name)
        {
            var caption = new Label { Text = name, ForeColor = Dim,
                TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Microsoft YaHei UI", 8.5f) };
            sections.Add(caption);
            list.Controls.Add(caption);
        }

        private void Link(string title, string keywords)
        {
            TabPage page = tabs.TabPages.Cast<TabPage>().FirstOrDefault(x => x.Text == title);
            if (page == null) return;
            var item = new PageLink { Page = page, Text = title, Keywords = title + " " + keywords,
                Group = sections.Count - 1, Font = Theme.UiFont, AccessibleName = title };
            item.Click += delegate { tabs.SelectedTab = page; };
            links.Add(item);
            list.Controls.Add(item);
        }

        internal void SyncSelection()
        {
            foreach (PageLink item in links)
            {
                bool current = item.Page == tabs.SelectedTab;
                if (current == item.Selected) continue;
                item.Selected = current;
                item.Invalidate();
                if (current && item.Visible) list.ScrollControlIntoView(item);
            }
        }

        internal void FocusSelected()
        {
            var page = links.FirstOrDefault(x => x.Selected && x.Visible);
            if (page != null) page.Focus();
        }

        public void FindSettings() { search.Focus(); search.SelectAll(); }
        public bool ClearFilter()
        {
            if (search.TextLength == 0) return false;
            search.Clear();
            return true;
        }

        public Rectangle ScreenBounds(string title)
        {
            var item = links.FirstOrDefault(x => x.Text.Contains(title));
            if (item == null) return Rectangle.Empty;
            if (!item.Visible) ClearFilter();
            list.ScrollControlIntoView(item);
            return item.RectangleToScreen(item.ClientRectangle);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (list != null) Arrange();
        }

        private void Arrange()
        {
            int h = Math.Max(44, search.PreferredHeight + 18);
            search.SetBounds(48, 19 + (h - search.PreferredHeight) / 2, Math.Max(40, Width - 78), search.PreferredHeight);
            placeholder.SetBounds(search.Left - 3, search.Top - 3, search.Width + 3, search.Height + 6);
            list.SetBounds(6, 28 + h, Math.Max(60, Width - 12), Math.Max(60, Height - h - 37));
            list.SuspendLayout();
            try
            {
                list.AutoScrollPosition = Point.Empty;
                int y = 0, cap = Math.Max(31, sections[0].Font.Height + 9);
                int row = Math.Max(Theme.UiFont.Height + 15, Math.Min(53,
                    (list.Height - sections.Count * cap - 6) / Math.Max(1, links.Count)));
                int width = list.Width - 10;
                if (row * links.Count + cap * sections.Count > list.Height)
                    width -= SystemInformation.VerticalScrollBarWidth;
                string query = search.Text.Trim();
                for (int i = 0; i < sections.Count; ++i)
                {
                    var entries = links.Where(p => p.Group == i);
                    bool started = false;
                    foreach (var item in entries)
                    {
                        bool show = item.Keywords.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                        item.Visible = show;
                        if (!show) continue;
                        if (!started)
                        {
                            sections[i].SetBounds(19, y, width - 20, cap);
                            y += cap;
                            started = true;
                        }
                        item.SetBounds(5, y, width, row - 2);
                        y += row;
                    }
                    sections[i].Visible = started;
                }
                empty.Visible = y == 0;
                empty.SetBounds(5, 0, width, 51);
            }
            finally { list.ResumeLayout(true); }
            SyncSelection();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Width < 64 || search == null) return;
            int h = Math.Max(44, search.PreferredHeight + 18), y = 19 + h / 2;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = ModernUI.Round(new Rectangle(14, 19, Width - 28, h), 11))
            using (var b = new SolidBrush(Theme.SurfaceRaised)) g.FillPath(b, p);
            using (var pen = new Pen(Dim, 1.8f))
            {
                g.DrawEllipse(pen, 26, y - 8, 12, 12);
                g.DrawLine(pen, 36, y + 2, 42, y + 8);
            }
            using (var edge = new Pen(Theme.Border)) g.DrawLine(edge, Width - 1, 0, Width - 1, Height);
        }

        private sealed class PageLink : Button
        {
            public TabPage Page;
            public string Keywords;
            public int Group;
            public bool Selected;
            private bool hover;
            public PageLink()
            {
                Cursor = Cursors.Hand;
                DoubleBuffered = true;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
            }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Parent.BackColor);
                if (Width < 20 || Height < 12) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (Selected || hover || Focused)
                {
                    using (var shape = ModernUI.Round(new Rectangle(1, 1, Width - 3, Height - 3), 10))
                    using (var ink = new SolidBrush(Selected ? UiPalette.Current.AccentSoft : Theme.SurfaceRaised))
                    using (var edge = new Pen(Accent))
                    {
                        g.FillPath(ink, shape);
                        if (Focused && ShowFocusCues) g.DrawPath(edge, shape);
                    }
                }
                int cy = Height / 2;
                if (Selected)
                    using (var pen = new Pen(Accent, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, 8, cy - 7, 8, cy + 7);
                TextRenderer.DrawText(g, Text, Font, new Rectangle(20, 0, Width - 26, Height),
                    Selected ? Accent : Theme.Text, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    // A single scroll surface per page. Fit descriptions to the viewport
    // instead of keeping them at a fixed desktop width when a window shrinks.
    internal sealed class SettingsStack : FlowLayoutPanel
    {
        private bool arranging;
        public SettingsStack()
        {
            Dock = DockStyle.Fill;
            FlowDirection = FlowDirection.TopDown;
            WrapContents = false;
            AutoScroll = true;
            DoubleBuffered = true;
            // WinForms excludes a top inset from the measured scroll extent.
            // Put that space on the card so the last control remains reachable.
            Padding = new Padding(16, 0, 12, 0);
            Margin = System.Windows.Forms.Padding.Empty;
            BackColor = ModernUI.Card;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (arranging) return;
            arranging = true;
            try
            {
                int width = Math.Max(160, Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 8);
                foreach (Control item in Controls)
                {
                    if (item is Button && !(item is SettingsFold)) continue;
                    if (item.Width != width) item.Width = width;
                    if (item is Label || item is CheckBox)
                    {
                        int room = width - (item is CheckBox ? 33 : 6);
                        int h = TextRenderer.MeasureText(item.Text, item.Font, new Size(Math.Max(50, room), int.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                        item.Height = Math.Max(36, h + 10);
                    }
                }
                base.OnLayout(e);
            }
            finally { arranging = false; }
        }
    }

    // A keyboard-accessible disclosure. Hidden settings retain their draft
    // values and use the page's own scrollbar when expanded.
    internal sealed class SettingsFold : Button
    {
        private readonly Control[] items;
        private bool open;
        internal bool Expanded { get { return open; } }
        internal SettingsFold(FlowLayoutPanel parent, string title, bool expanded, params Control[] children)
        {
            Text = title;
            items = children;
            AccessibleName = title;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Height = Math.Max(49, Theme.UiFont.Height + 19);
            Margin = new Padding(3, 7, 3, 2);
            parent.Controls.Add(this);
            foreach (Control child in items) parent.Controls.Add(child);
            Expand(expanded);
        }

        internal void Expand(bool expanded)
        {
            if (Parent == null) return;
            Parent.SuspendLayout();
            try
            {
                open = expanded;
                AccessibleDescription = open ? "已展开" : "已折叠";
                foreach (Control child in items) child.Visible = open;
            }
            finally { Parent.ResumeLayout(true); }
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            Expand(!open);
            base.OnClick(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (Width < 40) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            using (var path = ModernUI.Round(new Rectangle(0, 0, Width - 2, Height - 2), 9))
            using (var fill = new SolidBrush(Focused && ShowFocusCues ? UiPalette.Current.AccentSoft : UiPalette.Current.Raised))
                g.FillPath(fill, path);
            var accent = open ? SettingsRail.Accent : Theme.Text;
            var flags = TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(12, 0, Width - 62, Height), accent, flags);
            int x = Width - 27, y = Height / 2;
            using (var p = new Pen(accent, 2) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(p, open ? new[] { new Point(x - 5, y + 2), new Point(x, y - 3), new Point(x + 5, y + 2) }
                    : new[] { new Point(x - 5, y - 3), new Point(x, y + 2), new Point(x + 5, y - 3) });
        }
    }
}
