using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // A read-only projection. Replaying the logs also accounts for undo, a
    // restored backup and a manual change to the mastered notebook.
    internal static class SmartReview
    {
        public static void Show(Form owner, StudyStore study, PracticeStore practice,
            NotebookStore notebooks, DataLoader loader, Action<List<WordEntry>, string> start)
        {
            Show(owner, Build(study, practice, notebooks, loader, DateTime.Now), start);
        }

        internal static void Show(Form owner, Plan plan, Action<List<WordEntry>, string> start)
        {
            if (start == null) throw new ArgumentNullException("start");
            List<WordEntry> words;
            string mode;
            using (var dialog = new ReviewDialog(plan, owner))
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                words = dialog.Chosen;
                mode = dialog.Mode;
            }
            // The owner must be interactive again before it opens a practice window.
            if (words != null && words.Count != 0) start(words, mode);
        }

        public static int DueCount(StudyStore study, PracticeStore practice,
            NotebookStore notebooks, DataLoader loader, DateTime now)
        {
            return Build(study, practice, notebooks, loader, now).DueWords;
        }

        internal enum Filter { Due, Pending, Repaired, Upcoming, All }

        internal sealed class Plan
        {
            internal DateTime Today;
            internal int[] Steps;
            internal readonly List<Item> Rows = new List<Item>();
            internal int Unavailable;
            internal int DueWords
            {
                get { return Rows.Where(x => x.Due <= Today).Select(x => x.Key).Distinct().Count(); }
            }

            internal List<Item> Select(string mode, Filter filter)
            {
                IEnumerable<Item> rows = Rows.Where(x => x.Mode == mode);
                if (filter == Filter.Due) rows = rows.Where(x => x.Due <= Today);
                if (filter == Filter.Pending) rows = rows.Where(x => x.Pending != 0);
                if (filter == Filter.Repaired) rows = rows.Where(x => x.Repaired);
                if (filter == Filter.Upcoming) rows = rows.Where(x => x.Due > Today);
                return rows.OrderByDescending(x => x.Pending != 0).ThenBy(x => x.Due)
                    .ThenByDescending(x => x.Repaired).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
            }
        }

        internal sealed class Item
        {
            internal string Key, Mode, Source;
            internal WordEntry Word;
            internal DateTime LastDay, Anchor, Due;
            internal int Questions, Pending, Successes, Interval, Errors, Tries;
            internal bool Repaired, RetryOnly;
            internal bool Early { get { return Pending == 0 && LastDay > Anchor; } }

            internal string Reason
            {
                get
                {
                    if (Pending > 0) return "还有 " + Pending + " 题待订正";
                    if (RetryOnly) return "重答正确，隔天再练";
                    if (Repaired) return "已订正，隔天再练";
                    if (Early) return "提前答对，保留原日期";
                    return "连续 " + Successes + " 轮首答正确";
                }
            }
            public override string ToString() { return GameEngine.CleanEnglish(Word) + "  " + Reason; }
        }

        private struct Answer
        {
            internal DateTime Time;
            internal bool Correct, Retry, Practice, Dictation;
            internal string Question;
        }

        private sealed class History
        {
            internal readonly WordEntry Word = new WordEntry();
            internal readonly List<Answer> Spelling = new List<Answer>();
            internal readonly List<Answer> Examples = new List<Answer>();
            internal List<ExampleQuestion> Questions;
            private HashSet<string> knownSentences;

            // Never pass a live store reference to the practice engine. An old
            // practice attempt can have only an English headword and no feedback.
            internal void Supply(WordEntry source)
            {
                if (source == null) return;
                if (string.IsNullOrWhiteSpace(Word.english)) Word.english = DataLoader.Sanitize(source.english);
                if (string.IsNullOrWhiteSpace(Word.chinese)) Word.chinese = DataLoader.Sanitize(source.chinese);
                if (string.IsNullOrWhiteSpace(Word.partOfSpeech)) Word.partOfSpeech = DataLoader.Sanitize(source.partOfSpeech);
                if (string.IsNullOrWhiteSpace(source.examples) || Word.examples == source.examples) return;
                if (string.IsNullOrEmpty(Word.examples)) Word.examples = source.examples;
                else
                {
                    if (knownSentences == null) knownSentences = new HashSet<string> { Word.examples };
                    if (!knownSentences.Add(source.examples)) return;
                    Word.examples = DataLoader.MergeWordEntry(new[] { Word, source }).examples;
                }
                Questions = null;
            }

            internal bool Incomplete()
            {
                if (Spelling.Count > 0 && string.IsNullOrWhiteSpace(Word.chinese)) return true;
                if (Examples.Count == 0) return false;
                Questions = ExampleCloze.Questions(Word);
                return Questions.Count == 0;
            }
        }

        // JavaScriptSerializer restores JSON timestamps as UTC. A live answer
        // and the same answer after relaunch must land on the same study day.
        private static DateTime Local(DateTime value)
        {
            return LocalClock.At(value);
        }

        private static DateTime Day(DateTime time)
        {
            return time.Date == DateTime.MinValue ? DateTime.MinValue : StudyStore.StudyDay(time);
        }

        private sealed class Reader
        {
            private readonly DateTime now;
            private readonly Dictionary<string, string> keys = new Dictionary<string, string>();
            private readonly Dictionary<string, NotebookRecord> records = new Dictionary<string, NotebookRecord>();
            private readonly Dictionary<string, string> aliases = new Dictionary<string, string>();
            private readonly Dictionary<string, History> histories = new Dictionary<string, History>();
            private readonly Dictionary<string, DateTime> olderMastery = new Dictionary<string, DateTime>();

            internal Reader(DateTime now, NotebookStore notebooks)
            {
                this.now = now;
                if (notebooks == null) return;
                foreach (NotebookRecord record in notebooks.Records)
                {
                    if (record == null || record.word == null) continue;
                    string key = Key(record.word.english);
                    if (key.Length == 0) continue;
                    NotebookRecord known;
                    if (!records.TryGetValue(key, out known) || known.notebook != Notebooks.Mastered)
                        records[key] = record;
                    RememberAlias(key, record.word);
                }
            }

            private string Key(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return "";
                string key;
                if (!keys.TryGetValue(text, out key))
                    keys[text] = key = DataLoader.WordKey(new WordEntry { english = text });
                return key;
            }

            private void RememberAlias(string key, WordEntry word)
            {
                // PracticeAttempt.word is CleanEnglish, which omits comma variants.
                if (key.IndexOf(',') < 0) return;
                string alias = Key(GameEngine.CleanEnglish(word));
                string known;
                aliases[alias] = aliases.TryGetValue(alias, out known) && known != key ? "" : key;
            }

            private void Add(string key, WordEntry word, string mode, Answer answer, WordEntry alternate = null)
            {
                if (key.Length == 0 || answer.Time.Year < 2 || answer.Time > now) return;
                if (mode != "word" && mode != "spelling" && mode != "dictation" && mode != "example") return;
                NotebookRecord record;
                if (records.TryGetValue(key, out record) && record.notebook == Notebooks.Mastered) return;
                History history;
                if (!histories.TryGetValue(key, out history))
                {
                    histories.Add(key, history = new History());
                    if (record != null) history.Supply(record.word);
                }
                history.Supply(word);
                if (alternate != null && !ReferenceEquals(word, alternate)) history.Supply(alternate);
                if (mode == "example") history.Examples.Add(answer);
                else
                {
                    answer.Question = "";
                    answer.Dictation = mode == "dictation";
                    history.Spelling.Add(answer);
                }
            }

            internal void ReadStudy(StudyStore study)
            {
                if (study == null) return;
                foreach (StudyList list in study.Lists)
                {
                    if (list == null || list.history == null) continue;
                    foreach (StudyTask task in list.history)
                    {
                        if (task == null || task.word == null || task.skipped) continue;
                        string key = Key(task.word.english);
                        RememberAlias(key, task.word);
                        if (task.mastered)
                        {
                            // A surviving manual decision in an incomplete archive
                            // is a fallback only. Current notebook membership wins.
                            DateTime stamp = Local(task.answeredAt), previous;
                            if (!records.ContainsKey(key) && stamp.Year > 1 && stamp <= now &&
                                (!olderMastery.TryGetValue(key, out previous) || previous < stamp))
                                olderMastery[key] = stamp;
                            continue;
                        }
                        Add(key, task.word, task.mode, new Answer
                        {
                            Time = Local(task.answeredAt), Correct = task.correct,
                            Retry = task.replay || task.attempt > 1,
                            Question = task.mode == "example" ? Sentence(task.examplePrompt, task.exampleAnswer) : ""
                        });
                    }
                }
            }

            private bool Matches(string key, WordEntry word)
            {
                return word != null && !string.IsNullOrWhiteSpace(word.english)
                    && (key.Length == 0 || Key(word.english) == key || Key(GameEngine.CleanEnglish(word)) == key);
            }

            private static T At<T>(List<T> items, int index) where T : class
            {
                return items != null && index >= 0 && index < items.Count ? items[index] : null;
            }

            internal void ReadPractice(PracticeStore practice)
            {
                if (practice == null) return;
                var sessions = new Dictionary<string, PracticeEngineSnapshot>();
                foreach (PracticeSessionState session in practice.AllSessions)
                    if (session != null && !string.IsNullOrEmpty(session.id) && session.engine != null)
                        sessions[session.id] = session.engine;
                foreach (PracticeAttempt attempt in practice.AllAttempts)
                {
                    if (attempt == null) continue;
                    PracticeEngineSnapshot engine;
                    sessions.TryGetValue(attempt.sessionId ?? "", out engine);
                    string key = Key(attempt.word);
                    WordEntry deckWord = engine == null ? null : At(engine.deck, attempt.taskIndex);
                    if (!Matches(key, deckWord)) deckWord = null;
                    WordEntry word = attempt.feedback == null ? null : attempt.feedback.word;
                    if (!Matches(key, word)) word = deckWord;
                    if (word != null) key = Key(word.english);
                    else if (!records.ContainsKey(key) && !histories.ContainsKey(key))
                    {
                        string alias;
                        if (aliases.TryGetValue(key, out alias)) key = alias;
                    }
                    if (deckWord != null && Key(deckWord.english) != key) deckWord = null;
                    string mode = attempt.mode;
                    if (string.IsNullOrEmpty(mode) && attempt.feedback != null) mode = attempt.feedback.mode;
                    if (string.IsNullOrEmpty(mode) && deckWord != null) mode = At(engine.modes, attempt.taskIndex);
                    ExampleQuestion example = mode == "example" && deckWord != null
                        ? At(engine.examples, attempt.taskIndex) : null;
                    string question = example == null ? "" : Sentence(example.prompt, example.answer);
                    if (mode == "example" && question.Length == 0)
                        question = "\u001e" + attempt.sessionId + "/" + attempt.taskIndex;
                    Add(key, word, mode, new Answer
                    {
                        Time = Local(attempt.answeredAt), Correct = attempt.correct, Retry = attempt.retry,
                        Question = question, Practice = true
                    }, deckWord);
                }
            }

            internal void Finish(Plan plan, DataLoader loader)
            {
                // No AllWords / FindWord / CurrentTask calls: those can rebuild
                // lists, add book associations or settle a running session.
                foreach (var prior in olderMastery)
                {
                    History h;
                    if (!histories.TryGetValue(prior.Key, out h)) continue;
                    h.Examples.RemoveAll(x => x.Time <= prior.Value);
                    h.Spelling.RemoveAll(x => x.Time <= prior.Value);
                    if (h.Spelling.Count == 0 && h.Examples.Count == 0) histories.Remove(prior.Key);
                }
                var missing = new HashSet<string>(histories.Where(x => x.Value.Incomplete()).Select(x => x.Key));
                if (missing.Count > 0 && loader != null) RestoreWords(loader, missing);
                foreach (var pair in histories)
                {
                    History h = pair.Value;
                    if (GameEngine.CleanEnglish(h.Word).Length == 0) { plan.Unavailable++; continue; }
                    if (h.Spelling.Count > 0)
                    {
                        if (string.IsNullOrWhiteSpace(h.Word.chinese)) plan.Unavailable++;
                        else plan.Rows.Add(Schedule(pair.Key, "word", h.Word, h.Spelling, plan.Steps, null));
                    }
                    if (h.Examples.Count > 0)
                    {
                        var questions = h.Questions ?? ExampleCloze.Questions(h.Word);
                        if (questions.Count == 0) plan.Unavailable++;
                        else plan.Rows.Add(Schedule(pair.Key, "example", h.Word, h.Examples, plan.Steps, questions));
                    }
                }
            }

            private void RestoreWords(DataLoader loader, HashSet<string> missing)
            {
                try
                {
                    foreach (string book in loader.GetAvailableBooks())
                        foreach (string unit in loader.GetUnitsForBook(book))
                        {
                            List<WordEntry> words;
                            try { words = loader.LoadWordList(book, new[] { unit }); }
                            catch (IOException) { continue; }
                            catch (UnauthorizedAccessException) { continue; }
                            foreach (WordEntry word in words)
                            {
                                string key = Key(word.english);
                                if (!missing.Contains(key)) continue;
                                History h = histories[key];
                                h.Supply(word);
                                if (!h.Incomplete()) missing.Remove(key);
                                if (missing.Count == 0) return;
                            }
                        }
                }
                // A removed or inaccessible book only invalidates its own suggestions.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static Plan Build(StudyStore study, PracticeStore practice,
            NotebookStore notebooks, DataLoader loader, DateTime now)
        {
            now = Local(now);
            int[] days = study == null || study.Settings == null ? null : study.Settings.reviewDays;
            var plan = new Plan { Today = Day(now), Steps = (days ?? new[] { 1, 3, 7, 14 })
                .Where(x => x > 0 && x <= 3650).Distinct().OrderBy(x => x).DefaultIfEmpty(1).ToArray() };
            var reader = new Reader(now, notebooks);
            reader.ReadStudy(study);
            reader.ReadPractice(practice);
            reader.Finish(plan, loader);
            return plan;
        }

        private static DateTime Advance(DateTime day, int days)
        {
            return (DateTime.MaxValue.Date - day).Days < days ? DateTime.MaxValue.Date : day.AddDays(days);
        }

        private static string Sentence(string prompt, string answer)
        {
            return string.IsNullOrWhiteSpace(prompt) ? ""
                : DataLoader.Sanitize(prompt) + "\u001f" + DataLoader.Sanitize(answer);
        }

        private static Item Schedule(string key, string mode, WordEntry word, List<Answer> answers,
            int[] steps, List<ExampleQuestion> questions)
        {
            var item = new Item { Key = key, Word = word, Mode = mode, Questions = questions == null ? 1 : questions.Count };
            var pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            string onlySentence = questions != null && questions.Count == 1
                ? Sentence(questions[0].prompt, questions[0].answer) : null;
            // A different cloze for the same headword must not count as a correction.
            // Only carry identifiable, still playable questions across study days.
            foreach (var day in answers.OrderBy(x => x.Time).GroupBy(x => Day(x.Time)))
            {
                if (pending.Count != 0 && questions != null)
                    foreach (string old in pending.Keys.Where(p => !questions.Any(q => string.Equals(
                        Sentence(q.prompt, q.answer), p, StringComparison.OrdinalIgnoreCase))).ToArray())
                        pending.Remove(old);
                bool retry = false, corrected = false;
                item.LastDay = day.Key;
                item.Errors = item.Tries = 0;
                bool daily = false, practice = false, dictation = false;
                foreach (Answer answer in day)
                {
                    item.Tries++;
                    if (answer.Practice) practice = true; else daily = true;
                    dictation |= answer.Dictation;
                    retry |= answer.Retry;
                    string question = answer.Question;
                    if (onlySentence != null && (question.Length == 0 || question[0] == '\u001e'))
                        question = onlySentence;
                    if (answer.Correct) corrected |= pending.Remove(question);
                    else
                    {
                        item.Errors++;
                        if (!pending.ContainsKey(question)) pending[question] = day.Key;
                    }
                }
                item.Source = daily && practice ? "日常与练习" : daily ? "日常学习" : "自由练习";
                if (dictation) item.Source += " · 含听写";
                item.Pending = pending.Count;
                item.Repaired = item.Pending == 0 && (retry || corrected);
                item.RetryOnly = item.Repaired && !corrected;
                if (item.Pending != 0 || item.Repaired)
                {
                    item.Successes = 0;
                    item.Anchor = item.Repaired ? day.Key : pending.Values.Min();
                    item.Interval = item.Repaired ? 1 : 0;
                }
                // Successful retrieval before the suggested day neither pushes
                // the deadline back nor advances the interval ladder.
                else if (day.Key >= item.Due)
                {
                    item.Anchor = day.Key;
                    item.Successes++;
                    item.Interval = steps[Math.Min(item.Successes - 1, steps.Length - 1)];
                }
                item.Due = Advance(item.Anchor, item.Interval);
            }
            return item;
        }

        // The shared ModernButton opts out of focus. These use the same palette
        // and rounded edges while retaining the standard Tab/Enter/Space behavior.
        private static Color Accent { get { return UiPalette.Current.Accent; } }
        private static Color Warning { get { return UiPalette.Current.Warning; } }

        private sealed class ReviewButton : Button
        {
            internal bool Selected, Primary;
            private bool hover;

            internal ReviewButton(string caption, EventHandler click)
            {
                Text = caption;
                AccessibleName = caption;
                Click += click;
                TabStop = true;
                Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                    ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true);
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var window = (ReviewDialog)Parent;
                Color fill = Primary && Enabled ? Accent : Selected ? UiPalette.Current.AccentSoft : ModernUI.CardRaised;
                Color ink = !Enabled ? Theme.MutedText : Primary ? UiPalette.Current.OnAccent : Selected ? Accent : Theme.Text;
                e.Graphics.Clear(BackColor);
                if (hover && Enabled) fill = ModernUI.Blend(fill, ink, .09f);
                Rectangle bounds = Rectangle.Inflate(ClientRectangle, -1, -1);
                Box(e.Graphics, bounds, window.Px(10), fill, Focused ? ink : Selected ? Accent : fill);
                if (Focused && Primary) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -4, -4), ink, fill);
                window.TextLine(e.Graphics, Text, bounds, ink, Primary ? 15 : 14, Selected || Primary, TextFormatFlags.HorizontalCenter);
            }
        }

        private static void Box(Graphics g, Rectangle bounds, int radius, Color color, Color edge)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = ModernUI.Round(bounds, radius))
            using (Brush fill = new SolidBrush(color))
            using (Pen pen = new Pen(edge))
            {
                g.FillPath(fill, path);
                if (edge != color) g.DrawPath(pen, path);
            }
        }

        internal sealed class ReviewDialog : Form
        {
            [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
            private static extern int SetWindowTheme(IntPtr handle, string application, string idList);

            private readonly Plan plan;
            private readonly ReviewButton spelling, example, rules, begin, back;
            private readonly List<ReviewButton> filters = new List<ReviewButton>();
            private readonly NumericUpDown count = new NumericUpDown();
            private readonly ListBox queue = new ListBox();
            private readonly ToolTip tips = new ToolTip();
            private readonly int due, pending;
            private List<Item> rows = new List<Item>();
            private Filter filter = Filter.Due;
            private bool showRules, refreshing;
            private int requested = 20;
            private float dpi, unit;
            private Rectangle left, right;
            private Font numberFont;

            internal string Mode { get; private set; }
            internal List<WordEntry> Chosen { get; private set; }

            internal ReviewDialog(Plan plan, Form owner)
            {
                this.plan = plan;
                Text = "智能复习";
                BackColor = Theme.Background;
                ForeColor = Theme.Text;
                StartPosition = FormStartPosition.CenterParent;
                ShowInTaskbar = false;
                MinimizeBox = false;
                DoubleBuffered = true;
                ResizeRedraw = true;
                AutoScaleMode = AutoScaleMode.None;
                ModernUI.ApplyAppIcon(this);
                using (Graphics g = (owner ?? this).CreateGraphics()) dpi = g.DpiX / 96f;
                unit = dpi;
                Rectangle work = (owner == null ? Screen.FromPoint(Cursor.Position) : Screen.FromControl(owner)).WorkingArea;
                ClientSize = new Size(Math.Min(Px(1010), Math.Max(420, work.Width - 56)),
                    Math.Min(Px(686), Math.Max(330, work.Height - 90)));
                MinimumSize = SizeFromClientSize(new Size(Math.Min(ClientSize.Width, Px(748)),
                    Math.Min(ClientSize.Height, Px(490))));
                due = plan.DueWords;
                pending = plan.Rows.Where(x => x.Pending > 0).Select(x => x.Key).Distinct().Count();
                int words = plan.Rows.Count(x => x.Mode == "word" && x.Due <= plan.Today);
                int examples = plan.Rows.Count(x => x.Mode == "example" && x.Due <= plan.Today);
                Mode = words == 0 && (examples > 0 || !plan.Rows.Any(x => x.Mode == "word")) && plan.Rows.Count != 0
                    ? "example" : "word";
                spelling = AddButton("词义拼写   " + words, delegate { SetMode("word"); });
                example = AddButton("例句填空   " + examples, delegate { SetMode("example"); });
                tips.SetToolTip(spelling, "Ctrl+1   数字为已到期词数，包含原有听写记录");
                tips.SetToolTip(example, "Ctrl+2   数字为已到期词数，同一个词可有多道例句题");
                foreach (string label in new[] { "已到期", "待订正", "订正后", "未到期", "全部" })
                {
                    Filter option = (Filter)filters.Count;
                    filters.Add(AddButton(label, delegate { filter = option; RefreshList(); }));
                }

                queue.Name = "reviewQueue";
                queue.AccessibleName = "复习顺序，使用上下方向键查看每个词的建议";
                queue.BorderStyle = BorderStyle.None;
                queue.IntegralHeight = false;
                queue.DrawMode = DrawMode.OwnerDrawFixed;
                queue.BackColor = ModernUI.Card;
                queue.ForeColor = Theme.Text;
                queue.DrawItem += DrawItem;
                queue.HandleCreated += delegate
                {
                    if (!SystemInformation.HighContrast && Application.RenderWithVisualStyles)
                        SetWindowTheme(queue.Handle, "DarkMode_Explorer", null);
                };
                queue.SelectedIndexChanged += delegate { Invalidate(); };
                queue.GotFocus += delegate { queue.Invalidate(); };
                queue.LostFocus += delegate { queue.Invalidate(); };
                Controls.Add(queue);

                rules = AddButton("计算规则", delegate { showRules = !showRules; UpdateRules(); });
                rules.BackColor = ModernUI.Card;
                count.Name = "reviewCount";
                count.AccessibleName = "本轮词数";
                count.Minimum = 1;
                count.BackColor = ModernUI.CardRaised;
                count.ForeColor = Theme.Text;
                count.TextAlign = HorizontalAlignment.Center;
                count.BorderStyle = BorderStyle.None;
                count.ValueChanged += delegate
                {
                    if (refreshing) return;
                    requested = (int)count.Value;
                    queue.Invalidate();
                    Invalidate();
                };
                Controls.Add(count);
                back = AddButton("返回   Esc", delegate { DialogResult = DialogResult.Cancel; });
                CancelButton = back;
                begin = AddButton("开始练习   Ctrl+Enter", delegate { Start(); });
                begin.Primary = true;
                begin.Name = "reviewStart";
                ResizeLayout();
                RefreshList();
                Shown += delegate { if (queue.Visible) queue.Focus(); else spelling.Focus(); };
            }

            private ReviewButton AddButton(string caption, EventHandler click)
            {
                var button = new ReviewButton(caption, click) { BackColor = Theme.Background };
                Controls.Add(button);
                return button;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    tips.Dispose();
                    if (numberFont != null) numberFont.Dispose();
                }
                base.Dispose(disposing);
            }

            private void SetMode(string mode)
            {
                if (Mode == mode) return;
                Mode = mode;
                RefreshList();
            }

            private void UpdateRules()
            {
                rules.Visible = rows.Count != 0;
                rules.Text = showRules ? "返回详情" : "计算规则";
                rules.AccessibleName = rules.Text;
                Invalidate();
            }

            private void RefreshList()
            {
                rows = plan.Select(Mode, filter);
                refreshing = true;
                queue.BeginUpdate();
                try
                {
                    queue.Items.Clear();
                    queue.Items.AddRange(rows.ToArray());
                    if (rows.Count != 0) queue.SelectedIndex = 0;
                    queue.Visible = count.Enabled = begin.Enabled = rows.Count != 0;
                    count.Minimum = rows.Count == 0 ? 0 : 1;
                    count.Maximum = rows.Count;
                    count.Value = Math.Min(requested, rows.Count);
                    spelling.Selected = Mode == "word";
                    example.Selected = Mode == "example";
                    for (int i = 0; i < filters.Count; i++) filters[i].Selected = i == (int)filter;
                    showRules = false;
                    UpdateRules();
                }
                finally
                {
                    queue.EndUpdate();
                    refreshing = false;
                }
                Invalidate(true);
            }

            private void Start()
            {
                if (rows.Count == 0) return;
                Chosen = rows.Take((int)count.Value).Select(x => x.Word).ToList();
                if (Chosen.Count > 0) DialogResult = DialogResult.OK;
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == (Keys.Control | Keys.D1)) SetMode("word");
                else if (keyData == (Keys.Control | Keys.D2)) SetMode("example");
                else if (keyData == (Keys.Control | Keys.Enter)) Start();
                else return base.ProcessCmdKey(ref msg, keyData);
                return true;
            }

            internal int Px(int value) { return (int)Math.Round(value * unit); }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (begin != null && WindowState != FormWindowState.Minimized) ResizeLayout();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x02E0 && begin != null) // WM_DPICHANGED
                {
                    int next = m.WParam.ToInt32() & 65535;
                    if (next > 0) dpi = next / 96f;
                }
                base.WndProc(ref m);
                if (m.Msg == 0x02E0 && begin != null) ResizeLayout();
            }

            private void ResizeLayout()
            {
                int w = ClientSize.Width, h = ClientSize.Height;
                if (w <= 0 || h <= 0) return;
                unit = Math.Min(dpi, Math.Min(w / 744f, h / 484f));
                int pad = Px(24), gap = Px(16), bar = Px(82), body = Px(136);
                int bodyHeight = h - body - Px(88);
                int width = (int)((w - 2 * pad - gap) * .55);
                left = new Rectangle(pad, body, width, bodyHeight);
                right = Rectangle.FromLTRB(left.Right + gap, body, w - pad, body + bodyHeight);
                spelling.SetBounds(pad, bar, Px(130), Px(38));
                example.SetBounds(spelling.Right + Px(6), bar, Px(130), Px(38));
                int x = w - pad;
                for (int i = filters.Count - 1; i >= 0; i--)
                {
                    int size = i == filters.Count - 1 ? Px(62) : Px(76);
                    x -= size;
                    filters[i].SetBounds(x, bar, size, Px(38));
                    x -= Px(4);
                }
                int listHeight = left.Height - Px(54);
                int lines = Math.Max(2, listHeight / Math.Max(1, Px(bodyHeight < Px(335) ? 53 : 61)));
                queue.ItemHeight = Math.Max(1, Math.Min(255, listHeight / lines));
                queue.SetBounds(left.X + Px(7), left.Y + Px(44), left.Width - Px(14), listHeight);
                rules.SetBounds(right.Right - Px(104), right.Top + Px(12), Px(88), Px(31));
                if (numberFont == null || Math.Abs(numberFont.Size - Px(16)) > 0.1f)
                {
                    Font old = numberFont;
                    count.Font = numberFont = new Font("Segoe UI", Math.Max(1, Px(16)), FontStyle.Bold, GraphicsUnit.Pixel);
                    if (old != null) old.Dispose();
                }
                count.SetBounds(pad + Px(74), h - Px(44) - count.Height / 2, Px(75), count.Height);
                begin.SetBounds(w - pad - Px(213), h - Px(66), Px(213), Px(44));
                back.SetBounds(begin.Left - Px(121), begin.Top, Px(109), begin.Height);
                Invalidate(true);
            }

            internal void TextLine(Graphics g, string text, Rectangle bounds, Color ink,
                int size = 14, bool bold = false, TextFormatFlags alignment = TextFormatFlags.Left)
            {
                using (var font = new Font("Microsoft YaHei UI", Math.Max(1, Px(size)),
                    bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g, text, font, bounds, ink, alignment | TextFormatFlags.NoPadding |
                        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
            }

            private string When(DateTime day)
            {
                int gap = (day - plan.Today).Days;
                if (gap == 0) return "今天";
                if (gap == 1) return "明天";
                if (gap < 0) return "逾期 " + (-gap) + " 天";
                return day.ToString(day.Year == plan.Today.Year ? "M 月 d 日" : "yyyy-MM-dd");
            }

            private void DrawItem(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= rows.Count) return;
                Item item = rows[e.Index];
                bool active = (e.State & DrawItemState.Selected) != 0;
                bool taken = e.Index < count.Value;
                Rectangle r = e.Bounds;
                using (var fill = new SolidBrush(ModernUI.Card)) e.Graphics.FillRectangle(fill, r);
                if (active) Box(e.Graphics, Rectangle.Inflate(r, -1, -1), Px(10),
                    UiPalette.Current.AccentSoft, queue.Focused ? Accent : Theme.Border);
                TextLine(e.Graphics, (e.Index + 1).ToString("00"),
                    new Rectangle(Px(6), r.Y, Px(42), r.Height), taken ? Accent : ModernUI.MutedSoft,
                    13, true, TextFormatFlags.HorizontalCenter);
                int centre = r.Top + r.Height / 2;
                int width = r.Width - Px(164);
                TextLine(e.Graphics, GameEngine.CleanEnglish(item.Word),
                    new Rectangle(Px(54), centre - Px(24), width, Px(25)), taken ? Theme.Text : Theme.MutedText, 16, true);
                TextLine(e.Graphics, item.Reason,
                    new Rectangle(Px(54), centre + Px(1), width, Px(21)), Theme.MutedText, 13);
                TextLine(e.Graphics, When(item.Due), new Rectangle(r.Right - Px(110), r.Y, Px(96), r.Height),
                    item.Pending != 0 ? Warning : item.Due <= plan.Today ? Accent : Theme.MutedText,
                    14, item.Pending != 0, TextFormatFlags.Right);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (begin == null || left.Height < 1 || right.Width < 1) return;
                Graphics g = e.Graphics;
                int pad = left.Left;
                TextLine(g, "智能复习", new Rectangle(pad, Px(12), Px(240), Px(41)), Theme.Text, 26, true);
                TextLine(g, plan.Today.ToString("yyyy 年 M 月 d 日") + "   ·   每天 04:01 换日",
                    new Rectangle(pad, Px(52), Px(350), Px(22)), Theme.MutedText, 13);
                TextLine(g, "已到期  " + due + "  词",
                    new Rectangle(right.Right - Px(365), Px(18), Px(193), Px(47)), Accent, 18, true, TextFormatFlags.Right);
                TextLine(g, "待订正  " + pending + "  词",
                    new Rectangle(right.Right - Px(171), Px(18), Px(171), Px(47)), Warning, 18, true, TextFormatFlags.Right);

                Box(g, left, Px(16), ModernUI.Card, Theme.Border);
                Box(g, right, Px(16), ModernUI.Card, Theme.Border);
                TextLine(g, "复习顺序    " + rows.Count + " 词",
                    new Rectangle(left.X + Px(20), left.Top, left.Width - Px(135), Px(44)), Theme.MutedText, 14);
                TextLine(g, "建议时间", new Rectangle(left.Right - Px(116), left.Top, Px(94), Px(44)),
                    Theme.MutedText, 14, false, TextFormatFlags.Right);
                if (rows.Count == 0) DrawEmpty(g);
                if (showRules || rows.Count == 0) DrawRules(g);
                else if (queue.SelectedIndex >= 0 && queue.SelectedIndex < rows.Count)
                    DrawDetail(g, rows[queue.SelectedIndex]);

                TextLine(g, "本轮取前", new Rectangle(pad, begin.Top, Px(65), begin.Height), Theme.Text, 15);
                Box(g, new Rectangle(count.Left - Px(8), begin.Top + Px(3), count.Width + Px(16), begin.Height - Px(6)),
                    Px(9), ModernUI.CardRaised, Theme.Border);
                int questions = rows.Take((int)count.Value).Sum(x => x.Questions);
                TextLine(g, "词    ·    共 " + questions + " 题",
                    Rectangle.FromLTRB(count.Right + Px(19), begin.Top, back.Left - Px(5), begin.Bottom),
                    Theme.MutedText, 14);
            }

            private void DrawEmpty(Graphics g)
            {
                string title = "没有符合条件的词";
                string hint = "换个筛选条件，或选“全部”查看记录。";
                if (plan.Rows.Count == 0)
                {
                    title = "还没有可复习的词";
                    hint = plan.Unavailable == 0 ? "完成日常学习或自由练习后再来看看。" : "旧记录缺少释义或可填空的例句。";
                }
                else if (filter == Filter.Due)
                {
                    Item next = plan.Rows.Where(x => x.Mode == Mode).OrderBy(x => x.Due).FirstOrDefault();
                    title = "这个题型今天已无到期词";
                    hint = next == null ? "切换题型，查看其他复习建议。" :
                        "下次复习在 " + next.Due.ToString("yyyy 年 M 月 d 日") + "。";
                }
                int centre = left.Top + left.Height / 2;
                TextLine(g, title, new Rectangle(left.Left, centre - Px(28), left.Width, Px(32)),
                    Accent, 18, true, TextFormatFlags.HorizontalCenter);
                TextLine(g, hint, new Rectangle(left.Left, centre + Px(10), left.Width, Px(27)),
                    Theme.MutedText, 14, false, TextFormatFlags.HorizontalCenter);
            }

            private Rectangle Line(int top, int height)
            {
                return new Rectangle(right.Left + Px(20), right.Top + Px(top), right.Width - Px(40), Px(height));
            }

            private void DrawRules(Graphics g)
            {
                TextLine(g, "计算规则", Line(10, 34), Accent, 15, true);
                string days = string.Join("、", plan.Steps.Take(5)) + (plan.Steps.Length > 5 ? "…" : "");
                string[] lines = {
                    "只读本机的日常学习和练习记录。",
                    "词义和例句分开算，听写并入词义。",
                    "待订正优先，之后按到期日排序。",
                    "订正或重答正确后，隔天再练。",
                    "到期首答正确，按设置的正天数延长。",
                    "依次间隔 " + days + " 天",
                    "同日只算一轮，提前答对不改日期。",
                    "不计跳过和已掌握，不改日常计划。",
                    plan.Unavailable == 0 ? "两种题型都到期的词，首页只计一次。"
                        : "已略过 " + plan.Unavailable + " 组缺少出题材料的记录。"
                };
                int line = Math.Min(Px(39), (right.Height - Px(62)) / lines.Length);
                for (int i = 0; i < lines.Length; i++)
                    TextLine(g, lines[i], new Rectangle(right.X + Px(20), right.Y + Px(50) + i * line,
                        right.Width - Px(40), line), i == 5 ? Accent : i == 2 ? Warning : Theme.MutedText,
                        right.Width < Px(330) ? 13 : 14);
            }

            private void DrawDetail(Graphics g, Item item)
            {
                bool tight = right.Height < Px(345);
                bool open = item.Pending != 0;
                Color accent = open ? Warning : Accent;
                TextLine(g, "复习依据", Line(10, 34), Theme.MutedText, 14);
                TextLine(g, GameEngine.CleanEnglish(item.Word), Line(tight ? 47 : 60, 36), Theme.Text, 23, true);
                string gloss = PartOfSpeech.DisplayChinese(item.Word).Replace('\n', ' ').Replace('\r', ' ');
                TextLine(g, string.IsNullOrWhiteSpace(gloss) ? "本词有 " + item.Questions + " 道例句题" : gloss,
                    Line(tight ? 81 : 99, 25), Theme.MutedText, 14);
                int at = tight ? 111 : 146;
                TextLine(g, item.LastDay.ToString("yyyy-MM-dd") + "   ·   " + item.Source,
                    Line(at, 23), Theme.MutedText, 13);
                TextLine(g, item.Reason, Line(at + 24, 25), accent, 15, true);
                if (!tight)
                    TextLine(g, item.Pending != 0 && item.Errors == 0 ? "另有较早的例句未订正。"
                        : "这天作答 " + item.Tries + " 次，答错 " + item.Errors + " 次。",
                        Line(at + 54, 24), Theme.MutedText, 14);
                if (right.Height >= Px(400))
                {
                    Item other = plan.Rows.FirstOrDefault(x => x.Key == item.Key && x.Mode != item.Mode);
                    string label = item.Mode == "word" ? "例句填空" : "词义拼写";
                    TextLine(g, label + "    " + (other == null ? "暂无可用记录" : "建议 " + other.Due.ToString("yyyy-MM-dd") + " 复习"),
                        Line(247, 25), Theme.MutedText, 14);
                }

                int height = Px(tight ? 66 : 86);
                Rectangle date = new Rectangle(right.Left + Px(14), right.Bottom - height - Px(14), right.Width - Px(28), height);
                Color wash = ModernUI.Blend(ModernUI.Card, accent, .08f);
                Box(g, date, Px(12), wash, wash);
                TextLine(g, (item.Due < plan.Today ? "原到期日    " : "建议复习    ") + item.Due.ToString("yyyy-MM-dd"),
                    new Rectangle(date.X + Px(12), date.Top + Px(tight ? 6 : 12), date.Width - Px(24), Px(26)), accent, 16, true);
                string detail = open ? "尚未答对，建议现在订正。" :
                    item.Anchor.ToString("M 月 d 日") + " 起，间隔 " + item.Interval + " 天。";
                TextLine(g, detail, new Rectangle(date.X + Px(12), date.Bottom - Px(tight ? 32 : 40),
                    date.Width - Px(24), Px(25)), Theme.Text, 14);
            }
        }
    }
}
