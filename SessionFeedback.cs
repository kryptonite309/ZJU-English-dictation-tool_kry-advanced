using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class AnswerFeedback
    {
        public WordEntry word { get; set; }
        public string answer { get; set; }
        public string input { get; set; }
        public string mode { get; set; }
        public string difference { get; set; }
        public bool correct { get; set; }
        public string comparedWith { get; set; }

        internal static AnswerFeedback Create(WordEntry word, string input, string mode,
            AnswerOutcome result, IEnumerable<string> candidates)
        {
            string closest = result.Correct ? null : SpellingDifference.ClosestExpected(input, candidates);
            return new AnswerFeedback { word = word, input = input, mode = mode, correct = result.Correct,
                answer = result.CorrectAnswer, comparedWith = closest,
                difference = result.Correct ? string.Empty : SpellingDifference.Against(input, closest) };
        }

        private static readonly TextAppearance DefaultError = AppearanceSettings.Defaults().text["error"];

        public void Render(StyledCanvas canvas, AppearanceStore appearance)
        {
            canvas.ClearContent();
            string term = GameEngine.CleanEnglish(word);
            string expected = string.IsNullOrWhiteSpace(answer) ? term : answer;
            string category = mode == "example" ? "例句填空" : mode == "dictation" ? "听写" : "看释义拼写";
            string template;
            TextAppearance error = appearance.Settings.text["error"];
            bool standard = !correct && appearance.Settings.prompts.TryGetValue("error", out template)
                && (template == "正确答案  {answer}" || template == "✗ 错误；正确答案：{answer}")
                && error.color == DefaultError.color
                && error.font == DefaultError.font && error.size == DefaultError.size
                && error.weight == DefaultError.weight && error.bold == DefaultError.bold;
            canvas.ResultTopic(correct ? "已答对" : "待订正", category, correct);
            if (standard)
                canvas.Add("正确答案：" + expected, "correct");
            else
            {
                string result = appearance.Prompt(correct ? "correct" : "error", word, input, expected);
                canvas.Add(result, correct ? "correct" : "error");
                if (string.IsNullOrEmpty(expected) || result.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
                    canvas.Add(expected, "word");
            }

            string mine = "你的答案：" + (string.IsNullOrWhiteSpace(input) ? "（留空）" : input);
            if (!correct)
            {
                string compare = string.IsNullOrWhiteSpace(comparedWith) ? expected : comparedWith;
                string hint = SpellingCoach.Hint(input, compare, mode, word);
                bool alternate = !string.Equals(expected, compare, StringComparison.OrdinalIgnoreCase);
                if (alternate && !standard) mine += "    对照答案：" + compare;
                canvas.Add(mine, standard ? "error" : "normal");
                if (alternate && standard) canvas.Add("对照答案：" + compare, "correct");
                if (hint.Length > 0) canvas.AddHint(hint);
                // Reports already contain both full answers. Keep every edit
                // when several letters are wrong, without repeating the pair.
                if (!string.IsNullOrWhiteSpace(difference))
                {
                    string[] lines = difference.Split('\n');
                    bool report = lines.Length >= 4 && lines[0].StartsWith("拼写差异", StringComparison.Ordinal);
                    string changes = report ? string.Join("\n", lines.Skip(3)) : difference;
                    if (hint.Length == 0 || !report || changes.Contains("；"))
                    {
                        if (standard) canvas.AddHint(changes);
                        else canvas.Add(changes, "error");
                    }
                }
            }
            else canvas.AddHint(mine);

            string meaning = PartOfSpeech.DisplayChinese(word);
            if (!string.Equals(term, expected, StringComparison.OrdinalIgnoreCase))
                meaning = term + "    " + meaning;
            if (!string.IsNullOrWhiteSpace(meaning)) canvas.Add(meaning, "meaning");
            if (!correct) canvas.AddExample(word);
        }
    }

    internal sealed class SessionSummary
    {
        public string title;
        public string module;
        public int words;
        public int total;
        public int firstCorrect;
        public int recovered;
        public int bestRun;
        public bool manualEnd;
        public long milliseconds;
        public string Accuracy { get { return total == 0 ? "未进行有效作答" : (100d * firstCorrect / total).ToString("0.#") + "%"; } }
        private static string Key(StudyTask task)
        {
            return DataLoader.WordKey(task.word) + "\u001f" + task.mode + "\u001f" + (task.examplePrompt ?? "");
        }
        public static SessionSummary FromStudy(StudyList list)
        {
            var history = (list.history ?? new List<StudyTask>()).Where(x => x.word != null && !x.skipped && !x.mastered).ToList();
            return new SessionSummary { title = list.status == "ended" ? "本次学习已结束" : "本次学习完成",
                module = list.kind == "new" ? "新学" : list.kind == "list_review" ? "历史列表复习" : "错题与易错词复习",
                manualEnd = list.status == "ended",
                words = history.Select(x => DataLoader.WordKey(x.word)).Distinct().Count(),
                total = history.GroupBy(Key).Count(),
                firstCorrect = list.status == "ended" ? history.GroupBy(Key).Count(g => g.Any(x => x.correct))
                    : history.GroupBy(Key).Count(g => g.OrderBy(x => x.answeredAt).First().correct && !g.OrderBy(x => x.answeredAt).First().replay),
                recovered = history.GroupBy(Key).Count(g => !g.First().correct && g.Any(t => t.correct)),
                bestRun = LearningLedger.BestRun(history.Select(t => t.correct)),
                milliseconds = list.activeMilliseconds };
        }
        public static SessionSummary FromPractice(PracticeSessionState session, IEnumerable<PracticeAttempt> attempts, bool manual)
        {
            var answered = attempts.Where(x => x.sessionId == session.id).ToList();
            var first = answered.GroupBy(x => x.taskIndex)
                .Select(g => g.OrderBy(x => x.answeredAt).First()).ToList();
            return new SessionSummary { title = manual ? "本次练习已结束" : "本次学习完成",
                module = FreePracticeForm.Module(session.kind),
                manualEnd = manual,
                words = answered.Select(x => StudyStore.NormalizeAnswer(x.word)).Where(k => k.Length != 0).Distinct().Count(),
                recovered = answered.GroupBy(x => x.taskIndex).Count(g => !g.First().correct && g.Any(t => t.correct)),
                bestRun = LearningLedger.BestRun(answered.Select(t => t.correct)),
                total = first.Count,
                firstCorrect = manual ? answered.GroupBy(x => x.taskIndex).Count(g => g.Any(x => x.correct))
                    : first.Count(x => x.correct && !x.retry), milliseconds = session.activeMilliseconds };
        }
    }

    internal sealed class SessionSummaryView : AppearanceBackgroundPanel
    {
        private readonly SessionSummary summary;
        private readonly bool showTime;
        private readonly string precision;
        private readonly GoalProgress goal;
        private readonly Timer timer;
        private readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
        private float reveal = 1f;

        public SessionSummaryView(SessionSummary summary, bool showTime, string precision,
            GoalProgress goal = null, bool reduceMotion = false)
        {
            this.summary = summary; this.showTime = showTime; this.precision = precision;
            this.goal = goal;
            Dock = DockStyle.Fill;
            Resize += delegate { Invalidate(); };
            AccessibleName = summary.title + "，" + (goal == null ? "" : goal.Label);
            if (!reduceMotion && !summary.manualEnd && summary.total > 0)
            {
                timer = new Timer { Interval = 32 };
                timer.Tick += delegate
                {
                    reveal = Math.Min(1f, clock.ElapsedMilliseconds / 700f);
                    if (reveal >= 1) { timer.Stop(); clock.Stop(); }
                    Invalidate();
                };
                VisibleChanged += delegate
                {
                    if (!Visible) { timer.Stop(); reveal = 1; clock.Stop(); }
                };
                reveal = 0; clock.Restart(); timer.Start();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) timer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int w = Math.Min(940, ClientSize.Width - 64);
            int h = Math.Min(650, ClientSize.Height - 48);
            if (w < 260 || h < 260) return;
            int x = (ClientSize.Width - w) / 2, y = (ClientSize.Height - h) / 2;
            int cx = x + w / 2;
            float scale = Math.Min(1f, Math.Min(w / 870f, h / 580f));
            bool achieved = goal != null && goal.Reached;
            Color accent = achieved ? RewardVisuals.Goal : RewardVisuals.Accent;
            Color secondary = RewardVisuals.Subtle;
            int pad = Math.Max(24, w / 14), inner = w - pad * 2;
            RewardVisuals.Fill(g, new Rectangle(x, y, w, h), 28, Color.FromArgb(245, UiPalette.Current.Surface));
            int cy = y + h * 14 / 100;
            float radius = 36 * scale;
            float ease = 1f - (1 - reveal) * (1 - reveal);
            if (!summary.manualEnd && summary.total > 0)
            {
                for (int i = 0; i < 12; i++)
                {
                    double angle = (i + .5) * Math.PI / 6;
                    float r = radius * (1.3f + .45f * ease + (i % 2) * .22f);
                    float dx = (float)Math.Cos(angle), dy = (float)Math.Sin(angle);
                    using (var pen = new Pen(i % 2 == 0 ? accent : UiPalette.Current.Muted, 3f))
                    {
                        pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        g.DrawLine(pen, cx + r * dx, cy + r * dy,
                            cx + (r + radius * .15f) * dx, cy + (r + radius * .15f) * dy);
                    }
                }
            }
            RewardVisuals.Check(g, cx, cy, radius * (.85f + .15f * ease), accent);
            string heading = summary.manualEnd ? summary.title : achieved ? "今天的目标，达成了！"
                : summary.total > 0 && summary.firstCorrect == summary.total ? "全部一次答对！"
                : summary.recovered > 0 ? "又攻克了 " + summary.recovered + " 道错题" : summary.title;
            RewardVisuals.DrawText(g, heading, new Rectangle(x, y + h * 26 / 100, w, h / 10),
                38 * scale, Theme.Text, true);
            string detail = summary.module + "    ·    " + summary.total + " 道作答";
            if (showTime) detail += "    ·    用时 " + LearningTimer.Format(summary.milliseconds, precision);
            RewardVisuals.DrawText(g, detail, new Rectangle(x, y + h * 36 / 100, w, h * 6 / 100),
                18 * scale, secondary);
            int top = y + h * 46 / 100;
            RewardVisuals.Fill(g, new Rectangle(x + pad, top, inner, h / 5), 18, UiPalette.Current.Raised);
            string[] labels = { "作答词数", summary.manualEnd ? "最终正确率" : "首次正确率", "订正成功", "最高连对" };
            string[] values = { summary.words.ToString(), summary.total == 0 ? "—" : summary.Accuracy,
                summary.recovered.ToString(), summary.bestRun.ToString() };
            for (int i = 0; i < labels.Length; i++)
            {
                int left = x + pad + inner * i / labels.Length, width = inner / labels.Length;
                RewardVisuals.DrawText(g, labels[i], new Rectangle(left, top + h / 40, width, h / 18),
                    16 * scale, secondary);
                RewardVisuals.DrawText(g, values[i], new Rectangle(left, top + h / 13, width, h / 11),
                    30 * scale, i == 1 || i == 3 ? accent : Theme.Text, true);
            }
            if (goal != null)
            {
                int baseline = y + h * 71 / 100;
                RewardVisuals.DrawText(g, goal.Label,
                    new Rectangle(x + pad, baseline, inner * 2 / 3, h / 16), 19 * scale,
                    accent, true, TextFormatFlags.Left);
                RewardVisuals.DrawText(g, goal.Streak > 0 ? "连续学习 " + goal.Streak + " 天" : "",
                    new Rectangle(x + pad + inner / 2, baseline, inner / 2, h / 16),
                    17 * scale, secondary, false, TextFormatFlags.Right);
                double fraction = goal.Words / (double)Math.Max(1, goal.Target);
                RewardVisuals.Track(g, new Rectangle(x + pad, y + h * 80 / 100, inner, 10),
                    Math.Min(1, fraction) * (.35 + .65 * ease), accent);
            }
            RewardVisuals.DrawText(g, "按 Esc 返回主页", new Rectangle(x, y + h * 88 / 100, w, h / 16),
                16 * scale, secondary);
        }
    }
}
