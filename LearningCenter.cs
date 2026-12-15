using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class LearningCenterForm : Form
    {
        private readonly StudyStore study;
        private readonly PracticeStore practice;
        private readonly NotebookStore notebooks;
        private readonly DataLoader loader;
        private readonly LearningLedger ledger;
        private readonly AppearanceStore appearance;
        private GoalProgress today;
        private readonly List<CenterButton> links = new List<CenterButton>();
        public List<WordEntry> Selection { get; private set; }
        public string Mode { get; private set; }
        public string Kind { get; private set; }
        public bool LibraryChanged { get; private set; }

        public LearningCenterForm(StudyStore study, PracticeStore practice, NotebookStore notebooks,
            DataLoader loader, LearningLedger goals, AppearanceStore appearance)
        {
            this.study = study;
            this.practice = practice;
            this.notebooks = notebooks;
            this.loader = loader;
            this.appearance = appearance;
            ledger = goals;
            today = ledger.Snapshot(DateTime.Now);
            Text = "学习中心";
            ModernUI.ApplyAppIcon(this);
            BackColor = Theme.Background; ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = ModernUI.FitWindow(1060, 660);
            MinimumSize = new Size(780, 550);
            DoubleBuffered = true;
            ResizeRedraw = true;
            var plan = SmartReview.Build(study, practice, notebooks, loader, DateTime.Now);
            AddLink("智能复习", plan.DueWords > 0 ? "有 " + plan.DueWords + " 个词建议今天复习" :
                "今天暂无到期词，可查看计划", RewardVisuals.Gold, delegate
            {
                Kind = "adaptive";
                if (plan.Today != StudyStore.StudyDay(DateTime.Now))
                    plan = SmartReview.Build(this.study, this.practice, this.notebooks, this.loader, DateTime.Now);
                SmartReview.Show(this, plan, SelectDrill);
            });
            AddLink("拼写复盘", "查错因，选择要巩固的词", RewardVisuals.Mint, delegate
            {
                Kind = "coach";
                SpellingCoach.Show(this, this.study, this.practice, this.notebooks, this.loader, SelectDrill);
            });
            AddLink("学习足迹与目标", "12 周热力图、目标与备考计划", Color.FromArgb(120,206,255), delegate
            {
                using (var insights = new ProgressReviewForm(this.study, this.loader, ledger))
                    if (insights.ShowDialog(this) == DialogResult.OK)
                    {
                        today = ledger.Snapshot(DateTime.Now);
                        Invalidate();
                    }
            });
            AddLink("学习统计", "查看学习记录和历史列表", Color.FromArgb(163, 184, 255), delegate
            {
                using (var stats = new StatisticsForm(this.study, this.practice, this.appearance)) stats.ShowDialog(this);
            });
            AddLink("自建词库", "导入、检查和导出词书", Color.FromArgb(213, 179, 253), delegate
            {
                if (!WordbookStudio.Show(this, this.loader, this.loader.DataDirectory)) return;
                LibraryChanged = true;
                MessageBox.Show(this,"导入成功。可在新学或自由练习里选择新词书。","自建词库");
                plan = SmartReview.Build(this.study, this.practice, this.notebooks, this.loader, DateTime.Now);
            });
            var ongoing = practice.Drills == null ? null : practice.Drills.Current;
            if (ongoing != null && ongoing.active && ongoing.engine != null && ongoing.engine.deck != null)
            {
                int total = ongoing.engine.deck.Count;
                int number = Math.Min(total, ongoing.engine.currentIndex + 1);
                AddLink("继续" + FreePracticeForm.Module(ongoing.kind),
                    "第 " + number + " 题，共 " + total + " 题", RewardVisuals.Mint, delegate
                    {
                        Kind = "resume";
                        DialogResult = DialogResult.OK;
                        Close();
                    });
            }
            Arrange();
        }

        private void SelectDrill(List<WordEntry> words, string mode)
        {
            if (words == null || words.Count == 0) return;
            Selection = words;
            Mode = mode;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void AddLink(string title, string detail, Color color, EventHandler action)
        {
            var link = new CenterButton(title, detail, color, links.Count + 1);
            link.Click += action;
            links.Add(link); Controls.Add(link);
        }

        private int Pad { get { return Math.Max(24, ClientSize.Width / 28); } }
        private int LinkWidth { get { return Math.Max(268, ClientSize.Width * 33 / 100); } }
        private int ContentTop { get { return Math.Min(118, ClientSize.Height / 5); } }
        private int ContentHeight { get { return ClientSize.Height - ContentTop - 76; } }

        private void Arrange()
        {
            if (links == null || links.Count == 0) return;
            int spacing = links.Count > 5 ? Math.Max(5, Math.Min(10, (ContentHeight - 306) / 5)) : 12;
            int h = Math.Max(50, Math.Min(117, (ContentHeight - (links.Count - 1) * spacing) / links.Count));
            for (int i = 0; i < links.Count; i++)
                links[i].SetBounds(ClientSize.Width - Pad - LinkWidth, ContentTop + i * (h + spacing), LinkWidth, h);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            int index = (int)keyData - (int)Keys.D1;
            if (index >= 0 && index < links.Count) { links[index].PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (today == null || ClientSize.Width < 400) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = Pad, width = ClientSize.Width - 3 * pad - LinkWidth, top = ContentTop;
            int h = ContentHeight;
            float scale = Math.Min(1f, Math.Max(.78f, width / 600f));
            Color muted = RewardVisuals.Subtle;
            Color accent = today.Reached ? RewardVisuals.Gold : RewardVisuals.Mint;
            RewardVisuals.DrawText(g, "学习中心", new Rectangle(pad, 8, width, top - 16),
                35 * scale, Theme.Text, true, TextFormatFlags.Left);
            RewardVisuals.DrawText(g, today.Day.ToString("yyyy 年 M 月 d 日") + "     ·     每天 04:01 更新",
                new Rectangle(pad, 8, ClientSize.Width - 2 * pad, top - 16), 16 * scale, muted,
                false, TextFormatFlags.Right);
            RewardVisuals.Fill(g, new Rectangle(pad, top, width, h), 22, ModernUI.Card);
            int inset = Math.Max(20, width / 16), left = pad + inset, inner = width - 2 * inset;
            Rectangle title = new Rectangle(left, top + h / 16, inner, h / 10);
            RewardVisuals.DrawText(g, today.Reached ? "今日目标已完成" : "今日答对", title,
                18 * scale, accent, true, TextFormatFlags.Left);
            RewardVisuals.DrawText(g, "连续学习 " + today.Streak + " 天", title, 16 * scale,
                muted, false, TextFormatFlags.Right);
            RewardVisuals.DrawText(g, today.Words + " / " + today.Target + " 词",
                new Rectangle(left, top + h * 16 / 100, inner, h * 15 / 100),
                40 * scale, Theme.Text, true, TextFormatFlags.Left);
            RewardVisuals.Track(g, new Rectangle(left, top + h / 3, inner, 9),
                today.Words / (double)Math.Max(1, today.Target), accent);
            RewardVisuals.DrawText(g, "最近七天答对的词数",
                new Rectangle(left, top + h * 42 / 100, inner, h / 11),
                17 * scale, Theme.Text, true, TextFormatFlags.Left);
            int[] counts = Enumerable.Range(-6,7).Select(i => ledger.ForDay(today.Day.AddDays(i)).Words).ToArray();
            int high = Math.Max(1, counts.Max());
            int slot = inner / counts.Length, bottom = top + h * 83 / 100;
            for (int i = 0; i < counts.Length; i++)
            {
                int x = left + slot * i;
                int bar = Math.Max(3, (int)(h * .225 * counts[i] / high));
                var color = i == 6 ? accent : Color.FromArgb(87, 124, 143);
                RewardVisuals.Fill(g, new Rectangle(x + slot / 4, bottom - bar, slot / 2, bar), 7, color);
                RewardVisuals.DrawText(g, counts[i].ToString(), new Rectangle(x, bottom - bar - 26, slot, 24),
                    15 * scale, i == 6 ? accent : Theme.Text, true);
                RewardVisuals.DrawText(g, i == 6 ? "今天" : today.Day.AddDays(i-6).ToString("M/d"),
                    new Rectangle(x, bottom + 5, slot, h / 10), 15 * scale, muted);
            }
            RewardVisuals.DrawText(g, "同一词每天计一次，订正也算。", new Rectangle(pad, top + h + 10,
                width, 44), 15 * scale, muted, false, TextFormatFlags.Left);
            RewardVisuals.DrawText(g, "数字键选择    ·    Esc 返回", new Rectangle(ClientSize.Width - LinkWidth - pad,
                top + h + 10, LinkWidth, 44), 15 * scale, muted, false, TextFormatFlags.Right);
        }
    }

    internal sealed class CenterButton : Button
    {
        private readonly string note;
        private readonly int key;
        private readonly Color color;
        private bool over;

        public CenterButton(string title, string detail, Color accent, int number)
        {
            Text = title; note = detail; color = accent; key = number;
            AccessibleName = title + "，" + detail;
            Cursor = Cursors.Hand; TabIndex = number;
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            BackColor = Theme.Background;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);
            bool active = over || Focused;
            RewardVisuals.Fill(g, ClientRectangle, 18, active ? ModernUI.CardRaised : ModernUI.Card);
            if (active)
                using (var path = ModernUI.Round(new Rectangle(1,1,Width - 3,Height - 3),17))
                using (var pen = new Pen(color,1.5f)) g.DrawPath(pen,path);
            int margin = Math.Min(24, Height / 4);
            int y = Height / 2, chip = Math.Min(37, Height / 2);
            Rectangle id = new Rectangle(margin,y-chip/2,chip,chip);
            RewardVisuals.Fill(g,id,10,Color.FromArgb(30,color));
            RewardVisuals.DrawText(g,key.ToString(),id,17,color,true);
            int left = id.Right + margin / 2 + 4;
            bool compact = Height < 65;
            RewardVisuals.DrawText(g, Text, new Rectangle(left,y-(compact?23:28),Width-left-12,compact?24:31),
                Math.Min(21, Height / 4 + 2), Theme.Text,true,TextFormatFlags.Left);
            RewardVisuals.DrawText(g, note, new Rectangle(left,y+(compact?1:4),Width-left-10,compact?20:23),
                compact || Width < 310 ? 12 : 15,RewardVisuals.Subtle,false,TextFormatFlags.Left);
        }
    }
}
