using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static partial class StabilityTests
    {
        private static void Flow()
        {
            if (UpdateService.IsolatedPreview)
            {
                string target = Path.Combine(root, "ignored-override");
                string variable = "ENGLISH_DICTATION_PROJECT_ROOT";
                string saved = Environment.GetEnvironmentVariable(variable);
                try
                {
                    Directory.CreateDirectory(Path.Combine(target, "data"));
                    Environment.SetEnvironmentVariable(variable, target);
                    Check(AppPaths.FindProjectRoot().TrimEnd('\\') == root.TrimEnd('\\'),
                        "isolated preview ignores external project roots");
                    string folder = Path.Combine(root, "backups", "restore-helper");
                    Directory.CreateDirectory(folder);
                    string runner = Path.Combine(folder, "main.restore.exe");
                    Check(AppPaths.PreviewRestoreRoot(runner) == root.TrimEnd('\\'),
                        "restore helper identifies only its isolated installation");
                    bool wrongPath = false;
                    try { AppPaths.PreviewRestoreRoot(Path.Combine(target, "main.restore.exe")); }
                    catch (InvalidOperationException) { wrongPath = true; }
                    Check(wrongPath, "restore helper cannot be launched from a different path");
                    string marker = Path.Combine(root, "isolated-build.txt");
                    File.Move(marker, marker + ".hold");
                    bool blocked = false;
                    try { AppPaths.FindProjectRoot(); }
                    catch (InvalidOperationException)
                    {
                        try { AppPaths.PreviewRestoreRoot(runner); }
                        catch (InvalidOperationException) { blocked = true; }
                    }
                    finally { File.Move(marker + ".hold", marker); }
                    Check(blocked && !Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories).Any(),
                        "incomplete preview cannot open a different installation");
                }
                finally { Environment.SetEnvironmentVariable(variable, saved); }
            }
            LargeWrites();
            ModeRemoval();
            Drawing();
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                SettingsFlow(main);
                Call(main, "RefreshAfterSettings");
                Begin(main, true);
                var window = Field<Form>(main, "freePracticeWindow");
                var input = Field<TextBox>(main, "inputLine");
                var toolbar = (PracticeActions)Field<Button>(main, "freeNextButton").Parent;
                ShowOffscreen(window);
                foreach (int width in new[] { 1551, 1050, 1551, 1050 })
                {
                    window.ClientSize = new Size(width, 690);
                    Pump(80);
                    Check(toolbar.Controls.Cast<Control>().All(item => item.Bottom <= toolbar.Height
                        && item.Right <= toolbar.Width), "toolbar fits in one resize at " + width);
                }
                Answer(main, "formulatin");
                Check(Field<Button>(main, "freeNextButton").Text == "再试一次", "retry action matches feedback");
                Call(main, "ContinueFreeFeedback");
                Answer(main, "formulating");
                Check(Field<Button>(main, "freeNextButton").Text == "下一题", "retry text clears on a new question");
                input.Text = "f";
                Pump(45);
                Check(input.Enabled && input.Text == "f" && input.SelectionLength == 0,
                    "next input survives paint and motion");
                window.Hide();
                main.Close();
            }
        }

        private static void PalettePreviews()
        {
            Check(UiPalette.Resolve(null).Monochrome && UiPalette.Resolve("unknown").Monochrome,
                "missing or unsupported theme uses monochrome");
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                var study = Field<StudyStore>(main, "study");
                var input = Field<TextBox>(main, "inputLine");
                var dashboard = Field<HomeDashboardHost>(main, "homeDashboard");
                var appearance = Path.Combine(root, "appearance.json");
                string before = File.Exists(appearance) ? File.ReadAllText(appearance) : null;
                main.ClientSize = new Size(1220, 770);
                study.Settings.dailyWordGoal = 8;
                Begin(main, true);
                Field<Button>(main, "freeStartButton").Visible = false;
                Field<Button>(main, "freePauseButton").Visible = true;
                var free = Field<Form>(main, "freePracticeWindow");
                ShowOffscreen(free);
                free.ClientSize = new Size(1240, 760);
                Answer(main, "formulating");
                Answer(main, "formulate");
                input.Text = "app";
                input.Select(3, 0);
                Pump(210);
                var word = Field<WordEntry>(main, "currentWord");
                using (var form = Options(main))
                {
                    ShowOffscreen(form);
                    form.SelectTab("外观");
                    Field<PalettePicker>(form, "palette").SelectColor("amber");
                    form.Close();
                }
                Call(main, "RefreshAfterSettings");
                Check(UiPalette.Current.Monochrome && study.Settings.uiPalette == "mono",
                    "cancelling a preview keeps the original scheme");
                foreach (var scheme in UiPalette.All.Concat(new [] { UiPalette.All[0] }))
                {
                    var previous = UiPalette.Current;
                    using (var form = Options(main))
                    {
                        form.ClientSize = new Size(1050, 690);
                        ShowOffscreen(form);
                        form.SelectTab("外观");
                        var picker = Field<PalettePicker>(form, "palette");
                        picker.SelectColor(scheme.Key);
                        Pump(50);
                        if (previous.Monochrome || !scheme.Monochrome)
                        {
                            Capture(picker, scheme.Key + "-picker");
                            Capture(form, scheme.Key + "-settings");
                        }
                        Check(picker.Value == scheme.Key && UiPalette.Current == previous,
                            "preview is independent of the applied scheme " + scheme.Key);
                        Call(form, "PersistSettings");
                        form.Close();
                    }
                    Call(main, "RefreshAfterSettings");
                    Pump(180);
                    var reload = new StudyStore(root, Field<DataLoader>(main, "loader"), new NotebookStore(root));
                    Check(UiPalette.Current == scheme && Theme.Background == scheme.Background
                        && reload.Settings.uiPalette == scheme.Key && input.Text == "app"
                        && input.SelectionStart == 3 && input.SelectionLength == 0
                        && ReferenceEquals(word, Field<WordEntry>(main, "currentWord")),
                        "live controls and disk use " + scheme.Key + " without losing entered text");
                    dashboard.SaveSnapshot(Path.Combine(root, scheme.Key + "-home.png"));
                    Capture(free, scheme.Key + "-question");
                }
                Check((File.Exists(appearance) ? File.ReadAllText(appearance) : null) == before,
                    "theme changes preserve the separate appearance store");
                var assets = Field<AppearanceStore>(main, "appearance");
                var draft = assets.CopySettings();
                string wallpaper = Path.Combine("appearance_images", "fixture.png");
                Directory.CreateDirectory(Path.GetDirectoryName(wallpaper));
                using (var tile = new Bitmap(36, 36)) tile.Save(wallpaper, System.Drawing.Imaging.ImageFormat.Png);
                draft.backgrounds["main"].image = draft.backgrounds["free"].image = wallpaper;
                assets.Save(draft);
                Call(main, "RefreshAfterSettings");
                string savedAppearance = File.ReadAllText(appearance);
                var canvas = Field<StyledCanvas>(main, "logArea");
                Check(dashboard.DebugState.Contains("image=True") && Field<Bitmap>(canvas, "backgroundImage") != null,
                    "existing wallpapers stay on by default");
                foreach (bool show in new[] { false, true })
                {
                    using (var form = Options(main))
                    {
                        ShowOffscreen(form);
                        form.SelectTab("外观");
                        Field<CheckBox>(form, "showWallpapers").Checked = show;
                        Call(form, "PersistSettings");
                        form.Close();
                    }
                    Call(main, "RefreshAfterSettings");
                    Check(dashboard.DebugState.Contains("image=" + show)
                        && (Field<Bitmap>(canvas, "backgroundImage") != null) == show && input.Text == "app"
                        && assets.ImagePath(assets.Settings.backgrounds["main"]) != null
                        && File.ReadAllText(appearance) == savedAppearance,
                        "wallpapers can be toggled without altering assets, styles or draft " + show);
                }
                free.Hide();
                main.Close();
            }
        }

        private static void LargeWrites()
        {
            string dir = Path.Combine(root, "batch");
            string a = Path.Combine(dir, "study_state.json"), b = Path.Combine(dir, "practice_state.json");
            string c = Path.Combine(dir, "pronunciation.json");
            string x = "\"" + new string('题', 535121) + "\U0001f34e\"";
            string y = "\"" + string.Concat(Enumerable.Repeat("📝 写", 96000)) + "\"";
            bool failed = false;
            using (ProgressFiles.OpenSession(dir))
            {
                ProgressFiles.AtomicWrite(a, "old-a");
                ProgressFiles.AtomicWrite(b, "old-b");
                try
                {
                    ProgressFiles.Save(dir, new object(), delegate
                    {
                        ProgressFiles.StageParts(a, new[] { x.Substring(0, 128), x.Substring(128) });
                        ProgressFiles.Stage(b, y);
                        throw new InvalidDataException("late serializer failure");
                    }, null);
                }
                catch (InvalidDataException) { failed = true; }
                Check(failed && !ProgressFiles.HasPendingSave(dir) && ProgressFiles.IsInterrupted(dir)
                    && File.ReadAllText(a) == "old-a" && File.ReadAllText(b) == "old-b",
                    "large interrupted preparation preserves original generation");
                foreach (string slot in Directory.GetFiles(Path.Combine(dir, "data/_progress-save"), "*.next"))
                    using (File.Open(slot, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            bool notified = false;
            using (ProgressFiles.OpenSession(dir))
            using (File.Open(b, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    ProgressFiles.Save(dir, new object(), delegate
                    {
                        // Split a surrogate pair, then mutate the caller's array.
                        // The writer must have its own snapshot and a single UTF-8 encoder.
                        var parts = new[] { x.Substring(0, x.Length - 2), null, "", x.Substring(x.Length - 2) };
                        ProgressFiles.StageParts(a, parts);
                        parts[3] = "stale";
                        ProgressFiles.Stage(b, y);
                        ProgressFiles.StageParts(c, new List<string> { "{", "}" });
                    }, delegate { notified = true; });
                }
                catch (IOException) { }
                Check(!notified && ProgressFiles.HasPendingSave(dir) && File.ReadAllText(a) == x
                    && File.ReadAllText(b) == "old-b" && !File.Exists(c),
                    "partial publication keeps the entire journal and suppresses callbacks");
            }
            using (ProgressFiles.OpenSession(dir))
            {
                ProgressFiles.Recover(dir);
                ProgressFiles.Recover(dir);
                Check(!ProgressFiles.HasPendingSave(dir) && File.ReadAllText(a) == x &&
                    File.ReadAllText(b) == y && File.ReadAllText(c) == "{}", "large Unicode generation recovered intact");
                var utf8 = new UTF8Encoding(false);
                Check(File.ReadAllBytes(a).SequenceEqual(utf8.GetBytes(x))
                    && File.ReadAllBytes(b).SequenceEqual(utf8.GetBytes(y))
                    && File.ReadAllBytes(c).SequenceEqual(utf8.GetBytes("{}")),
                    "segmented and single writes retain exact UTF-8 bytes through recovery");
            }
        }

        private static void ModeRemoval()
        {
            string dir = Path.Combine(root, "reindex");
            Directory.CreateDirectory(Path.Combine(dir, "data/book-test"));
            File.Copy("data/book-test/u1.csv", Path.Combine(dir, "data/book-test/u1.csv"));
            var loader = new DataLoader(Path.Combine(dir, "data"));
            var notebooks = new NotebookStore(dir);
            var engine = new GameEngine(loader, notebooks);
            engine.StartGame("book-test", new List<string> { "u1" }, "all", "sequential",
                false, true, true, new[] { "dictation", "spelling" }, false, true);
            var practice = new PracticeStore(dir);
            practice.Begin(engine);
            var word = engine.GetNextQuestion();
            practice.RecordAttempt(word, "dictation", 0, false, DateTime.Now);
            practice.RecordAttempt(word, "dictation", 0, false, DateTime.Now);
            practice.SavePosition(engine, "for", 1, true, true);
            practice.RemoveRemainingMode(engine, "dictation");
            var rows = practice.CurrentAttempts().ToList();
            Check(!practice.HasAttempt(0) && rows.Count == 2 && rows[0].taskIndex < 0 &&
                rows[0].taskIndex == rows[1].taskIndex && rows[1].retry && practice.Current.input == "",
                "retired dictation keeps both attempts without reusing the next task");
            practice.RecordAttempt(word, engine.QuestionMode, engine.CurrentIndex, true, DateTime.Now);
            rows = new PracticeStore(dir).CurrentAttempts().ToList();
            Check(rows.Count == 3 && !rows[2].retry && rows[2].taskIndex == 0 && rows[0].taskIndex != 0,
                "first spelling answer after omitting dictation stays first on disk");
        }

        // WM_PAINT may be suppressed for fully offscreen windows.
        private static void PaintCanvas(StyledCanvas canvas)
        {
            using (var bitmap = new Bitmap(canvas.Width, canvas.Height))
                canvas.DrawToBitmap(bitmap, new Rectangle(Point.Empty, canvas.Size));
        }

        private static void Drawing()
        {
            using (var form = new Form { ClientSize = new Size(670, 330) })
            using (var canvas = new StyledCanvas { Dock = DockStyle.Fill })
            {
                canvas.SetAppearance(new AppearanceStore(root), "new");
                form.Controls.Add(canvas);
                ShowOffscreen(form);
                canvas.ClearContent();
                canvas.Topic("看释义拼写", "1 / 2");
                canvas.Add("切换到下一题", "meaning");
                canvas.EnterQuestion(true);
                PaintCanvas(canvas);
                int first = canvas.LayoutPasses;
                for (int i = 0; i < 4; i++) PaintCanvas(canvas);
                Check(!canvas.Moving && canvas.LayoutPasses == first, "reduced motion, unchanged repaints reuse layout");
                form.ClientSize = new Size(540, 330);
                PaintCanvas(canvas);
                Check(canvas.LayoutPasses > first, "resize invalidates layout");
                canvas.EnterQuestion(false);
                PaintCanvas(canvas);
                Check(canvas.Moving, "motion starts with first paint");
                canvas.Visible = false;
                Check(!canvas.Moving, "hidden prompt stops transition timer");
                canvas.Visible = true;
                string text = string.Concat(Enumerable.Repeat("The students discuss this semester. ", 70));
                canvas.ClearContent();
                canvas.Add(text, "example");
                canvas.Add("新释义", "meaning");
                canvas.ScrollToBottom();
                PaintCanvas(canvas); Pump(25);
                int bottom = -canvas.AutoScrollPosition.Y;
                Check(bottom > canvas.ClientSize.Height && bottom + canvas.ClientSize.Height >=
                    canvas.AutoScrollMinSize.Height - 1, "long hint scrolls to content after scrollbar reflow");
                canvas.ClearContent();
                canvas.Add(text, "example");
                canvas.Add("新释义", "meaning");
                canvas.KeepScrollPosition();
                PaintCanvas(canvas);
                Check(-canvas.AutoScrollPosition.Y == bottom, "same prompt can preserve reading position");
                canvas.ClearContent(); canvas.Add(text, "example");
                PaintCanvas(canvas);
                Check(canvas.AutoScrollPosition.Y == 0, "new prompt starts at the top");
            }
        }

        private static StudySettingsForm Options(MainForm main)
        {
            var collect = (Action<StudySettings, bool>)Delegate.CreateDelegate(typeof(Action<StudySettings, bool>),
                main, main.GetType().GetMethod("CollectFreeSettingsControls", flags));
            return new StudySettingsForm(Field<StudyStore>(main, "study"), Field<NotebookStore>(main, "notebooks"),
                Field<DataLoader>(main, "loader"), Field<BackupService>(main, "backups"),
                Field<AppearanceStore>(main, "appearance"), Field<Panel>(main, "settingsPanel"), collect);
        }

        private static void SettingsFlow(MainForm main)
        {
            var study = Field<StudyStore>(main, "study");
            bool original = study.Settings.freeDictation;
            var shared = Field<Panel>(main, "settingsPanel");
            using (var form = Options(main))
            {
                ShowOffscreen(form);
                var pages = Field<TabControl>(form, "tabs");
                Check(pages.SelectedTab.Text == "每日计划" && form.HasPersistentSaveButtonForTests(),
                    "one persistent save action, plan selected first");
                var navigation = Field<SettingsRail>(form, "navigation");
                Check(Field<Label>(navigation, "placeholder").Visible, "search hint visible on opening");
                var search = Field<TextBox>(navigation, "search");
                search.Text = "配色";
                var links = Field<Panel>(navigation, "list").Controls.OfType<Button>().Where(x => x.Visible).ToList();
                Check(links.Count == 1 && links[0].Text == "外观", "typing 配色 finds the appearance page");
                navigation.ClearFilter();
                var goal = Field<NumericUpDown>(form, "dailyGoal");
                decimal value = goal.Value;
                var more = goal.Parent.Controls.OfType<Button>().First(x => x.Text == "+");
                var less = goal.Parent.Controls.OfType<Button>().First(x => x.Text == "−");
                more.PerformClick();
                Check(goal.Value == value + 1, "daily goal increases once");
                less.PerformClick();
                Check(goal.Value == value, "daily goal decreases once");
                goal.Value = goal.Maximum;
                more.PerformClick();
                Check(goal.Value == goal.Maximum, "stepper respects upper bound");
                goal.Value = value;
                Capture(form, "settings-plan");
                form.SelectTab("自由练习");
                Pump(70);
                Capture(form, "settings-free");
                Field<CheckBox>(main, "questionDictation").Checked = !original;
                form.SelectTab("快捷键");
                form.Close();
            }
            Call(main, "RefreshAfterSettings");
            Check(!shared.IsDisposed && shared.Parent == null &&
                Field<CheckBox>(main, "questionDictation").Checked == original && study.Settings.freeDictation == original,
                "cancel detaches free controls and discards unsaved choices");
            using (var form = Options(main))
            {
                form.ClientSize = new Size(1050, 690);
                ShowOffscreen(form);
                var pages = Field<TabControl>(form, "tabs");
                var save = Field<Button>(form, "persistentSaveButton");
                foreach (TabPage page in pages.TabPages)
                {
                    form.SelectTab(page.Text);
                    Pump(30);
                    var viewport = form.RectangleToScreen(form.ClientRectangle);
                    var body = page.Controls[0].Controls[0] as SettingsStack;
                    Check(body != null && !body.HorizontalScroll.Visible && save.Visible &&
                        viewport.Contains(form.GuideTabScreen(page.Text)) && viewport.Contains(save.RectangleToScreen(save.ClientRectangle)),
                        page.Text + " fits the narrow window with guide and save");
                    Capture(form, "settings-" + pages.SelectedIndex);
                    foreach (var fold in body.Controls.OfType<SettingsFold>())
                        if (!fold.Expanded) fold.PerformClick();
                    Pump(35);
                    body.AutoScrollPosition = new Point(0, 99999);
                    Pump(20);
                    var last = body.Controls.Cast<Control>().Where(c => c.Visible)
                        .OrderByDescending(c => c.Bottom).First();
                    Check(last.Bottom <= body.ClientSize.Height && last.Bottom > 0,
                        page.Text + " can scroll the last control fully into view");
                    body.AutoScrollPosition = Point.Empty;
                }
                form.SelectTab("自由练习");
                Field<CheckBox>(main, "questionDictation").Checked = !original;
                Field<CheckBox>(main, "questionWord").Checked = true;
                Field<RadioButton>(main, "orderUnitRandom").Checked = true;
                form.SelectTab("快捷键");
                Field<NumericUpDown>(form, "dailyGoal").Value = 23;
                Call(form, "PersistSettings");
                Field<NumericUpDown>(form, "dailyGoal").Value = 7;
                Check(study.Settings.dailyWordGoal == 23, "subsequent draft edits cannot mutate saved settings");
                var reload = new StudyStore(root, Field<DataLoader>(main, "loader"), new NotebookStore(root));
                Check(reload.Settings.freeDictation == !original && reload.Settings.freeQuestionOrder == "unit_random"
                    && reload.Settings.dailyWordGoal == 23, "free modes survive saving from another page");
                form.Close();
            }
        }
    }
}
