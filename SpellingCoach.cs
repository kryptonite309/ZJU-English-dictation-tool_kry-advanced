using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // Read-only projection of submitted answers. Keep the original verdict even
    // when today's spelling rules or accepted answers have since changed.
    internal static class SpellingCoach
    {
        public static void Show(Form owner, StudyStore study, PracticeStore practice,
            NotebookStore notebooks, DataLoader loader, Action<List<WordEntry>, string> start)
        {
            DateTime now = DateTime.Now;
            List<WordEntry> words;
            string mode;
            using (var dialog = new CoachForm(Collect(study, practice, notebooks, loader, now), now, owner))
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                words = dialog.Chosen; mode = dialog.TrainingMode;
            }
            if (start != null && words != null && words.Count != 0) start(words, mode);
        }

        private const string Unknown = "记录不全", Empty = "留空", Same = "无可见差异";
        internal const string Pending = "待巩固", Fixed = "已改正", Mastered = "已掌握";

        // Invoke only after the normal validator reports a wrong answer.
        public static string Hint(string input, string expected, string mode, WordEntry word)
        {
            var d = Compare(input, expected, mode, word);
            return d.Kind == Unknown || d.Kind == Empty || d.Kind == Same ? "" : d.Kind + " · " + d.Note;
        }

        internal sealed class Difference
        {
            public string Actual, Expected, Kind, Note;
            public int Prefix, Suffix;
        }

        private static string Quote(string value)
        {
            if (value == " ") return "空格";
            if (value.Length > 26) value = value.Substring(0, char.IsHighSurrogate(value[22]) ? 22 : 23) + "…";
            return "“" + value + "”";
        }

        // Common edges expose the exact changed span without a quadratic edit
        // matrix. Only describe observable differences, including in long phrases.
        internal static Difference Compare(string input, string expected, string mode, WordEntry word)
        {
            var d = new Difference { Actual = DataLoader.Sanitize(input), Expected = DataLoader.Sanitize(expected) };
            string a = d.Actual.ToLowerInvariant(), b = d.Expected.ToLowerInvariant();
            if (input == null || b.Length == 0)
            {
                d.Kind = Unknown;
                d.Note = input == null ? "当时未保存作答原文，保留错答次数。" : "缺少当时的答案，无法确定需要填写的形式。";
                return d;
            }
            if (a.Length == 0)
            {
                d.Kind = Empty; d.Note = "这次提交了空答案。先回想完整拼写，再看提示。";
                return d;
            }
            if (StudyStore.NormalizeAnswer(a) == StudyStore.NormalizeAnswer(b))
            {
                d.Kind = Same; d.Note = "按原记录保留错答。忽略大小写和连续空格后，两段文字相同。";
                return d;
            }
            int p = 0, s = 0, limit = Math.Min(a.Length, b.Length);
            while (p < limit && a[p] == b[p]) p++;
            while (s < limit - p && a[a.Length - s - 1] == b[b.Length - s - 1]) s++;
            if (p > 0 && char.IsHighSurrogate(a[p - 1])) p--;
            if (s > 0 && char.IsLowSurrogate(a[a.Length - s])) s--;
            d.Prefix = p; d.Suffix = s;
            string before = d.Actual.Substring(p, a.Length - p - s);
            string after = d.Expected.Substring(p, b.Length - p - s);
            string pos = "第 " + (p + 1) + " 位";
            if (mode == "example" && StudyStore.NormalizeAnswer(a)
                == StudyStore.NormalizeAnswer(GameEngine.CleanEnglish(word)))
            {
                d.Kind = "例句词形";
                d.Note = "写成了词条原形。这个空要填" + Quote(d.Expected) + "。";
            }
            else if (string.Concat(a.Where(char.IsLetterOrDigit)) == string.Concat(b.Where(char.IsLetterOrDigit)))
            {
                d.Kind = "空格与标点";
                d.Note = before.Length == 0 ? pos + "漏了" + Quote(after) + "。"
                    : after.Length == 0 ? pos + "多了" + Quote(before) + "。"
                    : "从" + pos + "开始，核对空格、连字符或其他标点。";
            }
            else if (before.Length == 2 && after.Length == 2 && a[p] == b[p + 1] && a[p + 1] == b[p])
            {
                d.Kind = "顺序颠倒";
                d.Note = "第 " + (p + 1) + "、" + (p + 2) + " 位写反了，应为" + Quote(after) + "。";
            }
            else if (a.Contains(" ") && b.Contains(" ") && a.Split(' ').OrderBy(x => x, StringComparer.Ordinal)
                .SequenceEqual(b.Split(' ').OrderBy(x => x, StringComparer.Ordinal)))
            {
                d.Kind = "词序"; d.Note = "单词相同，排列不同。按原句的顺序再读一遍。";
            }
            else if (before.Length == 0 || after.Length == 0)
            {
                bool missing = before.Length == 0;
                string longer = missing ? b : a, change = missing ? after : before;
                bool repeated = change.Length == 1 && char.IsLetter(longer[p])
                    && ((p > 0 && longer[p - 1] == longer[p]) || (p + 1 < longer.Length && longer[p + 1] == longer[p]));
                d.Kind = repeated ? "双写字母" : missing ? "漏写" : "多写";
                d.Note = pos + (missing ? "漏写了" : "多写了") + Quote(change) + "。";
                if (repeated) d.Note += "留意连续相同字母的个数。";
            }
            else if (before.Length == 1 && after.Length == 1)
            {
                d.Kind = "字符替换"; d.Note = pos + "的" + Quote(before) + "应为" + Quote(after) + "。";
            }
            else
            {
                d.Kind = "片段差异"; d.Note = "从" + pos + "开始，把" + Quote(before) + "改为" + Quote(after) + "。";
            }
            return d;
        }

        internal sealed class Miss
        {
            public string Key, Source, Mode, Prompt;
            public WordEntry Word;
            public Difference Diff;
            public DateTime At, CorrectedAt;
            public bool Retry, IsMastered, HasExample;
            public bool Resolved { get { return CorrectedAt != DateTime.MinValue; } }
        }

        private static DateTime Local(DateTime value)
        {
            return LocalClock.At(value);
        }

        private sealed class Record
        {
            public WordEntry Word;
            public DateTime At;
            public string Mode, Source, Prompt, Input, Expected;
            public bool Correct, Retry;
            public string Target(string key)
            {
                if (string.IsNullOrWhiteSpace(Expected))
                    return string.IsNullOrWhiteSpace(Prompt) ? null
                        : key + "\u001fprompt\u001f" + StudyStore.NormalizeAnswer(Prompt);
                return key + "\u001f" + StudyStore.NormalizeAnswer(Expected);
            }
        }

        private static string ExampleAnswer(string answer, List<string> answers)
        {
            return !string.IsNullOrWhiteSpace(answer) ? answer :
                (answers ?? new List<string>()).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        }

        private static IEnumerable<Record> Daily(IEnumerable<StudyList> lists)
        {
            foreach (var list in lists)
            {
                if (list == null || list.history == null) continue;
                foreach (var t in list.history)
                {
                    if (t == null || t.skipped || t.mastered || t.word == null) continue;
                    yield return new Record { Word = t.word, At = Local(t.answeredAt),
                        Mode = t.mode, Correct = t.correct, Retry = t.replay || t.attempt > 1,
                        Input = t.submittedAnswer, Prompt = t.examplePrompt,
                        Expected = t.mode == "example" ? ExampleAnswer(t.exampleAnswer, t.exampleAnswers)
                            : GameEngine.CleanEnglish(t.word),
                        Source = list.kind == "new" ? "新学" : list.kind == "list_review" ? "列表复习"
                            : list.kind == "problem_review" ? "错题复习" : "日常学习" };
                }
            }
        }

        private static IEnumerable<Record> Practice(IEnumerable<PracticeAttempt> attempts,
            IEnumerable<PracticeSessionState> sessions)
        {
            var byId = new Dictionary<string, PracticeSessionState>();
            foreach (var s in sessions)
                if (s != null && !string.IsNullOrEmpty(s.id)) byId[s.id] = s;
            foreach (var a in attempts)
            {
                if (a == null) continue;
                PracticeSessionState session;
                byId.TryGetValue(a.sessionId ?? "", out session);
                var engine = session == null ? null : session.engine;
                int i = a.taskIndex;
                var saved = a.feedback;
                WordEntry word = saved == null ? null : saved.word;
                WordEntry indexed = engine != null && engine.deck != null && i >= 0 && i < engine.deck.Count
                    ? engine.deck[i] : null;
                string name = DataLoader.Sanitize(a.word);
                if (name.Length == 0) name = GameEngine.CleanEnglish(word);
                // A stale index cannot attach another word's example to an old attempt.
                if (name.Length == 0) continue;
                if (!string.Equals(name, GameEngine.CleanEnglish(indexed), StringComparison.OrdinalIgnoreCase))
                    indexed = null;
                if (!string.Equals(name, GameEngine.CleanEnglish(word), StringComparison.OrdinalIgnoreCase))
                    word = indexed ?? new WordEntry { english = name };
                var example = indexed != null && engine.examples != null && i < engine.examples.Count
                    ? engine.examples[i] : null;
                string mode = string.IsNullOrEmpty(a.mode) && saved != null ? saved.mode : a.mode;
                string expected = saved == null ? null : saved.answer;
                if (mode != "example" && string.IsNullOrWhiteSpace(expected))
                    expected = GameEngine.CleanEnglish(word);
                if (mode == "example" && example != null && string.IsNullOrWhiteSpace(expected))
                    expected = ExampleAnswer(example.answer, example.answers);
                string kind = session == null ? "" : session.kind;
                yield return new Record { Word = word, At = Local(a.answeredAt), Mode = mode,
                    Correct = a.correct, Retry = a.retry, Input = saved == null ? null : saved.input,
                    Expected = expected, Prompt = mode == "example" && example != null
                        && StudyStore.NormalizeAnswer(example.answer) == StudyStore.NormalizeAnswer(expected)
                            ? example.prompt : null,
                    Source = kind == "problem_free" ? "错题自由练习" : kind == "favorites" ? "收藏夹练习"
                        : kind == "free" ? "自由练习" : string.IsNullOrEmpty(kind) ? "练习" : "专项练习" };
            }
        }

        internal static List<Miss> Collect(StudyStore study, PracticeStore practice,
            NotebookStore notebooks, DataLoader loader, DateTime now)
        {
            return Build(study == null ? null : study.Lists, practice == null ? null : practice.AllAttempts,
                practice == null ? null : practice.AllSessions,
                notebooks == null ? null : notebooks.Records, loader, now);
        }

        internal static List<Miss> Build(IEnumerable<StudyList> lists, IEnumerable<PracticeAttempt> attempts,
            IEnumerable<PracticeSessionState> sessions, IEnumerable<NotebookRecord> records,
            DataLoader loader, DateTime now)
        {
            var history = Daily(lists ?? Enumerable.Empty<StudyList>()).Concat(
                Practice(attempts ?? Enumerable.Empty<PracticeAttempt>(), sessions ?? Enumerable.Empty<PracticeSessionState>()));
            var corrected = new Dictionary<string, DateTime>();
            var errors = new List<Miss>();
            var words = new Dictionary<string, HashSet<WordEntry>>();
            // Scan newest first. The nearest later correct answer resolves the same
            // saved target. A correct "run" cannot mark "running" or "ran" corrected.
            foreach (var r in history.Where(x => x.At.Year > 1 && x.At <= Local(now)).Reverse().OrderByDescending(x => x.At))
            {
                string key = DataLoader.WordKey(r.Word);
                if (key.Length == 0 || GameEngine.CleanEnglish(r.Word).Length == 0) continue;
                string target = r.Target(key);
                if (r.Correct)
                {
                    if (target != null) corrected[target] = r.At;
                    continue;
                }
                DateTime fixedAt = DateTime.MinValue;
                if (target != null) corrected.TryGetValue(target, out fixedAt);
                if (!words.ContainsKey(key)) words[key] = new HashSet<WordEntry>();
                words[key].Add(r.Word);
                string comparison = r.Expected;
                if (r.Mode != "example" && PhraseAnswers.IsPhrase(comparison)
                    && comparison.IndexOfAny(new[] { '/', '(' }) >= 0)
                    comparison = SpellingDifference.ClosestExpected(r.Input, PhraseAnswers.Expand(comparison));
                errors.Add(new Miss { Key = key, At = r.At, Source = r.Source, Retry = r.Retry,
                    Mode = r.Mode == "example" || r.Mode == "dictation" ? r.Mode : "word",
                    Prompt = r.Prompt, Diff = Compare(r.Input, comparison, r.Mode, r.Word), CorrectedAt = fixedAt });
            }
            var mastered = new HashSet<string>();
            foreach (var n in records ?? Enumerable.Empty<NotebookRecord>())
            {
                if (n == null || n.word == null) continue;
                string key = DataLoader.WordKey(n.word);
                if (!words.ContainsKey(key)) continue;
                if (n.notebook == Notebooks.Mastered) mastered.Add(key);
                words[key].Add(n.word);
            }
            // Load local vocabulary only to recover missing legacy definitions.
            // Read just the relevant vocabulary, without rebuilding the whole pool.
            var missing = new HashSet<string>(words.Where(x => !x.Value.Any(w =>
                !string.IsNullOrWhiteSpace(w.chinese))).Select(x => x.Key));
            if (loader != null && missing.Count != 0)
            {
                try
                {
                    foreach (string book in loader.GetAvailableBooks())
                    {
                        foreach (var w in loader.LoadWordList(book, loader.GetUnitsForBook(book)))
                        {
                            string key = DataLoader.WordKey(w);
                            if (!missing.Contains(key)) continue;
                            words[key].Add(w);
                            if (!string.IsNullOrWhiteSpace(w.chinese)) missing.Remove(key);
                        }
                        if (missing.Count == 0) break;
                    }
                }
                catch (IOException) { /* Archived answers remain usable without the book. */ }
                catch (UnauthorizedAccessException) { }
            }
            foreach (var group in errors.GroupBy(x => x.Key))
            {
                var word = DataLoader.MergeWordEntry(words[group.Key]);
                bool hasExample = ExampleCloze.First(word) != null;
                foreach (var error in group)
                {
                    error.Word = word; error.HasExample = hasExample;
                    error.IsMastered = mastered.Contains(group.Key);
                }
            }
            return errors;
        }

        internal sealed class Row
        {
            public List<Miss> Errors;
            public string Key { get { return Errors[0].Key; } }
            public WordEntry Word { get { return Errors[0].Word; } }
            public string Status;
            public int Days, Unresolved;
            public override string ToString() { return GameEngine.CleanEnglish(Word) + "，" + Status; }
            public int FocusRecord(string search)
            {
                string q = StudyStore.NormalizeAnswer(search);
                if (q.Length > 0 && !Key.Contains(q) && !StudyStore.NormalizeAnswer(Word.chinese).Contains(q))
                {
                    int match = Errors.FindIndex(e => StudyStore.NormalizeAnswer(e.Diff.Actual).Contains(q)
                        || StudyStore.NormalizeAnswer(e.Diff.Expected).Contains(q));
                    if (match >= 0) return match;
                }
                return Status == Pending ? Math.Max(0, Errors.FindIndex(e => !e.Resolved)) : 0;
            }
            public bool CanTrain(string mode)
            {
                return Status != Mastered && (mode == "example" ? Errors[0].HasExample
                    : !string.IsNullOrWhiteSpace(Word.chinese));
            }
        }

        internal static List<Row> Group(IEnumerable<Miss> errors, DateTime now, int days,
            string mode, string cause, string search)
        {
            DateTime since = days <= 0 ? DateTime.MinValue : StudyStore.StudyDay(Local(now)).AddDays(1 - days);
            string query = StudyStore.NormalizeAnswer(search);
            var rows = new List<Row>();
            foreach (var g in errors.Where(e => e != null && StudyStore.StudyDay(e.At) >= since
                && (string.IsNullOrEmpty(mode) || mode == e.Mode)
                && (string.IsNullOrEmpty(cause) || cause == e.Diff.Kind)).GroupBy(x => x.Key))
            {
                var list = g.OrderByDescending(x => x.At).ToList();
                if (query.Length != 0 && !g.Key.Contains(query)
                    && !StudyStore.NormalizeAnswer(list[0].Word.chinese).Contains(query)
                    && !list.Any(x => StudyStore.NormalizeAnswer(x.Diff.Actual).Contains(query)
                        || StudyStore.NormalizeAnswer(x.Diff.Expected).Contains(query))) continue;
                int pending = list.Count(x => !x.Resolved);
                rows.Add(new Row { Errors = list, Unresolved = pending,
                    Status = list[0].IsMastered ? Mastered : pending > 0 ? Pending : Fixed,
                    Days = list.Where(x => !x.Resolved).Select(x => StudyStore.StudyDay(x.At)).Distinct().Count() });
            }
            return rows.OrderBy(x => x.Status == Pending ? 0 : x.Status == Fixed ? 1 : 2)
                .ThenByDescending(x => x.Days).ThenByDescending(x => x.Unresolved)
                .ThenByDescending(x => x.Errors.Count).ThenByDescending(x => x.Errors[0].At)
                .ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
        }

        internal static List<WordEntry> Training(IEnumerable<Row> rows, ISet<string> selected, string mode)
        {
            bool manual = selected != null && selected.Count != 0;
            var eligible = rows.Where(row => row.CanTrain(mode)
                && (manual ? selected.Contains(row.Key) : row.Status == Pending));
            if (!manual) eligible = eligible.Take(10);
            return DataLoader.MergeWordEntries(eligible.Select(x => x.Word));
        }

        private static Color Accent { get { return UiPalette.Current.Accent; } }
        private static Color Warning { get { return UiPalette.Current.Warning; } }
        private const TextFormatFlags TextFlags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
            | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

        private static void DrawString(Graphics g, string text, Font font, Color color,
            Rectangle rect, bool right = false)
        {
            if (rect.Width > 0 && rect.Height > 0)
                TextRenderer.DrawText(g, text, font, rect, color,
                    TextFlags | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }

        private static void Box(Graphics g, Rectangle bounds, Color fill, Color edge, int radius)
        {
            if (bounds.Width < 4 || bounds.Height < 4) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = ModernUI.Round(bounds, radius))
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(edge))
            {
                g.FillPath(brush, path); g.DrawPath(pen, path);
            }
        }

        private sealed class CoachButton : Button
        {
            public bool Primary, Selected;
            public string Cause;
            public int Count, Total;
            private bool hover;
            public CoachButton()
            {
                FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
                DoubleBuffered = true; Cursor = Cursors.Hand;
                SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(Parent.BackColor);
                bool hot = Enabled && (hover || Focused);
                Color fill = Primary && Enabled ? (hot ? ModernUI.Blend(Accent, UiPalette.Current.OnAccent, .09f) : Accent)
                    : Selected ? UiPalette.Current.AccentSoft : hot ? ModernUI.MutedSurface
                    : Cause != null ? ModernUI.Card : ModernUI.CardRaised;
                var border = Focused ? Theme.Text : Selected ? Accent : Primary && Enabled ? fill : Theme.Border;
                var ink = !Enabled ? ModernUI.MutedSoft : Primary ? UiPalette.Current.OnAccent : Selected ? Accent : Theme.Text;
                Box(g, new Rectangle(1, 1, Width - 3, Height - 3), fill, border, Font.Height / 2);
                if (Focused && Primary) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5), ink, fill);
                if (Cause == null)
                {
                    TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, TextFlags | TextFormatFlags.HorizontalCenter);
                    return;
                }
                int pad = Font.Height * 3 / 4;
                var text = new Rectangle(pad, 0, Width - 2 * pad, Height * 3 / 4);
                string count = Count + " 次";
                DrawString(g, count, Font, Selected ? Accent : Warning, text, true);
                text.Width -= TextRenderer.MeasureText(g, count, Font).Width;
                DrawString(g, Cause, Font, ink, text);
                var line = new Rectangle(pad, Height * 71 / 100, Width - 2 * pad, Math.Max(3, Font.Height / 5));
                using (var brush = new SolidBrush(UiPalette.Current.Track)) g.FillRectangle(brush, line);
                line.Width = Math.Max(2, (int)(line.Width * (double)Count / Math.Max(1, Total)));
                using (var brush = new SolidBrush(Selected ? Accent : Warning)) g.FillRectangle(brush, line);
            }
        }

        // Preserve native ComboBox keyboard and screen reader behavior, while
        // drawing the closed picker and the menu in the same dark palette.
        private sealed class PickerBox : ComboBox
        {
            public PickerBox()
            {
                FlatStyle = FlatStyle.Flat;
                DrawMode = DrawMode.OwnerDrawFixed; BackColor = ModernUI.CardRaised;
                ForeColor = Theme.Text;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnSelectedIndexChanged(EventArgs e)
            { base.OnSelectedIndexChanged(e); Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(BackColor);
                using (var border = new Pen(Focused ? Accent : Theme.Border))
                    g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
                int x = Width - Height / 2, y = Height / 2, d = Math.Max(3, Height / 9);
                DrawString(g, GetItemText(SelectedItem), Font, ForeColor,
                    new Rectangle(Height / 3, 0, Width - Height * 4 / 3, Height));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(ModernUI.Muted, Math.Max(1.5f, Height / 22f)))
                    g.DrawLines(pen, new[] { new Point(x - d, y - d / 2),
                        new Point(x, y + d / 2), new Point(x + d, y - d / 2) });
            }
            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= Items.Count) return;
                bool active = (e.State & DrawItemState.Selected) != 0;
                using (var brush = new SolidBrush(active ? UiPalette.Current.AccentSoft : ModernUI.Card))
                    e.Graphics.FillRectangle(brush, e.Bounds);
                DrawString(e.Graphics, GetItemText(Items[e.Index]), Font, active ? Accent : Theme.Text,
                    Rectangle.Inflate(e.Bounds, -ItemHeight / 3, 0));
            }
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string subIds);

        private sealed class WordList : ListBox
        {
            public readonly HashSet<string> Checked = new HashSet<string>();
            public string Mode = "word";
            public Font Emphasis, Small;
            public Action SelectionEdited;
            public WordList()
            {
                AccessibleName = "错词列表，用上下键浏览，空格勾选";
                DrawMode = DrawMode.OwnerDrawFixed; IntegralHeight = false;
                BorderStyle = BorderStyle.None; BackColor = ModernUI.Card; ForeColor = Theme.Text;
            }
            public void Toggle()
            {
                var row = SelectedItem as Row;
                if (row == null || !row.CanTrain(Mode)) return;
                if (!Checked.Remove(row.Key)) Checked.Add(row.Key);
                Invalidate(); SelectionEdited();
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                var index = IndexFromPoint(e.Location);
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left && index >= 0 && index < Items.Count && e.Clicks == 1
                    && e.X <= ItemHeight * 3 / 4)
                {
                    SelectedIndex = index; Toggle();
                }
            }
            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                base.OnMouseDoubleClick(e);
                if (e.Button == MouseButtons.Left && IndexFromPoint(e.Location) >= 0 && e.X > ItemHeight * 3 / 4)
                    Toggle();
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space) { Toggle(); e.SuppressKeyPress = true; }
                else base.OnKeyDown(e);
            }
            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= Items.Count) return;
                var row = (Row)Items[e.Index]; var g = e.Graphics;
                bool active = (e.State & DrawItemState.Selected) != 0;
                bool check = Checked.Contains(row.Key), available = row.CanTrain(Mode);
                int h = ItemHeight, pad = h / 5, size = h * 26 / 100;
                var rect = e.Bounds;
                var bg = active ? UiPalette.Current.AccentSoft : ModernUI.Card;
                using (var brush = new SolidBrush(bg)) g.FillRectangle(brush, rect);
                if (active)
                    using (var brush = new SolidBrush(Accent))
                        g.FillRectangle(brush, rect.X, rect.Top + pad, Math.Max(2, h / 20), h - pad * 2);
                var tick = new Rectangle(rect.Left + pad, rect.Top + (h - size) / 2, size, size);
                Box(g, tick, check ? Accent : bg, check ? Accent : available ? ModernUI.Muted : Theme.Border, h / 15);
                if (check)
                    using (var pen = new Pen(UiPalette.Current.OnAccent, Math.Max(2f, h / 32f)))
                        g.DrawLines(pen, new[] {
                            new Point(tick.X + size / 5, tick.Y + size / 2),
                            new Point(tick.X + size * 2 / 5, tick.Y + size * 7 / 10),
                            new Point(tick.X + size * 4 / 5, tick.Y + size * 3 / 10) });
                var top = new Rectangle(tick.Right + pad, rect.Top + h / 12,
                    rect.Right - tick.Right - pad * 2, h * 45 / 100);
                var bottom = new Rectangle(top.X, rect.Top + h / 2, top.Width, h * 38 / 100);
                string state = row.Status;
                if (!available && row.Status != Mastered) state = Mode == "word" ? "缺释义" : "缺例句";
                DrawString(g, row.Errors.Count + " 次", Font, active ? Accent : Theme.Text, top, true);
                DrawString(g, state, Small, !available ? ModernUI.Muted : row.Status == Pending ? Warning : Accent, bottom, true);
                int reserved = Math.Max(h, TextRenderer.MeasureText(g, row.Errors.Count + " 次", Font).Width);
                top.Width -= reserved; bottom.Width -= reserved;
                DrawString(g, GameEngine.CleanEnglish(row.Word), Emphasis, Theme.Text, top);
                var recent = row.Errors[0];
                DrawString(g, recent.Diff.Kind + "  ·  " + recent.At.ToString("MM/dd")
                    + (bottom.Width < h * 3 ? "" : "  ·  " + ModeName(recent.Mode)), Small, ModernUI.Muted, bottom);
                using (var pen = new Pen(Theme.Border))
                    g.DrawLine(pen, top.X, rect.Bottom - 1, rect.Right - pad, rect.Bottom - 1);
            }
        }

        private static string ModeName(string mode)
        {
            return mode == "example" ? "例句填空" : mode == "dictation" ? "听写" : "看义拼写";
        }

        internal sealed class CoachForm : Form
        {
            private readonly List<Miss> errors;
            private readonly DateTime now;
            private readonly Panel board = new Panel();
            private readonly ToolTip tip = new ToolTip { AutoPopDelay = 14000 };
            private readonly WordList list = new WordList();
            private readonly TextBox search = new TextBox();
            private readonly RichTextBox detail = new RichTextBox();
            private readonly CoachButton[] bars = new CoachButton[4];
            private readonly PickerBox range, mode, status, cause, training;
            private readonly CoachButton all, clear, begin, earlier, later;
            private readonly Label title, summary, heading, empty, searchLabel, footer, keys;
            private readonly List<Font> fonts = new List<Font>();
            private Font small, normal, bold, large, marked, hero;
            private float scale;
            private Rectangle left, right;
            private List<Row> rows = new List<Row>();
            private List<string> causes = new List<string>();
            private List<Miss> pool = new List<Miss>();
            private int cursor;
            private bool updating, tight;
            public List<WordEntry> Chosen { get; private set; }
            public string TrainingMode { get { return training.SelectedIndex == 1 ? "example" : "word"; } }

            public CoachForm(List<Miss> history, DateTime opened, Form owner)
            {
                errors = history; now = opened; Text = "拼写复盘";
                StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
                BackColor = Theme.Background; ForeColor = Theme.Text;
                AutoScaleMode = AutoScaleMode.None; AutoScroll = true;
                ShowInTaskbar = owner == null; MinimizeBox = false;
                ModernUI.ApplyAppIcon(this);
                Controls.Add(board);
                board.BackColor = Theme.Background;
                board.Paint += delegate(object sender, PaintEventArgs e)
                {
                    Box(e.Graphics, left, ModernUI.Card, Theme.Border, P(14));
                    Box(e.Graphics, right, ModernUI.Card, Theme.Border, P(14));
                    if (search.Width > 0)
                        Box(e.Graphics, new Rectangle(search.Left - P(7), status.Top, search.Width + P(14),
                            status.Height), ModernUI.CardRaised, search.Focused ? Accent : Theme.Border, P(7));
                };
                title = Caption("拼写复盘", Theme.Text);
                summary = Caption("", Theme.MutedText);
                range = Picker("时间范围", "近 7 天", "近 30 天", "近 90 天", "全部时间");
                range.SelectedIndex = 1;
                mode = Picker("作答题型", "全部题型", "看义拼写", "听写", "例句填空");
                cause = Picker("按错因筛选", "全部错因");
                for (int i = 0; i < bars.Length; i++)
                {
                    bars[i] = AddButton("", delegate(object sender, EventArgs args)
                    {
                        int index = causes.IndexOf(((CoachButton)sender).Cause) + 1;
                        cause.SelectedIndex = cause.SelectedIndex == index ? 0 : index;
                    });
                }
                status = Picker("词条状态", "全部状态", Pending, Fixed, Mastered);
                searchLabel = Caption("搜索", ModernUI.Muted, true);
                search.BackColor = ModernUI.CardRaised; search.ForeColor = Theme.Text;
                search.BorderStyle = BorderStyle.None; search.AccessibleName = "搜索词条、释义或作答";
                search.GotFocus += delegate { board.Invalidate(); };
                search.LostFocus += delegate { board.Invalidate(); };
                board.Controls.Add(search);
                list.HandleCreated += delegate { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };
                detail.HandleCreated += delegate { SetWindowTheme(detail.Handle, "DarkMode_Explorer", null); };
                list.SelectionEdited = UpdateAction;
                board.Controls.Add(list);
                empty = Caption("", ModernUI.Muted, true);
                empty.TextAlign = ContentAlignment.MiddleCenter; empty.AutoEllipsis = false;
                heading = Caption("", Theme.Text, true);
                later = AddButton("较新", delegate { MoveRecord(-1); });
                earlier = AddButton("较早", delegate { MoveRecord(1); });
                detail.AccessibleName = "错答详情";
                detail.ReadOnly = true; detail.BorderStyle = BorderStyle.None;
                detail.BackColor = ModernUI.Card; detail.ForeColor = Theme.Text;
                detail.DetectUrls = false; detail.ScrollBars = RichTextBoxScrollBars.Vertical;
                board.Controls.Add(detail);
                all = AddButton("全选", delegate { SelectVisible(true); });
                clear = AddButton("清空", delegate { SelectVisible(false); });
                footer = Caption("", Theme.Text);
                keys = Caption("", ModernUI.Muted);
                training = Picker("专项练习题型", "看义拼写", "例句填空");
                begin = AddButton("开始练习", delegate { Start(); }); begin.Primary = true;
                tip.SetToolTip(range, "按本地学习日统计，每天 04:01 切换。");
                tip.SetToolTip(search, "可搜英文、中文释义、错答原文或例句答案。Ctrl+F 定位。");
                tip.SetToolTip(status, "同一词条的同一答案形式后来答对，即视为已改正。已掌握状态来自词本。");
                tip.SetToolTip(list, "点击勾选框或按空格选择。双击词条也能勾选。切换筛选仅保留可见词条。");
                tip.SetToolTip(training, "看义拼写需要中文释义，例句填空需要可用例句。已掌握的词只供查看。");
                tip.SetToolTip(all, "勾选当前筛选下可以练习的所有词条。");
                tip.SetToolTip(clear, "取消全部勾选，恢复自动推荐。");
                range.SelectedIndexChanged += delegate { RefreshView(true); };
                mode.SelectedIndexChanged += delegate { RefreshView(true); };
                cause.SelectedIndexChanged += delegate { RefreshView(false); };
                status.SelectedIndexChanged += delegate { RefreshView(false); };
                search.TextChanged += delegate { RefreshView(false); };
                training.SelectedIndexChanged += delegate { SyncSelection(); ShowDetail(); };
                list.SelectedIndexChanged += delegate
                {
                    if (updating) return;
                    var row = list.SelectedItem as Row;
                    cursor = row == null ? 0 : row.FocusRecord(search.Text);
                    ShowDetail();
                };
                using (Graphics g = owner == null ? Graphics.FromHwnd(IntPtr.Zero) : owner.CreateGraphics())
                    SetScale(g.DpiX);
                Rectangle work = owner == null ? Screen.FromPoint(Cursor.Position).WorkingArea : Screen.FromControl(owner).WorkingArea;
                ClientSize = new Size(Math.Max(320, Math.Min(P(1080), work.Width - P(56))),
                    Math.Max(280, Math.Min(P(724), work.Height - P(88))));
                MinimumSize = new Size(Math.Min(P(770), Width), Math.Min(P(536), Height));
                Resize += delegate { Place(); };
                RefreshView(true);
                Shown += delegate { if (list.Visible) list.Focus(); else range.Focus(); };
            }

            private int P(int size) { return (int)Math.Round(size * scale); }
            private Font MakeFont(int size, bool strong)
            {
                var font = new Font("Microsoft YaHei UI", P(size),
                    strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                fonts.Add(font); return font;
            }
            private void SetScale(float dpi)
            {
                var previousFonts = fonts.ToArray(); fonts.Clear();
                scale = Math.Max(1f, dpi / 96f);
                small = MakeFont(13, false); normal = MakeFont(14, false);
                bold = MakeFont(15, true); large = MakeFont(19, true); hero = MakeFont(26, true);
                marked = new Font(large, large.Style | FontStyle.Underline);
                fonts.Add(marked);
                board.Font = normal; list.Font = normal; list.Small = small;
                list.Emphasis = bold; list.ItemHeight = P(67);
                foreach (var p in new[] { range, mode, cause, status, training })
                {
                    p.Font = normal; p.ItemHeight = P(28); p.DropDownWidth = P(184);
                }
                title.Font = hero; summary.Font = normal; detail.Font = normal;
                search.Font = normal; heading.Font = bold;
                begin.Font = bold; keys.Font = small;
                foreach (var b in bars) b.Font = bold;
                foreach (var old in previousFonts) old.Dispose();
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x02E0 && scale > 0) // WM_DPICHANGED
                {
                    int dpi = (int)(m.WParam.ToInt64() & 0xffff);
                    if (dpi > 0 && Math.Abs(scale * 96 - dpi) > 0.1)
                    {
                        SetScale(dpi); Place(); ShowDetail();
                    }
                }
            }

            private Label Caption(string text, Color ink, bool card = false)
            {
                var label = new Label { Text = text, BackColor = card ? ModernUI.Card : Theme.Background,
                    ForeColor = ink, AutoEllipsis = true, UseMnemonic = false,
                    TextAlign = ContentAlignment.MiddleLeft };
                board.Controls.Add(label); return label;
            }

            private PickerBox Picker(string name, params string[] items)
            {
                var picker = new PickerBox { AccessibleName = name,
                    DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 14 };
                picker.Items.AddRange(items); picker.SelectedIndex = 0;
                board.Controls.Add(picker); return picker;
            }

            private CoachButton AddButton(string label, EventHandler action)
            {
                var b = new CoachButton { Text = label };
                b.Click += action; board.Controls.Add(b); return b;
            }

            private void Place()
            {
                if (scale <= 0 || WindowState == FormWindowState.Minimized || IsDisposed) return;
                int w = Math.Max(P(730), ClientSize.Width), h = Math.Max(P(474), ClientSize.Height);
                board.SuspendLayout(); board.Size = new Size(w, h);
                int edge = w >= P(900) ? P(28) : P(16), gap = P(12), gutter = P(16);
                int content = w - edge * 2;
                bool compact = h < P(585);
                int head = compact ? P(10) : P(20);
                title.SetBounds(edge, head, P(180), P(40));
                int end = w - edge;
                cause.SetBounds(end - P(168), head + P(4), P(168), P(34));
                mode.SetBounds(cause.Left - P(128), head + P(4), P(118), P(34));
                range.SetBounds(mode.Left - P(126), head + P(4), P(116), P(34));
                summary.SetBounds(edge, title.Bottom + P(3), content, P(24));
                int top = summary.Bottom + (compact ? P(8) : P(14));
                int visible = bars.Count(b => b.Cause != null);
                int width = (content + gap) / Math.Max(1, visible);
                for (int i = 0; i < bars.Length; i++)
                {
                    var b = bars[i]; b.Visible = !compact && b.Cause != null;
                    if (!compact && b.Cause != null)
                        b.SetBounds(edge + i * width, top,
                            i == visible - 1 ? content - i * width : width - gap, P(66));
                }
                if (!compact && visible != 0) top += P(82);
                int height = h - top - (compact ? P(70) : P(90));
                left = new Rectangle(edge, top, (content - gutter) * 46 / 100, height);
                right = new Rectangle(left.Right + gutter, top, end - left.Right - gutter, height);
                status.SetBounds(left.Left + P(14), top + P(14), P(112), P(32));
                searchLabel.SetBounds(status.Right + P(12), status.Top, P(44), status.Height);
                search.SetBounds(searchLabel.Right + P(6), status.Top + (status.Height - search.PreferredHeight) / 2,
                    left.Right - searchLabel.Right - P(29), search.PreferredHeight);
                list.SetBounds(left.Left + P(5), top + P(60), left.Width - P(10), height - P(72));
                empty.Bounds = Rectangle.Inflate(list.Bounds, -P(16), -P(12));
                earlier.SetBounds(right.Right - P(80), top + P(13), P(64), P(35));
                later.SetBounds(earlier.Left - P(70), earlier.Top, P(64), P(35));
                heading.SetBounds(right.Left + P(20), earlier.Top, later.Left - right.Left - P(26), earlier.Height);
                detail.SetBounds(right.Left + P(20), top + P(59), right.Width - P(40), height - P(75));
                int foot = left.Bottom + (compact ? P(12) : P(20));
                all.SetBounds(edge, foot, P(68), P(43));
                clear.SetBounds(all.Right + P(6), foot, all.Width, all.Height);
                begin.SetBounds(end - P(186), foot, P(186), P(44));
                training.SetBounds(begin.Left - P(138), foot + (begin.Height - training.Height) / 2, P(124), P(34));
                footer.SetBounds(clear.Right + gap, foot, training.Left - clear.Right - gap * 2, P(22));
                keys.SetBounds(footer.Left, foot + P(23), footer.Width, P(22));
                keys.Text = keys.Width > P(380) ? "空格 勾选    ← → 翻看错答    Ctrl+Enter 开始    Esc 关闭"
                    : "空格 勾选    Ctrl+Enter 开始";
                board.ResumeLayout(false); board.Invalidate();
                bool previousTight = tight;
                tight = detail.Height < P(360);
                if (tight != previousTight && !updating) ShowDetail();
            }

            private void RefreshView(bool reset)
            {
                if (updating) return;
                updating = true;
                var previous = list.SelectedItem as Row;
                if (reset)
                {
                    string[] modes = { "", "word", "dictation", "example" };
                    int days = new[] { 7, 30, 90, 0 }[range.SelectedIndex];
                    string filter = modes[mode.SelectedIndex];
                    var first = days == 0 ? DateTime.MinValue : StudyStore.StudyDay(now).AddDays(1 - days);
                    pool = errors.Where(x => StudyStore.StudyDay(x.At) >= first
                        && (filter.Length == 0 || filter == x.Mode)).ToList();
                    int distinct = pool.Select(x => x.Key).Distinct().Count();
                    summary.Text = "日常与练习合计    " + distinct + " 个错词    ·    " + pool.Count
                        + " 次错答    ·    含 " + pool.Count(x => x.Retry) + " 次重试错答";
                    var counts = pool.GroupBy(x => x.Diff.Kind).OrderByDescending(g => g.Count())
                        .ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
                    causes = counts.Select(g => g.Key).ToList();
                    cause.Items.Clear(); cause.Items.Add("全部错因");
                    foreach (var g in counts) cause.Items.Add(g.Key + "  " + g.Count() + " 次");
                    cause.SelectedIndex = 0;
                    for (int i = 0; i < bars.Length; i++)
                    {
                        var bar = bars[i];
                        bar.Cause = i < counts.Count ? counts[i].Key : null;
                        bar.Count = i < counts.Count ? counts[i].Count() : 0;
                        bar.Total = pool.Count;
                        bar.AccessibleName = bar.Cause + "，" + bar.Count + " 次，点击筛选";
                        tip.SetToolTip(bar, bar.Cause + "出现 " + bar.Count + " 次。再次点击取消筛选。");
                    }
                }
                string currentCause = cause.SelectedIndex > 0 ? causes[cause.SelectedIndex - 1] : null;
                foreach (var bar in bars)
                {
                    bar.Selected = currentCause != null && currentCause == bar.Cause;
                    bar.Invalidate();
                }
                rows = Group(pool, now, 0, null, currentCause, search.Text);
                if (status.SelectedIndex > 0) rows = rows.Where(x => x.Status == (string)status.SelectedItem).ToList();
                list.BeginUpdate(); list.Items.Clear();
                foreach (var row in rows) list.Items.Add(row);
                if (rows.Count > 0)
                    list.SelectedIndex = previous == null ? 0 : Math.Max(0, rows.FindIndex(x => x.Key == previous.Key));
                list.EndUpdate();
                list.Visible = rows.Count != 0; empty.Visible = rows.Count == 0;
                empty.Text = pool.Count == 0 ? "这个范围内没有错答记录" : "没有符合筛选条件的词条";
                var current = list.SelectedItem as Row;
                cursor = current == null ? 0 : current.FocusRecord(search.Text); updating = false;
                Place(); SyncSelection(); ShowDetail();
            }

            private void SyncSelection()
            {
                list.Mode = TrainingMode;
                list.Checked.IntersectWith(rows.Where(x => x.CanTrain(TrainingMode)).Select(x => x.Key));
                list.Invalidate(); UpdateAction();
            }

            private void SelectVisible(bool select)
            {
                list.Checked.Clear();
                if (select) list.Checked.UnionWith(rows.Where(x => x.CanTrain(TrainingMode)).Select(x => x.Key));
                list.Invalidate(); UpdateAction();
            }

            private void UpdateAction()
            {
                bool manual = list.Checked.Count != 0;
                int eligible = rows.Count(x => x.CanTrain(TrainingMode));
                int count = manual ? list.Checked.Count : Math.Min(10,
                    rows.Count(x => x.Status == Pending && x.CanTrain(TrainingMode)));
                all.Enabled = eligible > list.Checked.Count;
                clear.Enabled = manual; begin.Enabled = count > 0;
                begin.Text = count == 0 ? "开始专项练习"
                    : (manual ? "练习已选" : "练习推荐") + "  ·  " + count + " 词";
                footer.Text = "显示 " + rows.Count + " 词    ·    " + (manual ? "已选 " + count + " 词"
                    : count > 0 ? "优先练反复错的词" : eligible != 0 ? "可勾选再练"
                    : rows.Count == 0 ? "暂无可练词条" : "当前题型无可练词条");
                tip.SetToolTip(begin, manual ? "仅练已勾选的词条。" :
                    "推荐最多 10 个待巩固词条。先看未改正错答分布的天数，再看次数和最近错答时间。");
                tip.SetToolTip(footer, footer.Text);
            }

            private void MoveRecord(int change)
            {
                var row = list.SelectedItem as Row;
                if (row == null || cursor + change < 0 || cursor + change >= row.Errors.Count) return;
                cursor += change; ShowDetail();
            }

            private void Write(string value, Font font, Color color)
            {
                if (string.IsNullOrEmpty(value)) return;
                detail.SelectionStart = detail.TextLength; detail.SelectionLength = 0;
                detail.SelectionFont = font; detail.SelectionColor = color;
                detail.AppendText(value);
            }

            private void Answer(string label, string value, Difference diff, Color highlight)
            {
                Write(label + "   ", small, ModernUI.Muted);
                if (value.Length == 0)
                    Write(diff.Kind == Empty ? "（留空）" : "（未保存）", normal, ModernUI.Muted);
                else
                {
                    int p = diff.Prefix, s = diff.Suffix;
                    Write(value.Substring(0, p), large, Theme.Text);
                    Write(value.Substring(p, value.Length - p - s), UiPalette.Current.Monochrome ? marked : large, highlight);
                    Write(value.Substring(value.Length - s), large, Theme.Text);
                }
                Write("\n", normal, Theme.Text);
            }

            private void ShowDetail()
            {
                var row = list.SelectedItem as Row;
                later.Enabled = row != null && cursor > 0;
                earlier.Enabled = row != null && cursor + 1 < row.Errors.Count;
                detail.Clear();
                if (row == null)
                {
                    heading.Text = "复盘说明";
                    Write(errors.Count == 0 ? "还没有错答记录\n" : "换个范围看看\n", large, Accent);
                    Write(errors.Count == 0 ? "\n提交作答后，可以在这里对照原文和答案，按错因挑词练习。"
                        : "\n试试扩大时间范围、切换题型或清空搜索内容。", normal, Theme.Text);
                    Write("\n\n这里只读取本地保存的作答。跳过的题目和标记掌握的操作不计入错答。", normal, ModernUI.Muted);
                }
                else
                {
                    var e = row.Errors[cursor];
                    string gap = tight ? "" : "\n";
                    heading.Text = "错答详情    " + (cursor + 1) + " / " + row.Errors.Count;
                    Write(GameEngine.CleanEnglish(row.Word) + "\n", hero, Theme.Text);
                    string meaning = PartOfSpeech.DisplayChinese(row.Word);
                    if (!string.IsNullOrWhiteSpace(meaning)) Write(meaning + "\n", normal, ModernUI.Muted);
                    Write(e.At.ToString("yyyy/MM/dd HH:mm") + "   ·   " + e.Source + "   ·   "
                        + ModeName(e.Mode) + (e.Retry ? "（重试）" : "") + "\n", small, ModernUI.Muted);
                    if (!string.IsNullOrWhiteSpace(e.Prompt)) Write(gap + e.Prompt + "\n", normal, Theme.Text);
                    Write(gap, small, Theme.Text);
                    Answer("你的作答", e.Diff.Actual, e.Diff, Warning);
                    Answer("本题答案", e.Diff.Expected, e.Diff, Accent);
                    int repeated = row.Errors.Count(x => x.Diff.Actual.Equals(e.Diff.Actual,
                        StringComparison.OrdinalIgnoreCase) && x.Diff.Expected.Equals(e.Diff.Expected,
                        StringComparison.OrdinalIgnoreCase));
                    if (repeated > 1 && e.Diff.Actual.Length != 0 && e.Diff.Expected.Length != 0)
                        Write("同一答案写成这样 " + repeated + " 次。\n", small, ModernUI.Muted);
                    Write(gap + e.Diff.Kind + "    ", bold, Warning);
                    Write(e.Diff.Note + "\n", normal, Theme.Text);
                    if (e.Resolved) Write(gap + "已改正    " + e.CorrectedAt.ToString("yyyy/MM/dd HH:mm")
                        + " 答对了同一形式。\n", normal, Accent);
                    else if (e.IsMastered) Write(gap + "词本中已标为掌握，仅保留记录。\n", normal, ModernUI.Muted);
                    else Write(gap + "待巩固    此后还没有答对这一形式的记录。\n", normal, ModernUI.Muted);
                    if (row.Status != Mastered && !row.CanTrain(TrainingMode))
                        Write(TrainingMode == "word" ? "缺少中文释义，暂不能看义拼写。"
                            : "没有可用的填空例句，试试切换为看义拼写。", small, ModernUI.Muted);
                }
                detail.Select(0, 0); detail.ScrollToCaret();
            }

            private void Start()
            {
                Chosen = Training(rows, list.Checked, TrainingMode);
                if (Chosen.Count != 0) DialogResult = DialogResult.OK;
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys key)
            {
                if (new[] { range, mode, cause, status, training }.Any(x => x.DroppedDown))
                    return base.ProcessCmdKey(ref msg, key);
                if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
                if (key == (Keys.Control | Keys.Enter)) { if (begin.Enabled) Start(); return true; }
                if (key == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
                if (search.Focused && (key == Keys.Enter || key == Keys.Down))
                { if (list.Visible) list.Focus(); return true; }
                if (list.Focused)
                {
                    if (key == (Keys.Control | Keys.A)) { SelectVisible(true); return true; }
                    if (key == (Keys.Control | Keys.D)) { SelectVisible(false); return true; }
                    if (key == Keys.Left || key == Keys.Right)
                    { MoveRecord(key == Keys.Left ? -1 : 1); return true; }
                }
                return base.ProcessCmdKey(ref msg, key);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) tip.Dispose();
                base.Dispose(disposing);
                if (disposing)
                {
                    foreach (var font in fonts) font.Dispose();
                    fonts.Clear();
                }
            }
        }
    }
}
