using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    internal static partial class StabilityTests
    {
        private static string[] OrderOf(GameEngine engine)
        {
            return engine.CurrentDeck.Select(GameEngine.CleanEnglish).ToArray();
        }

        private static void CheckRetryHistory(PracticeStore store)
        {
            var snap = store.Current.engine;
            var seen = new HashSet<int>();
            foreach (var row in store.CurrentAttempts())
            {
                int i = row.taskIndex;
                if (i < 0) continue; // retained attempt of a removed dictation
                Check(row.word == GameEngine.CleanEnglish(snap.deck[i]) && row.mode == snap.modes[i]
                    && row.retry == !seen.Add(i)
                    && (row.mode != "example" || snap.examples[i].answer == row.feedback.answer),
                    "history still identifies the original task and attempt number");
            }
        }

        private static void SetRetryMode(MainForm main, int mode, bool save)
        {
            using (var form = Options(main))
            {
                ShowOffscreen(form);
                form.SelectTab("自由练习");
                var choice = Field<ComboBox>(main, "freeRetryChoice");
                Check(choice.Items.Count == 3 && choice.Visible && choice.Bottom <= choice.Parent.ClientSize.Height
                    && choice.Right <= choice.Parent.ClientSize.Width, "all three retry policies available without clipping");
                choice.SelectedIndex = mode;
                if (save)
                {
                    form.SelectTab("答题与归档");
                    Call(form, "PersistSettings");
                }
                form.Close();
            }
            Call(main,"RefreshAfterSettings");
        }

        private static void FreeRetries()
        {
            RepaintOptions();
            CheckFeedbackInk();
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                var study = Field<StudyStore>(main, "study");
                var practice = Field<PracticeStore>(main, "practice");
                var engine = Field<GameEngine>(main, "engine");
                var free = Field<Form>(main, "freePracticeWindow");
                study.Settings.timerEnabled = false;
                study.Settings.undoLimit = 5;
                Field<CheckBox>(main, "questionWord").Checked = false;
                Field<CheckBox>(main, "questionExample").Checked = true;
                free.StartPosition = FormStartPosition.Manual; free.Location = new Point(-30000, -30000);
                free.ShowInTaskbar = false; free.ClientSize = new Size(1240, 890);
                Call(main, "StartGame");
                SetRetryMode(main, 1, false);
                Check(!study.Settings.freeRetryAtEnd && Field<ComboBox>(main, "freeRetryChoice").SelectedIndex == 0,
                    "cancelling keeps immediate retry");
                var before = engine.GetExampleQuestion();
                var input = Field<TextBox>(main, "inputLine");
                input.Text = "form";
                SetRetryMode(main, 1, true);
                Check(study.Settings.freeRetryOnWrong && study.Settings.freeRetryAtEnd && engine.RetryOnWrong
                    && input.Text == "form" && ReferenceEquals(before, engine.GetExampleQuestion()),
                    "tail policy applies during the live session without replacing its draft or cloze");
                Answer(main, "formulate");
                Pump(80);
                Capture(free, "queued");
                Check(OrderOf(engine).SequenceEqual(new[]{"apple","pear","book","formulate"})
                    && engine.CurrentIndex == 0 && engine.ExportState().examples.Last().answer == "formulating"
                    && !practice.HasAttempt(0) && practice.HasAttempt(3) && practice.PendingRetries(0) == 1,
                    "a wrong cloze moves behind all other tasks with its exact inflection");
                Check(Field<Button>(main,"freeNextButton").Text == "下一题"
                    && Field<string>(Field<AnswerBar>(main,"freeAnswerBar"),"message").Contains("末尾"),
                    "correction page states the task was deferred");
                Call(main, "ToggleFreePause");
                var saved = new PracticeStore(root);
                Check(saved.Current.paused && saved.Current.feedback.answer == "formulating"
                    && saved.Current.engine.examples.Last().answer == "formulating",
                    "pause on the feedback page saves the new order and original correction together");
                CheckRetryHistory(saved);
                free.Hide(); main.Close();
            }
            using (var main = new MainForm())
            {
                ShowOffscreen(main);
                var practice = Field<PracticeStore>(main, "practice");
                var engine = Field<GameEngine>(main, "engine");
                var free = Field<Form>(main, "freePracticeWindow");
                var bar = Field<ModernProgressBar>(main, "freeProgress");
                var canvas = Field<StyledCanvas>(main, "logArea");
                var input = Field<TextBox>(main, "inputLine");
                ShowOffscreen(free);
                free.ClientSize = new Size(1240, 890);
                Call(main, "ResumeFreePractice");
                Check(Field<ComboBox>(main,"freeRetryChoice").SelectedIndex == 1
                    && canvas.ContentText.Contains("formulating") && !input.Enabled, "resume restores correction and policy");
                Call(main,"ContinueFreeFeedback");
                Check(engine.GetNextQuestion().english == "apple" && canvas.ContentText.Contains("待重练 1 题")
                    && canvas.ContentText.Contains("2 / 4") && bar.Completed == 0 && bar.Total == 4,
                    "the next original question advances but a miss does not count as success");
                Answer(main,"appl");
                Call(main,"ContinueFreeFeedback");
                Check(OrderOf(engine).SequenceEqual(new[]{"pear","book","formulate","apple"})
                    && practice.PendingRetries(0) == 2, "two errors return in FIFO order");
                input.Text = "pe";
                Call(main, "PreviousFreePage");
                Check(canvas.ContentText.Contains("你的答案：appl"), "history identifies the second error");
                Call(main, "PreviousFreePage");
                Check(canvas.ContentText.Contains("formulating"), "history keeps the earlier cloze after reordering");
                Call(main, "ReturnToLiveFreePage");
                Check(input.Text == "pe", "history does not steal a live draft");
                Answer(main,"pear"); Answer(main,"book");
                Check(engine.GetExampleQuestion().answer == "formulating" && bar.Completed == 2 && bar.Total == 4
                    && canvas.ContentText.Contains("错题重练"), "retry starts only after remaining originals");
                Answer(main,"wrong again");
                Call(main,"ContinueFreeFeedback");
                Check(engine.GetNextQuestion().english == "apple" && engine.CurrentDeck.Count == 4
                    && practice.CurrentAttempts().Last().retry && practice.PendingRetries(engine.CurrentIndex) == 2,
                    "another miss goes behind the other pending error without growing the list");
                Answer(main,"apple"); Pump(180); Capture(free,"recovered");
                Check(engine.GetExampleQuestion().answer == "formulating" && bar.Completed == 3
                    && bar.AccessibleName.Contains("订正成功"), "successful retry increments progress only once");
                Answer(main,"formulate");
                Check(engine.CurrentIndex == 3 && practice.Current.active
                    && Field<Button>(main,"freeNextButton").Text == "再试一次",
                    "the last remaining error is still available to correct");
                Call(main,"ContinueFreeFeedback");
                Answer(main,"formulating");
                Check(!practice.Current.active && bar.Completed == 4 && bar.Total == 4, "all original tasks resolved");
                var saved = new PracticeStore(root);
                CheckRetryHistory(saved);
                var summary = SessionSummary.FromPractice(saved.Current, saved.Attempts, false);
                Check(summary.total == 4 && summary.recovered == 2 && summary.firstCorrect == 2
                    && summary.words == 4 && saved.CurrentAttempts().Count() == 8
                    && saved.Completed.Count(x => x.id == saved.Current.id) == 1,
                    "repeated failures do not inflate total, first-try accuracy, words or recoveries");
                Call(main,"UndoStudy");
                Check(practice.Current.active && bar.Completed == 3 && engine.GetExampleQuestion().answer == "formulating",
                    "undo after final retry reopens the last cloze");
                Answer(main,"formulating");
                Check(!practice.Current.active && practice.Completed.Count(x=>x.id==practice.Current.id)==1,
                    "one completion after correcting the undone retry");
                RetryUndoAndModes(main);
                DistinctClozes(main);
                free.Hide(); main.Close();
            }
        }

        private static void RetryUndoAndModes(MainForm main)
        {
            var practice = Field<PracticeStore>(main,"practice");
            var engine = Field<GameEngine>(main,"engine");
            var input = Field<TextBox>(main,"inputLine");
            var study = Field<StudyStore>(main,"study");
            var notebooks = Field<NotebookStore>(main,"notebooks");
            Begin(main, true);
            Answer(main,"bad");
            var state = engine.ExportState();
            Check(engine.QuestionMode == "word" && state.modes.Last() == "example"
                && state.examples.Last().answer == "formulating" && state.deck.Count == 8,
                "only the failed mode moves, preserving the original spelling prompt");
            Call(main,"UndoStudy");
            Check(engine.CurrentIndex == 0 && engine.GetExampleQuestion().answer == "formulating"
                && !practice.CurrentAttempts().Any() && practice.PendingRetries(0)==0,
                "undo on feedback restores the moved cloze without leaving another copy");
            Answer(main,"bad"); Call(main,"ContinueFreeFeedback");
            input.Text = "form";
            Call(main,"UndoStudy");
            state = engine.ExportState();
            Check(state.currentIndex == 0 && input.Text == "form" && state.modes[0] == "word"
                && state.modes[1] == "example" && state.examples[1].answer == "formulating"
                && state.deck.Count == 8 && !practice.CurrentAttempts().Any(),
                "undo on a live prompt keeps the draft and puts the missed task next");
            Answer(main,"bad"); Call(main,"ContinueFreeFeedback");
            Answer(main,"bad"); Call(main,"ContinueFreeFeedback");
            input.Text = "ap";
            Call(main,"ToggleFreePause");
            var disk = new PracticeStore(root);
            var words = new NotebookStore(root);
            var copy = new GameEngine(new DataLoader(Path.Combine(root,"data")),words);
            disk.Resume(copy);
            Check(copy.CurrentIndex==0 && copy.GetNextQuestion().english=="apple" && disk.Current.input=="ap"
                && disk.PendingRetries(0)==2 && disk.Current.engine.modes[6]=="word"
                && disk.Current.engine.modes[7]=="example","two modes of one word survive restart as separate retries");
            Call(main,"ToggleFreePause");
            Call(main,"UndoStudy"); Call(main,"UndoStudy");
            Check(practice.PendingRetries(0)==0 && !practice.CurrentAttempts().Any()
                && engine.CurrentDeck.Count == 8 && input.Text == "ap",
                "consecutive undo handles both moved modes");
            SetRetryMode(main, 0, true);
            Answer(main,"bad");
            Check(engine.CurrentIndex==0 && engine.GetNextQuestion().english=="apple"
                && Field<Button>(main,"freeNextButton").Text=="再试一次","switching to immediate affects the next answer");
            Call(main,"ContinueFreeFeedback");
            SetRetryMode(main,2,true);
            Answer(main,"bad");
            Check(!engine.RetryOnWrong && !study.Settings.freeRetryOnWrong && engine.CurrentIndex==1
                && !study.Settings.freeRetryAtEnd && practice.PendingRetries(1)==0,
                "switching off advances without adding a retry");
            Call(main,"ContinueFreeFeedback");
            SetRetryMode(main,1,true);
            // An older completed session must not be affected by later remaps.
            string archivedId = practice.Completed.First().id;
            var prior = practice.Attempts.Where(x=>x.sessionId==archivedId).Select(x=>x.taskIndex).ToArray();
            var deck = Field<DataLoader>(main,"loader").LoadWordList("book-test",new[]{"u1"});
            engine.RestoreState(new PracticeEngineSnapshot { deck = deck,
                modes = new List<string>{"word","word","dictation","word"}, retryOnWrong = true });
            practice.Begin(engine, "favorites");
            Call(main,"AskNextQuestion");
            Answer(main,"bad"); Call(main,"ContinueFreeFeedback");
            practice.RemoveRemainingMode(engine,"dictation");
            Check(engine.CurrentDeck.Count==3 && engine.CurrentDeck.Last().english=="formulate"
                && practice.CurrentAttempts().Single().taskIndex==2 && practice.PendingRetries(0)==1,
                "omitting a future dictation also remaps a pending favorite");
            Call(main,"UndoStudy");
            Check(engine.GetNextQuestion().english=="apple" && engine.CurrentDeck[1].english=="formulate"
                && !practice.CurrentAttempts().Any(), "undo after removing a mode requeues the right task");
            engine.StartTargeted(deck, "word");
            practice.Begin(engine,"coach");
            Call(main,"AskNextQuestion"); Answer(main,"bad");
            Check(engine.CurrentIndex==0 && Field<Button>(main,"freeNextButton").Text=="再试一次",
                "targeted drills keep their own retry policy");
            Call(main,"ContinueFreeFeedback");
            engine.StartTargeted(deck, "word");
            practice.Begin(engine);
            Call(main,"AskNextQuestion"); Answer(main,"bad");
            Call(main,"ContinueFreeFeedback");
            notebooks.Master(deck[0]);
            Answer(main,"apple"); Answer(main,"pear"); Answer(main,"book");
            Check(!practice.Current.active && engine.CurrentIndex==engine.CurrentDeck.Count,
                "a queued word mastered elsewhere is skipped without looping");
            var final = new PracticeStore(root);
            Check(prior.SequenceEqual(final.Attempts.Where(x=>x.sessionId==archivedId).Select(x=>x.taskIndex)),
                "later changes never reindex previously completed sessions");
        }

        private static void DistinctClozes(MainForm main)
        {
            var engine = Field<GameEngine>(main, "engine");
            var practice = Field<PracticeStore>(main, "practice");
            var word = new WordEntry { english="overeat", chinese="吃得过多" };
            var forms = new[] { "overeats", "overate", "overeating" };
            var examples = forms.Select(x => new ExampleQuestion { prompt = "Test ________.",
                answer=x, answers=new List<string>{x} }).ToList();
            engine.RestoreState(new PracticeEngineSnapshot { deck=Enumerable.Repeat(word,3).ToList(),
                modes=Enumerable.Repeat("example",3).ToList(), examples=examples, retryOnWrong=true });
            practice.Begin(engine);
            Call(main,"AskNextQuestion");
            bool inOrder = true;
            for (int i=0; i<17; ++i)
            {
                inOrder &= engine.GetExampleQuestion().answer == forms[i % 3];
                Answer(main,"wrong");
                Call(main,"ContinueFreeFeedback");
            }
            var disk = new PracticeStore(root);
            var attempts = disk.CurrentAttempts().ToList();
            Check(inOrder && engine.CurrentDeck.Count == 3 && disk.PendingRetries(0) == 3
                && attempts.Count == 17 && attempts.Count(x => !x.retry) == 3
                && attempts.All(a => disk.Current.engine.examples[a.taskIndex].answer == a.feedback.answer),
                "several inflections of one term keep separate histories after many rotations");
            Answer(main,"overeating");
            Answer(main,"overeats");
            Answer(main,"overate");
            var summary = SessionSummary.FromPractice(practice.Current,practice.Attempts,false);
            Check(!practice.Current.active && summary.words == 1 && summary.recovered == 3
                && summary.total == 3 && summary.firstCorrect == 0, "one term, three clozes and no duplicate credit");
            SetRetryMode(main,2,true);
            engine.RestoreState(new PracticeEngineSnapshot { deck=new List<WordEntry>{word},
                modes=new List<string>{"word"}, retryOnWrong=false });
            practice.Begin(engine);
            Call(main,"AskNextQuestion");
            Answer(main,"over");
            Call(main,"ContinueFreeFeedback");
            Check(!practice.Current.active && Field<SessionSummaryView>(main,"freeSummary") != null
                && practice.Current.feedback == null && practice.Completed.Count(x=>x.id==practice.Current.id)==1,
                "a last miss with retries off leads to exactly one summary");
        }

        private static void RepaintOptions()
        {
            foreach (ButtonBase control in new ButtonBase[]{ new SettingsRadio(), new SettingsCheck() })
            using (control)
            using (var bitmap = new Bitmap(310,38))
            using (var g = Graphics.FromImage(bitmap))
            {
                control.BackColor = Theme.Surface; control.ForeColor = Theme.Text;
                control.Font = Theme.UiFont; control.Size = bitmap.Size;
                var paint = control.GetType().GetMethod("OnPaint",flags);
                control.Text = "切换词书保留勾选，Shift 可连选";
                g.Clear(Color.Magenta);
                paint.Invoke(control,new object[]{new PaintEventArgs(g,control.ClientRectangle)});
                control.Text = "顺序";
                paint.Invoke(control,new object[]{new PaintEventArgs(g,control.ClientRectangle)});
                bool clean = true;
                for (int y=0; y<bitmap.Height; ++y)
                    for (int x=120; x<bitmap.Width; ++x)
                        clean &= bitmap.GetPixel(x,y).ToArgb() == control.BackColor.ToArgb();
                Check(clean,control.GetType().Name+" clears stale text from a reused paint buffer");
            }
        }

        private static bool HasInk(Control control, Color ink)
        {
            using (var bmp = new Bitmap(control.Width,control.Height))
            {
                control.DrawToBitmap(bmp,new Rectangle(Point.Empty,control.Size));
                int count=0;
                for(int y=0;y<bmp.Height;y++)
                    for(int x=0;x<bmp.Width;x++)
                        if(bmp.GetPixel(x,y).ToArgb()==ink.ToArgb() && ++count>=8) return true;
            }
            return false;
        }

        private static void CheckFeedbackInk()
        {
            var appearance = new AppearanceStore(root);
            var miss = new AnswerFeedback { mode="example", correct=false, answer="overeats", input="overeat",
                word=new WordEntry { english="overeat", chinese="吃得过多", examples="He [[overeats]] at dinner." } };
            var right = new AnswerFeedback { mode="example", correct=true, answer="overeats", input="overeats",word=miss.word };
            using(var form=new Form { ClientSize=new Size(860,495), BackColor=Theme.Background, Text="自由练习" })
            using(var canvas=new StyledCanvas { Dock=DockStyle.Fill })
            using(var bar = new ModernProgressBar { Dock=DockStyle.Top, Height=62, Total=4 })
            {
                form.Controls.Add(canvas); form.Controls.Add(bar);
                ShowOffscreen(form);
                foreach(var palette in UiPalette.All)
                {
                    UiPalette.Select(palette.Key,form);
                    canvas.SetAppearance(appearance,"free");
                    appearance.Settings.prompts["error"] = palette.Monochrome
                        ? "✗ 错误；正确答案：{answer}" : "正确答案  {answer}";
                    miss.Render(canvas,appearance);
                    bar.ShowIncorrect(null);
                    Check(HasInk(canvas,Theme.AnswerColor(true)) && HasInk(canvas,Theme.AnswerColor(false))
                        && HasInk(bar,Theme.AnswerColor(false)),palette.Key+" incorrect badge, correction and user input have distinct ink");
                    if (palette.Monochrome) Capture(form,"incorrect");
                    right.Render(canvas,appearance);
                    bar.ShowResult(null,null,1,false,true);
                    Check(HasInk(canvas,Theme.AnswerColor(true)) && HasInk(bar,Theme.AnswerColor(true)),
                        palette.Key+" correct answer and progress badge stay green");
                    if (palette.Monochrome) Capture(form,"correct");
                }
                UiPalette.Select("mono",form);
                appearance.Settings.backgrounds["free"].color=Color.White.ToArgb();
                appearance.Settings.backgrounds["free"].image="";
                canvas.SetAppearance(appearance,"free");
                miss.Render(canvas,appearance);
                Check(HasInk(canvas,Theme.AnswerColor(true,true)) && HasInk(canvas,Theme.AnswerColor(false,true)),
                    "use darker feedback on a light background");
                Check(HasInk(canvas,Color.FromArgb(76,76,76)) && HasInk(canvas,Color.FromArgb(45,45,45)),
                    "default hints and example text stay readable on white");
                appearance.Settings.prompts["error"]="提示 {answer}";
                appearance.Settings.text["error"].color=Color.DarkOrchid.ToArgb();
                miss.Render(canvas,appearance);
                Check(HasInk(canvas,Color.DarkOrchid) && canvas.ContentText.Contains("提示 overeats"),
                    "an explicit custom prompt and color survive");
            }
        }
    }
}
