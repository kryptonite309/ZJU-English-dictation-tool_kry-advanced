using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static class ExamPace
    {
        internal static DateTime? Parse(string value)
        {
            DateTime date;
            return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date) && date >= DateTimePicker.MinimumDateTime &&
                date <= DateTimePicker.MaximumDateTime ? date : (DateTime?)null;
        }

        public static string Describe(DateTime today, DateTime? date, int remaining)
        {
            if (!date.HasValue) return "勾选日期后，可估算考前每天要新抽多少词。";
            int days = (date.Value.Date - today.Date).Days;
            if (days < 0) return "考试日期已过，可取消勾选或设置新日期。";
            if (days == 0) return "今天考试。放松心态，按自己的节奏来。";
            if (remaining == 0) return "词书已没有待抽新词，可以专心复习了。";
            return "距考试 " + days + " 天，剩 " + remaining + " 词待抽。建议每天新抽 "
                + (int)Math.Ceiling(remaining / (double)days) + " 词。";
        }
    }

    internal sealed class ProgressReviewForm : Form
    {
        private readonly StudyStore study;
        private readonly LearningLedger ledger;
        private readonly DateTime today;
        private readonly Dictionary<string,int> available;
        private readonly NumericUpDown goal;
        private readonly DateTimePicker exam;
        private readonly ComboBox book;
        private readonly Button save;
        private readonly Button cancel;
        private readonly Rectangle[] cells = new Rectangle[84];
        private int selected = 83;
        private readonly int learnedDays;
        private readonly int first;
        private readonly int firstRight;
        public ProgressReviewForm(StudyStore study, DataLoader loader, LearningLedger ledger)
        {
            this.study = study; this.ledger = ledger;
            var state = ledger.Snapshot(DateTime.Now);
            today = state.Day;
            available = study.AvailableCounts();
            var last = Enumerable.Range(-83, 84).Select(i => ledger.ForDay(today.AddDays(i))).ToArray();
            learnedDays = last.Count(d => d.Attempts > 0);
            first = last.Sum(d => d.FirstAttempts); firstRight = last.Sum(d => d.FirstCorrect);
            Text = "学习足迹与目标";
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 16, FontStyle.Regular, GraphicsUnit.Pixel);
            DoubleBuffered = true; ResizeRedraw = true;
            ModernUI.ApplyAppIcon(this);
            ClientSize = ModernUI.FitWindow(1080, 676);
            MinimumSize = new Size(800, 582);
            goal = new NumericUpDown { Minimum = 1, Maximum = 9999, Value = state.Target,
                BackColor = ModernUI.CardRaised, ForeColor = Theme.Text, AccessibleName = "每天答对词数" };
            var date = ExamPace.Parse(study.Settings.examDay);
            exam = new DateTimePicker { ShowCheckBox = true, Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd", Value = date ?? today.AddDays(30), Checked = date.HasValue,
                AccessibleName = "考试日期，取消勾选可关闭计划" };
            book = new DarkComboBox { DropDownStyle = ComboBoxStyle.DropDownList, IntegralHeight = true,
                FlatStyle = FlatStyle.Flat, BackColor = ModernUI.CardRaised, ForeColor = Theme.Text,
                AccessibleName = "备考词书" };
            foreach (var name in loader.GetAvailableBooks()) book.Items.Add(name);
            if (book.Items.Count != 0)
            {
                book.SelectedIndex = Math.Max(0, book.Items.IndexOf(study.Settings.examBook ?? ""));
                if (date.HasValue && !string.Equals(book.Text, study.Settings.examBook, StringComparison.OrdinalIgnoreCase))
                    exam.Checked = false;
            }
            else book.Enabled = exam.Enabled = exam.Checked = false;

            save = new Button { Text = "保存目标", ForeColor = UiPalette.Current.OnAccent,
                BackColor = RewardVisuals.Accent, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            save.FlatAppearance.BorderSize = 0;
            cancel = new Button { Text = "返回", DialogResult = DialogResult.Cancel,
                FlatStyle = FlatStyle.Flat, ForeColor = Theme.Text, BackColor = ModernUI.CardRaised };
            cancel.FlatAppearance.BorderSize = 0;
            save.Click += delegate { SavePlan(); };
            goal.ValueChanged += delegate { Invalidate(); };
            exam.ValueChanged += delegate { Invalidate(); };
            book.SelectedIndexChanged += delegate { Invalidate(); };
            Controls.AddRange(new Control[] {goal, exam, book, cancel, save});
            AcceptButton = save; CancelButton = cancel;
            Arrange();
        }

        private int Side { get { return Math.Max(282, Math.Min(354, ClientSize.Width * 34 / 100)); } }
        private int Pad { get { return Math.Max(20, ClientSize.Width / 34); } }
        private int TopY { get { return Math.Min(102, ClientSize.Height / 6); } }
        private int Body { get { return ClientSize.Height - TopY - Pad; } }
        private int RightX { get { return ClientSize.Width - Pad - Side; } }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

        private void Arrange()
        {
            if (save == null) return;
            int x = RightX + 20, w = Side - 40, y = TopY;
            int step = Math.Max(77, Math.Min(86, (Body - 132) / 4));
            goal.SetBounds(x, y + 53, w, 36);
            book.SetBounds(x, y + 53 + step, w, 36);
            exam.SetBounds(x, y + 53 + step * 2, w, 36);
            cancel.SetBounds(x,y + Body - 62, w * 36 / 100, 42);
            save.SetBounds(cancel.Right + 10, cancel.Top, w - cancel.Width - 10, 42);
        }

        private void SavePlan()
        {
            int oldGoal = study.Settings.dailyWordGoal;
            string oldDate = study.Settings.examDay, oldBook = study.Settings.examBook;
            try
            {
                study.Settings.dailyWordGoal = (int)goal.Value;
                study.Settings.examDay = exam.Checked ? exam.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
                study.Settings.examBook = exam.Checked ? book.Text : null;
                study.SaveSettings();
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex)
            {
                study.Settings.dailyWordGoal = oldGoal;
                study.Settings.examDay = oldDate; study.Settings.examBook = oldBook;
                MessageBox.Show(this, ex.Message, "目标未保存");
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = Array.FindIndex(cells, b => b.Contains(e.Location));
            Cursor = hit < 0 ? Cursors.Default : Cursors.Hand;
            if (hit >= 0 && hit != selected) { selected = hit; Invalidate(); }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            int offset = keys == (Keys.Control | Keys.Left) ? -1 : keys == (Keys.Control | Keys.Right) ? 1 : 0;
            if (offset != 0)
            {
                selected = Math.Max(0, Math.Min(cells.Length-1,selected + offset));
                Invalidate(); return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        private static string Accuracy(int good, int attempts)
        {
            return attempts == 0 ? "—" : (good * 100d / attempts).ToString("0.#") + "%";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (goal == null || ClientSize.Width < 350) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = Pad, top = TopY, h = Body, width = RightX - 2 * pad;
            int left = pad + 22, inner = width - 44;
            float scale = Math.Min(1f, Math.Max(.8f, inner / 560f));
            Color accent = RewardVisuals.Accent, muted = RewardVisuals.Subtle;
            RewardVisuals.DrawText(g, "学习足迹与目标", new Rectangle(pad, 0, width, top), 32 * scale,
                Theme.Text, true, TextFormatFlags.Left);
            RewardVisuals.DrawText(g, "按学习日统计    ·    04:01 更新",
                new Rectangle(RightX,0,Side,top), 15*scale, muted, false, TextFormatFlags.Right);
            RewardVisuals.Fill(g, new Rectangle(pad,top,width,h), 22,ModernUI.Card);
            RewardVisuals.Fill(g, new Rectangle(RightX,top,Side,h), 22,ModernUI.Card);
            RewardVisuals.DrawText(g,"过去 12 周", new Rectangle(left,top+12,inner,36),20*scale,
                Theme.Text,true,TextFormatFlags.Left);
            RewardVisuals.DrawText(g, "学习 " + learnedDays + " 天    ·    首次正确率 " + Accuracy(firstRight, first),
                new Rectangle(left,top+12,inner,36),16*scale,accent,false,TextFormatFlags.Right);
            int spacing = Math.Min((inner - 34) / 12,(h-181)/7);
            int baseY = top + 78;
            int startX = left + 22 + (inner - 22 - 12 * spacing) / 2;
            for (int i = 0; i < 12; i += 3)
                RewardVisuals.DrawText(g,today.AddDays(7*i-83).ToString("M/d"),
                    new Rectangle(startX+i*spacing,baseY-26,spacing*2,24),
                    14*scale,muted,false,TextFormatFlags.Left);
            for (int i = 0; i < 7; i++)
                RewardVisuals.DrawText(g, "日一二三四五六"[(int)today.AddDays(i-83).DayOfWeek].ToString(),
                    new Rectangle(startX-26,baseY+i*spacing,24,spacing),
                    14*scale,muted);
            for (int i = 0; i < 84; i++)
            {
                var day = today.AddDays(i - 83);
                var record = ledger.ForDay(day);
                double level = Math.Min(1, record.Words / (double)goal.Value);
                Color ink = record.Attempts == 0 ? ModernUI.CardRaised : record.Words == 0
                    ? UiPalette.Current.Track : ModernUI.Blend(UiPalette.Current.Track, accent, .2f + .8f * (float)level);
                int gap = spacing >= 38 ? 6 : 4;
                int x = startX + i/7*spacing, y = baseY + i%7*spacing;
                Rectangle rect = cells[i] = new Rectangle(x+gap/2,y+gap/2,spacing-gap,spacing-gap);
                RewardVisuals.Fill(g,rect,5,ink);
                if (level >= 1)
                    RewardVisuals.Check(g, x + spacing/2, y + spacing/2, rect.Width * .31f, accent);
                else if (record.Attempts > 0 && record.Words == 0)
                    RewardVisuals.DrawText(g, "–", rect, 16 * scale, Theme.Text, true);
                if (i == selected)
                {
                    using (var innerEdge = new Pen(ModernUI.Card, 2))
                    using (var path = ModernUI.Round(rect, 5)) g.DrawPath(innerEdge, path);
                    using (var edge = new Pen(RewardVisuals.Goal,2))
                    using (var path = ModernUI.Round(Rectangle.Inflate(rect,1,1),6)) g.DrawPath(edge,path);
                }
            }
            int note = baseY+spacing*7+6;
            RewardVisuals.DrawText(g,"横线表示当天有作答但未答对，打勾表示达标",
                new Rectangle(left,note,inner,25),14*scale,muted,false,TextFormatFlags.Left);
            DateTime which = today.AddDays(selected-83);
            var activity = ledger.ForDay(which);
            RewardVisuals.DrawText(g,which.ToString("M 月 d 日") + "   ·   答对 " + activity.Words
                + " 词   ·   作答 " + activity.Attempts + " 次   ·   首次正确率 "
                + Accuracy(activity.FirstCorrect,activity.FirstAttempts),
                new Rectangle(left,top+h-65,inner,27),16*scale,Theme.Text,true,TextFormatFlags.Left);
            RewardVisuals.DrawText(g,"悬停查看每天的记录，或按 Ctrl + 左右方向键",
                new Rectangle(left,top+h-37,inner,23),14*scale,muted,false,TextFormatFlags.Left);
            foreach (Control input in new Control[] { goal,book,exam })
                RewardVisuals.DrawText(g, input == goal ? "每日目标（答对词数）" :
                    input == book ? "备考词书" : "考试日期（可选）",
                    new Rectangle(input.Left,input.Top-31,input.Width,26),16,Theme.Text,true,TextFormatFlags.Left);
            int remaining;
            available.TryGetValue(book.Text,out remaining);
            string message = !book.Enabled ? "导入词书后可估算考前任务。" :
                ExamPace.Describe(today,exam.Checked ? exam.Value.Date : (DateTime?)null,remaining);
            var text = new Rectangle(goal.Left,exam.Bottom+14,goal.Width,Math.Max(42,cancel.Top-exam.Bottom-24));
            TextRenderer.DrawText(g, message + (text.Height < 110 ? "\n" : "\n\n") + "不改变日常抽取配额。", Font,
                text, muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }
}
