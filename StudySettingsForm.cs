using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal sealed class StudySettingsForm : Form
    {
        private readonly StudyStore store;
        private readonly NotebookStore notebooks;
        private readonly DataLoader loader;
        private readonly BackupService backups;
        private readonly AppearanceStore appearance;
        private readonly SettingsRail navigation;
        private readonly Label pageTitle;
        private PalettePicker palette;
        private CheckBox showWallpapers;
        private bool backupLoaded, booksLoaded, voicesLoaded, countsLoaded;
        private Label voiceHint;
        private SettingsFold typeFold, archiveFold;
        internal bool ReviewRequested { get; private set; }
        internal bool CoverageRequested { get; private set; }
        internal event Action<string, string> BookChanged;
        internal event Action ClearWrongRequested;
        private readonly PronunciationStore pronunciation;
        private readonly Panel freePracticePanel;
        private readonly Action<StudySettings, bool> collectFreeSettings;
        private TabControl tabs;
        private Button persistentSaveButton, startPracticeButton;
        private TableLayoutPanel footer;
        private Label footerHint;
        private Func<StudySettings, List<WordEntry>> selectWords;
        private PracticeStore freePractice;
        private Action saveRoundBeforeSwitch, saveForBackup;
        private bool saving;
        internal GameEngine PreparedPractice { get; private set; }
        private readonly StudySettings draft;
        private readonly PronunciationSettings pronunciationDraft;
        private readonly Dictionary<string, NumericUpDown> quotas = new Dictionary<string, NumericUpDown>();
        private NumericUpDown dailyGoal, a, b, c, exampleTarget, dictationTarget, spellingTarget,
            undoLimit, backupMinutes, backupKeep;
        private CheckBox reduceMotion, random, fuzzy, relaxedPhrases, newExample, newDictation, newSpelling,
            listExample, listDictation, listSpelling, problemExample, problemDictation,
            problemSpelling, freeExample, freeDictation, freeSpelling, overlap, dueOnly,
            problemFreeExample, problemFreeDictation, problemFreeSpelling,
            problemFreeShowFirstLetter, problemFreeRetryOnWrong,
            carryCount, carryPreview, exampleFirstLetter, dictationMeaningHint,
            reviewFirstLetter, backupBeforeEnd, timerEnabled, updateOnStartup;
        private TextBox days, previewKey, exampleHintKey, previousPageKey, nextPageKey, favoriteKey,
            masteryKey, undoKey, backupKey, pauseKey;
        private ComboBox newQuestionOrder, listQuestionOrder, problemQuestionOrder,
            freeQuestionOrder, timerPrecision;
        private ListBox newTaskOrder, listTaskOrder, problemTaskOrder, freeTaskOrder,
            problemFreeTaskOrder;
        private TextBox speechReplayKey;
        private CheckBox speechEnabled, speechAutomatic;
        private ComboBox speechVoice;
        private NumericUpDown speechRate;
        private TrackBar speechVolume;
        private Label speechVolumeValue;
        private WordPronouncer speechPreview;
        private ListView backupList;
        private TextBox backupPath;
        private ComboBox managedBook;
        private TextBox renamedBook;
        private Label managedBookSummary;
        internal bool PreviewOnly { get; set; }

        public StudySettingsForm(StudyStore study, NotebookStore notebookStore,
            DataLoader dataLoader, BackupService backupService, AppearanceStore appearanceStore,
            Panel freeSettingsPanel = null,
            Action<StudySettings, bool> freeSettingsCollector = null)
        {
            ModernUI.ApplyAppIcon(this);
            store = study; notebooks = notebookStore; loader = dataLoader; backups = backupService;
            appearance = appearanceStore;
            freePracticePanel = freeSettingsPanel;
            collectFreeSettings = freeSettingsCollector;
            draft = new JavaScriptSerializer().Deserialize<StudySettings>(
                new JavaScriptSerializer().Serialize(store.Settings));
            pronunciation = new PronunciationStore(store.ProjectRoot);
            pronunciationDraft = new JavaScriptSerializer().Deserialize<PronunciationSettings>(
                new JavaScriptSerializer().Serialize(pronunciation.Settings));
            if (draft.defaultBookCounts == null) draft.defaultBookCounts = new Dictionary<string, int>();
            Text = UpdateService.IsolatedPreview ? "设置 · 大英默写器体验版" : "设置 · 大英默写器";
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = ModernUI.FitWindow(1250, 865);
            MinimumSize = new Size(1040, 664);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            SuspendLayout();
            tabs = new SettingsPages();
            BuildPlanTab(tabs);
            if (freePracticePanel != null)
            {
                var free = Page(tabs, "自由练习");
                free.Controls.Add(freePracticePanel);
                freeTaskOrder = TaskOrder(draft.freeTaskOrder);
                new SettingsFold(free, "调整题型先后", false, OrderEditor(freeTaskOrder));
            }
            BuildAnswerTab(tabs);
            BuildShortcutTab(tabs);
            BuildLibraryTab(tabs);
            BuildFavoritesTab(tabs);
            BuildCalendarTab(tabs);
            BuildPronunciationTab(tabs);
            BuildAppearanceTab(tabs);
            BuildBackupTab(tabs);
            BuildUpdateTab(tabs);
            Theme.Apply(tabs);
            foreach (TabPage p in tabs.TabPages)
            {
                var stack = (SettingsStack)p.Controls[0].Controls[0];
                foreach (Label info in stack.Controls.OfType<Label>()) info.ForeColor = SettingsRail.Dim;
                stack.ResumeLayout(true);
            }

            navigation = new SettingsRail(tabs);
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2,
                RowCount = 1, BackColor = Theme.Background, Margin = Padding.Empty };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 218f));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            shell.Controls.Add(navigation, 0, 0);
            var area = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                BackColor = Theme.Background, Padding = new Padding(20, 0, 20, 0), Margin = Padding.Empty };
            area.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            area.RowStyles.Add(new RowStyle(SizeType.Absolute, 79f));
            area.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            area.RowStyles.Add(new RowStyle(SizeType.Absolute, 78f));
            shell.Controls.Add(area, 1, 0);
            pageTitle = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 16, FontStyle.Bold), ForeColor = Theme.Text };
            area.Controls.Add(pageTitle, 0, 0);
            area.Controls.Add(tabs, 0, 1);
            footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1,
                Margin = Padding.Empty, Padding = new Padding(0, 14, 0, 14) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            footerHint = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = SettingsRail.Dim, AutoEllipsis = true };
            startPracticeButton = Button("保存并开始", delegate { RequestFreeStart(); });
            startPracticeButton.Dock = DockStyle.Fill;
            startPracticeButton.Margin = Padding.Empty;
            startPracticeButton.AccessibleName = "保存并按新设置开始自由练习，Ctrl+Enter";
            ((ModernButton)startPracticeButton).Primary = true;
            ((ModernButton)startPracticeButton).PrimaryFill = SettingsRail.Accent;
            Button cancel = Button("取消", delegate { Close(); });
            cancel.Dock = DockStyle.Fill;
            cancel.Margin = new Padding(0, 0, 10, 0);
            ((ModernButton)cancel).Subtle = true;
            persistentSaveButton = Button("保存设置", delegate { SaveSettings(); });
            persistentSaveButton.Dock = DockStyle.Fill;
            persistentSaveButton.Margin = Padding.Empty;
            ((ModernButton)persistentSaveButton).Primary = true;
            ((ModernButton)persistentSaveButton).PrimaryFill = SettingsRail.Accent;
            footer.Controls.Add(footerHint, 0, 0);
            footer.Controls.Add(cancel, 1, 0);
            footer.Controls.Add(persistentSaveButton, 2, 0);
            footer.Controls.Add(startPracticeButton, 3, 0);
            area.Controls.Add(footer, 0, 2);
            Controls.Add(shell);
            tabs.SelectedIndexChanged += delegate { PageChanged(); };
            Shown += delegate { PageChanged(); navigation.FocusSelected(); };
            PageChanged();
            ResumeLayout(true);
        }

        private void PageChanged()
        {
            if (tabs.SelectedTab == null) return;
            string page = tabs.SelectedTab.Text;
            pageTitle.Text = page;
            UpdateFooter();
            if (page == "单词朗读" && !voicesLoaded) LoadVoices();
            if (page == "备份" && !backupLoaded) { RefreshBackups(); backupLoaded = true; }
            if (page == "词书管理" && !booksLoaded) { RefreshManagedBooks(null); booksLoaded = true; }
            navigation.SyncSelection();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (PreviewOnly) return true;
            Control focus = FromHandle(message.HWnd);
            if (focus is TextBox && focus.Tag is int) return base.ProcessCmdKey(ref message, keyData);
            if (keyData == (Keys.Control | Keys.F)) { navigation.FindSettings(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveSettings(); return true; }
            if (keyData == (Keys.Control | Keys.Enter) && FreeActions)
            {
                if (!(focus is ComboBox && ((ComboBox)focus).DroppedDown)) RequestFreeStart();
                return true;
            }
            if (keyData == Keys.Escape && !(focus is ComboBox && ((ComboBox)focus).DroppedDown))
            {
                if (!navigation.ClearFilter()) Close();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        internal void SelectTab(string title)
        {
            TabPage page = tabs.TabPages.Cast<TabPage>().FirstOrDefault(x => x.Text.Contains(title));
            if (page != null)
            {
                navigation.ClearFilter();
                tabs.SelectedTab = page;
                PageChanged();
            }
        }

        internal void EnableFreeStart(PracticeStore practice, Func<StudySettings, List<WordEntry>> select,
            Action savePosition, Action checkpoint)
        {
            if (freePracticePanel == null || collectFreeSettings == null || PreviewOnly) return;
            freePractice = practice;
            selectWords = select;
            saveRoundBeforeSwitch = savePosition;
            saveForBackup = checkpoint;
            UpdateFooter();
        }

        private bool FreeActions
        {
            get { return !PreviewOnly && freePractice != null && selectWords != null && tabs.SelectedTab != null
                && tabs.SelectedTab.Text == "自由练习"; }
        }

        private string FreeHint()
        {
            return freePractice != null && freePractice.Active != null
                ? "开新题单前会询问是否结算" : "Ctrl + Enter  保存并开始";
        }

        private void UpdateFooter()
        {
            bool free = FreeActions || (PreviewOnly && tabs.SelectedTab != null && tabs.SelectedTab.Text == "自由练习");
            footer.SuspendLayout();
            footer.ColumnStyles[2].Width = free ? 134 : 168;
            footer.ColumnStyles[3].Width = free ? 184 : 0;
            persistentSaveButton.Text = free ? "仅保存" : "保存设置";
            persistentSaveButton.AccessibleName = free ? "仅保存设置，Ctrl+S" : "保存设置，Ctrl+S";
            persistentSaveButton.Margin = free ? new Padding(0,0,10,0) : Padding.Empty;
            ((ModernButton)persistentSaveButton).Primary = !free;
            startPracticeButton.Visible = free;
            footerHint.Text = free ? FreeHint()
                : UpdateService.IsolatedPreview ? "体验版  ·  设置只保存在本目录" : "Ctrl + S  保存设置";
            footer.ResumeLayout(true);
        }

        internal void UpdateStartAvailability(bool available)
        {
            if (!FreeActions) return;
            if (available && !startPracticeButton.Enabled) footerHint.Text = FreeHint();
            startPracticeButton.Enabled = available;
        }

        private void RequestFreeStart()
        {
            if (!FreeActions || saving || PreparedPractice != null) return;
            footerHint.AccessibleDescription = null;
            // Ctrl+Enter can arrive before the coverage preview timer.
            collectFreeSettings(draft, true);
            if (!draft.freeExample && !draft.freeDictation && !draft.freeSpelling)
            {
                footerHint.Text = "请先选择一种题型";
                return;
            }
            SaveAndClose(true);
        }

        private GameEngine PreparePractice(StudySettings options)
        {
            List<WordEntry> words;
            try { words = selectWords(options); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException ||
                    error is InvalidDataException || error is ArgumentException)) throw;
                footerHint.Text = "无法读取词书，请检查文件";
                return null;
            }
            if (words.Count == 0)
            {
                footerHint.Text = "当前范围没有可练习的词";
                return null;
            }
            bool dictation = options.freeDictation;
            if (dictation && (!pronunciationDraft.enabled || !WordPronouncer.HasVoices()))
            {
                string reason = !pronunciationDraft.enabled ? "单词朗读已关闭。" : "没有可用的英语语音。";
                if (!options.freeExample && !options.freeSpelling)
                {
                    footerHint.Text = reason + "请调整题型";
                    return null;
                }
                if (MessageBox.Show(this, reason + "本轮跳过听写，继续使用其他题型吗？",
                    "听写不可用", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return null;
                dictation = false;
            }
            var prepared = new GameEngine(loader, notebooks);
            prepared.StartDeck(words, options.freeExample, dictation, options.freeSpelling,
                options.freeTaskOrder, options.freeShowFirstLetter, options.freeRetryOnWrong,
                options.freeSource == "favorites");
            if (prepared.CurrentDeck.Count > 0) return prepared;
            footerHint.Text = "当前范围没有可练习的题目";
            return null;
        }

        private static string PracticeRangeName(StudySettings options)
        {
            if (options.freeSource == "favorites") return "收藏夹练习";
            var books = options.freeRanges;
            if (books == null || books.Count == 0) return "自由练习";
            if (books.Count == 1 && books[0].units.Count > 0)
            {
                var units = books[0].units;
                return books[0].book + " · " + units[0] + (units.Count == 1 ? "" : " 等 " + units.Count + " 个单元");
            }
            return books.Count + " 本 · " + books.Sum(b => b.units.Count) + " 个单元";
        }

        internal void RequestCoverage()
        {
            if (SaveSettings()) CoverageRequested = true;
        }

        internal void RequestReview()
        {
            if (SaveSettings()) ReviewRequested = true;
        }

        internal bool HasPersistentSaveButtonForTests()
        {
            return persistentSaveButton != null && persistentSaveButton.Parent != null
                && !(persistentSaveButton.Parent is TabPage);
        }

        internal Rectangle GuideTabScreen(string title)
        {
            return navigation.ScreenBounds(title);
        }

        public void DetachFreeSettings()
        {
            if (freePracticePanel != null && freePracticePanel.Parent != null)
                freePracticePanel.Parent.Controls.Remove(freePracticePanel);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (speechPreview != null) { speechPreview.Dispose(); speechPreview = null; }
            DetachFreeSettings();
            base.OnFormClosing(e);
        }

        private static FlowLayoutPanel Page(TabControl tabs, string title)
        {
            TabPage page = new TabPage(title) { BackColor = Theme.Background, ForeColor = Theme.Text };
            tabs.TabPages.Add(page);
            ModernCard card = new ModernCard { Dock = DockStyle.Fill,
                Margin = Padding.Empty, Padding = new Padding(9, 18, 9, 16) };
            page.Controls.Add(card);
            var flow = new SettingsStack();
            flow.SuspendLayout();
            card.Controls.Add(flow);
            return flow;
        }

        private static Label Label(string text, int width)
        {
            int measured = TextRenderer.MeasureText(text ?? string.Empty, Theme.UiFont,
                new Size(width, int.MaxValue), TextFormatFlags.WordBreak).Height;
            return new Label { Text = text, Width = width, Height = Math.Max(36, measured + 8),
                BackColor = Theme.Background, ForeColor = Theme.Text,
                TextAlign = ContentAlignment.MiddleLeft };
        }

        private static Panel Row(string label, Control input, int labelWidth)
        {
            Label title = Label(label, labelWidth);
            title.AutoEllipsis = true;
            input.AccessibleName = label;
            if (input is NumericUpDown) return new SettingsNumberRow(title, (NumericUpDown)input);
            int preferred = input.Width;
            Panel row = new Panel { Width = 730, Height = Math.Max(49, input.Height + 14),
                BackColor = ModernUI.Card };
            row.Controls.Add(title);
            row.Controls.Add(input);
            Action size = delegate
            {
                int width = Math.Min(preferred, Math.Max(70, row.Width - 210));
                int edge = row.Width - width;
                title.SetBounds(0, 0, Math.Max(30, edge - 12), row.Height);
                input.SetBounds(edge, Math.Max(0, (row.Height - input.Height) / 2), width, input.Height);
            };
            row.Resize += delegate { size(); };
            input.SizeChanged += delegate { size(); };
            size();
            return row;
        }

        private static NumericUpDown Number(int value, int min, int max)
        {
            return new NumericUpDown { Width = 90, Minimum = min, Maximum = max,
                Value = Math.Min(max, Math.Max(min, value)), BackColor = Theme.Surface, ForeColor = Theme.Text };
        }

        private static CheckBox Check(string text, bool value)
        {
            int measured = TextRenderer.MeasureText(text ?? string.Empty, Theme.UiFont,
                new Size(560, int.MaxValue), TextFormatFlags.WordBreak).Height;
            return new SettingsCheck { Text = text, Checked = value, Width = 570,
                Height = Math.Max(38, measured + 9),
                BackColor = ModernUI.Card, ForeColor = Theme.Text };
        }

        private static Button Button(string text, EventHandler click)
        {
            Button button = new ModernButton { Text = text, Width = Math.Max(176,
                TextRenderer.MeasureText(text, Theme.UiFont).Width + 34), Height = 46 };
            ((ModernButton)button).AllowKeyboard();
            button.Click += click;
            return button;
        }

        private void BuildPlanTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "每日计划");
            dailyGoal = Number(draft.dailyWordGoal, 1, 9999);
            a = Number(draft.newCount, 0, 10000);
            b = Number(draft.listCount, 0, 10000);
            c = Number(draft.problemCount, 0, 10000);
            var goalRow = Row("每天答对的不同词数", dailyGoal, 330);
            page.Controls.Add(goalRow);
            page.Controls.Add(Label("每天 04:01 开始计算。新学、复习和自由练习都计入目标，订正也算。", 720));
            new SettingsFold(page, "每轮学习数量", true,
                Row("新学词数", a, 300), Row("复习历史列表数", b, 300), Row("错题与易错词数", c, 300));
            random = Check("跨单元随机抽取", draft.randomExtraction);
            overlap = Check("同一个词当天可同时参加列表复习和错题复习", draft.allowOverlap);
            carryCount = Check("跨日优先词计入新学词数", draft.carryOverCountsInNewCount);
            carryPreview = Check("跨日优先词重新预习", draft.carryOverPreview);
            var quotaRows = new List<Control> { random, overlap, carryCount, carryPreview,
                Label("下方设置每本词书的新学配额。开始前还可以调整。", 710) };
            foreach (string book in loader.GetAvailableBooks())
            {
                int current = draft.defaultBookCounts.ContainsKey(book) ? draft.defaultBookCounts[book] : 0;
                NumericUpDown count = Number(current, 0, 10000);
                quotas.Add(book, count);
                quotaRows.Add(Row(book, count, 360));
            }
            var quotaFold = new SettingsFold(page, "抽取规则与词书配额", false, quotaRows.ToArray());
            quotaFold.Click += delegate
            {
                if (!quotaFold.Expanded || countsLoaded) return;
                RefreshAvailableCounts();
            };
            reduceMotion = Check("减少动效，保留答对、斩词和达标提示", draft.reduceMotion);
            timerEnabled = Check("显示并记录学习用时", draft.timerEnabled);
            timerPrecision = new DarkComboBox { Width = 260 };
            timerPrecision.Items.AddRange(new object[] { "精确到分钟", "精确到毫秒" });
            timerPrecision.SelectedIndex = draft.timerPrecision == "millisecond" ? 1 : 0;
            new SettingsFold(page, "计时与动效", false, reduceMotion, timerEnabled,
                Row("计时器精度", timerPrecision, 320),
                Label("暂停、切换窗口或离开练习后停止计时。统计按分钟显示。", 710));
        }

        // Counting unstudied entries reads every book. Do it only when
        // the user actually opens the quota editor.
        private void RefreshAvailableCounts()
        {
            Dictionary<string, int> available = store.AvailableCounts();
            foreach (var book in quotas)
            {
                int count;
                available.TryGetValue(book.Key, out count);
                var label = book.Value.Parent.Controls.OfType<Label>().First();
                label.Text = book.Key + "  ·  可抽 " + count;
            }
            countsLoaded = true;
        }

        private static FlowLayoutPanel Buttons(params Button[] buttons)
        {
            var panel = new FlowLayoutPanel { Width = 720, Height = 58, WrapContents = true,
                BackColor = ModernUI.Card, Margin = new Padding(0, 2, 0, 4) };
            foreach (var b in buttons)
            {
                b.Margin = new Padding(3, 4, 9, 4);
                panel.Controls.Add(b);
            }
            panel.Resize += delegate
            {
                int x = 0, y = 0, h = 0;
                foreach (var b in buttons)
                {
                    if (x > 0 && x + b.Width + b.Margin.Horizontal > panel.Width)
                    { y += h; h = 0; x = 0; }
                    x += b.Width + b.Margin.Horizontal;
                    h = Math.Max(h, b.Height + b.Margin.Vertical);
                }
                if (panel.Height != y + h) panel.Height = y + h;
            };
            return panel;
        }

        private void BuildAnswerTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "答题与归档");
            relaxedPhrases = Check("词组宽松判定", !draft.strictPhrases);
            fuzzy = Check("接受手动添加的答案和单词的斜线变体", draft.fuzzyAnswers);
            page.Controls.Add(relaxedPhrases);
            page.Controls.Add(Label("斜线选一项，括号内容可省略，sb.、sth. 和 one’s 可换成对应代词。例句仍按原句词形判定。", 720));
            page.Controls.Add(fuzzy);
            Button acceptedAnswers = Button("管理可接受答案", delegate
            {
                using (var form = new AcceptedAnswersForm(store, loader)) form.ShowDialog(this);
            });
            page.Controls.Add(acceptedAnswers);
            exampleFirstLetter = Check("例句先提示首字母，再显示中文释义", draft.exampleFirstLetterHints);
            dictationMeaningHint = Check("听写时，输入框为空可用提示键查看释义", draft.dictationMeaningHint);
            reviewFirstLetter = Check("每日错题复习的拼写题直接显示首字母", notebooks.ReviewFirstLetter);
            new SettingsFold(page, "作答提示", true, exampleFirstLetter, dictationMeaningHint, reviewFirstLetter);

            newQuestionOrder = QuestionOrderCombo(draft.newQuestionOrder);
            listQuestionOrder = QuestionOrderCombo(draft.listQuestionOrder);
            problemQuestionOrder = QuestionOrderCombo(draft.problemQuestionOrder);
            newTaskOrder = TaskOrder(draft.newTaskOrder);
            listTaskOrder = TaskOrder(draft.listTaskOrder);
            problemTaskOrder = TaskOrder(draft.problemTaskOrder);
            problemFreeTaskOrder = TaskOrder(draft.problemFreeTaskOrder);
            var modes = new List<Control>();
            var newModes = Modes("新学", draft.newExample, draft.newDictation, draft.newSpelling,
                newQuestionOrder, newTaskOrder, out newExample, out newDictation, out newSpelling);
            modes.Add(newModes);
            modes.Add(Modes("历史列表复习", draft.listExample, draft.listDictation, draft.listSpelling,
                listQuestionOrder, listTaskOrder, out listExample, out listDictation, out listSpelling));
            modes.Add(Modes("错题与易错词复习", draft.problemExample, draft.problemDictation, draft.problemSpelling,
                problemQuestionOrder, problemTaskOrder, out problemExample, out problemDictation, out problemSpelling));
            if (freePracticePanel == null || collectFreeSettings == null)
            {
                freeQuestionOrder = QuestionOrderCombo(draft.freeQuestionOrder, "范围内随机");
                freeTaskOrder = TaskOrder(draft.freeTaskOrder);
                modes.Add(Modes("自由练习", draft.freeExample, draft.freeDictation, draft.freeSpelling,
                    freeQuestionOrder, freeTaskOrder, out freeExample, out freeDictation, out freeSpelling));
            }
            modes.Add(Modes("错题自由模式", draft.problemFreeExample, draft.problemFreeDictation,
                draft.problemFreeSpelling, null, problemFreeTaskOrder,
                out problemFreeExample, out problemFreeDictation, out problemFreeSpelling));
            problemFreeShowFirstLetter = Check("错题自由模式拼写题直接显示首字母", draft.problemFreeShowFirstLetter);
            problemFreeRetryOnWrong = Check("错题自由模式答错后重试", draft.problemFreeRetryOnWrong);
            modes.Add(problemFreeShowFirstLetter);
            modes.Add(problemFreeRetryOnWrong);
            typeFold = new SettingsFold(page, "题型与出题顺序", false, modes.ToArray());

            exampleTarget = Number(draft.exampleCorrectTarget, 0, 99);
            dictationTarget = Number(draft.dictationCorrectTarget, 0, 99);
            spellingTarget = Number(draft.spellingCorrectTarget, 0, 99);
            dueOnly = Check("只抽取已到复习时间的错题和易错词", draft.reviewDueOnly);
            days = new TextBox { Width = 275, Text = string.Join(",", draft.reviewDays ?? new[] { 1, 3, 7, 14 }) };
            Button manageNotebooks = Button("管理全部单词本", delegate
            {
                using (var form = new NotebookManagerForm(loader, notebooks, (Keys)draft.favoriteKey))
                    form.ShowDialog(this);
            });
            var recent = Button("最近 5 次操作", delegate
            {
                using (var form = new NotebookManagerForm(loader, notebooks, (Keys)draft.favoriteKey))
                { form.ShowRecent(); form.ShowDialog(this); }
            });
            var clear = Button("清空错题本", delegate { if (ClearWrongRequested != null) ClearWrongRequested(); });
            clear.Visible = freePracticePanel != null;
            archiveFold = new SettingsFold(page, "复习间隔与单词本", false, dueOnly,
                Row("间隔天数，用逗号分隔", days, 320),
                Label("错题转入易错本需要同时满足以下三项。只计首次作答，“斩”可手动移入已掌握。", 720),
                Row("例句首次答对次数", exampleTarget, 320), Row("听写首次答对次数", dictationTarget, 320),
                Row("拼写首次答对次数", spellingTarget, 320), Buttons(manageNotebooks, recent, clear));
        }

        private static Panel Modes(string title, bool examples, bool listen, bool spelling,
            ComboBox order, ListBox tasks, out CheckBox example, out CheckBox dictation, out CheckBox word)
        {
            var panel = new Panel { Width = 720, Height = 207 };
            var caption = Label(title, 245);
            caption.Location = new Point(0, 3);
            panel.Controls.Add(caption);
            if (order != null)
            {
                order.Width = 205;
                order.Location = new Point(panel.Width - order.Width, 6);
                order.Anchor = AnchorStyles.Right | AnchorStyles.Top;
                panel.Controls.Add(order);
            }
            example = Check("例句填空", examples);
            dictation = Check("听写", listen);
            word = Check("普通拼写", spelling);
            int x = 0;
            foreach (var option in new[] { example, dictation, word })
            {
                option.AccessibleName = title + " " + option.Text;
                option.SetBounds(x, 46, 165, 40);
                panel.Controls.Add(option);
                x += 168;
            }
            var editor = OrderEditor(tasks);
            editor.SetBounds(0, 92, panel.Width, 112);
            editor.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            panel.Controls.Add(editor);
            return panel;
        }

        private static ComboBox QuestionOrderCombo(string value, string randomLabel = "词书内随机")
        {
            ComboBox combo = new DarkComboBox { Width = 300 };
            combo.Items.AddRange(new object[] { "顺序", "单元内随机", randomLabel });
            combo.SelectedIndex = value == "unit_random" ? 1 : value == "book_random" ? 2 : 0;
            return combo;
        }

        private static string QuestionOrderValue(ComboBox combo)
        {
            return combo.SelectedIndex == 1 ? "unit_random" : combo.SelectedIndex == 2
                ? "book_random" : "sequential";
        }

        private static string ModeDisplay(string mode)
        {
            return mode == "example" ? "例句填空" : mode == "dictation" ? "听写" : "普通拼写";
        }

        private static string ModeValue(string display)
        {
            return display == "例句填空" ? "example" : display == "听写" ? "dictation" : "spelling";
        }

        private static ListBox TaskOrder(IEnumerable<string> order)
        {
            var list = new ListBox { Width = 240, Height = 106, IntegralHeight = false,
                BackColor = Theme.Surface, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
                AccessibleName = "题型先后顺序" };
            foreach (string mode in order ?? new[] { "example", "dictation", "spelling" })
                list.Items.Add(ModeDisplay(mode));
            foreach (string mode in new[] { "example", "dictation", "spelling" })
                if (!list.Items.Contains(ModeDisplay(mode))) list.Items.Add(ModeDisplay(mode));
            list.SelectedIndex = 0;
            return list;
        }

        private static Panel OrderEditor(ListBox list)
        {
            var panel = new Panel { Width = 720, Height = 112 };
            var caption = Label("题型先后", 143);
            caption.Location = new Point(1, 1);
            Button up = Button("上移", delegate { MoveSelected(list, -1); });
            Button down = Button("下移", delegate { MoveSelected(list, 1); });
            up.Width = down.Width = 100;
            panel.Controls.Add(caption);
            panel.Controls.Add(list);
            panel.Controls.Add(up);
            panel.Controls.Add(down);
            Action fit = delegate
            {
                int right = panel.Width - 100;
                up.Location = new Point(right, 1);
                down.Location = new Point(right, 60);
                list.SetBounds(153, 1, Math.Max(80, right - 166), 106);
            };
            panel.Resize += delegate { fit(); };
            fit();
            return panel;
        }

        private static void MoveSelected(ListBox list, int delta)
        {
            int current = list.SelectedIndex;
            int target = current + delta;
            if (current < 0 || target < 0 || target >= list.Items.Count) return;
            object item = list.Items[current];
            list.Items.RemoveAt(current);
            list.Items.Insert(target, item);
            list.SelectedIndex = target;
        }

        private static List<string> TaskOrderValues(ListBox list)
        {
            return list.Items.Cast<object>().Select(x => ModeValue(x.ToString())).ToList();
        }

        private void BuildLibraryTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "词书管理");
            page.Controls.Add(Label("支持 CSV、TXT 和 XLSX。导入前可预览，同名词书与单元会保留。", 750));
            managedBook = new DarkComboBox { Width = 360 };
            managedBook.SelectedIndexChanged += delegate
            {
                string selected = managedBook.SelectedItem as string ?? string.Empty;
                renamedBook.Text = selected;
                RefreshManagedBookSummary();
            };
            page.Controls.Add(Row("当前词书", managedBook, 320));
            managedBookSummary = Label(string.Empty, 1000);
            page.Controls.Add(managedBookSummary);
            renamedBook = new TextBox { Width = 360 };
            page.Controls.Add(Row("重命名为", renamedBook, 320));
            page.Controls.Add(Buttons(Button("重命名词书", delegate { RenameSelectedBook(); }),
                Button("自建词库与导出", delegate { OpenStudio(null); }),
                Button("为当前词书添加单元", delegate
            {
                string current = managedBook.SelectedItem as string;
                if (current != null) OpenStudio(current);
                else MessageBox.Show(this,"请先新建词书。","词书管理");
            })));
            page.Controls.Add(Label("导入和重命名会立即生效。", 710));
        }

        private void RefreshManagedBooks(string select)
        {
            List<string> books = loader.GetAvailableBooks();
            managedBook.Items.Clear();
            managedBook.Items.AddRange(books.Cast<object>().ToArray());
            if (!string.IsNullOrWhiteSpace(select))
            {
                int index = books.FindIndex(x => string.Equals(x, select, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) managedBook.SelectedIndex = index;
            }
            if (managedBook.SelectedIndex < 0 && managedBook.Items.Count > 0) managedBook.SelectedIndex = 0;
            RefreshManagedBookSummary();
        }

        private void RefreshManagedBookSummary()
        {
            string book = managedBook == null ? null : managedBook.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(book))
            {
                if (managedBookSummary != null) managedBookSummary.Text = "当前没有可用词书。可以在下方新建词书。";
                return;
            }
            List<string> units = loader.GetUnitsForBook(book);
            int words = loader.LoadWordList(book, units).Count;
            managedBookSummary.Text = book + "  " + units.Count + " 个单元  " + words + " 个词条";
        }

        private void OpenStudio(string existing)
        {
            List<string> before = loader.GetAvailableBooks();
            if (!WordbookStudio.Show(this,loader,loader.DataDirectory,existing)) return;
            RefreshManagedBooks(existing ?? loader.GetAvailableBooks().Except(before).FirstOrDefault());
            if (BookChanged != null) BookChanged(null, null);
            if (countsLoaded) RefreshAvailableCounts();
            MessageBox.Show(this,"导入成功。关闭设置后，自由练习与每日新学即会读取新词条。","自建词库");
        }

        private void RenameSelectedBook()
        {
            string oldName = managedBook.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(oldName)) return;
            string newName;
            try { newName = DataLoader.ValidateDataName(renamedBook.Text, "新词书名称"); }
            catch (Exception error) { MessageBox.Show(this, error.Message, "名称无效"); return; }
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return;
            if (MessageBox.Show(this, "确定将词书“" + oldName + "”重命名为“" + newName + "”吗？",
                "重命名词书", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                backups.Create(true, store.Settings.autoBackupKeep);
                loader.RenameBook(oldName, newName);
                try { store.RenameBookReferences(oldName, newName); }
                catch
                {
                    loader.RenameBook(newName, oldName);
                    throw;
                }
                if (string.Equals(draft.examBook, oldName, StringComparison.OrdinalIgnoreCase))
                    draft.examBook = newName;
                FreeBookRange.Rename(draft, oldName, newName);
                if (quotas.ContainsKey(oldName))
                {
                    quotas[newName] = quotas[oldName];
                    quotas.Remove(oldName);
                    Label text = quotas[newName].Parent.Controls.OfType<Label>().FirstOrDefault();
                    if (text != null) text.Text = newName + text.Text.Substring(oldName.Length);
                    quotas[newName].AccessibleName = newName;
                }
                if (BookChanged != null) BookChanged(oldName, newName);
                RefreshManagedBooks(newName);
                MessageBox.Show(this, "词书已重命名。", "完成");
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, "重命名失败"); }
        }

        private TextBox Shortcut(int key, bool allowPlain, bool allowEscape = false)
        {
            TextBox capture = new TextBox { ReadOnly = true, Width = 240,
                Text = new KeysConverter().ConvertToString((Keys)key) };
            capture.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs e)
            {
                if (allowEscape && e.KeyCode == Keys.Escape) e.IsInputKey = true;
            };
            capture.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey
                    || e.KeyCode == Keys.Menu) return;
                if (e.KeyCode == Keys.Escape)
                {
                    if (!allowEscape) return;
                    capture.Tag = (int)Keys.Escape;
                    capture.Text = new KeysConverter().ConvertToString(Keys.Escape);
                    return;
                }
                if (!allowPlain && (e.KeyData & Keys.Modifiers) == Keys.None)
                {
                    MessageBox.Show(this, "此快捷键需包含 Ctrl、Alt 或 Shift，以免误触发。", "快捷键");
                    return;
                }
                capture.Tag = (int)e.KeyData;
                capture.Text = new KeysConverter().ConvertToString(e.KeyData);
            };
            capture.Tag = key;
            return capture;
        }

        private void BuildFavoritesTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "收藏夹");
            Label summary = Label(string.Empty, 1000);
            Action refresh = delegate
            {
                FavoriteFolder target = notebooks.GetFavoriteFolder(notebooks.DefaultFavoriteFolderId);
                summary.Text = "当前有 " + notebooks.FavoriteFolders.Count + " 个收藏夹，共 "
                    + notebooks.GetFavoriteWords().Count + " 个收藏词。快捷收藏夹为“" + target.name + "”。";
            };
            refresh(); page.Controls.Add(summary);
            Button manage = Button("打开收藏夹管理", delegate
            {
                using (FavoriteManagerForm form = new FavoriteManagerForm(loader, notebooks, (Keys)store.Settings.favoriteKey))
                    form.ShowDialog(this);
                refresh();
            });
            manage.Width = 260; page.Controls.Add(manage);
            page.Controls.Add(Label("用收藏快捷键快速收录单词。点“收藏到…”可同时选多个收藏夹。", 780));
            page.Controls.Add(Label("要复习收藏词，请在自由练习中把来源改为“收藏夹”。", 780));
        }

        private void BuildShortcutTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "快捷键");
            page.Controls.Add(Label("点选输入框，按下新组合键。预习和例句提示可以共用一个按键。", 780));
            previewKey = Shortcut(draft.previewKey, true);
            exampleHintKey = Shortcut(draft.exampleHintKey, true);
            previousPageKey = Shortcut(draft.previousPageKey, false);
            nextPageKey = Shortcut(draft.nextPageKey, false);
            favoriteKey = Shortcut(draft.favoriteKey, false);
            masteryKey = Shortcut((int)notebooks.MasteryShortcut, false);
            undoKey = Shortcut(draft.undoKey, false);
            backupKey = Shortcut(draft.manualBackupKey, false);
            pauseKey = Shortcut(draft.pauseKey, true, true);
            speechReplayKey = Shortcut(pronunciationDraft.replayKey, false);
            Panel shortcutGuideRow = Row("预习下一层", previewKey, 320);
            page.Controls.Add(shortcutGuideRow);
            page.Controls.Add(Row("例句提示与提交", exampleHintKey, 320));
            page.Controls.Add(Row("重播单词", speechReplayKey, 320));
            page.Controls.Add(Row("上一页", previousPageKey, 320));
            page.Controls.Add(Row("下一页", nextPageKey, 320));
            page.Controls.Add(Row("加入或移出快捷收藏夹", favoriteKey, 320));
            page.Controls.Add(Row("斩当前词", masteryKey, 320));
            page.Controls.Add(Row("撤销上一个词", undoKey, 320));
            page.Controls.Add(Row("暂停或继续", pauseKey, 320));
            page.Controls.Add(Row("手动备份", backupKey, 320));
            undoLimit = Number(draft.undoLimit, 0, 5);
            page.Controls.Add(Row("保留撤销步数（最多 5 步）", undoLimit, 320));
        }

        private void BuildPronunciationTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "单词朗读");
            page.Controls.Add(Label("内置美音和英音，离线可用。导入的词条若无录音，会使用 Windows 英语语音。", 720));
            speechEnabled = Check("启用单词朗读", pronunciationDraft.enabled);
            speechAutomatic = Check("展示新单词时自动朗读一次", pronunciationDraft.automatic);
            page.Controls.Add(speechEnabled);
            page.Controls.Add(speechAutomatic);
            speechVoice = new DarkComboBox { Width = 390 };
            page.Controls.Add(Row("朗读音色", speechVoice, 420));
            voiceHint = Label("内置语音不可用，请重新下载完整包或安装 Windows 英语语音。", 720);
            voiceHint.Visible = false;
            page.Controls.Add(voiceHint);
            speechRate = Number(pronunciationDraft.rate, -10, 10);
            page.Controls.Add(Row("语速（-10 最慢，10 最快）", speechRate, 420));
            speechVolume = new TrackBar { Minimum = 0, Maximum = 100,
                Value = Math.Min(100, Math.Max(0, pronunciationDraft.volume)),
                Width = 350, AutoSize = false, Height = 38, TickStyle = TickStyle.None,
                SmallChange = 1, LargeChange = 10, BackColor = Theme.Background };
            speechVolumeValue = new Label { Width = 70, Height = 38,
                TextAlign = ContentAlignment.MiddleLeft, BackColor = Theme.Background,
                ForeColor = Theme.Text };
            Panel volumeControl = new Panel { Width = 440, Height = 42,
                BackColor = Theme.Background };
            speechVolume.Location = new Point(0, 2);
            speechVolumeValue.Location = new Point(362, 1);
            volumeControl.Controls.Add(speechVolume);
            volumeControl.Controls.Add(speechVolumeValue);
            Action updateVolume = delegate { speechVolumeValue.Text = speechVolume.Value + "%"; };
            speechVolume.ValueChanged += delegate { updateVolume(); };
            updateVolume();
            page.Controls.Add(Row("朗读音量", volumeControl, 420));
            page.Controls.Add(Label("可在“快捷键”中更改重播按键。", 720));
            page.Controls.Add(Button("试听 " + VoicePack.PreviewWord, delegate { PreviewPronunciation(); }));
            page.Controls.Add(Button("语音来源与许可", delegate
            {
                using (Form viewer = new Form { Text = "离线语音与第三方声明", StartPosition = FormStartPosition.CenterParent,
                    Size = new Size(760, 560), MinimizeBox = false, ShowInTaskbar = false })
                {
                    viewer.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill,
                        ScrollBars = ScrollBars.Vertical, BackColor = Theme.Background, ForeColor = Theme.Text,
                        Text = (VoicePack.Text("NOTICES.txt") + "\n\nConcentus\n" + VoicePack.Text("Concentus.LICENSE.txt"))
                            .Replace("\r\n", "\n").Replace("\n", Environment.NewLine) });
                    viewer.ShowDialog(this);
                }
            }));
        }

        private void LoadVoices()
        {
            bool bundled = VoicePack.Available;
            speechVoice.Items.Add(bundled ? "自动 · 优先使用内置美音" : "自动选择英语语音");
            if (bundled)
            {
                speechVoice.Items.Add(VoicePack.American);
                speechVoice.Items.Add(VoicePack.British);
            }
            foreach (string name in WordPronouncer.GetEnglishVoices()) speechVoice.Items.Add(name);
            voiceHint.Visible = speechVoice.Items.Count == 1;
            int selected = string.IsNullOrWhiteSpace(pronunciationDraft.voice)
                ? 0 : speechVoice.Items.IndexOf(pronunciationDraft.voice);
            if (selected < 0)
            {
                selected = speechVoice.Items.Add(pronunciationDraft.voice);
                voiceHint.Text = "之前选择的音色尚未安装，朗读时会尝试使用其他英语语音。";
                voiceHint.Visible = true;
            }
            speechVoice.SelectedIndex = selected;
            voicesLoaded = true;
        }

        private void BuildUpdateTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "程序更新");
            if (UpdateService.IsolatedPreview)
            {
                page.Controls.Add(Label("当前为 " + UpdateService.DisplayVersion, 1050));
                page.Controls.Add(Label("体验版只使用本文件夹中的学习记录，进度与备份独立保存。正式版的学习记录不会同步改变。", 1050));
                page.Controls.Add(Label("体验期间已暂停联网检查和自动更新，保留原来的更新选项。", 1050));
                return;
            }
            page.Controls.Add(Label("程序从项目 GitHub Releases 获取稳定版本。自动安装前必须同时找到升级包 ZIP 和 SHA256SUMS.txt，并通过校验。", 1050));
            page.Controls.Add(Label("安装前会创建完整手动备份；更新只替换程序文件，不会覆盖 data、学习进度、单词本、外观、导入词书、备份或用户设置。", 1050));
            updateOnStartup = Check("每次启动程序时自动检查更新（网络失败时不打扰）",
                draft.checkUpdatesOnStartup);
            page.Controls.Add(updateOnStartup);
            Button check = Button("立即检查更新", delegate
            {
                new UpdateService(AppPaths.FindProjectRoot(), backups).CheckAsync(this, false);
            });
            check.Width = 220; check.Height = 48;
            page.Controls.Add(check);
        }

        private void CollectPronunciation()
        {
            pronunciationDraft.enabled = speechEnabled.Checked;
            pronunciationDraft.automatic = speechAutomatic.Checked;
            if (voicesLoaded) pronunciationDraft.voice = speechVoice.SelectedIndex <= 0
                ? string.Empty : speechVoice.SelectedItem.ToString();
            pronunciationDraft.rate = (int)speechRate.Value;
            pronunciationDraft.volume = (int)speechVolume.Value;
            pronunciationDraft.replayKey = (int)speechReplayKey.Tag;
        }

        private void PreviewPronunciation()
        {
            CollectPronunciation();
            if (speechPreview != null) speechPreview.Dispose();
            speechPreview = new WordPronouncer(pronunciationDraft, this,
                delegate(string problem) { MessageBox.Show(this, problem, "朗读试听"); });
            string error;
            if (!speechPreview.Speak(VoicePack.PreviewWord, out error))
                MessageBox.Show(this, error ?? "请先启用单词朗读。", "朗读试听");
        }

        private bool SaveSettings() { return SaveAndClose(false); }

        private bool SaveAndClose(bool startPractice)
        {
            if (PreviewOnly || saving) return false;
            saving = true;
            try
            {
                if (!CommitSettings(startPractice)) return false;
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message, "设置未保存");
                return false;
            }
            finally { saving = false; }
        }

        private void PersistSettings() { CommitSettings(false); }

        private bool CommitSettings(bool startPractice)
        {
            int previewValue = (int)previewKey.Tag;
            int exampleValue = (int)exampleHintKey.Tag;
            int previousPageValue = (int)previousPageKey.Tag;
            int nextPageValue = (int)nextPageKey.Tag;
            int favoriteValue = (int)favoriteKey.Tag;
            int masteryValue = (int)masteryKey.Tag;
            int undoValue = (int)undoKey.Tag;
            int backupValue = (int)backupKey.Tag;
            int pauseValue = (int)pauseKey.Tag;
            int speechValue = (int)speechReplayKey.Tag;
            int[] exclusiveKeys = { previousPageValue, nextPageValue, favoriteValue, masteryValue,
                undoValue, backupValue, pauseValue, speechValue };
            if (StudySettings.UsesAnswerCharacter(pauseValue) || StudySettings.UsesAnswerCharacter(exampleValue)
                || pauseValue == (int)Keys.Enter)
            {
                SelectTab("快捷键");
                throw new InvalidOperationException("暂停和例句提示不能占用输入用的字母、数字、标点或空格。建议使用 Esc 暂停、Enter 提示。");
            }
            if (exclusiveKeys.Distinct().Count() != exclusiveKeys.Length
                || exclusiveKeys.Contains(previewValue) || exclusiveKeys.Contains(exampleValue))
            {
                SelectTab("快捷键");
                throw new InvalidOperationException("快捷键有冲突，请为不同操作设置不同的按键。");
            }
            string[] parts = days.Text.Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
            int[] intervals = new int[parts.Length];
            for (int i = 0; i < parts.Length; ++i)
                if (!int.TryParse(parts[i].Trim(), out intervals[i])) intervals[i] = -1;
            if (intervals.Length == 0 || intervals.Any(x => x < 0 || x > 3650))
            {
                SelectTab("答题与归档");
                archiveFold.Expand(true);
                days.Focus();
                throw new InvalidOperationException("请输入 0 到 3650 之间的整数，多项用逗号分隔。");
            }
            draft.dailyWordGoal = (int)dailyGoal.Value;
            draft.reduceMotion = reduceMotion.Checked;
            draft.uiPalette = palette.Value;
            draft.hideWallpapers = !showWallpapers.Checked;
            draft.newCount = (int)a.Value; draft.listCount = (int)b.Value;
            draft.problemCount = (int)c.Value;
            draft.randomExtraction = random.Checked; draft.allowOverlap = overlap.Checked;
            draft.carryOverCountsInNewCount = carryCount.Checked;
            draft.carryOverPreview = carryPreview.Checked;
            draft.newExample = newExample.Checked; draft.newDictation = newDictation.Checked;
            draft.newSpelling = newSpelling.Checked;
            draft.listExample = listExample.Checked; draft.listDictation = listDictation.Checked;
            draft.listSpelling = listSpelling.Checked;
            draft.problemExample = problemExample.Checked;
            draft.problemDictation = problemDictation.Checked;
            draft.problemSpelling = problemSpelling.Checked;
            draft.problemFreeExample = problemFreeExample.Checked;
            draft.problemFreeDictation = problemFreeDictation.Checked;
            draft.problemFreeSpelling = problemFreeSpelling.Checked;
            draft.problemFreeShowFirstLetter = problemFreeShowFirstLetter.Checked;
            draft.problemFreeRetryOnWrong = problemFreeRetryOnWrong.Checked;
            if (freeQuestionOrder != null)
            {
                draft.freeExample = freeExample.Checked;
                draft.freeDictation = freeDictation.Checked;
                draft.freeSpelling = freeSpelling.Checked;
                draft.freeQuestionOrder = QuestionOrderValue(freeQuestionOrder);
            }
            draft.newQuestionOrder = QuestionOrderValue(newQuestionOrder);
            draft.listQuestionOrder = QuestionOrderValue(listQuestionOrder);
            draft.problemQuestionOrder = QuestionOrderValue(problemQuestionOrder);
            draft.newTaskOrder = TaskOrderValues(newTaskOrder);
            draft.listTaskOrder = TaskOrderValues(listTaskOrder);
            draft.problemTaskOrder = TaskOrderValues(problemTaskOrder);
            draft.freeTaskOrder = TaskOrderValues(freeTaskOrder);
            draft.problemFreeTaskOrder = TaskOrderValues(problemFreeTaskOrder);
            draft.exampleFirstLetterHints = exampleFirstLetter.Checked;
            draft.dictationMeaningHint = dictationMeaningHint.Checked;
            draft.exampleCorrectTarget = (int)exampleTarget.Value;
            draft.dictationCorrectTarget = (int)dictationTarget.Value;
            draft.spellingCorrectTarget = (int)spellingTarget.Value;
            draft.strictPhrases = !relaxedPhrases.Checked;
            draft.fuzzyAnswers = fuzzy.Checked; draft.reviewDays = intervals;
            draft.reviewDueOnly = dueOnly.Checked;
            draft.previewKey = previewValue; draft.exampleHintKey = exampleValue;
            draft.previousPageKey = previousPageValue;
            draft.nextPageKey = nextPageValue;
            draft.favoriteKey = favoriteValue;
            draft.undoKey = undoValue; draft.manualBackupKey = backupValue;
            draft.pauseKey = pauseValue;
            draft.undoLimit = (int)undoLimit.Value;
            draft.autoBackupMinutes = (int)backupMinutes.Value;
            draft.autoBackupKeep = (int)backupKeep.Value;
            draft.backupBeforeManualEnd = backupBeforeEnd.Checked;
            draft.timerEnabled = timerEnabled.Checked;
            draft.timerPrecision = timerPrecision.SelectedIndex == 1 ? "millisecond" : "minute";
            if (updateOnStartup != null) draft.checkUpdatesOnStartup = updateOnStartup.Checked;
            draft.defaultBookCounts = quotas.ToDictionary(x => x.Key, x => (int)x.Value.Value);
            if (collectFreeSettings != null) collectFreeSettings(draft, true);
            if (!draft.freeExample && !draft.freeDictation && !draft.freeSpelling && freePracticePanel != null)
            {
                SelectTab("自由练习");
                throw new InvalidOperationException("请为自由练习至少选择一种题型。");
            }
            if ((!draft.newExample && !draft.newDictation && !draft.newSpelling)
                || (!draft.listExample && !draft.listDictation && !draft.listSpelling)
                || (!draft.problemExample && !draft.problemDictation && !draft.problemSpelling)
                || (!draft.problemFreeExample && !draft.problemFreeDictation && !draft.problemFreeSpelling)
                || (!draft.freeExample && !draft.freeDictation && !draft.freeSpelling))
            {
                SelectTab("答题与归档");
                typeFold.Expand(true);
                throw new InvalidOperationException("请为每个学习模式至少选择一种题型。");
            }
            CollectPronunciation();
            var copy = new JavaScriptSerializer();
            int previousSpellingTarget = store.Settings.spellingCorrectTarget;
            var next = copy.Deserialize<StudySettings>(copy.Serialize(draft));
            GameEngine prepared = null;
            PracticeSessionState previous = null;
            if (startPractice)
            {
                // Validate the actual deck first. Refusal keeps the settings editor and its unsaved choices open.
                prepared = PreparePractice(next);
                if (prepared == null) return false;
                previous = freePractice.Active;
                if (previous != null)
                {
                    var summary = SessionSummary.FromPractice(previous, freePractice.CurrentAttempts(), true);
                    using (var dialog = new FinishPracticeDialog(previous, summary, prepared.CurrentDeck.Count,
                        next.backupBeforeManualEnd))
                    {
                        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                    }
                    if (next.backupBeforeManualEnd)
                    {
                        saveForBackup();
                        try { backups.Create(true, next.autoBackupKeep); }
                        catch (Exception error)
                        {
                            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                            footerHint.Text = "备份失败，原题单未结算";
                            footerHint.AccessibleDescription = error.Message;
                            return false;
                        }
                    }
                }
            }
            store.SaveTogether(delegate
            {
                store.UpdateSettings(next);
                notebooks.MasteryShortcut = (Keys)masteryValue;
                notebooks.ReviewFirstLetter = reviewFirstLetter.Checked;
                if (draft.spellingCorrectTarget > 0 && draft.spellingCorrectTarget != previousSpellingTarget)
                    notebooks.ReviewCorrectTarget = draft.spellingCorrectTarget;
                if (copy.Serialize(pronunciationDraft) != copy.Serialize(pronunciation.Settings))
                    pronunciation.Save(copy.Deserialize<PronunciationSettings>(copy.Serialize(pronunciationDraft)));
                if (prepared != null)
                {
                    saveRoundBeforeSwitch();
                    freePractice.StartConfirmed(prepared, next.freeSource == "favorites" ? "favorites" : "free",
                        PracticeRangeName(next), previous);
                }
            });
            PreparedPractice = prepared;
            return true;
        }

        private void BuildCalendarTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "学习统计");
            page.Controls.Add(Label("查看今天、近 7 天和近 30 天的正确率与学习时长。", 720));
            page.Controls.Add(Label("在日历中选择一天，双击学习列表即可回看当时的记录。", 720));
            Button open = Button("打开学习统计", delegate
            {
                using (StatisticsForm form = new StatisticsForm(store, new PracticeStore(store.ProjectRoot), appearance))
                    form.ShowDialog(this);
            });
            open.Width = 240; open.Height = 50;
            page.Controls.Add(open);
        }

        private void BuildAppearanceTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "外观");
            page.Controls.Add(Label("选择配色预览，保存后应用到整个界面。", 720));
            palette = new PalettePicker(draft.uiPalette);
            page.Controls.Add(palette);
            showWallpapers = Check("显示壁纸和视频背景（关闭后保留原文件）", !draft.hideWallpapers);
            page.Controls.Add(showWallpapers);
            Button openAppearance = Button("打开外观编辑器", delegate
            {
                using (AppearanceSettingsForm form = new AppearanceSettingsForm(appearance))
                    form.ShowDialog(this);
            });
            page.Controls.Add(openAppearance);
        }

        private void BuildBackupTab(TabControl tabs)
        {
            FlowLayoutPanel page = Page(tabs, "备份");
            backupMinutes = Number(draft.autoBackupMinutes, 1, 1440);
            backupKeep = Number(draft.autoBackupKeep, 1, 100);
            backupBeforeEnd = Check("手动结束列表前额外保存一份手动备份", draft.backupBeforeManualEnd);
            new SettingsFold(page, "自动备份", false, Row("备份间隔（分钟）", backupMinutes, 320),
                Row("最多保留份数", backupKeep, 320), backupBeforeEnd);
            page.Controls.Add(Label("手动备份独立保存。恢复前会再备份当前记录。", 710));
            backupList = new ModernListView { Width = 740, Height = 296, View = View.Details,
                FullRowSelect = true, MultiSelect = false, BackColor = ModernUI.Card,
                ForeColor = Theme.Text, ShowItemToolTips = true };
            backupList.Columns.Add("类型", 90); backupList.Columns.Add("创建时间", 213);
            backupList.Columns.Add("文件数", 95); backupList.Columns.Add("备份编号", 300);
            backupList.SelectedIndexChanged += delegate
            {
                BackupInfo selected = SelectedBackup();
                backupPath.Text = selected == null ? "选择一份备份以查看完整目录。" : selected.path;
            };
            page.Controls.Add(backupList);
            page.Controls.Add(Label("所选备份的完整目录", 1100));
            backupPath = new TextBox { Width = 1100, Height = 70, Multiline = true,
                ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                Text = "选择一份备份以查看完整目录。" };
            page.Controls.Add(backupPath);
            page.Controls.Add(Buttons(Button("立即备份", delegate { CreateManualBackup(); }),
                Button("刷新列表", delegate { RefreshBackups(); }),
                Button("恢复所选", delegate { RestoreSelected(); }),
                Button("删除手动备份", delegate { DeleteSelected(); })));
        }

        private void RefreshBackups()
        {
            backupList.Items.Clear();
            backupPath.Text = "选择一份备份以查看完整目录。";
            foreach (BackupInfo info in backups.List("manual").Concat(backups.List("auto"))
                .OrderByDescending(x => x.createdAt))
            {
                ListViewItem row = new ListViewItem(info.kind == "manual" ? "手动" : "自动");
                row.SubItems.Add(info.createdAt.ToString("yyyy-MM-dd HH:mm:ss"));
                row.SubItems.Add(info.fileCount.ToString());
                row.SubItems.Add(Path.GetFileName(info.path));
                row.ToolTipText = info.path;
                row.Tag = info;
                backupList.Items.Add(row);
            }
            if (backupList.Items.Count > 0)
            {
                backupList.Items[0].Selected = true;
                backupPath.Text = ((BackupInfo)backupList.Items[0].Tag).path;
            }
        }

        private BackupInfo SelectedBackup()
        {
            return backupList.SelectedItems.Count == 0 ? null : backupList.SelectedItems[0].Tag as BackupInfo;
        }

        private void CreateManualBackup()
        {
            try
            {
                Form owner = Owner;
                while (owner != null && !(owner is MainForm)) owner = owner.Owner;
                if (owner != null) ((MainForm)owner).SaveForBackup();
                BackupInfo info = backups.Create(true, store.Settings.autoBackupKeep);
                RefreshBackups();
                MessageBox.Show(this, "手动备份已完成：\n" + info.path, "备份成功");
            }
            catch (Exception error) { MessageBox.Show(this, error.Message, "备份失败"); }
        }

        private void RestoreSelected()
        {
            BackupInfo selected = SelectedBackup();
            if (selected == null) return;
            if (MessageBox.Show(this, "将恢复到 " + selected.createdAt.ToString("yyyy-MM-dd HH:mm:ss")
                + " 的程序和学习记录。退出后会另存一份当前状态。继续吗？",
                "确认恢复", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { backups.BeginRestore(selected.path); }
            catch (Exception error) { MessageBox.Show(this, error.Message, "恢复失败"); }
        }

        private void DeleteSelected()
        {
            BackupInfo selected = SelectedBackup();
            if (selected == null) return;
            if (selected.kind != "manual")
            {
                MessageBox.Show(this, "只能在此手动清理手动备份。", "提示"); return;
            }
            if (MessageBox.Show(this, "确定删除这份手动备份？此操作无法从程序内撤销。",
                "清理备份", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try { backups.DeleteManual(selected.path); RefreshBackups(); }
            catch (Exception error) { MessageBox.Show(this, error.Message, "删除失败"); }
        }
    }

    internal sealed class FinishPracticeDialog : Form
    {
        private readonly ModernButton back, finish;
        private readonly Font headingFont;
        private readonly Font progressFont;

        internal FinishPracticeDialog(PracticeSessionState current, SessionSummary summary, int nextCount,
            bool backup)
        {
            ModernUI.ApplyAppIcon(this);
            Text = "自由练习";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = MinimizeBox = ShowInTaskbar = false;
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            headingFont = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            progressFont = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            int line = Math.Max(26, Font.Height + 6);
            int width = Math.Max(530, TextRenderer.MeasureText("仅统计已答题目，未答题不算错。结算后无法继续当前题单。", Font).Width + 76);
            int pad = Math.Max(22, line - 5);
            int content = width - 2 * pad;
            int y = pad - 4;
            Controls.Add(Line("结算当前题单并开始新一轮？", headingFont, Theme.Text, pad, y, content, line + 14));
            y += line + 28;
            var card = new ModernCard { Bounds = new Rectangle(pad, y, content, 2 * line + 32) };
            string range = string.IsNullOrWhiteSpace(current.rangeLabel)
                ? FreePracticeForm.Module(current.kind) + "  ·  " + current.createdAt.ToString("MM-dd HH:mm") : current.rangeLabel;
            card.Controls.Add(Line(range, Font, Theme.MutedText, 16, 12, content - 32, line));
            string progress = "已答 " + summary.total + " / " + current.engine.deck.Count + " 题";
            progress += summary.total == 0 ? "   ·   不计正确率"
                : "   ·   答对 " + summary.firstCorrect + " 题   ·   正确率 " + summary.Accuracy;
            card.Controls.Add(Line(progress, progressFont, Theme.Text, 16, line + 16, content - 32, line + 4));
            Controls.Add(card);
            y += card.Height + 14;
            Controls.Add(Line("仅统计已答题目，未答题不算错。结算后无法继续当前题单。", Font, Theme.Text,
                pad, y, content, line));
            y += line + 4;
            Controls.Add(Line("新题单共 " + nextCount + " 题" + (backup ? "，结算前会先备份当前进度。" : "。"),
                Font, Theme.MutedText, pad, y, content, line));
            y += line + 20;
            int height = line + 20;
            int positiveWidth = Math.Max(156, TextRenderer.MeasureText("结算并开始", progressFont).Width + 48);
            int negativeWidth = Math.Max(130, TextRenderer.MeasureText("返回设置", Font).Width + 40);
            int split = width - pad - positiveWidth;
            back = new ModernButton { Text = "返回设置", DialogResult = DialogResult.Cancel, Subtle = true,
                TabIndex = 0, Bounds = new Rectangle(split - negativeWidth - 12, y, negativeWidth, height) };
            finish = new ModernButton { Text = "结算并开始", DialogResult = DialogResult.OK, Primary = true,
                TabIndex = 1, Bounds = new Rectangle(split, y, positiveWidth, height) };
            back.AllowKeyboard();
            finish.AllowKeyboard();
            Controls.Add(back);
            Controls.Add(finish);
            CancelButton = back;
            Shown += delegate { back.Focus(); };
            ClientSize = new Size(width, y + height + pad);
        }

        private static Label Line(string text, Font font, Color color, int x, int y, int width, int height)
        {
            return new Label { Text = text, Font = font, ForeColor = color, BackColor = Color.Transparent,
                UseMnemonic = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(x, y, width, height) };
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            // Holding the launch shortcut must never confirm the irreversible action.
            if (keyData == (Keys.Control | Keys.Enter)) return true;
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { headingFont.Dispose(); progressFont.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class StudyListViewerForm : Form
    {
        public StudyListViewerForm(StudyList list)
        {
            ModernUI.ApplyAppIcon(this);
            Text = "学习列表 " + list.id;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = ModernUI.FitWindow(1000, 650);
            MinimumSize = new Size(760, 500);
            TextBox text = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, BackColor = Theme.Background, ForeColor = Theme.Text };
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("创建：" + list.createdAt.ToString("yyyy-MM-dd HH:mm:ss"));
            builder.AppendLine("学习日：" + list.studyDate + "    状态：" + list.status);
            builder.AppendLine("来源列表：" + string.Join(", ", list.sourceListIds ?? new List<string>()));
            builder.AppendLine();
            foreach (StudyItem item in list.items)
                builder.AppendLine(GameEngine.CleanEnglish(item.word) + "  [" +
                    (item.mastered ? "已斩" : item.released ? "跨日返池" :
                    item.exampleComplete && item.spellingComplete ? "已完成" : "未完成") + "]");
            text.Text = builder.ToString();
            Controls.Add(text);
            Theme.Apply(this);
        }
    }

    internal sealed class AcceptedAnswersForm : Form
    {
        private readonly StudyStore store;
        private readonly List<WordEntry> all;
        private readonly ListBox words;
        private readonly TextBox search;
        private readonly TextBox aliases;

        public AcceptedAnswersForm(StudyStore study, DataLoader loader)
        {
            ModernUI.ApplyAppIcon(this);
            store = study;
            all = store.AllWords().Select(x => x.word).ToList();
            Text = "手动可接受答案";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = ModernUI.FitWindow(1180, 760);
            MinimumSize = new Size(900, 620);
            BackColor = Theme.Background; ForeColor = Theme.Text;
            search = new TextBox { Location = new Point(24, 24), Width = 400,
                Anchor = AnchorStyles.Top | AnchorStyles.Left };
            search.TextChanged += delegate { RefreshWords(); };
            Controls.Add(search);
            words = new ListBox { Location = new Point(24, 68), Width = 400, Height = 630,
                BackColor = Theme.Surface, ForeColor = Theme.Text, DisplayMember = "english",
                HorizontalScrollbar = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
            words.SelectedIndexChanged += delegate { ShowWord(); };
            Controls.Add(words);
            Label help = new Label { Text = "每行输入一个可接受答案。开启“额外接受手动答案”后生效。",
                Location = new Point(455, 24), Width = 690, Height = 56,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            Controls.Add(help);
            aliases = new TextBox { Location = new Point(455, 92), Width = 690, Height = 545,
                Multiline = true, ScrollBars = ScrollBars.Vertical,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            Controls.Add(aliases);
            Controls.Add(new Label { Text = "已允许的词组变体无需重复填写。",
                Location = new Point(455, 646), Width = 690, Height = 34,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right });
            Button save = Button("保存此词答案", delegate { Save(); });
            save.Location = new Point(945, 690);
            save.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            Controls.Add(save);
            Theme.Apply(this);
            RefreshWords();
        }

        private static Button Button(string text, EventHandler click)
        {
            Button button = new ModernButton { Text = text, Width = 200, Height = 44 };
            ((ModernButton)button).AllowKeyboard();
            button.Click += click;
            return button;
        }

        private void RefreshWords()
        {
            words.Items.Clear();
            int widest = 0;
            foreach (WordEntry word in all.Where(x => x.english.IndexOf(search.Text,
                StringComparison.CurrentCultureIgnoreCase) >= 0))
            {
                words.Items.Add(word);
                widest = Math.Max(widest, TextRenderer.MeasureText(word.english ?? string.Empty, words.Font).Width);
            }
            words.HorizontalExtent = widest + 24;
        }

        private void ShowWord()
        {
            WordEntry word = words.SelectedItem as WordEntry;
            StudyWord record = word == null ? null : store.FindWord(word);
            aliases.Text = record == null || record.acceptedAnswers == null ? string.Empty :
                string.Join(Environment.NewLine, record.acceptedAnswers);
        }

        private void Save()
        {
            WordEntry word = words.SelectedItem as WordEntry;
            if (word == null) return;
            store.SetAcceptedAnswers(word, aliases.Lines);
            MessageBox.Show(this, "已保存 " + GameEngine.CleanEnglish(word) + " 的可接受答案。", "完成");
        }
    }
}
