using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // Only names from the current catalog are written back or passed to the
    // loader. Two books may have identically named units.
    internal sealed class FreeBookRange
    {
        public string book { get; set; }
        public List<string> units { get; set; }

        internal static void Rename(StudySettings settings, string oldName, string newName)
        {
            if (string.Equals(settings.freeBook, oldName, StringComparison.OrdinalIgnoreCase))
                settings.freeBook = newName;
            if (settings.freeRanges == null) return;
            foreach (var range in settings.freeRanges)
                if (range != null && string.Equals(range.book, oldName, StringComparison.OrdinalIgnoreCase))
                    range.book = newName;
        }
    }

    // A settings draft, separate from both the persisted settings and the
    // deck of an in-progress practice. Units stay in natural catalog order.
    internal sealed class FreeBookChoice
    {
        internal readonly string Name;
        internal readonly List<string> Units;
        internal readonly HashSet<string> Selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private FreeBookChoice(string name, List<string> units) { Name = name; Units = units; }

        public override string ToString() { return Name; }

        internal static List<FreeBookChoice> Read(DataLoader loader, StudySettings settings)
        {
            var books = loader.GetAvailableBooks()
                .Select(name => new FreeBookChoice(name, loader.GetUnitsForBook(name))).ToList();
            if (books.Count == 0) return books;
            var saved = settings.freeRanges;
            if (saved == null)
            {
                string name = string.IsNullOrEmpty(settings.freeBook) ? books[0].Name : settings.freeBook;
                var book = books.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (book != null)
                {
                    var units = settings.freeUnits ?? new List<string>();
                    book.Selected.UnionWith(settings.freeUnitsConfigured || units.Count != 0 ? units : book.Units);
                }
            }
            else
            {
                var byName = books.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
                foreach (var range in saved)
                {
                    FreeBookChoice book;
                    if (range != null && range.book != null && range.units != null
                        && byName.TryGetValue(range.book, out book)) book.Selected.UnionWith(range.units);
                }
            }
            foreach (var book in books) book.Selected.IntersectWith(book.Units);
            return books;
        }

        internal void SetChecked(int index, bool value)
        {
            if (value) Selected.Add(Units[index]); else Selected.Remove(Units[index]);
        }

        internal FreeBookRange Snapshot()
        {
            return new FreeBookRange { book = Name, units = Units.Where(Selected.Contains).ToList() };
        }
    }

    internal sealed partial class MainForm
    {
        private List<FreeBookChoice> freeBooks = new List<FreeBookChoice>();
        private ListBox bookList;
        private CheckedListBox unitList;
        private Button unitToggleButton, clearRangeButton;
        private Label rangeSummary, rangeHint;
        private bool populatingRange;
        private FreeBookChoice rangeAnchor;
        private int anchorUnit;

        private FreeBookChoice CurrentBook { get { return bookList.SelectedItem as FreeBookChoice; } }

        private Panel BuildFreeRangePanel()
        {
            var panel = new Panel { Width = 340, Height = 300, Margin = new Padding(3, 6, 3, 0) };
            var heading = MakeLabel("跨书选择");
            heading.TextAlign = ContentAlignment.MiddleLeft;
            rangeSummary = MakeLabel("");
            rangeSummary.TextAlign = ContentAlignment.MiddleRight;
            bookList = new ListBox { AccessibleName = "词书，切换后保留各书勾选", IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.FixedSingle,
                ItemHeight = Math.Max(40, Theme.UiFont.Height + 14) };
            bookList.DrawItem += DrawFreeBook;
            bookList.SelectedIndexChanged += delegate { if (!populatingRange) PopulateUnits(); };
            unitList = new DarkCheckedListBox { AccessibleName = "当前词书的单元", CheckOnClick = true,
                IntegralHeight = false };
            unitList.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                if (!populatingRange) ApplyFreeUnitChange(e, (Control.ModifierKeys & Keys.Shift) != 0);
            };
            // This panel is first populated before its tab has a window handle.
            unitList.VisibleChanged += delegate { if (unitList.Visible) RevealFreeSelection(); };
            bookList.MouseMove += RangeToolTip;
            unitList.MouseMove += RangeToolTip;
            clearRangeButton = MakeButton("清空全部");
            unitToggleButton = MakeButton("全选本书");
            ((ModernButton)clearRangeButton).AllowKeyboard();
            ((ModernButton)unitToggleButton).AllowKeyboard();
            clearRangeButton.Click += delegate
            {
                rangeAnchor = null;
                foreach (var book in freeBooks) book.Selected.Clear();
                PopulateUnits();
            };
            unitToggleButton.Click += delegate { ToggleAllFreeUnits(); };
            rangeHint = MakeLabel("");
            rangeHint.TextAlign = ContentAlignment.MiddleLeft;
            panel.Controls.AddRange(new Control[] { heading, rangeSummary, bookList, unitList,
                clearRangeButton, unitToggleButton, rangeHint });
            panel.Layout += delegate
            {
                int w = panel.ClientSize.Width, left = w * 45 / 100, right = left + 10;
                int row = Math.Max(1, unitList.ItemHeight);
                int height = Math.Max(1, 176 / row) * row + 2;
                bool multi = freeBooks.Count > 1;
                heading.Text = multi ? "跨书选择" : "选择单元";
                heading.SetBounds(0, 0, 105, 36);
                rangeSummary.SetBounds(105, 0, Math.Max(1, w - 105), 36);
                bookList.SetBounds(0, 36, left, height);
                unitList.SetBounds(right, 36, w - right, height);
                clearRangeButton.SetBounds(0, 44 + height, left, 44);
                unitToggleButton.SetBounds(multi ? right : 0, 44 + height, multi ? w - right : w, 44);
                rangeHint.SetBounds(0, 90 + height, w, 34);
            };
            settingsPanel.ParentChanged += delegate { UpdateRangeSummary(); };
            unitOptions = new Control[] { panel };
            return panel;
        }

        // The mouse or space bar toggles one item before CheckedItems changes.
        // A Shift gesture extends the anchor's state in natural book/unit order,
        // including intermediate books and keeping unrelated checks intact.
        private void ApplyFreeUnitChange(ItemCheckEventArgs e, bool extend)
        {
            var book = CurrentBook;
            if (book == null) return;
            if (!extend || rangeAnchor == null)
            {
                rangeAnchor = book;
                anchorUnit = e.Index;
                book.SetChecked(e.Index, e.NewValue == CheckState.Checked);
            }
            else
            {
                bool value = rangeAnchor.Selected.Contains(rangeAnchor.Units[anchorUnit]);
                e.NewValue = value ? CheckState.Checked : CheckState.Unchecked;
                int start = freeBooks.IndexOf(rangeAnchor), end = bookList.SelectedIndex;
                int first = Math.Min(start, end), last = Math.Max(start, end);
                bool forward = start < end || (start == end && anchorUnit <= e.Index);
                int firstUnit = forward ? anchorUnit : e.Index;
                int lastUnit = forward ? e.Index : anchorUnit;
                populatingRange = true;
                unitList.BeginUpdate();
                try
                {
                    for (int b = first; b <= last; ++b)
                    {
                        var item = freeBooks[b];
                        int from = b == first ? firstUnit : 0;
                        int to = b == last ? lastUnit : item.Units.Count - 1;
                        for (int i = from; i <= to; ++i)
                        {
                            item.SetChecked(i, value);
                            // The control applies e.NewValue to the clicked row after this event.
                            if (item == book && i != e.Index && unitList.GetItemChecked(i) != value)
                                unitList.SetItemChecked(i, value);
                        }
                    }
                }
                finally { unitList.EndUpdate(); populatingRange = false; }
            }
            UpdateRangeSummary();
        }

        private void RangeToolTip(object sender, MouseEventArgs e)
        {
            var list = (ListBox)sender;
            int index = list.IndexFromPoint(e.Location);
            string value = index < 0 ? string.Empty : list.Items[index].ToString();
            int room = list.ClientSize.Width - (list == unitList ? 30 : 85);
            if (value.Length > 0 && TextRenderer.MeasureText(value, list.Font, Size.Empty,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width <= room) value = string.Empty;
            if (freeFavoriteTip.GetToolTip(list) != value) freeFavoriteTip.SetToolTip(list, value);
        }

        private void DrawFreeBook(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= bookList.Items.Count) return;
            var book = (FreeBookChoice)bookList.Items[e.Index];
            var bounds = e.Bounds;
            bool active = (e.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(active ? UiPalette.Current.AccentSoft : Theme.Surface))
                e.Graphics.FillRectangle(fill, bounds);
            if (active)
                using (var mark = new SolidBrush(UiPalette.Current.Accent))
                    e.Graphics.FillRectangle(mark, bounds.Left, bounds.Top + 6, 3, bounds.Height - 12);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            string count = book.Selected.Count + "/" + book.Units.Count;
            int width = TextRenderer.MeasureText(e.Graphics, count, e.Font).Width;
            TextRenderer.DrawText(e.Graphics, count, e.Font,
                new Rectangle(bounds.Right - 6 - width, bounds.Y, width, bounds.Height),
                book.Selected.Count == 0 ? Theme.MutedText : UiPalette.Current.Accent, flags | TextFormatFlags.Right);
            TextRenderer.DrawText(e.Graphics, book.Name, e.Font, new Rectangle(bounds.Left + 7, bounds.Y,
                Math.Max(1, bounds.Width - width - 16), bounds.Height), Theme.Text, flags | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        }

        private void PopulateBooks()
        {
            FillBooks(FreeBookChoice.Read(loader, study.Settings), study.Settings.freeBook);
            if (freeBooks.Count == 0) ShowDarkDialog("警告", "在 data 目录中未找到任何包含 CSV 的词书。", false);
        }

        private void FillBooks(List<FreeBookChoice> books, string current)
        {
            freeBooks = books;
            rangeAnchor = null;
            populatingRange = true;
            bookList.BeginUpdate();
            try
            {
                bookList.Items.Clear();
                bookList.Items.AddRange(books.ToArray());
                int index = books.FindIndex(b => string.Equals(b.Name, current, StringComparison.OrdinalIgnoreCase));
                if (index < 0) index = books.FindIndex(b => b.Selected.Count > 0);
                if (books.Count > 0) bookList.SelectedIndex = Math.Max(0, index);
            }
            finally { bookList.EndUpdate(); populatingRange = false; }
            bookList.Parent.PerformLayout();
            PopulateUnits();
        }

        private void PopulateUnits()
        {
            var book = CurrentBook;
            populatingRange = true;
            unitList.BeginUpdate();
            try
            {
                unitList.Items.Clear();
                if (book != null)
                {
                    foreach (string unit in book.Units) unitList.Items.Add(unit, book.Selected.Contains(unit));
                    RevealFreeSelection();
                }
            }
            finally { unitList.EndUpdate(); populatingRange = false; }
            UpdateRangeSummary();
        }

        private void RevealFreeSelection()
        {
            var book = CurrentBook;
            if (book == null || !unitList.IsHandleCreated) return;
            int first = book.Units.FindIndex(book.Selected.Contains);
            if (first >= 0 && first < unitList.Items.Count)
                unitList.TopIndex = Math.Max(0, first - 1);
        }

        private string FreeRangeSummary()
        {
            int total = freeBooks.Sum(book => book.Selected.Count);
            return total == 0 ? "请勾选单元" : "已选 " + freeBooks.Count(book => book.Selected.Count > 0)
                + " 本 · " + total + " 个单元";
        }

        private void UpdateRangeSummary()
        {
            var book = CurrentBook;
            bool multi = freeBooks.Count > 1;
            bool all = book != null && book.Units.Count > 0 && book.Selected.Count == book.Units.Count;
            rangeSummary.Text = FreeRangeSummary();
            bool active = regularPractice.Current != null && regularPractice.Current.active;
            rangeHint.Text = active ? "新范围下轮生效，Shift 可连选"
                : rangeAnchor != null ? (rangeAnchor.Selected.Contains(rangeAnchor.Units[anchorUnit])
                    ? "按住 Shift 点末项可连续勾选" : "按住 Shift 点末项可连续取消")
                : multi ? "切换词书保留勾选，Shift 可连选" : "按住 Shift 可连续勾选单元";
            unitToggleButton.Enabled = book != null && book.Units.Count > 0;
            unitToggleButton.Text = multi ? (all ? "清空本书" : "全选本书") : (all ? "全部取消" : "一键全选");
            clearRangeButton.Visible = multi;
            clearRangeButton.Enabled = freeBooks.Any(b => b.Selected.Count > 0);
            bookList.Invalidate();
        }

        private void ToggleAllFreeUnits()
        {
            var book = CurrentBook;
            if (book == null) return;
            rangeAnchor = null;
            if (book.Selected.Count == book.Units.Count) book.Selected.Clear();
            else book.Selected.UnionWith(book.Units);
            PopulateUnits();
        }

        private void SaveFreeRange(StudySettings target)
        {
            target.freeRanges = freeBooks.Where(b => b.Selected.Count > 0).Select(b => b.Snapshot()).ToList();
            // Keep a usable single-book projection for older installs.
            var primary = target.freeRanges.FirstOrDefault(r => CurrentBook != null && r.book == CurrentBook.Name)
                ?? target.freeRanges.FirstOrDefault();
            target.freeBook = primary == null ? bookList.Text : primary.book;
            target.freeUnits = primary == null ? new List<string>() : new List<string>(primary.units);
            target.freeUnitsConfigured = true;
        }

        // Import and rename are immediate. Refresh from the unsaved draft, not
        // the underlying settings. Only extend a book that was fully selected.
        private void RefreshPracticeBooks(string oldName, string newName)
        {
            var draft = new StudySettings();
            SaveFreeRange(draft);
            string current = bookList.Text;
            if (!string.IsNullOrEmpty(oldName))
            {
                FreeBookRange.Rename(draft, oldName, newName);
                if (string.Equals(current, oldName, StringComparison.OrdinalIgnoreCase)) current = newName;
            }
            var books = FreeBookChoice.Read(loader, draft);
            foreach (var previous in freeBooks.Where(b => b.Units.Count > 0 && b.Selected.Count == b.Units.Count))
            {
                string name = previous.Name == oldName ? newName : previous.Name;
                var match = books.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
                if (match != null) match.Selected.UnionWith(match.Units);
            }
            FillBooks(books, current);
        }
    }
}
