using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static partial class StabilityTests
    {
        private static void RangeCsv(string book, string unit, string rows)
        {
            var dir = Path.Combine(root, "data", book);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, unit + ".csv"),
                "english,chinese,examples\n" + rows + "\n", new UTF8Encoding(false));
        }

        [DllImport("user32.dll")]
        private static extern bool GetKeyboardState(byte[] keys);
        [DllImport("user32.dll")]
        private static extern bool SetKeyboardState(byte[] keys);

        // Only change this QA thread's virtual key state for the synchronous
        // ItemCheck dispatch. No system-wide keys or mouse input are sent.
        private static void ShiftToggle(CheckedListBox units, int index)
        {
            var keys = new byte[256];
            if (!GetKeyboardState(keys)) throw new InvalidOperationException("Keyboard state unavailable");
            var shift = (byte[])keys.Clone();
            shift[(int)Keys.ShiftKey] = 128;
            try
            {
                if (!SetKeyboardState(shift)) throw new InvalidOperationException("Cannot simulate Shift");
                units.SetItemChecked(index, !units.GetItemChecked(index));
            }
            finally { SetKeyboardState(keys); }
        }

        private static void QuickDialog(MainForm main, Action<StudySettingsForm> action, bool fromHome = false, bool homeButton = false)
        {
            Exception failure = null;
            bool visited = false;
            using (var timer = new Timer { Interval = 85 })
            {
                timer.Tick += delegate
                {
                    var form = Application.OpenForms.OfType<StudySettingsForm>().SingleOrDefault();
                    if (form == null) return;
                    timer.Stop();
                    visited = true;
                    try
                    {
                        Check(Field<TabControl>(form, "tabs").SelectedTab.Text == "自由练习",
                            "free settings opened from " + (fromHome ? "home" : "practice"));
                        action(form);
                    }
                    catch (Exception error) { failure = error; }
                    finally { if (form.Visible) form.Close(); }
                };
                timer.Start();
                if (homeButton) main.GetType().GetMethod("ExecuteHomeAction",flags).Invoke(main,new object[]{true});
                else if (fromHome) Call(main,"OpenStudySettings");
                else main.GetType().GetMethod("ShowSettingsPage",flags).Invoke(main,new object[]{"自由练习"});
            }
            if (failure != null) throw failure;
            Check(visited, "real modal completed");
            Pump(100);
        }

        private static bool QuickCommand(StudySettingsForm form, Keys command)
        {
            var message = Message.Create(form.Handle, 0x100, IntPtr.Zero, IntPtr.Zero);
            return (bool)form.GetType().GetMethod("ProcessCmdKey",flags).Invoke(form,new object[]{message,command});
        }

        private static void QuickBook(MainForm main, int index)
        {
            Field<Button>(main,"clearRangeButton").PerformClick();
            Field<ListBox>(main,"bookList").SelectedIndex = index;
            Field<CheckedListBox>(main,"unitList").SetItemChecked(0,true);
        }

        private static void ConfirmRound(StudySettingsForm form, Action<FinishPracticeDialog> inspect, bool shortcut = false)
        {
            Exception failure = null;
            int shown = 0;
            using (var timer = new Timer { Interval = 75 })
            {
                timer.Tick += delegate
                {
                    var dialog = Application.OpenForms.OfType<FinishPracticeDialog>().SingleOrDefault();
                    if (dialog == null) return;
                    timer.Stop(); shown++;
                    try
                    {
                        var back = Field<ModernButton>(dialog,"back");
                        var finish = Field<ModernButton>(dialog,"finish");
                        Check(dialog.CancelButton == back && dialog.ActiveControl == back && finish.Enabled
                            && back.Text=="返回设置" && finish.Text=="结算并开始", "safe initial focus and explicit finish");
                        Check(!finish.Bounds.IntersectsWith(back.Bounds) && dialog.ClientRectangle.Contains(finish.Bounds)
                            && dialog.ClientRectangle.Contains(back.Bounds), "both choices fit prompt");
                        var message=Message.Create(dialog.Handle,0x100,IntPtr.Zero,IntPtr.Zero);
                        var consumed=(bool)dialog.GetType().GetMethod("ProcessCmdKey",flags)
                            .Invoke(dialog,new object[]{message,Keys.Control|Keys.Enter});
                        Check(consumed && dialog.Visible,"repeat Ctrl+Enter never confirms");
                        inspect(dialog);
                    }
                    catch(Exception error) { failure=error; }
                    finally { if(dialog.DialogResult==DialogResult.None) dialog.Close(); }
                };
                timer.Start();
                if(shortcut) QuickCommand(form,Keys.Control|Keys.Enter);
                else Field<Button>(form,"startPracticeButton").PerformClick();
            }
            if (failure!=null) throw failure;
            Check(shown==1,"one confirmation before replacing an unfinished list");
        }

        private static string DialogProgress(FinishPracticeDialog dialog)
        {
            return dialog.Controls.OfType<ModernCard>().Single().Controls.OfType<Label>()
                .Single(x=>x.Text.StartsWith("已答 ")).Text;
        }

        private static void QuickStart()
        {
            RangeCsv("book2","unit1-1","pear,梨,A [[pear]].\napple,苹果,An [[apple]].");
            RangeCsv("book3","unit6-2","insulin,胰岛素,\ntumour,肿瘤,\nthyroid,甲状腺,");
            var speech = new PronunciationStore(root);
            speech.Settings.enabled = false; speech.Save(speech.Settings);
            var loader = new DataLoader(Path.Combine(root, "data"));
            var study = new StudyStore(root, loader, new NotebookStore(root));
            study.Settings.freeExample = true;
            study.Settings.freeSpelling = study.Settings.freeDictation = false;
            study.Settings.freeRetryOnWrong = study.Settings.freeRetryAtEnd = true;
            study.Settings.freeQuestionOrder = "sequential";
            study.Settings.timerEnabled = false;
            study.Settings.freeBook = "book2";
            study.Settings.freeUnits = new List<string> { "unit1-1" };
            study.SaveSettings();
            string firstId, secondId;
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                main.GetType().GetMethod("DisplayMode", flags).Invoke(main,new object[]{"free"});
                var free = Field<Form>(main, "freePracticeWindow");
                free.StartPosition=FormStartPosition.Manual; free.Location=new Point(-30000,-30000);
                free.ShowInTaskbar=false;
                var live = Field<PracticeStore>(main,"regularPractice");
                var input = Field<TextBox>(main,"inputLine");
                var engine = Field<GameEngine>(main,"engine");
                QuickDialog(main, delegate(StudySettingsForm form) {
                    var save = Field<Button>(form,"persistentSaveButton");
                    var start = Field<Button>(form,"startPracticeButton");
                    form.SelectTab("每日计划"); Pump(45);
                    Check(!start.Visible && save.Visible && save.Text=="保存设置" &&
                        ((ModernButton)save).Primary,"other pages retain one normal save");
                    QuickCommand(form,Keys.Control|Keys.Enter);
                    Check(form.Visible && form.PreparedPractice==null,"Ctrl+Enter scoped to free settings");
                    form.SelectTab("自由练习");
                    Field<Button>(main,"clearRangeButton").PerformClick(); Pump(240);
                    Check(!start.Enabled && save.Text=="仅保存","empty range cannot start, save still available");
                    QuickCommand(form,Keys.Control|Keys.Enter);
                    Check(form.Visible && form.PreparedPractice==null,"empty shortcut does not dismiss the page");
                    QuickBook(main,1); Pump(260);
                    Check(start.Visible && start.Enabled && !save.Bounds.IntersectsWith(start.Bounds)
                        && !Field<Label>(form,"footerHint").Text.Contains("结算"),"no extra switches for a clean start");
                    Capture(form,"start-ready");
                    start.PerformClick();
                },true);
                Check(free.Visible && input.Enabled && !Field<bool>(main,"freePaused")
                    && engine.GetNextQuestion().english=="insulin" && engine.CurrentDeck.Count==3
                    && engine.QuestionMode=="word","one click opens first task, covers missing clozes");
                Check(new StudyStore(root,loader,new NotebookStore(root)).Settings.freeBook=="book3",
                    "same selection persisted");
                firstId=live.Current.id;
                Answer(main,"a"); Pump(80);
                Check(live.HasAttempt(2) && live.Current.feedback != null,"wrong answer stays associated with tail");
                Call(main,"ContinueFreeFeedback"); input.Text="tu";
                live.AddActiveMilliseconds(3100);
                QuickDialog(main, delegate(StudySettingsForm form) {
                    QuickBook(main,0);
                    Check(QuickCommand(form,Keys.Control|Keys.S),"Ctrl+S only saves");
                });
                Check(live.Current.id==firstId && input.Text=="tu" && engine.CurrentDeck.Count==3,
                    "save only leaves the current draft and queue intact");
                var backups = new BackupService(root);
                int before = backups.List("manual").Count;
                QuickDialog(main,delegate(StudySettingsForm form) {
                    QuickBook(main,1);
                    Field<CheckBox>(form,"backupBeforeEnd").Checked=true;
                    ConfirmRound(form,delegate(FinishPracticeDialog dialog) {
                        Check(DialogProgress(dialog).Contains("1 / 3") && DialogProgress(dialog).Contains("正确率 0%"),
                            "only submitted answers are counted, not the first unanswered position");
                        Check(dialog.Controls.OfType<Label>().Any(x=>x.Text.Contains("备份")), "backup notice follows preference");
                        Capture(dialog,"confirm-answered");
                        Field<Button>(dialog,"back").PerformClick();
                    },true);
                    Check(form.Visible && form.PreparedPractice==null &&
                        Field<ListBox>(main,"bookList").SelectedIndex==1 && Field<CheckedListBox>(main,"unitList").GetItemChecked(0),
                        "back keeps unsaved choices open");
                    Check(new StudyStore(root,loader,new NotebookStore(root)).Settings.freeBook=="book2"
                        && backups.List("manual").Count==before,"cancelling does not persist edits or create backups");
                    Check(live.Active.id==firstId && live.Completed.Count==0 && live.CurrentAttempts().Count()==1
                        && input.Text=="tu" && live.PendingRetries(0)==1 && live.Current.activeMilliseconds==3100,
                        "no settlement on cancel, clock and deferred queue preserved");
                    ConfirmRound(form,delegate(FinishPracticeDialog dialog) { dialog.Close(); });
                    Check(form.Visible && live.Active.id==firstId && live.Completed.Count==0,
                        "caption close is not consent");
                    ConfirmRound(form,delegate(FinishPracticeDialog dialog) {
                        typeof(Form).GetMethod("ProcessDialogKey",flags).Invoke(dialog,new object[]{Keys.Escape});
                    });
                    Check(form.Visible && live.Active.id==firstId && live.Completed.Count==0,"Escape returns to settings");
                    using (var locked = new FileStream(Path.Combine(root,"backup-busy.txt"), FileMode.CreateNew,
                        FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
                    {
                        ConfirmRound(form, delegate(FinishPracticeDialog dialog) {
                            Field<Button>(dialog,"finish").PerformClick();
                        });
                        Check(form.Visible && form.PreparedPractice==null && Field<Label>(form,"footerHint").Text.Contains("备份失败")
                            && live.Active.id==firstId && live.Completed.Count==0 && input.Text=="tu"
                            && new PracticeStore(root).Active.id==firstId && backups.List("manual").Count==before
                            && new StudyStore(root,loader,new NotebookStore(root)).Settings.freeBook=="book2",
                            "locked backup source leaves settings, draft and old list intact on disk");
                    }
                    Field<Button>(main,"clearRangeButton").PerformClick(); Pump(190);
                    QuickCommand(form,Keys.Control|Keys.Enter);
                    Check(form.Visible && live.Active.id==firstId,"empty range cannot settle an existing round");
                    QuickBook(main,0);
                    Field<CheckBox>(main,"questionExample").Checked=false;
                    Field<CheckBox>(main,"questionDictation").Checked=true;
                    QuickCommand(form,Keys.Control|Keys.Enter);
                    Check(form.Visible && form.PreparedPractice==null && live.Active.id==firstId
                        && Field<Label>(form,"footerHint").Text.Contains("朗读"),"unavailable dictation never settles an existing list");
                    form.Close();
                });
                free.WindowState = FormWindowState.Minimized; Pump(60);
                QuickDialog(main,delegate(StudySettingsForm form) {
                    form.ClientSize=new Size(1040,665); Pump(220);
                    var go=Field<Button>(form,"startPracticeButton");
                    var just=Field<Button>(form,"persistentSaveButton");
                    var hint=Field<Label>(form,"footerHint");
                    Check(go.Visible && just.Visible && !go.Bounds.IntersectsWith(just.Bounds)
                        && !hint.Bounds.IntersectsWith(just.Bounds) && hint.Text.Contains("结算")
                        && TextRenderer.MeasureText(hint.Text, hint.Font).Width<=hint.ClientSize.Width
                        && form.RectangleToScreen(form.ClientRectangle).Contains(go.RectangleToScreen(go.ClientRectangle)),
                        "compact footer without list picker");
                    Capture(form,"start-pending");
                    Field<CheckBox>(form,"backupBeforeEnd").Checked=true;
                    QuickBook(main,0);
                    ConfirmRound(form,delegate(FinishPracticeDialog dialog){
                        Check(live.Active.id==firstId && live.Completed.Count==0, "preview is non-destructive");
                        Field<Button>(dialog,"finish").PerformClick();
                    },true);
                },true,true);
                Check(free.WindowState!=FormWindowState.Minimized && free.Visible, "minimized window restored");
                secondId=live.Current.id;
                Check(secondId!=firstId && live.Active.id==secondId && live.Completed.Count==1
                    && live.Completed[0].id==firstId && !live.Completed[0].active && !live.Completed[0].paused
                    && live.Completed[0].activeMilliseconds==3100 && live.AllSessions.Count(x=>x.active)==1,
                    "one settled session and one new active list");
                Check(engine.GetNextQuestion().english=="pear" && engine.QuestionMode=="example"
                    && input.Text=="" && input.Enabled && live.PendingRetries(0)==0 && !live.CurrentAttempts().Any(),
                    "starts at question one with no previous draft or retries");
                var old=SessionSummary.FromPractice(live.Completed.Single(),live.Attempts,true);
                Check(old.total==1 && old.firstCorrect==0 && old.words==1 && live.AllAttempts.Count()==1,
                    "unanswered items are not marked wrong or counted");
                var manual=backups.List("manual");
                Check(manual.Count==before+1,"one backup made after consent");
                var snap=new PracticeStore(manual.OrderByDescending(x=>x.createdAt).First().path);
                Check(snap.Active.id==firstId && snap.Active.input=="tu" && snap.Completed.Count==0
                    && snap.CurrentAttempts().Count()==1 && snap.PendingRetries(0)==1,"backup restores exact pre-settlement state");
                Answer(main,"pear"); Pump(110); input.Text="ap";
                Call(main,"ToggleFreePause"); free.Hide(); main.Close();
            }
            var savedStore=new PracticeStore(root);
            Check(savedStore.Active.id==secondId && savedStore.Active.paused && savedStore.Active.input=="ap"
                && savedStore.Completed.Count==1 && savedStore.AllAttempts.Count()==2
                && savedStore.Drills.Current==null,"restart sees only the new round and its draft");
            using(var main=new MainForm())
            {
                ShowOffscreen(main);
                var free=Field<Form>(main,"freePracticeWindow");
                free.StartPosition=FormStartPosition.Manual;free.Location=new Point(-30000,-30000);free.ShowInTaskbar=false;
                var live=Field<PracticeStore>(main,"regularPractice");
                var input=Field<TextBox>(main,"inputLine");
                QuickDialog(main,delegate(StudySettingsForm form) {
                    QuickBook(main,1);
                    Field<CheckBox>(form,"backupBeforeEnd").Checked=false;
                    ConfirmRound(form,delegate(FinishPracticeDialog dialog) {
                        Check(DialogProgress(dialog).Contains("1 / 2") && DialogProgress(dialog).Contains("100%")
                            && !dialog.Controls.OfType<Label>().Any(x=>x.Text.Contains("备份")),
                            "paused partial list uses answered-only accuracy and no disabled backup");
                        Field<Button>(dialog,"finish").PerformClick();
                    });
                });
                Check(live.Completed.Count==2 && live.Completed.Last().id==secondId
                    && live.Active.engine.deck.Count==3 && input.Enabled && input.Text=="",
                    "paused session can be settled directly after reopening");
                var thirdId=live.Active.id;
                QuickDialog(main,delegate(StudySettingsForm form) {
                    QuickBook(main,0);
                    ConfirmRound(form,delegate(FinishPracticeDialog dialog){
                        Check(DialogProgress(dialog).Contains("0 / 3") && DialogProgress(dialog).Contains("不计正确率"),
                            "zero answers still require consent and show no fake score");
                        Capture(dialog,"confirm-empty");
                        Field<Button>(dialog,"finish").PerformClick();
                    });
                });
                Check(live.Completed.Count==3 && live.Completed.Last().id==thirdId && live.AllAttempts.Count()==2
                    && live.AllSessions.Count(s=>s.active)==1, "zero-answer list closed once and no artificial submissions");
                Check(new BackupService(root).List("manual").Count==1,"no backups when disabled");
                free.Hide();main.Close();
            }
            var restored = new PracticeStore(root);
            Check(restored.AllSessions.Count()==4 && restored.Completed.Count==3 && restored.AllSessions.Count(s=>s.active)==1
                && restored.AllAttempts.Count()==2 && restored.AllSessions.Select(s=>s.id).Distinct().Count()==4 &&
                !File.ReadAllText(Path.Combine(root,"practice_state.json")).Contains("\"held\""),
                "second restart preserves a single active slot with no parked queues");
            var active=restored.Active;
            bool stale=false;
            try { restored.StartConfirmed(new GameEngine(loader,new NotebookStore(root)),"free","",active); }
            catch(InvalidOperationException) { stale=true; }
            Check(stale && restored.Active==active && restored.Completed.Count==3, "store rejects an empty replacement deck");
            var plan=new GameEngine(loader,new NotebookStore(root));
            plan.StartGame("book2",new List<string>{"unit1-1"},"all","sequential",true,false,false,null,false,false);
            stale=false;
            try { restored.StartConfirmed(plan,"free","",restored.Completed.First()); }
            catch(InvalidOperationException) { stale=true; }
            Check(stale && restored.Active==active && restored.Completed.Count==3,
                "consent for a different list cannot be reused");
        }

        private static void Coverage()
        {
            RangeCsv("book2", "unit1-1", "tumour,肿瘤,\ncellular,细胞的,Cellular structure.\n"
                + "see,看,I [[see]] it.；She [[sees]] it.\ncarry on,继续,\nknown,熟悉的,");
            RangeCsv("book3", "unit6-2", "CELLULAR,细胞的,\ninsulin,胰岛素,\ncarry on,继续,Please [[carry on]].");
            var speech = new PronunciationStore(root);
            speech.Settings.enabled = false; speech.Save(speech.Settings);
            var loader = new DataLoader(Path.Combine(root, "data"));
            var notebooks = new NotebookStore(root);
            var study = new StudyStore(root, loader, notebooks);
            var engine = new GameEngine(loader, notebooks) { AnswerValidator = study.IsCorrect };
            var ranges = new List<FreeBookRange> {
                new FreeBookRange { book = "book2", units = new List<string>{"unit1-1"} },
                new FreeBookRange { book = "book3", units = new List<string>{"unit6-2"} }
            };
            notebooks.Master(loader.LoadWordList("book2", ranges[0].units).Single(w => w.english == "known"));
            var words = engine.RangeWords(ranges, "all", "sequential");
            var expected = new[] { "tumour", "cellular", "see", "carry on", "insulin" };
            Check(words.Select(DataLoader.WordKey).SequenceEqual(expected), "merge and exclude mastered before coverage");
            foreach (var order in new[] { "sequential", "unit_random", "book_random" })
            for (int mask = 1; mask < 8; mask++)
            {
                bool example = (mask & 1) != 0, dictation = (mask & 2) != 0, spelling = (mask & 4) != 0;
                var preview = new FreeCoverage(words, example, dictation, spelling);
                engine.StartRange(ranges, "all", order, example, dictation, spelling,
                    new[]{"dictation", "example", "example"}, false, true);
                var deck = engine.ExportState();
                int fallback = mask == 1 ? 3 : 0;
                Check(preview.Words == 5 && preview.Missing.Count == 3 && preview.Fallback == fallback
                    && preview.Questions == deck.deck.Count && new HashSet<string>(deck.deck.Select(DataLoader.WordKey)).SetEquals(expected)
                    && deck.modes.Count(m => m == "example") == (example ? 3 : 0)
                    && deck.modes.Count(m => m == "dictation") == (dictation ? 5 : 0)
                    && deck.modes.Count(m => m == "word") == (spelling ? 5 : fallback)
                    && deck.examples.Where((q,i) => (q != null) != (deck.modes[i] == "example")).Count() == 0,
                    "every eligible word, no duplicate fallback, matching forecast " + order + " " + mask);
            }
            engine.StartRange(ranges, "phrases_only", "sequential", true, false, false, null, false, true);
            Check(engine.CurrentDeck.Count == 1 && engine.QuestionMode == "example",
                "valid example on a duplicate in another book wins over spelling");
            engine.StartRange(ranges, "all", "sequential", true, true, false, null, false, true);
            engine.CoverMissingClozesBeforeOmittingDictation(i => false);
            engine.RemoveRemainingMode("dictation");
            Check(engine.CurrentDeck.Count == 6 && engine.ExportState().modes.Count(m => m == "word") == 3
                && new HashSet<string>(engine.CurrentDeck.Select(DataLoader.WordKey)).SetEquals(expected),
                "turning off speech on resume cannot remove words covered only by dictation");
            var first = words[0];
            notebooks.ToggleFavorite(first);
            engine.StartFavorites("all", "sequential", true, false, false, null, false, true);
            Check(engine.CurrentDeck.Count == 1 && engine.QuestionMode == "word" && engine.GetNextQuestion().Equals(first),
                "favorites without a cloze still get a question");
            notebooks.MoveToNotebook(first, Notebooks.Wrong);
            Check(engine.StartProblemFreeMode(new[] {first}, true, false, false, null, false, true)
                && engine.IsReviewMode && engine.GetNextQuestion().Equals(first) && engine.QuestionMode == "word",
                "problem free practice includes words without clozes");
            study.Settings.freeRanges = ranges;
            study.Settings.freeBook = "book2"; study.Settings.freeUnits = ranges[0].units;
            study.Settings.freeExample = true; study.Settings.freeDictation = study.Settings.freeSpelling = false;
            study.Settings.freeQuestionOrder = "sequential";
            study.Settings.freeRetryOnWrong = study.Settings.freeRetryAtEnd = true;
            study.Settings.timerEnabled = false;
            study.SaveSettings();
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                var free = Field<Form>(main, "freePracticeWindow");
                free.StartPosition = FormStartPosition.Manual; free.Location = new Point(-30000,-30000);
                free.ShowInTaskbar = false;
                Call(main,"StartGame");
                var active = Field<GameEngine>(main,"engine");
                Check(active.CurrentDeck.Count == 6 && active.QuestionMode == "word" &&
                    active.GetNextQuestion().english == "tumour", "fallback keeps the word in place");
                Field<TextBox>(main,"inputLine").Text = "tu";
                Call(main,"ToggleFreePause");
                using (var form = Options(main))
                {
                    ShowOffscreen(form); form.SelectTab("自由练习"); Pump(300);
                    var label = Field<Label>(main,"coverageSummary");
                    var button = Field<Button>(main,"coveragePractice");
                    Check(label.Text.Contains("5 词") && label.Text.Contains("6 题") && label.Text.Contains("自动")
                        && button.Enabled && button.Text.Contains("3") && !label.Bounds.IntersectsWith(button.Bounds),
                        "free settings show the next deck and separate catch-up action");
                    Field<CheckBox>(main,"questionWord").Checked = true; Pump(225);
                    Check(label.Text.Contains("8 题") && !label.Text.Contains("自动"), "mixed modes preview recalculates");
                    Field<CheckBox>(main,"questionWord").Checked = false; Pump(225);
                    Capture(form, "missing-cloze");
                    button.PerformClick();
                    Check(form.CoverageRequested,"open separate coverage drill");
                }
                Call(main,"RefreshAfterSettings"); Call(main,"StartCoveragePractice");
                var regular = Field<PracticeStore>(main,"regularPractice");
                var drill = Field<PracticeStore>(main,"practice");
                Check(regular.Drills == drill && drill.Current.kind == "coverage"
                    && OrderOf(active).SequenceEqual(new[]{"tumour","cellular","insulin"})
                    && active.ExportState().modes.All(m => m == "word"), "only missing words in independent drill");
                Answer(main, "a"); Pump(100);
                Check(OrderOf(active).SequenceEqual(new[]{"cellular","insulin","tumour"})
                    && active.CurrentIndex == 0 && drill.HasAttempt(2) && !drill.HasAttempt(0),
                    "single letter is a wrong answer and returns at the tail");
                Call(main,"ToggleFreePause");
                free.Hide(); main.Close();
            }
            var restored = new PracticeStore(root);
            Check(restored.Current.active && restored.Current.paused && restored.Current.input == "tu"
                && restored.Current.engine.deck.Count == 6 && restored.Current.engine.currentIndex == 0 &&
                restored.Drills.Current.paused && restored.Drills.Current.engine.deck.Count == 3
                && restored.Drills.Current.engine.deck.Last().english == "tumour",
                "restart restores both decks, original draft, feedback and retry order");
            DailyCoverage();
        }

        private static void DailyCoverage()
        {
            var dir = Path.Combine(root, "daily");
            Directory.CreateDirectory(Path.Combine(dir,"data/book-test"));
            File.WriteAllText(Path.Combine(dir,"data/book-test/u1.csv"),
                "english,chinese,examples\ninsulin,胰岛素,\n", new UTF8Encoding(false));
            var loader = new DataLoader(Path.Combine(dir,"data"));
            var study = new StudyStore(dir, loader, new NotebookStore(dir));
            study.Settings.newExample = true;
            study.Settings.newDictation = study.Settings.newSpelling = false;
            study.SaveSettings();
            var list = study.ExtractNew(new Dictionary<string,int>{{"book-test",1}},DateTime.Now);
            for (int i=0; i<6 && list.phase == "preview"; i++) study.AdvancePreview();
            Check(list.tasks.Count == 1 && list.tasks[0].mode == "spelling" && study.Progress(list).total == 2
                && study.Progress(list).completed == 1, "daily cloze-only task never silently completes");
            list.tasks[0].mode = "example"; // Legacy pending placeholder from an earlier version.
            Check(study.SkipMissingExample() == null && study.CurrentTask().mode == "spelling" && list.history.Count == 0,
                "pending blank task fixed without inventing a skipped or successful answer");
            study.Submit("a",DateTime.Now);
            Check(study.CurrentTask().replay && study.Progress(list).completed == 1, "daily miss is retried");
            study.Submit("insulin", DateTime.Now);
            Check(study.Progress(list).completed == 2 && !list.history.Any(t => t.skipped), "only real answer earns progress");
        }

        private static void CrossBooks()
        {
            for (int u = 1; u <= 8; ++u)
                foreach (var book in new[] { "book2", "book3" })
                    foreach (var part in new[] { "-1", "-2" })
                        RangeCsv(book, "unit" + u + part, "unselected,排除,");
            RangeCsv("book2", "unit1-1", "pear,梨,A [[pear]].\napple,苹果,An [[apple]].");
            RangeCsv("book2", "unit1-2", "book,书,Read a [[book]].");
            RangeCsv("book3", "unit1-1", "APPLE,苹果树,An [[apple]] tree.\nred,红,It is [[red]].\nblue,蓝,It is [[blue]].");
            RangeCsv("book3", "unit2-1", "go on,继续,Please [[go on]].");
            var speech = new PronunciationStore(root);
            speech.Settings.enabled = false;
            speech.Save(speech.Settings);
            var loader = new DataLoader(Path.Combine(root, "data"));
            var old = StudySettings.Defaults();
            var books = FreeBookChoice.Read(loader, old);
            Check(books.Count == 2 && books[0].Selected.Count == 16 && books[1].Selected.Count == 0,
                "fresh install starts with one full book");
            old.freeBook = "BOOK3"; old.freeUnitsConfigured = true;
            Check(FreeBookChoice.Read(loader, old).All(b => b.Selected.Count == 0),
                "explicitly empty legacy units do not become a whole book");
            old.freeUnits.AddRange(new[] { "UNIT1-1", "missing" });
            books = FreeBookChoice.Read(loader, old);
            Check(books[0].Selected.Count == 0 && books[1].Selected.SetEquals(new[] { "unit1-1" }),
                "old single-book setting resolves only the matching catalog entry");
            old.freeBook = "removed";
            Check(FreeBookChoice.Read(loader, old).All(b => b.Selected.Count == 0),
                "a missing book cannot silently select an unrelated book");
            old.freeRanges = new List<FreeBookRange> { null, new FreeBookRange(),
                new FreeBookRange { book = "../other", units = new List<string> { "unit1-1" } },
                new FreeBookRange { book = "BOOK2", units = new List<string> { null, "../other", "UNIT1-2" } },
                new FreeBookRange { book = "book2", units = new List<string> { "unit1-1", "unit1-2" } } };
            books = FreeBookChoice.Read(loader, old);
            Check(books[0].Snapshot().units.SequenceEqual(new[] { "unit1-1", "unit1-2" }) && books[1].Selected.Count == 0,
                "stale or duplicate entries resolve to distinct real units in natural order");

            var initial = new StudyStore(root, loader, new NotebookStore(root));
            initial.Settings.freeBook = "book3";
            initial.Settings.freeUnits = new List<string> { "unit5-1", "unit5-2" };
            initial.Settings.timerEnabled = false;
            initial.SaveSettings();
            var expected = new[] { "pear", "apple", "book", "red", "blue", "go on" };
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                var study = Field<StudyStore>(main, "study");
                var list = Field<ListBox>(main, "bookList");
                var units = Field<CheckedListBox>(main, "unitList");
                var summary = Field<Label>(main, "rangeSummary");
                var toggle = Field<Button>(main, "unitToggleButton");
                var clear = Field<Button>(main, "clearRangeButton");
                var source = Field<ComboBox>(main, "freeSource");
                Check(list.SelectedIndex == 1 && units.CheckedItems.Cast<string>().SequenceEqual(initial.Settings.freeUnits),
                    "legacy scope is visible before first save");
                using (var form = Options(main))
                {
                    ShowOffscreen(form);
                    form.SelectTab("自由练习");
                    Pump(50);
                    Check(clear.Visible && !toggle.Bounds.IntersectsWith(clear.Bounds), "multi-book buttons do not overlap");
                    Capture(form, "crossbook-legacy");
                    Check(units.TopIndex <= 8 && units.GetItemRectangle(8).Bottom <= units.ClientSize.Height,
                        "the first saved check is in view on opening the settings");
                    clear.PerformClick();
                    list.SelectedIndex = 0;
                    units.SetItemChecked(0, true);
                    units.SetItemChecked(14, true);
                    list.SelectedIndex = 1;
                    ShiftToggle(units, 2);
                    Check(summary.Text.Contains("6 个") && units.CheckedIndices.Cast<int>().SequenceEqual(new[] { 0, 1, 2 }),
                        "Shift selects from the end of one book to the start of the next, keeping other checks");
                    units.SetItemChecked(1, false);
                    list.SelectedIndex = 0;
                    ShiftToggle(units, 15);
                    Check(summary.Text.Contains("3 个") && units.CheckedIndices.Cast<int>().SequenceEqual(new[] { 0, 14 }),
                        "backwards Shift clears only the requested interval");
                    units.SetItemChecked(7, true);
                    ShiftToggle(units, 3);
                    Check(units.CheckedIndices.Cast<int>().SequenceEqual(new[] { 0, 3, 4, 5, 6, 7, 14 }),
                        "within-book Shift can go upwards");
                    ShiftToggle(units, 0);
                    Check(units.GetItemChecked(0) && units.CheckedItems.Count == 9,
                        "extending to an already checked endpoint keeps it checked");
                    list.SelectedIndex = 1;
                    clear.PerformClick();
                    Check(units.CheckedItems.Count == 0 && !clear.Enabled, "clear removes the whole range");
                    units.SetItemChecked(2, true); units.SetItemChecked(0, true);
                    list.SelectedIndex = 0;
                    Check(units.CheckedItems.Count == 0, "opening another book does not opt it in");
                    toggle.PerformClick();
                    Check(units.CheckedItems.Count == 16, "select all affects only this book");
                    toggle.PerformClick();
                    units.SetItemChecked(1, true); units.SetItemChecked(0, true);
                    list.SelectedIndex = 1;
                    Check(units.CheckedIndices.Cast<int>().SequenceEqual(new[] { 0, 2 })
                        && summary.Text.Contains("2 本") && summary.Text.Contains("4 个"), "fast switches preserve exact units and counts");
                    source.SelectedIndex = 1;
                    Check(!list.Visible && !units.Visible && !clear.Visible, "favorites hide the entire range");
                    source.SelectedIndex = 0;
                    Check(units.CheckedItems.Count == 2 && list.Visible && summary.Text.Contains("4 个"),
                        "favorites round-trip preserves checked units");
                    Pump(60);
                    Capture(form, "crossbook");
                    var retryMode = Field<ComboBox>(main, "freeRetryChoice");
                    int originalMode = retryMode.SelectedIndex;
                    retryMode.SelectedIndex = 1;
                    Pump(40);
                    Capture(form, "crossbook-tail");
                    retryMode.SelectedIndex = originalMode;
                    form.ClientSize = new Size(1050, 690);
                    Pump(70);
                    Capture(form, "crossbook-small");
                    Check(units.ClientSize.Height % units.ItemHeight == 0, "the unit list shows only complete rows");
                    Check(!toggle.Bounds.IntersectsWith(clear.Bounds) && units.Right <= units.Parent.Width
                        && summary.Right <= summary.Parent.Width, "compact layout retains both columns");
                    Call(form, "PersistSettings");
                    form.Close();
                }
                Call(main, "RefreshAfterSettings");
                var saved = new StudyStore(root, loader, new NotebookStore(root)).Settings;
                Check(saved.freeRanges.Count == 2 && saved.freeRanges[0].book == "book2"
                    && saved.freeRanges[0].units.SequenceEqual(new[] { "unit1-1", "unit1-2" })
                    && saved.freeRanges[1].book == "book3"
                    && saved.freeRanges[1].units.SequenceEqual(new[] { "unit1-1", "unit2-1" })
                    && saved.freeBook == "book3" && saved.freeUnits.SequenceEqual(saved.freeRanges[1].units),
                    "saved and reopened with two independent unit lists and a legacy projection");
                using (var form = Options(main))
                {
                    ShowOffscreen(form);
                    form.SelectTab("自由练习");
                    clear.PerformClick();
                    list.SelectedIndex = 0;
                    units.SetItemChecked(7, true);
                    form.Close();
                }
                Call(main, "RefreshAfterSettings");
                Check(list.SelectedIndex == 1 && summary.Text.Contains("4 个") && units.GetItemChecked(2),
                    "cancel restores checks across all books");
                CheckRangeDeck(loader, saved.freeRanges, expected);
                var free = Field<Form>(main, "freePracticeWindow");
                free.StartPosition = FormStartPosition.Manual;
                free.Location = new Point(-30000, -30000); free.ShowInTaskbar = false;
                Call(main, "StartGame");
                var engine = Field<GameEngine>(main, "engine");
                Check(engine.CurrentDeck.Select(DataLoader.WordKey).SequenceEqual(expected),
                    "Start uses all checked books, not only the visible book");
                var input = Field<TextBox>(main, "inputLine");
                input.Text = "pe";
                Call(main, "ToggleFreePause");
                var practice = Field<PracticeStore>(main, "practice");
                using (var form = Options(main))
                {
                    ShowOffscreen(form); form.SelectTab("自由练习");
                    Check(Field<Label>(main, "rangeHint").Text.Contains("下轮"), "scope change explains pending practice");
                    clear.PerformClick();
                    list.SelectedIndex = 0;
                    units.SetItemChecked(1, true);
                    list.SelectedIndex = 1;
                    Pump(60);
                    Capture(form, "crossbook-paused");
                    Call(form, "PersistSettings"); form.Close();
                }
                Call(main, "RefreshAfterSettings");
                Check(study.Settings.freeBook == "book2" && study.Settings.freeRanges.Count == 1
                    && practice.Current.paused && practice.Current.input == "pe"
                    && practice.Current.engine.deck.Select(DataLoader.WordKey).SequenceEqual(expected),
                    "empty visible book does not override other selections or paused deck");
                free.Hide();
                main.Close();
            }
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                var practice = Field<PracticeStore>(main, "practice");
                var engine = Field<GameEngine>(main, "engine");
                var input = Field<TextBox>(main, "inputLine");
                Check(practice.Current.paused && input.Text == "pe" && engine.CurrentDeck.Select(DataLoader.WordKey).SequenceEqual(expected),
                    "restart preserves multi-book pause and draft");
                Call(main, "StartGame");
                Check(!practice.Current.paused && input.Text == "pe" && engine.CurrentDeck.Count == 6,
                    "resume cannot regenerate the old deck from the changed settings");
                practice.FinishCurrent();
                var free = Field<Form>(main, "freePracticeWindow");
                free.StartPosition = FormStartPosition.Manual; free.Location = new Point(-30000,-30000);
                free.ShowInTaskbar = false;
                Call(main, "StartGame");
                Check(engine.CurrentDeck.Count == 1 && engine.CurrentDeck[0].english == "book",
                    "next round now uses the replacement range");
                practice.FinishCurrent();
                free.Hide();
                RefreshRangeBooks(main, loader);
                main.Close();
            }
        }

        private static void CheckRangeDeck(DataLoader loader, List<FreeBookRange> ranges, string[] expected)
        {
            var notebooks = new NotebookStore(root);
            var engine = new GameEngine(loader, notebooks);
            foreach (var order in new[] { "sequential", "unit_random", "book_random" })
            {
                engine.StartRange(ranges, "all", order, false, false, true, null, false, true);
                var names = engine.CurrentDeck.Select(DataLoader.WordKey).ToList();
                Check(names.Count == expected.Length && new HashSet<string>(names).SetEquals(expected),
                    "same unit names, unselected rows excluded and spelling deduplicated " + order);
                if (order == "sequential") Check(names.SequenceEqual(expected), "catalog order, independent of click order");
                if (order == "unit_random")
                    Check(names[2] == "book" && names[5] == "go on" && names.Take(2).Contains("apple")
                        && names.Take(2).Contains("pear"), "shuffle stays within real unit boundaries");
                var apple = engine.CurrentDeck.First(w => w.english == "apple");
                Check(apple.chinese.Contains("苹果树") && ExampleCloze.Questions(apple).Count == 2,
                    "duplicate words merge definitions and both examples " + order);
                engine.StartRange(ranges, "all", order, true, false, false, null, false, true);
                Check(engine.CurrentDeck.Count == 7 && engine.CurrentDeck.Count(w => w.english == "apple") == 2,
                    "cloze practice retains separate example questions " + order);
            }
            engine.StartRange(ranges, "phrases_only", "sequential", false, true, true,
                new[] { "spelling", "dictation" }, false, false);
            Check(engine.CurrentDeck.Count == 2 && engine.CurrentDeck.All(w => w.english == "go on")
                && engine.ExportState().modes.SequenceEqual(new[] { "word", "dictation" }),
                "phrase filter and task order apply across books");
            var known = loader.LoadWordList("book2", new[] { "unit1-1" }).First();
            notebooks.Master(known);
            engine.StartRange(ranges, "words_only", "sequential", false, false, true, null, true, false);
            Check(engine.CurrentDeck.Count == 4 && engine.CurrentDeck.All(w => w.english != "pear" && w.english != "go on"),
                "mastered words and phrases excluded across books");
            notebooks.MoveToNotebook(known, Notebooks.None);
        }

        private static void RefreshRangeBooks(MainForm main, DataLoader loader)
        {
            var study = Field<StudyStore>(main, "study");
            var list = Field<ListBox>(main, "bookList");
            var units = Field<CheckedListBox>(main, "unitList");
            var update = main.GetType().GetMethod("RefreshPracticeBooks", flags);
            list.SelectedIndex = 1;
            Call(main, "ToggleAllFreeUnits");
            RangeCsv("book2", "unit9", "unknown,未知,");
            RangeCsv("book3", "unit9", "known,已知,");
            update.Invoke(main, new object[] { null, null });
            Check(units.CheckedItems.Count == 17, "import extends only a fully checked book");
            loader.RenameBook("book2", "book10");
            study.RenameBookReferences("book2", "book10");
            update.Invoke(main, new object[] { "book2", "book10" });
            Check(list.Text == "book3" && units.CheckedItems.Count == 17
                && study.Settings.freeRanges[0].book == "book10", "renaming a hidden book preserves the current draft");
            list.SelectedIndex = 1;
            Check(list.Text == "book10" && units.CheckedItems.Count == 1 && units.GetItemChecked(1),
                "renamed partial selection keeps existing checks only");
            using (var form = Options(main))
            {
                ShowOffscreen(form); form.SelectTab("自由练习");
                var clear = Field<Button>(main, "clearRangeButton");
                clear.PerformClick();
                RangeCsv("book6 课堂笔记与扩展词汇 & Exercises", "期中复习第一单元 & Extra", "extra,补充,");
                update.Invoke(main, new object[] { null, null });
                list.SelectedIndex = 0;
                units.SetItemChecked(16, true);
                list.SelectedIndex = 2;
                ShiftToggle(units, 0);
                list.SelectedIndex = 1;
                Check(units.GetItemChecked(0) && Field<Label>(main, "rangeSummary").Text.Contains("3 本"),
                    "Shift includes entire intermediate books");
                Field<Button>(main, "unitToggleButton").PerformClick();
                Check(units.CheckedItems.Count == 0 && Field<Label>(main, "rangeSummary").Text.Contains("2 本"),
                    "clearing a whole book keeps the other books checked");
                form.ClientSize = new Size(1020, 658);
                Pump(60); Capture(form, "crossbook-long");
                Field<ComboBox>(main, "freeSource").SelectedIndex = 1;
                form.SelectTab("快捷键");
                Call(form, "PersistSettings"); form.Close();
            }
            Call(main, "RefreshAfterSettings");
            Check(study.Settings.freeSource == "favorites" && study.Settings.freeRanges.Count == 2,
                "saving favorites from another tab preserves the prior unit selection");
            using (var form = Options(main))
            {
                ShowOffscreen(form); form.SelectTab("自由练习");
                Field<ComboBox>(main, "freeSource").SelectedIndex = 0;
                Field<Button>(main, "clearRangeButton").PerformClick();
                Call(form, "PersistSettings"); form.Close();
            }
            Call(main, "RefreshAfterSettings");
            Check(new StudyStore(root, loader, new NotebookStore(root)).Settings.freeRanges.Count == 0
                && Field<List<FreeBookChoice>>(main, "freeBooks").All(b => b.Selected.Count == 0),
                "cleared range stays empty across save and reload");
        }
    }
}
