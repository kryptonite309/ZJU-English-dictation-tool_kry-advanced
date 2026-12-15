using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class StudyStatisticsSnapshot
    {
        public int newWords;
        public int listReviewWords;
        public int problemReviewWords;
        public int freeAttempts;
        public int attempts;
        public int correct;
        public int firstAttempts;
        public int firstCorrect;
        public int retries;
        public long milliseconds;
        public SortedDictionary<DateTime, int[]> trend = new SortedDictionary<DateTime, int[]>();
        public int Accuracy { get { return attempts == 0 ? 0 : correct * 100 / attempts; } }
        public int FirstAccuracy { get { return firstAttempts == 0 ? 0 : firstCorrect * 100 / firstAttempts; } }
    }

    internal static class StudyStatistics
    {
        public static StudyStatisticsSnapshot Calculate(StudyStore store, PracticeStore practice,
            DateTime? from, DateTime? through)
        {
            StudyStatisticsSnapshot result = new StudyStatisticsSnapshot();
            Func<DateTime, bool> include = value => value != DateTime.MinValue
                && (!from.HasValue || StudyStore.StudyDay(value) >= from.Value.Date)
                && (!through.HasValue || StudyStore.StudyDay(value) <= through.Value.Date);
            Func<string, bool> includeDay = value =>
            {
                DateTime parsed;
                return DateTime.TryParse(value, out parsed)
                    && (!from.HasValue || parsed.Date >= from.Value.Date)
                    && (!through.HasValue || parsed.Date <= through.Value.Date);
            };
            var moduleDays = new HashSet<string>(StringComparer.Ordinal);
            foreach (StudyList list in store.Lists)
            {
                foreach (StudyTask task in (list.history ?? new List<StudyTask>()).Where(x =>
                    x != null && !x.skipped && !x.mastered && include(x.answeredAt)))
                {
                    if (task.word != null && moduleDays.Add(list.kind + "\u001f" +
                        StudyStore.StudyDayKey(task.answeredAt) + "\u001f" + DataLoader.WordKey(task.word)))
                    {
                        if (list.kind == "new") result.newWords++;
                        else if (list.kind == "list_review") result.listReviewWords++;
                        else if (list.kind == "problem_review") result.problemReviewWords++;
                    }
                    result.attempts++;
                    if (task.correct) result.correct++;
                    bool first = !task.replay && task.attempt <= 1;
                    if (first)
                    {
                        result.firstAttempts++;
                        if (task.correct) result.firstCorrect++;
                    }
                    else result.retries++;
                    AddTrend(result, StudyStore.StudyDay(task.answeredAt), task.correct);
                }
                if (includeDay(list.studyDate)) result.milliseconds += Math.Max(0, list.activeMilliseconds);
            }
            foreach (PracticeAttempt attempt in practice.AllAttempts.Where(x => include(x.answeredAt)))
            {
                result.freeAttempts++;
                result.attempts++;
                if (attempt.correct) result.correct++;
                if (!attempt.retry)
                {
                    result.firstAttempts++;
                    if (attempt.correct) result.firstCorrect++;
                }
                else result.retries++;
                AddTrend(result, StudyStore.StudyDay(attempt.answeredAt), attempt.correct);
            }
            foreach (PracticeSessionState session in practice.AllSessions)
                if (include(session.createdAt)) result.milliseconds += Math.Max(0, session.activeMilliseconds);
            return result;
        }

        private static void AddTrend(StudyStatisticsSnapshot snapshot, DateTime day, bool correct)
        {
            int[] value;
            if (!snapshot.trend.TryGetValue(day.Date, out value))
            { value = new int[2]; snapshot.trend[day.Date] = value; }
            value[0]++;
            if (correct) value[1]++;
        }
    }

    internal sealed class StatisticsChart : Control
    {
        private SortedDictionary<DateTime, int[]> data = new SortedDictionary<DateTime, int[]>();
        public StatisticsChart() { DoubleBuffered = true; Height = 250; BackColor = ModernUI.Card; }
        public void SetData(SortedDictionary<DateTime, int[]> value)
        { data = value ?? new SortedDictionary<DateTime, int[]>(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int legendHeight = Math.Max(28, Theme.UiFont.Height + 4);
            Rectangle plot = new Rectangle(58, 24, Math.Max(10, Width - 86), Math.Max(10, Height - 36 - legendHeight));
            using (Pen grid = new Pen(UiPalette.Current.Track))
                for (int i = 0; i <= 4; i++) e.Graphics.DrawLine(grid, plot.Left,
                    plot.Top + plot.Height * i / 4, plot.Right, plot.Top + plot.Height * i / 4);
            List<KeyValuePair<DateTime, int[]>> points = data.OrderBy(x => x.Key).TakeLastCompat(30).ToList();
            if (points.Count == 0)
            {
                TextRenderer.DrawText(e.Graphics, "当前区间还没有作答数据", Theme.UiFont, plot,
                    Theme.MutedText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            int max = Math.Max(1, points.Max(x => x.Value[0]));
            PointF[] attempts = new PointF[points.Count];
            PointF[] correct = new PointF[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                float x = points.Count == 1 ? plot.Left + plot.Width / 2f
                    : plot.Left + plot.Width * i / (float)(points.Count - 1);
                attempts[i] = new PointF(x, plot.Bottom - plot.Height * points[i].Value[0] / (float)max);
                correct[i] = new PointF(x, plot.Bottom - plot.Height * points[i].Value[1] / (float)max);
            }
            int centre = plot.Left + plot.Width / 2, y = plot.Bottom + 8 + legendHeight / 2;
            DrawSeries(e.Graphics, attempts, false, centre - 68 - Theme.UiFont.Height * 2, y);
            DrawSeries(e.Graphics, correct, true, centre + 12, y);
        }

        private void DrawSeries(Graphics g, PointF[] points, bool correct, int x, int y)
        {
            var palette = UiPalette.Current;
            Color color = correct ? palette.Accent : palette.Monochrome ? palette.Muted : palette.Goal;
            using (Pen line = new Pen(color, 2.5f))
            using (Brush fill = new SolidBrush(correct ? color : BackColor))
            {
                if (correct) line.DashStyle = DashStyle.Dash;
                if (points.Length > 1) g.DrawLines(line, points);
                g.DrawLine(line, x, y, x + 40, y);
                // A correct answer dot fits inside the attempts square even when both series coincide.
                Action<PointF> marker = delegate(PointF p)
                {
                    if (correct) g.FillEllipse(fill, p.X - 3, p.Y - 3, 6, 6);
                    else
                    {
                        g.FillRectangle(fill, p.X - 5, p.Y - 5, 10, 10);
                        g.DrawRectangle(line, p.X - 5, p.Y - 5, 10, 10);
                    }
                };
                foreach (PointF p in points) marker(p);
                marker(new PointF(x + 20, y));
            }
            TextRenderer.DrawText(g, correct ? "正确" : "作答", Theme.UiFont,
                new Point(x + 46, y - Theme.UiFont.Height / 2), Theme.Text);
        }
    }

    internal static class EnumerableCompatibility
    {
        public static IEnumerable<T> TakeLastCompat<T>(this IEnumerable<T> source, int count)
        {
            Queue<T> queue = new Queue<T>();
            foreach (T item in source)
            {
                queue.Enqueue(item);
                if (queue.Count > count) queue.Dequeue();
            }
            return queue;
        }
    }

    internal sealed class StatisticsForm : Form
    {
        private readonly StudyStore store;
        private readonly PracticeStore practice;
        private readonly AppearanceStore appearance;
        private readonly FlowLayoutPanel cards;
        private readonly StatisticsChart chart;
        private readonly StudyCalendarView calendar;
        private readonly LearningLedger ledger;
        private readonly Label dailySummary;
        private readonly ListView dailyLists;
        private readonly TabControl tabs;
        private readonly List<ModernButton> rangeButtons = new List<ModernButton>();
        private string range = "today";

        public StatisticsForm(StudyStore store, PracticeStore practice, AppearanceStore appearance)
        {
            ModernUI.ApplyAppIcon(this);
            this.store = store; this.practice = practice; this.appearance = appearance;
            Text = "学习统计";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = ModernUI.FitWindow(1500, 940);
            MinimumSize = new Size(1120, 760);
            BackColor = Theme.Background; ForeColor = Theme.Text; Font = Theme.UiFont;
            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2,
                ColumnCount = 1, Padding = new Padding(18), BackColor = Theme.Background };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(shell);
            FlowLayoutPanel ranges = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false,
                BackColor = Theme.Background, Padding = new Padding(0, 6, 0, 0) };
            foreach (KeyValuePair<string, string> item in new[] {
                new KeyValuePair<string,string>("today", "今日"),
                new KeyValuePair<string,string>("7", "近 7 天"),
                new KeyValuePair<string,string>("30", "近 30 天"),
                new KeyValuePair<string,string>("all", "累计") })
            {
                ModernButton button = new ModernButton { Text = item.Value, Width = 132, Height = 42,
                    Primary = item.Key == range, Tag = item.Key };
                button.Click += delegate(object sender, EventArgs e)
                {
                    range = (string)((Button)sender).Tag;
                    foreach (ModernButton choice in rangeButtons)
                    { choice.Primary = (string)choice.Tag == range; choice.Invalidate(); }
                    RefreshOverview();
                };
                rangeButtons.Add(button);
                ranges.Controls.Add(button);
            }
            shell.Controls.Add(ranges, 0, 0);
            tabs = new ModernTabControl { Dock = DockStyle.Fill };
            shell.Controls.Add(tabs, 0, 1);

            TabPage overview = new TabPage("概览与趋势") { BackColor = Theme.Background };
            tabs.TabPages.Add(overview);
            TableLayoutPanel overviewLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                RowCount = 2, ColumnCount = 1, Padding = new Padding(12), BackColor = Theme.Background };
            overviewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 286));
            overviewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            overview.Controls.Add(overviewLayout);
            cards = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
                BackColor = Theme.Background, Padding = new Padding(4) };
            overviewLayout.Controls.Add(cards, 0, 0);
            chart = new StatisticsChart { Dock = DockStyle.Fill };
            overviewLayout.Controls.Add(chart, 0, 1);

            TabPage calendarPage = new TabPage("学习日历") { BackColor = Theme.Background };
            tabs.TabPages.Add(calendarPage);
            TableLayoutPanel calendarLayout = new TableLayoutPanel { Dock = DockStyle.Fill,
                RowCount = 3, ColumnCount = 1, Padding = new Padding(12), BackColor = Theme.Background };
            calendarLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 80));
            calendarLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            calendarLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
            calendarPage.Controls.Add(calendarLayout);
            ledger = new LearningLedger(store,practice);
            calendar = new StudyCalendarView(store, appearance, ledger) { Dock = DockStyle.Fill };
            calendar.SelectedDateChanged += delegate { RefreshDay(); };
            calendarLayout.Controls.Add(calendar, 0, 0);
            dailySummary = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11,
                FontStyle.Bold), ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 4, 8, 4) };
            calendarLayout.Controls.Add(dailySummary, 0, 1);
            dailyLists = new ModernListView { Dock = DockStyle.Fill, BackColor = ModernUI.Card,
                ForeColor = Theme.Text, View = View.Details, FullRowSelect = true, MultiSelect = false };
            dailyLists.Columns.Add("提取时间", 185); dailyLists.Columns.Add("学习部分", 210);
            dailyLists.Columns.Add("词数", 80); dailyLists.Columns.Add("用时", 90);
            dailyLists.Columns.Add("状态", 110); dailyLists.Columns.Add("列表编号", 440);
            dailyLists.Resize += delegate { ResizeDailyListColumns(); };
            dailyLists.DoubleClick += delegate
            {
                StudyList selected = dailyLists.SelectedItems.Count == 0 ? null
                    : dailyLists.SelectedItems[0].Tag as StudyList;
                if (selected != null) new StudyListViewerForm(selected).ShowDialog(this);
            };
            calendarLayout.Controls.Add(dailyLists, 0, 2);
            Theme.Apply(this);
            RefreshOverview(); RefreshDay(); ResizeDailyListColumns();
        }

        internal void SelectCalendarForTests()
        {
            tabs.SelectedIndex = 1;
            ResizeDailyListColumns();
        }

        private void ResizeDailyListColumns()
        {
            if (dailyLists == null || dailyLists.Columns.Count < 6
                || dailyLists.ClientSize.Width <= 0) return;
            int[] widths = { 185, 210, 80, 90, 110 };
            for (int index = 0; index < widths.Length; index++)
                dailyLists.Columns[index].Width = widths[index];
            int used = widths.Sum();
            int available = Math.Max(0, dailyLists.ClientSize.Width - 1);
            dailyLists.Columns[5].Width = Math.Max(260, available - used);
        }

        private void RefreshOverview()
        {
            DateTime today = StudyStore.StudyDay(DateTime.Now);
            DateTime? from = range == "today" ? today : range == "7" ? today.AddDays(-6)
                : range == "30" ? today.AddDays(-29) : (DateTime?)null;
            StudyStatisticsSnapshot value = StudyStatistics.Calculate(store, practice, from, today);
            while (cards.Controls.Count > 0) cards.Controls[0].Dispose();
            AddCard("新学", value.newWords.ToString(), "按学习日去重的作答词数");
            AddCard("列表复习", value.listReviewWords.ToString(), "历史列表作答单词");
            AddCard("错题复习", value.problemReviewWords.ToString(), "错题与易错词作答");
            AddCard("自由练习", value.freeAttempts.ToString(), "自由练习作答次数");
            AddCard("总体正确率", value.Accuracy + "%", value.correct + " / " + value.attempts);
            AddCard("首次正确率", value.FirstAccuracy + "%", value.firstCorrect + " / " + value.firstAttempts);
            AddCard("复现次数", value.retries.ToString(), "重复作答与错题复现");
            AddCard("学习时长", Math.Floor(TimeSpan.FromMilliseconds(value.milliseconds).TotalMinutes) + " 分钟",
                "仅计入有效学习时间");
            chart.SetData(value.trend);
        }

        private void AddCard(string title, string value, string detail)
        {
            ModernMetric metric = new ModernMetric { Width = 330, Height = 124,
                Margin = new Padding(8), Caption = title, Value = value, Detail = detail };
            cards.Controls.Add(metric);
        }

        private void RefreshDay()
        {
            string date = calendar.SelectedDate.ToString("yyyy-MM-dd");
            List<StudyList> lists = store.Lists.Where(x => x.studyDate == date ||
                (x.history != null && x.history.Any(t => t != null && !t.mastered && !t.skipped
                    && StudyStore.StudyDay(t.answeredAt) == calendar.SelectedDate.Date)))
                .OrderBy(x => x.createdAt).ToList();
            var day = ledger.ForDay(calendar.SelectedDate);
            dailySummary.Text = date + "    新学 " + day.Practiced("new") + "    列表复习 "
                + day.Practiced("list_review") + "    错题复习 " + day.Practiced("problem_review")
                + "    自由练习 " + day.Practiced("free") + "    共答对 " + day.Words + " 词";
            dailyLists.Items.Clear();
            foreach (StudyList list in lists)
            {
                string kind = list.kind == "new" ? "新学" : list.kind == "list_review"
                    ? "历史列表复习" : "错题与易错词复习";
                ListViewItem row = new ListViewItem(list.createdAt.ToString("yyyy-MM-dd HH:mm:ss"));
                row.SubItems.Add(kind); row.SubItems.Add(list.items.Count.ToString());
                row.SubItems.Add(Math.Floor(TimeSpan.FromMilliseconds(list.activeMilliseconds).TotalMinutes) + " 分");
                row.SubItems.Add(list.status == "completed" ? "已完成" : list.status == "active" ? "进行中" : "已结算");
                row.SubItems.Add(list.id); row.Tag = list; dailyLists.Items.Add(row);
            }
        }
    }
}
