using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class QuotaForm : Form
    {
        private readonly StudyStore store;
        private readonly Dictionary<string, NumericUpDown> inputs = new Dictionary<string, NumericUpDown>();
        private readonly CheckBox remember;
        public Dictionary<string, int> Quotas { get; private set; }

        public QuotaForm(StudyStore study, DataLoader loader)
        {
            ModernUI.ApplyAppIcon(this);
            store = study;
            Text = "抽取今日新词";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(680, 300 + loader.GetAvailableBooks().Count * 52);
            MinimumSize = new Size(560, 300);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            AutoScroll = true;
            Dictionary<string, int> remaining = store.AvailableCounts();
            bool hasDefaultQuotas = store.Settings.defaultBookCounts != null
                && store.Settings.defaultBookCounts.Values.Sum() > 0;
            int y = 20;
            Label intro = new Label { Text = "按书本分配数量；不足时只抽实际余量，不跨书补足。",
                Location = new Point(24, y), Width = 620, Height = 40 };
            Controls.Add(intro);
            y += 48;
            bool first = true;
            foreach (string book in loader.GetAvailableBooks())
            {
                int available = remaining.ContainsKey(book) ? remaining[book] : 0;
                string description = book + "    未提取 " + available;
                int labelHeight = Math.Max(36, TextRenderer.MeasureText(description,
                    Theme.UiFont, new Size(400, int.MaxValue), TextFormatFlags.WordBreak).Height + 6);
                Label label = new Label { Text = description,
                    Location = new Point(24, y + 4), Width = 400, Height = labelHeight };
                NumericUpDown input = new NumericUpDown
                {
                    Location = new Point(455, y + 4), Width = 145, Minimum = 0, Maximum = 10000,
                    Value = hasDefaultQuotas && store.Settings.defaultBookCounts.ContainsKey(book)
                        ? Math.Min(10000, Math.Max(0, store.Settings.defaultBookCounts[book]))
                        : first ? Math.Min(10000, Math.Max(0, store.Settings.newCount)) : 0
                };
                first = false;
                inputs.Add(book, input);
                Controls.Add(label);
                Controls.Add(input);
                y += Math.Max(52, labelHeight + 10);
            }
            remember = new CheckBox { Text = "记住本次配额作为默认", Location = new Point(24, y), Width = 320,
                Height = 34, Checked = true };
            Controls.Add(remember);
            y += 45;
            Button accept = new ModernButton { Text = "开始新学", Location = new Point(455, y), Width = 145,
                Height = 44, DialogResult = DialogResult.None };
            accept.Click += delegate
            {
                Quotas = inputs.ToDictionary(x => x.Key, x => (int)x.Value.Value);
                if (Quotas.Values.Sum() <= 0)
                {
                    MessageBox.Show(this, "请至少选择一个单词。", "抽取数量");
                    return;
                }
                if (remember.Checked)
                {
                    store.Settings.defaultBookCounts = new Dictionary<string, int>(Quotas);
                    store.SaveSettings();
                }
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(accept);
            Rectangle workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(680, workArea.Width - 72),
                Math.Min(Math.Max(300, y + 65), workArea.Height - 96));
            Theme.Apply(this);
        }
    }

    internal sealed class ListReviewSelectionForm : Form
    {
        private sealed class ListChoice
        {
            public StudyList List { get; set; }
            public override string ToString()
            {
                string kind = List.kind == "new" ? "新学列表" : "历史复习列表";
                string date = List.createdAt == DateTime.MinValue
                    ? List.studyDate : List.createdAt.ToString("yyyy-MM-dd HH:mm");
                int count = List.items == null ? 0 : List.items.Count(x => x != null && !x.released);
                return date + "    " + kind + "    " + count + " 词    #" + List.id;
            }
        }

        private readonly ListBox available = new ListBox();
        private readonly ListBox selected = new ListBox();
        private readonly Label summary = new Label();
        private readonly Dictionary<string, ListChoice> choices;
        private readonly List<string> availableSelectionOrder = new List<string>();

        public bool UseAutomatic { get; private set; }
        public List<string> SelectedIds { get; private set; }

        public ListReviewSelectionForm(StudyStore store)
        {
            ModernUI.ApplyAppIcon(this);
            Text = "选择历史列表";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = ModernUI.FitWindow(980, 620);
            MinimumSize = new Size(820, 520);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            SelectedIds = new List<string>();
            choices = store.ReviewableLists().Select(x => new ListChoice { List = x })
                .ToDictionary(x => x.List.id, StringComparer.OrdinalIgnoreCase);

            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill,
                Padding = new Padding(22), ColumnCount = 3, RowCount = 4,
                BackColor = Theme.Background };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            Controls.Add(root);

            Label availableTitle = new Label { Text = "可选择的历史列表",
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Theme.UiFont, FontStyle.Bold) };
            Label selectedTitle = new Label { Text = "已选顺序（最先选择的最先复习）",
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Theme.UiFont, FontStyle.Bold) };
            root.Controls.Add(availableTitle, 0, 0);
            root.Controls.Add(selectedTitle, 2, 0);

            ConfigureList(available);
            ConfigureList(selected);
            foreach (ListChoice choice in choices.Values.OrderByDescending(x => x.List.createdAt))
                available.Items.Add(choice);
            available.SelectedIndexChanged += delegate
            {
                HashSet<string> current = new HashSet<string>(available.SelectedItems
                    .Cast<ListChoice>().Select(x => x.List.id), StringComparer.OrdinalIgnoreCase);
                availableSelectionOrder.RemoveAll(x => !current.Contains(x));
                foreach (ListChoice choice in available.SelectedItems.Cast<ListChoice>())
                    if (!availableSelectionOrder.Contains(choice.List.id,
                        StringComparer.OrdinalIgnoreCase))
                        availableSelectionOrder.Add(choice.List.id);
            };
            root.Controls.Add(available, 0, 1);
            root.Controls.Add(selected, 2, 1);

            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown, WrapContents = false,
                Padding = new Padding(8, 32, 8, 8), BackColor = Theme.Background };
            Button add = new ModernButton { Text = "添加 →", Width = 94, Height = 42 };
            Button remove = new ModernButton { Text = "← 移除", Width = 94, Height = 42 };
            add.Click += delegate { AddSelection(); };
            remove.Click += delegate { RemoveSelection(); };
            actions.Controls.Add(add);
            actions.Controls.Add(remove);
            root.Controls.Add(actions, 1, 1);
            available.DoubleClick += delegate { AddSelection(); };
            selected.DoubleClick += delegate { RemoveSelection(); };

            summary.Dock = DockStyle.Fill;
            summary.TextAlign = ContentAlignment.MiddleLeft;
            root.Controls.Add(summary, 0, 2);
            root.SetColumnSpan(summary, 2);
            Button clear = new ModernButton { Text = "清空已选列表", Dock = DockStyle.Fill,
                Height = 42, Subtle = true, Margin = new Padding(8, 6, 0, 6) };
            clear.Click += delegate { selected.Items.Clear(); UpdateSummary(); };
            root.Controls.Add(clear, 2, 2);

            FlowLayoutPanel footer = new FlowLayoutPanel { Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
                BackColor = Theme.Background };
            Button manual = new ModernButton { Text = "按已选顺序开始", Width = 190, Height = 44 };
            Button automatic = new ModernButton { Text = "按默认规则开始", Width = 170,
                Height = 44, Subtle = true };
            Button cancel = new ModernButton { Text = "取消", Width = 110,
                Height = 44, Subtle = true, DialogResult = DialogResult.Cancel };
            manual.Click += delegate
            {
                SelectedIds = selected.Items.Cast<ListChoice>().Select(x => x.List.id).ToList();
                if (SelectedIds.Count == 0)
                {
                    MessageBox.Show(this, "请至少选择一份历史列表，或使用默认规则开始。",
                        "选择历史列表", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                UseAutomatic = false;
                DialogResult = DialogResult.OK;
                Close();
            };
            automatic.Click += delegate
            {
                UseAutomatic = true;
                SelectedIds.Clear();
                DialogResult = DialogResult.OK;
                Close();
            };
            footer.Controls.Add(manual);
            footer.Controls.Add(automatic);
            footer.Controls.Add(cancel);
            root.Controls.Add(footer, 0, 3);
            root.SetColumnSpan(footer, 3);

            AcceptButton = manual;
            CancelButton = cancel;
            UpdateSummary();
            Theme.Apply(this);
        }

        private static void ConfigureList(ListBox list)
        {
            list.Dock = DockStyle.Fill;
            list.IntegralHeight = false;
            list.SelectionMode = SelectionMode.MultiExtended;
            list.BackColor = ModernUI.Card;
            list.ForeColor = Theme.Text;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.HorizontalScrollbar = true;
        }

        private void AddSelection()
        {
            List<ListChoice> additions = availableSelectionOrder.Where(choices.ContainsKey)
                .Select(x => choices[x]).ToList();
            foreach (ListChoice choice in available.SelectedItems.Cast<ListChoice>())
                if (!additions.Any(x => string.Equals(x.List.id, choice.List.id,
                    StringComparison.OrdinalIgnoreCase))) additions.Add(choice);
            foreach (ListChoice choice in additions)
                if (!selected.Items.Cast<ListChoice>().Any(x =>
                    string.Equals(x.List.id, choice.List.id, StringComparison.OrdinalIgnoreCase)))
                    selected.Items.Add(choice);
            available.ClearSelected();
            availableSelectionOrder.Clear();
            UpdateSummary();
        }

        private void RemoveSelection()
        {
            foreach (ListChoice choice in selected.SelectedItems.Cast<ListChoice>().ToList())
                selected.Items.Remove(choice);
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            HashSet<string> words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ListChoice choice in selected.Items.Cast<ListChoice>())
                foreach (StudyItem item in choice.List.items ?? new List<StudyItem>())
                    if (item != null && item.word != null && !item.released)
                        words.Add(DataLoader.WordKey(item.word));
            summary.Text = "已选 " + selected.Items.Count + " 份列表，去重后 "
                + words.Count + " 个单词。重复单词保留第一次出现的位置。";
        }
    }

    internal sealed class StudySessionForm : Form
    {
        private readonly StudyStore store;
        private readonly NotebookStore notebooks;
        private readonly AppearanceStore appearance;
        private readonly PronunciationSettings pronunciationSettings;
        private readonly WordPronouncer pronouncer;
        private readonly Func<bool> manualBackup;
        private readonly string openedListId;
        private readonly Timer rolloverTimer;
        private readonly Label heading;
        private readonly StyledCanvas display;
        private readonly TextBox answer;
        private readonly AnswerBar answerBar;
        private readonly Button previous;
        private readonly Button advance;
        private readonly Button master;
        private readonly Button undo;
        private readonly Button backup;
        private readonly Button replay;
        private readonly Button pause;
        private readonly Button favorite;
        private readonly ToolTip favoriteTip = new ToolTip();
        private readonly FavoriteShortcutFilter favoriteShortcuts;
        private readonly ModernProgressBar progress;
        private readonly LearningLedger ledger;
        private readonly Label timerLabel;
        private readonly PauseOverlay pauseOverlay;
        private readonly LearningTimer learningTimer;
        private WordEntry shown;
        private string shownMode;
        private int lastAutoSpokenCursor = -1;
        private string lastAutoSpokenListId;
        private bool speechWarningShown;
        private int previewReviewIndex = -1;
        private int quizReviewIndex = -1;
        private StudyTask stagedTask;
        private string reviewDraft = string.Empty;
        private string LiveDraft { get { return quizReviewIndex >= 0 ? reviewDraft : answer.Text; } }
        private StudyTask lastAutoSpokenTask;
        private int exampleRevealStage;
        private bool isPaused;
        private AnswerFeedback feedback;
        private SessionSummaryView summaryView;
        private StudyList OpenedList { get { return store.Lists.FirstOrDefault(x => x.id == openedListId); } }
        internal string VisibleText { get { return display.ContentText; } }
        internal void RevealExampleForPreview()
        {
            if (!IsExampleQuizActive()) return;
            bool firstLetter = store.Settings.exampleFirstLetterHints;
            if (ExampleRevealFlow.ReadyToSubmit(exampleRevealStage, firstLetter)) return;
            exampleRevealStage = ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter);
            ShowStep();
            if (ExampleRevealFlow.ShowsMeaning(exampleRevealStage, firstLetter)) display.ScrollToBottom();
            else display.KeepScrollPosition();
        }

        public StudySessionForm(StudyStore study, NotebookStore notebookStore,
            Func<bool> backupAction, AppearanceStore appearanceStore)
            : this(study, notebookStore, backupAction, appearanceStore, new LearningLedger(study, null)) { }

        public StudySessionForm(StudyStore study, NotebookStore notebookStore,
            Func<bool> backupAction, AppearanceStore appearanceStore, LearningLedger goals)
        {
            ModernUI.ApplyAppIcon(this);
            ledger = goals;
            store = study;
            notebooks = notebookStore;
            manualBackup = backupAction;
            appearance = appearanceStore;
            pronunciationSettings = new PronunciationStore(AppPaths.FindProjectRoot()).Settings;
            pronouncer = new WordPronouncer(pronunciationSettings, this, SpeechUnavailable);
            openedListId = study.Active == null ? null : study.Active.id;
            StudyList restored = study.Active;
            feedback = restored == null ? null : restored.feedback;
            if (restored != null)
            {
                previewReviewIndex = restored.pausedPreviewReviewIndex;
                quizReviewIndex = restored.pausedQuizReviewIndex;
                exampleRevealStage = restored.pausedRevealStage;
                isPaused = restored.paused;
            }
            Text = UpdateService.IsolatedPreview ? "每日学习  " + UpdateService.DisplayVersion : "每日学习";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = ModernUI.FitWindow(1280, 820);
            MinimumSize = new Size(1000, 650);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (store.Active != null && store.Active.phase == "preview"
                    && e.KeyData == (Keys)store.Settings.previewKey)
                {
                    e.SuppressKeyPress = true;
                    Advance();
                }
            };

            TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill,
                Padding = new Padding(20), ColumnCount = 1, RowCount = 5 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            Controls.Add(layout);
            heading = new Label();
            timerLabel = new Label();
            layout.Controls.Add(PracticeHeader.Build(heading, timerLabel), 0, 0);
            ModernCard displayCard = new ModernCard { Dock = DockStyle.Fill,
                Padding = new Padding(14), Margin = new Padding(0, 0, 0, 10) };
            display = new StyledCanvas { Dock = DockStyle.Fill,
                BackColor = Theme.Background, ForeColor = Theme.Text };
            display.PrepareMastery(store.Settings.reduceMotion, delegate { return shown; });
            displayCard.Controls.Add(display);
            layout.Controls.Add(displayCard, 0, 1);
            answer = new TextBox { Dock = DockStyle.Fill, Font = Theme.LogFont,
                AutoSize = false,
                Margin = new Padding(0, 8, 0, 8) };
            answer.TextChanged += delegate { if (answer.TextLength > 0) display.DismissMastery(); };
            answer.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                if (store.Active != null && store.Active.phase == "preview") Advance();
                else if (IsExampleQuizActive())
                {
                    if (ExampleRevealFlow.HasTypedAnswer(answer.Text))
                    {
                        exampleRevealStage = ExampleRevealFlow.LastRevealStage(
                            store.Settings.exampleFirstLetterHints);
                        Submit();
                    }
                    return;
                }
                else if (IsDictationQuizActive() && !ExampleRevealFlow.HasTypedAnswer(answer.Text))
                {
                    RevealDictationMeaning();
                    return;
                }
                else Submit();
            };
            answerBar = new AnswerBar(answer) { Margin = new Padding(0, 0, 0, 6) };
            layout.Controls.Add(answerBar, 0, 2);
            previous = ActionButton("上一页", delegate { Previous(); });
            advance = ActionButton("下一步", delegate { AdvanceOrExample(); });
            master = ActionButton("斩当前词", delegate { Master(); });
            undo = ActionButton("撤销上词", delegate { Undo(); });
            backup = ActionButton("手动备份", delegate
            {
                if (manualBackup != null && manualBackup()) Append("手动备份已完成。", Theme.Correct);
            });
            replay = ActionButton("重播单词", delegate { ReplayWord(); });
            pause = ActionButton("暂停", delegate { TogglePause(); });
            favorite = ActionButton("收藏到…", delegate { EditFavoriteFolders(); });
            var actions = new PracticeActions(layout.RowStyles[3],
                previous, advance, master, undo, backup, replay, pause, favorite);
            layout.Controls.Add(actions, 0, 3);
            progress = new ModernProgressBar { Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0) };
            progress.ResetFeedback(ledger.Snapshot(DateTime.Now));
            layout.Controls.Add(progress, 0, 4);
            Theme.Apply(this);
            PracticeHeader.Style(heading, timerLabel, layout.RowStyles[0]);
            display.SetAppearance(appearance, study.Active == null ? "new" : study.Active.kind);
            TextAppearance inputStyle = appearance.Settings.text["normal"];
            answerBar.Apply(inputStyle);
            layout.RowStyles[2].Height = Math.Max(66,
                TextRenderer.MeasureText("Ag", answer.Font).Height + 30);
            rolloverTimer = new Timer { Interval = 30000 };
            rolloverTimer.Tick += delegate
            {
                bool wasActive = store.Active != null;
                store.SettleCrossDay(DateTime.Now);
                if (wasActive && store.Active == null)
                {
                    feedback = null;
                    if (OpenedList != null) { OpenedList.feedback = null; store.SaveList(OpenedList); }
                    ShowStep();
                }
            };
            rolloverTimer.Start();
            if (isPaused && restored.phase == "quiz" && feedback == null)
            {
                stagedTask = store.CurrentTask();
                exampleRevealStage = restored.pausedRevealStage;
                quizReviewIndex = restored.pausedQuizReviewIndex;
                if (quizReviewIndex >= 0) reviewDraft = restored.pausedInput ?? string.Empty;
                else answer.Text = restored.pausedInput ?? string.Empty;
            }
            ShowStep();
            learningTimer = new LearningTimer(this, timerLabel,
                restored == null ? 0 : restored.activeMilliseconds,
                store.Settings.timerEnabled, store.Settings.timerPrecision,
                delegate { return !isPaused && store.Active != null
                    && store.Active.id == openedListId; },
                delegate(long delta) { store.AddActiveMilliseconds(openedListId, delta); });
            pauseOverlay = new PauseOverlay { Visible = false };
            pauseOverlay.ResumeRequested += delegate { ResumeSession(); };
            Controls.Add(pauseOverlay);
            if (isPaused)
                Shown += delegate { BeginPauseOverlay(false); };
            favoriteShortcuts = new FavoriteShortcutFilter(this,
                delegate { return (Keys)store.Settings.favoriteKey; }, ToggleFavorite);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            store.SaveTogether(delegate
            {
                if (store.Active != null && store.Active.id == openedListId)
                    store.SaveSessionState(openedListId, LiveDraft, exampleRevealStage,
                        previewReviewIndex, quizReviewIndex, true);
                learningTimer.Dispose();
            });
            rolloverTimer.Stop();
            rolloverTimer.Dispose();
            pronouncer.Dispose();
            favoriteShortcuts.Dispose(); favoriteTip.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ShowStep();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            learningTimer.Refresh();
            base.OnDeactivate(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            learningTimer.Refresh();
        }

        private static Button ActionButton(string text, EventHandler action)
        {
            Button button = new ModernButton { Text = text, Dock = DockStyle.Fill, Height = 46,
                Margin = new Padding(0, 0, 8, 0) };
            button.Click += action;
            return button;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (summaryView != null)
            {
                if (keyData == Keys.Escape) Close();
                return true;
            }
            if (keyData == (Keys)store.Settings.pauseKey)
            {
                TogglePause();
                return true;
            }
            if (isPaused) return true;
            if (keyData == (Keys)store.Settings.favoriteKey) { ToggleFavorite(); return true; }
            if (feedback != null)
            {
                if (keyData == Keys.Enter) { ContinueFeedback(); return true; }
                if (keyData == (Keys)pronunciationSettings.replayKey) { ReplayWord(); return true; }
                if (keyData == (Keys)store.Settings.undoKey) { Undo(); return true; }
                return true;
            }
            if (quizReviewIndex >= 0 && keyData == Keys.Enter) { Advance(); return true; }
            if (store.Active == null && OpenedList != null && keyData == Keys.Enter)
            { ShowSummary(); return true; }
            if (IsExampleQuizActive() && keyData == Keys.Enter
                && ExampleRevealFlow.HasTypedAnswer(answer.Text))
            {
                exampleRevealStage = ExampleRevealFlow.LastRevealStage(
                    store.Settings.exampleFirstLetterHints);
                Submit();
                return true;
            }
            if (keyData == (Keys)store.Settings.previousPageKey)
            { Previous(); return true; }
            if (keyData == (Keys)store.Settings.nextPageKey)
            { NextViewedPage(); return true; }
            if (IsExampleQuizActive() && keyData == (Keys)store.Settings.exampleHintKey)
            { AdvanceExampleOrSubmit(); return true; }
            if (IsDictationQuizActive() && keyData == (Keys)store.Settings.exampleHintKey
                && !ExampleRevealFlow.HasTypedAnswer(answer.Text))
            { RevealDictationMeaning(); return true; }
            if (keyData == notebooks.MasteryShortcut) { Master(); return true; }
            if (keyData == (Keys)store.Settings.undoKey) { Undo(); return true; }
            if (keyData == (Keys)store.Settings.manualBackupKey)
            {
                if (manualBackup != null && manualBackup()) Append("手动备份已完成。", Theme.Correct);
                return true;
            }
            if (keyData == (Keys)pronunciationSettings.replayKey && replay.Enabled)
            { ReplayWord(); return true; }
            if (store.Active != null && store.Active.phase == "preview"
                && keyData == (Keys)store.Settings.previewKey)
            { Advance(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        internal void SaveForBackup(StudyStore expected)
        {
            if (store != expected || IsDisposed || store.Active == null || store.Active.id != openedListId) return;
            learningTimer.Checkpoint();
            store.SaveSessionState(openedListId, LiveDraft, exampleRevealStage,
                previewReviewIndex, quizReviewIndex, true);
        }

        private void TogglePause()
        {
            if (isPaused) ResumeSession();
            else BeginPauseOverlay(true);
        }

        private void BeginPauseOverlay(bool persist)
        {
            if (OpenedList == null || summaryView != null) return;
            display.DismissMastery();
            store.SaveTogether(delegate
            {
                if (persist)
                    store.SaveSessionState(openedListId, LiveDraft, exampleRevealStage,
                        previewReviewIndex, quizReviewIndex, true);
                learningTimer.StopAndCommit();
            });
            isPaused = true;
            pauseOverlay.Visible = false;
            pronouncer.Stop();
            pauseOverlay.Prepare(this, appearance, OpenedList.kind);
            pauseOverlay.Visible = true;
            pauseOverlay.BringToFront();
            pause.Text = "继续";
            learningTimer.Refresh();
        }

        private void ResumeSession()
        {
            if (!isPaused) return;
            isPaused = false;
            pauseOverlay.Visible = false;
            pause.Text = "暂停";
            store.ClearPause(openedListId);
            ShowStep();
            learningTimer.Refresh();
            if (answer.Enabled) answer.Focus(); else display.Focus();
        }

        private void ShowStep()
        {
            var previousWord = shown;
            var previousTask = stagedTask;
            RenderStep();
            if (shown != null && !isPaused && feedback == null && quizReviewIndex < 0 &&
                previewReviewIndex < 0 && (!object.ReferenceEquals(previousWord, shown)
                || !object.ReferenceEquals(stagedTask, previousTask)))
                display.EnterQuestion(store.Settings.reduceMotion);
            if (!answer.Enabled)
            {
                if (quizReviewIndex >= 0) answerBar.Resting("只读回看，继续向后翻页", "Enter");
                else if (feedback != null) answerBar.Resting(advance.Text, "Enter");
                else if (store.Active == null) answerBar.Resting("查看本轮结算", "Enter");
                else if (store.Active.phase == "preview")
                    answerBar.Resting(advance.Text, new KeysConverter().ConvertToString((Keys)store.Settings.previewKey));
            }
            favorite.Enabled = shown != null && !isPaused && summaryView == null;
            UpdateFavoriteButton();
        }

        private void ToggleFavorite()
        {
            if (isPaused || summaryView != null || shown == null) return;
            bool added = notebooks.ToggleFavorite(shown);
            UpdateFavoriteButton();
            FavoriteFolder target = notebooks.GetFavoriteFolder(notebooks.DefaultFavoriteFolderId);
            if (Visible) favoriteTip.Show((added ? "已加入“" : "已移出“") + target.name + "”", favorite, 1800);
        }

        private void UpdateFavoriteButton()
        {
            favorite.Text = FavoriteUi.ButtonText(notebooks, shown);
            favoriteTip.SetToolTip(favorite, "点击多选收藏归属；"
                + new KeysConverter().ConvertToString((Keys)store.Settings.favoriteKey)
                + " 快捷加入或移出“" + notebooks.GetFavoriteFolder(notebooks.DefaultFavoriteFolderId).name + "”"
                + "\n当前归属：" + notebooks.FavoriteFolderNames(shown));
        }

        private void EditFavoriteFolders()
        {
            if (isPaused || summaryView != null || shown == null) return;
            FavoriteUi.EditWord(this, notebooks, shown); UpdateFavoriteButton();
            if (answer.Enabled) answer.Focus(); else display.Focus();
        }

        private void RenderStep()
        {
            if (summaryView != null) return;
            if (feedback != null) { ShowFeedback(); return; }
            StudyList list = store.Active;
            StudyList opened = list ?? store.Lists.FirstOrDefault(x => x.id == openedListId);
            UpdateProgress(opened);
            if (list == null)
            {
                pronouncer.Stop(); replay.Enabled = false;
                stagedTask = null; exampleRevealStage = 0;
                if (quizReviewIndex >= 0 && opened != null && opened.history != null
                    && quizReviewIndex < opened.history.Count)
                {
                    ShowHistory(opened, quizReviewIndex);
                    return;
                }
                bool settled = opened != null && opened.status == "settled";
                heading.Text = settled ? "已跨日结算" : "本轮完成";
                display.ClearContent();
                Append(settled ? "本轮未完成的词已回到新学词池顶端。关闭窗口后可从新学入口优先抽取。"
                    : "本轮已完成。按 Enter 查看本次结算。",
                    settled ? Theme.Text : Theme.Correct);
                answer.Enabled = false; advance.Enabled = true; advance.Text = "查看结算"; master.Enabled = false;
                previous.Enabled = opened != null && opened.history != null && opened.history.Count > 0;
                undo.Enabled = store.UndoCount > 0;
                shown = null; shownMode = null;
                return;
            }
            string kind = list.kind == "new" ? "新学" :
                list.kind == "list_review" ? "历史列表复习" : "错题与易错词复习";
            if (list.phase == "preview")
            {
                stagedTask = null; exampleRevealStage = 0;
                quizReviewIndex = -1;
                if (previewReviewIndex >= 0 && previewReviewIndex < list.previewCursor)
                {
                    pronouncer.Stop();
                    StudyItem earlier = list.items[previewReviewIndex];
                    shown = earlier.word; shownMode = "preview-history";
                    heading.Text = kind + "  已看单词 " + (previewReviewIndex + 1) + "/" + list.items.Count;
                    display.ClearContent();
                    display.Add(GameEngine.CleanEnglish(earlier.word), "word");
                    display.AddExample(earlier.word);
                    display.Add("释义：\n" + PartOfSpeech.DisplayChinese(earlier.word), "meaning");
                    answer.Clear(); answer.Enabled = false;
                    previous.Enabled = previewReviewIndex > 0;
                    advance.Enabled = true; advance.Text = "后一词";
                    master.Enabled = false; undo.Enabled = false;
                    replay.Enabled = pronunciationSettings.enabled;
                    return;
                }
                previewReviewIndex = -1;
                StudyItem item = store.CurrentPreview();
                if (item == null)
                {
                    store.AdvancePreview();
                    ShowStep();
                    return;
                }
                shown = item.word; shownMode = "preview";
                heading.Text = kind + "  ·  单词预习";
                display.ClearContent();
                display.Topic("新词预习", (list.previewCursor + 1) + " / " + list.items.Count);
                display.Add(GameEngine.CleanEnglish(item.word), "word");
                if (list.previewStage >= 1)
                {
                    display.AddExample(item.word);
                }
                if (list.previewStage >= 2)
                {
                    display.Add("释义：\n" + PartOfSpeech.DisplayChinese(item.word), "meaning");
                    display.ScrollToBottom();
                }
                answer.Clear(); answer.Enabled = false;
                previous.Enabled = list.previewCursor > 0;
                advance.Enabled = true;
                advance.Text = list.previewStage == 2
                    ? (list.previewCursor + 1 < list.items.Count ? "下一个词" : "开始作答")
                    : list.previewStage == 0 ? "查看例句" : "查看释义";
                display.Focus();
                master.Enabled = true;
                undo.Enabled = store.UndoCount > 0;
                replay.Enabled = pronunciationSettings.enabled;
                if (!isPaused && Visible && pronunciationSettings.enabled && pronunciationSettings.automatic
                    && list.previewStage == 0
                    && (lastAutoSpokenListId != list.id || lastAutoSpokenCursor != list.previewCursor))
                {
                    lastAutoSpokenListId = list.id;
                    lastAutoSpokenCursor = list.previewCursor;
                    SpeakShownWord();
                }
                return;
            }
            pronouncer.Stop(); replay.Enabled = false;
            previewReviewIndex = -1;
            if (quizReviewIndex >= 0 && list.history != null && quizReviewIndex < list.history.Count)
            {
                ShowHistory(list, quizReviewIndex);
                return;
            }
            quizReviewIndex = -1;
            StudyTask task = store.CurrentTask();
            int missingExamples = 0;
            while (task != null && task.mode == "example")
            {
                string missing = store.SkipMissingExample();
                if (missing == null) break;
                missingExamples++;
                task = store.CurrentTask();
            }
            if (task == null)
            {
                ShowStep();
                if (missingExamples > 0) Append("该单词暂时没有例句（已跳过 "
                    + missingExamples + " 题）", Theme.Text);
                return;
            }
            // A repaint or resume of the same question must not clear a draft.
            if (!object.ReferenceEquals(stagedTask, task))
            {
                stagedTask = task;
                exampleRevealStage = 0;
                answer.Clear();
            }
            shown = task.word; shownMode = task.mode;
            replay.Enabled = pronunciationSettings.enabled;
            heading.Text = kind + (task.replay ? "  ·  错题复现" : "  ·  默写");
            display.ClearContent();
            display.Topic(task.mode == "example" ? "例句填空" : task.mode == "dictation" ? "听写" : "看释义拼写",
                Math.Min(list.taskCursor + 1, list.tasks.Count) + " / " + list.tasks.Count, task.replay);
            if (task.mode == "example")
            {
                bool firstLetter = store.Settings.exampleFirstLetterHints;
                string prompt = RenderExamplePrompt(task,
                    ExampleRevealFlow.ShowsFirstLetter(exampleRevealStage, firstLetter));
                display.Add(prompt, "example");
                if (ExampleRevealFlow.ShowsMeaning(exampleRevealStage, firstLetter))
                    display.Add("中文释义：\n" + GameEngine.ChineseHint(task.word), "meaning");
                display.AddHint("按 " + new KeysConverter().ConvertToString((Keys)store.Settings.exampleHintKey)
                    + (ExampleRevealFlow.ReadyToSubmit(exampleRevealStage, firstLetter)
                        ? " 提交答案。" : ExampleRevealFlow.ShowsFirstLetter(
                            ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter), firstLetter)
                            && !ExampleRevealFlow.ShowsMeaning(
                                ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter), firstLetter)
                            ? " 显示首字母提示。" : " 显示中文释义。"));
            }
            else if (task.mode == "dictation")
            {
                display.Add("听发音，写出英文", "normal");
                display.AddHint("按 " + new KeysConverter().ConvertToString((Keys)pronunciationSettings.replayKey)
                    + " 重播单词");
                if (exampleRevealStage > 0 && store.Settings.dictationMeaningHint)
                    display.Add("中文释义：\n" + PartOfSpeech.DisplayChinese(task.word), "meaning");
                else if (store.Settings.dictationMeaningHint)
                    display.Add("输入框为空时按 "
                        + new KeysConverter().ConvertToString((Keys)store.Settings.exampleHintKey)
                        + " 可显示中文释义。", "normal");
                replay.Enabled = pronunciationSettings.enabled;
                if (!isPaused && Visible && pronunciationSettings.enabled && !object.ReferenceEquals(
                    lastAutoSpokenTask, task))
                {
                    lastAutoSpokenTask = task;
                    SpeakShownWord();
                }
            }
            else
            {
                display.Add(PartOfSpeech.DisplayChinese(task.word), "meaning");
                if (list.kind == "problem_review" && notebooks.ReviewFirstLetter
                    && GameEngine.CleanEnglish(task.word).Length > 0)
                    Append("\n首字母提示：" + GameEngine.CleanEnglish(task.word).Substring(0, 1), Theme.Text);
            }
            if (missingExamples > 0)
                Append("\n该单词暂时没有例句（已跳过 " + missingExamples + " 题）", Theme.Text);
            answer.Enabled = true;
            if (answer.SelectionStart != answer.TextLength) answer.SelectionStart = answer.TextLength;
            if (!answer.Focused) answer.Focus();
            previous.Enabled = list.history != null && list.history.Count > 0;
            advance.Enabled = task.mode == "example"
                || (task.mode == "dictation" && store.Settings.dictationMeaningHint
                    && exampleRevealStage == 0);
            advance.Text = task.mode == "example" ? NextExampleActionText()
                : task.mode == "dictation" ? "显示中文" : "下一步";
            master.Enabled = true;
            undo.Enabled = store.UndoCount > 0;
        }

        private void Append(string text, Color color)
        {
            display.Add(text, color == Theme.Correct ? "correct" :
                color == Theme.Error ? "error" : "normal");
        }

        private void ReplayWord()
        {
            if (isPaused || !replay.Enabled || !pronunciationSettings.enabled || shown == null) return;
            SpeakShownWord();
        }

        private void SpeechUnavailable(string error)
        {
            if (isPaused || summaryView != null || shown == null) return;
            StudyTask task = store.CurrentTask();
            if (task != null && task.mode == "dictation" && task.word == shown && feedback == null)
                Append("当前词没有可用发音，请按中文释义拼写。\n" + PartOfSpeech.DisplayChinese(shown), Theme.Text);
            else if (!speechWarningShown) Append(error, Theme.Text);
            speechWarningShown = true;
        }

        private void SpeakShownWord()
        {
            string error;
            if (pronouncer.Speak(GameEngine.CleanEnglish(shown), out error) || speechWarningShown
                || string.IsNullOrWhiteSpace(error)) return;
            speechWarningShown = true;
            Append("朗读暂不可用：" + error, Theme.Text);
        }

        private void Advance()
        {
            StudyList list = store.Active;
            if (quizReviewIndex >= 0)
            {
                StudyList opened = list ?? store.Lists.FirstOrDefault(x => x.id == openedListId);
                quizReviewIndex = opened != null && quizReviewIndex + 1 < opened.history.Count
                    ? quizReviewIndex + 1 : -1;
                if (quizReviewIndex < 0 && list != null)
                {
                    answer.Text = reviewDraft;
                    reviewDraft = string.Empty;
                }
                ShowStep();
                return;
            }
            if (list == null || list.phase != "preview") return;
            if (previewReviewIndex >= 0)
            {
                previewReviewIndex = previewReviewIndex + 1 < list.previewCursor
                    ? previewReviewIndex + 1 : -1;
                ShowStep();
                return;
            }
            pronouncer.Stop();
            store.AdvancePreview();
            ShowStep();
        }

        private void AdvanceOrExample()
        {
            if (feedback != null) { ContinueFeedback(); return; }
            if (quizReviewIndex >= 0) { Advance(); return; }
            if (store.Active == null) { ShowSummary(); return; }
            if (IsExampleQuizActive()) AdvanceExampleOrSubmit();
            else if (IsDictationQuizActive()) RevealDictationMeaning();
            else Advance();
        }

        private void NextViewedPage()
        {
            if (previewReviewIndex < 0 && quizReviewIndex < 0) return;
            Advance();
        }

        private void UpdateProgress(StudyList list)
        {
            progress.Visible = list != null;
            if (list == null) return;
            StudyProgress current = store.Progress(list);
            progress.Total = current.total;
            progress.Completed = current.completed;
        }

        private bool IsExampleQuizActive()
        {
            return feedback == null && previewReviewIndex < 0 && quizReviewIndex < 0 && store.Active != null
                && store.Active.phase == "quiz" && store.CurrentTask() != null
                && store.CurrentTask().mode == "example";
        }

        private bool IsDictationQuizActive()
        {
            return feedback == null && previewReviewIndex < 0 && quizReviewIndex < 0 && store.Active != null
                && store.Active.phase == "quiz" && store.CurrentTask() != null
                && store.CurrentTask().mode == "dictation";
        }

        private void RevealDictationMeaning()
        {
            if (!IsDictationQuizActive() || !store.Settings.dictationMeaningHint
                || ExampleRevealFlow.HasTypedAnswer(answer.Text)) return;
            exampleRevealStage = 1;
            ShowStep();
            display.ScrollToBottom();
        }

        private void AdvanceExampleOrSubmit()
        {
            if (!IsExampleQuizActive()) return;
            bool firstLetter = store.Settings.exampleFirstLetterHints;
            if (ExampleRevealFlow.ReadyToSubmit(exampleRevealStage, firstLetter))
            {
                Submit();
                return;
            }
            exampleRevealStage = ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter);
            ShowStep();
            if (ExampleRevealFlow.ShowsMeaning(exampleRevealStage, firstLetter)) display.ScrollToBottom();
            else display.KeepScrollPosition();
        }

        private string NextExampleActionText()
        {
            bool firstLetter = store.Settings.exampleFirstLetterHints;
            if (ExampleRevealFlow.ReadyToSubmit(exampleRevealStage, firstLetter)) return "提交答案";
            int next = ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter);
            return ExampleRevealFlow.ShowsFirstLetter(next, firstLetter)
                && !ExampleRevealFlow.ShowsMeaning(next, firstLetter)
                ? "显示首字母" : "显示中文";
        }

        private static string RenderExamplePrompt(StudyTask task, bool showFirstLetter)
        {
            string prompt = task.examplePrompt;
            string expected = task.exampleAnswer;
            if (string.IsNullOrWhiteSpace(prompt) || string.IsNullOrWhiteSpace(expected))
            {
                ExampleQuestion fallback = ExampleCloze.First(task.word);
                if (fallback != null)
                {
                    prompt = fallback.prompt;
                    expected = fallback.answer;
                }
            }
            return new ExampleQuestion { prompt = prompt ?? string.Empty,
                answer = expected ?? string.Empty }.Render(showFirstLetter);
        }

        private void Previous()
        {
            StudyList list = store.Active;
            if (list != null && list.phase == "preview")
            {
                int target = previewReviewIndex < 0 ? list.previewCursor - 1 : previewReviewIndex - 1;
                if (target < 0) return;
                previewReviewIndex = target;
            }
            else
            {
                StudyList opened = list ?? store.Lists.FirstOrDefault(x => x.id == openedListId);
                if (opened == null || opened.history == null) return;
                int target = quizReviewIndex < 0 ? opened.history.Count - 1 : quizReviewIndex - 1;
                if (target < 0) return;
                if (quizReviewIndex < 0) reviewDraft = answer.Text;
                quizReviewIndex = target;
            }
            ShowStep();
        }

        private void ShowHistory(StudyList list, int index)
        {
            pronouncer.Stop(); replay.Enabled = false;
            StudyTask task = list.history[index];
            shown = task.word; shownMode = "quiz-history";
            replay.Enabled = pronunciationSettings.enabled;
            heading.Text = "答题回看  " + (index + 1) + "/" + list.history.Count
                + (task.replay ? "  错题复现" : "");
            display.ClearContent();
            if (task.mode == "example")
            {
                string prompt = task.examplePrompt;
                if (string.IsNullOrWhiteSpace(prompt))
                {
                    ExampleQuestion fallback = ExampleCloze.First(task.word);
                    prompt = fallback == null ? string.Empty : fallback.prompt;
                }
                display.Add("例句填空：\n" + prompt, "example");
            }
            else if (task.mode == "dictation") display.Add("听写题", "normal");
            else
            {
                display.Add("根据释义拼写英文：", "normal");
                display.Add(PartOfSpeech.DisplayChinese(task.word), "meaning");
            }
            if (task.mastered) Append("本题已斩。", Theme.Text);
            else if (task.skipped) Append("该单词暂时没有例句，已跳过。", Theme.Text);
            else
            {
                Append("当时作答：" + (task.submittedAnswer ?? "（旧记录未保存作答文本）"), Theme.Text);
                Append(task.correct ? "判定：正确" : "判定：错误", task.correct ? Theme.Correct : Theme.Error);
            }
            display.Add("正确答案：" + store.ExpectedAnswer(task), "word");
            if (task.mode == "dictation")
                display.Add("中文释义：" + PartOfSpeech.DisplayChinese(task.word), "meaning");
            answer.Clear(); answer.Enabled = false;
            previous.Enabled = index > 0;
            advance.Enabled = true; advance.Text = "后一题";
            master.Enabled = false; undo.Enabled = false;
        }

        private void Submit()
        {
            if (feedback != null || summaryView != null || isPaused) return;
            if (previewReviewIndex >= 0 || quizReviewIndex >= 0
                || shown == null || shownMode == "preview") return;
            if (IsExampleQuizActive() && !ExampleRevealFlow.ReadyToSubmit(exampleRevealStage,
                store.Settings.exampleFirstLetterHints)) return;
            string entered = answer.Text;
            WordEntry answeredWord = shown;
            StudyTask answeredTask = store.CurrentTask();
            DateTime answeredAt = DateTime.Now;
            GoalProgress prior = ledger.Snapshot(answeredAt);
            try
            {
                AnswerOutcome result = null;
                store.SaveTogether(delegate
                {
                    learningTimer.Checkpoint();
                    result = store.Submit(entered, answeredAt);
                    feedback = result.Correct ? null : AnswerFeedback.Create(answeredWord, entered,
                        answeredTask.mode, result, store.AcceptedAnswersForTask(answeredTask));
                    OpenedList.feedback = feedback;
                    if (store.Active == null) learningTimer.StopAndCommit();
                });
                if (result.Correct)
                {
                    pronouncer.Stop();
                    int streak = LearningLedger.TrailingRun(OpenedList.history.Where(t => t != null
                        && !t.skipped && !t.mastered).Select(t => t.correct));
                    progress.ShowResult(prior, ledger.Snapshot(answeredAt), streak,
                        answeredTask.replay, store.Settings.reduceMotion);
                    ShowStep();
                    return;
                }
                ShowFeedback();
                if (!result.Correct) SpeakShownWord();
                if (result.MovedToErrorProne) Append("已达到门槛，移入易错本。", Theme.Text);
            }
            catch (Exception error)
            {
                if (store.Interrupted) return;
                MessageBox.Show(this, error.Message, "作答失败");
                ShowStep();
            }
        }

        private void Master()
        {
            if (feedback != null || isPaused || summaryView != null) return;
            if (previewReviewIndex >= 0 || quizReviewIndex >= 0) return;
            pronouncer.Stop();
            WordEntry mastered = display.ChangeWithMastery(shown, store.Settings.reduceMotion, delegate
            {
                var word = store.MasterCurrent(DateTime.Now);
                if (word != null) ShowStep();
                return word;
            });
            if (mastered == null) return;
            progress.ShowMastered(appearance.MasteryDetail(mastered), ledger.Snapshot(DateTime.Now),
                store.Settings.reduceMotion);
        }

        private void Undo()
        {
            if (previewReviewIndex >= 0 || quizReviewIndex >= 0) return;
            pronouncer.Stop();
            StudyTask live = feedback == null ? stagedTask : null;
            display.ChangeWithMastery(store.MasteryToUndo, store.Settings.reduceMotion, delegate
            {
                WordEntry word = store.Undo();
                if (word == null) return null;
                progress.ResetFeedback(ledger.Snapshot(DateTime.Now));
                if (live != null && StudyStore.SamePendingTask(live, store.CurrentTask()))
                    stagedTask = store.CurrentTask();
                feedback = null;
                ShowStep();
                Append("已撤销：" + GameEngine.CleanEnglish(word) + "；当前题不变，下题重做该词。", Theme.Text);
                return word;
            }, display.ReversalTime);
        }

        private void ShowFeedback()
        {
            shown = feedback.word; shownMode = "feedback";
            heading.Text = feedback.correct ? "回答正确" : "看看差在哪里";
            if (!feedback.correct) progress.ShowIncorrect(ledger.Snapshot(DateTime.Now));
            feedback.Render(display, appearance);
            answer.Clear(); answer.Enabled = false;
            previous.Enabled = false; master.Enabled = false;
            replay.Enabled = pronunciationSettings.enabled;
            undo.Enabled = store.UndoCount > 0;
            advance.Enabled = true;
            advance.Text = store.Active == null ? "查看结算" : "下一题";
            answerBar.Resting(store.Active == null ? "查看本轮结算" : "继续下一题", "Enter");
            UpdateProgress(OpenedList);
            advance.Focus();
        }

        private void ContinueFeedback()
        {
            pronouncer.Stop();
            feedback = null;
            progress.ResetFeedback(ledger.Snapshot(DateTime.Now));
            if (OpenedList != null) { OpenedList.feedback = null; store.SaveList(OpenedList); }
            if (store.Active == null) ShowSummary(); else ShowStep();
        }

        private void ShowSummary()
        {
            if (OpenedList == null || store.Active != null || summaryView != null) return;
            learningTimer.StopAndCommit(); pronouncer.Stop();
            summaryView = new SessionSummaryView(SessionSummary.FromStudy(OpenedList),
                store.Settings.timerEnabled, store.Settings.timerPrecision,
                ledger.Snapshot(DateTime.Now), store.Settings.reduceMotion);
            summaryView.SetAppearance(appearance, OpenedList.kind);
            foreach (Control control in Controls) control.Visible = false;
            Controls.Add(summaryView); summaryView.BringToFront(); summaryView.Focus();
            summaryView.Visible = true;
        }
    }
}
