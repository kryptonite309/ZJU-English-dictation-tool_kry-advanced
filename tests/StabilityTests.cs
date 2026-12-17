using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace EnglishDictationTool
{
    // Only included by build.ps1 -StabilityTests. Never open an installed project.
    internal static partial class StabilityTests
    {
        private static readonly string root = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        private static int checks;
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("FAIL " + name);
            Console.WriteLine("PASS " + name);
            checks++;
        }
        private static T Field<T>(object target, string name)
        {
            return (T)target.GetType().GetField(name, flags).GetValue(target);
        }
        private static void Call(object target, string name)
        {
            target.GetType().GetMethod(name, flags).Invoke(target, null);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (!File.Exists(Path.Combine(root, "isolated-build.txt")) ||
                    !File.Exists(Path.Combine(root, "stability-test-only.flag")))
                    throw new Exception("Requires a fresh isolated test folder.");
                Directory.SetCurrentDirectory(root);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (args.Contains("video")) Video();
                else if (args.Contains("voice-pack")) VoiceAndMastery();
                else if (args.Contains("books")) CrossBooks();
                else if (args.Contains("coverage")) Coverage();
                else if (args.Contains("quick-start")) QuickStart();
                else
                {
                    Directory.CreateDirectory("data/book-test");
                    File.WriteAllText("data/book-test/u1.csv",
                        "english,chinese,examples,part_of_speech\r\n" +
                        "formulate,制定,They are [[formulating]] a plan.,v.\r\n" +
                        "apple,苹果,This is an [[apple]].,n.\r\n" +
                        "pear,梨,A [[pear]].,n.\r\n" +
                        "book,书,Read a [[book]].,n.\r\n", new UTF8Encoding(false));
                    var p = new PronunciationStore(root);
                    p.Settings.enabled = false; p.Save(p.Settings);
                    if (args.Contains("bindings")) AnswerBindings();
                    else if (args.Contains("retry")) FreeRetries();
                    else if (args.Contains("flow")) Flow();
                    else if (args.Contains("palettes")) PalettePreviews();
                    else if (args.Contains("archives")) Archives();
                    else if (args.Contains("preview")) Preview();
                    else if (args.Contains("phrases")) PhraseTests.Run(Path.Combine(root, "phrases"));
                    else if (args.Contains("bench")) Bench();
                    else if (args.Contains("soak")) Soak();
                    else Functional();
                }
                Console.WriteLine("PASS {0} checks", checks);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        private static void Pump(int ms)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(4); }
        }
        private static void Memory(string label)
        {
            using (var proc = Process.GetCurrentProcess())
                Console.WriteLine("{0} privateMB={1} workingMB={2} peakWorkingMB={3} managedMB={4} handles={5} gen2={6} cpuMs={7}",
                    label, proc.PrivateMemorySize64 >> 20, proc.WorkingSet64 >> 20,
                    proc.PeakWorkingSet64 >> 20, GC.GetTotalMemory(false) >> 20, proc.HandleCount,
                    GC.CollectionCount(2), (long)proc.TotalProcessorTime.TotalMilliseconds);
        }
        private static void Video()
        {
            string path = Path.Combine(root, "silent.avi");
            V134Tests.WriteTestAvi(path, 1280, 720, 24, 12);
            using (var form = new Form { ClientSize = new Size(1280, 720),
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Location = new Point(-30000, -30000) })
            using (var panel = new Panel { Dock = DockStyle.Fill })
            {
                form.Controls.Add(panel); form.Show(); Application.DoEvents();
                VideoBackground.TestForeground = delegate { return form; };
                var style = new BackgroundAppearance { fit = "cover", shade = 0 };
                using (var video = new VideoBackground(panel, path, style, 10))
                {
                    Pump(1100);
                    int first = Sample(video);
                    Memory("video-warm");
                    for (int i=0; i<4; i++) { Pump(2200); Memory("video-" + i); }
                    Console.WriteLine("frames={0} loops={1}", video.Frames, video.Loops);
                    Check(video.Frames > 20 && video.Loops >= 1, "720p video loops");
                    bool changed = false;
                    for (int i=0; i<6; i++) { Pump(110); changed |= first != Sample(video); }
                    Check(changed, "fresh pixels after render reuse");
                    VideoBackground.TestForeground = delegate { return null; };
                    Pump(160);
                    int frozen = video.Frames; Pump(350);
                    Check(!video.Playing && video.Frames == frozen, "inactive video paused");
                    VideoBackground.TestForeground = delegate { return form; };
                    panel.Dock = DockStyle.None;
                    panel.Size = new Size(640,360); Pump(400);
                    Check(video.Frames > frozen && video.Error == null, "resize and reactivate");
                    using (var overlay = new VideoBackground(panel, path, style, 100))
                    {
                        Pump(520);
                        Check(overlay.Playing && !video.Playing, "overlay alone is playing");
                    }
                    Pump(350);
                    Check(video.Playing, "owner resumes after overlay");
                }
                VideoBackground.TestForeground = null;
                form.Close();
            }
            Pump(200); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Memory("video-closed");
            VerifyVideoScaling();
            LargeVideo(path);
        }

        // Use distinct bands so an ignored crop, a vertical flip, a stale frame
        // or a B/R swap cannot pass as a successfully decoded background.
        private static void VerifyVideoScaling()
        {
            const System.Drawing.Imaging.PixelFormat format = System.Drawing.Imaging.PixelFormat.Format32bppPArgb;
            using (var source = new Bitmap(6, 6, format))
            using (var output = new Bitmap(13, 11, format))
            {
                using (var g = Graphics.FromImage(source))
                {
                    g.Clear(Color.Red);
                    g.FillRectangle(Brushes.Lime, 0, 2, 6, 2);
                    g.FillRectangle(Brushes.Blue, 0, 4, 6, 2);
                }
                Action<Rectangle> scale = delegate(Rectangle target)
                {
                    System.Threading.Tasks.Task.Run(delegate
                    {
                        VideoBackground.ScaleFrame(source, output, target);
                    }).Wait();
                };
                scale(new Rectangle(0, -11, 13, 33));
                Check(output.GetPixel(6, 5).ToArgb() == Color.Lime.ToArgb()
                    && output.GetPixel(0, 1).G > 160 && output.GetPixel(12, 9).G > 160,
                    "cover crops the middle band on an odd-sized canvas");
                scale(new Rectangle(0, 0, 13, 11));
                Check(output.GetPixel(2, 0).ToArgb() == Color.Red.ToArgb()
                    && output.GetPixel(10, 10).ToArgb() == Color.Blue.ToArgb(),
                    "stretch retains orientation and colour order");
                using (var g = Graphics.FromImage(source)) g.Clear(Color.FromArgb(128, 255, 0, 0));
                scale(new Rectangle(-5, 0, 23, 11));
                var color = output.GetPixel(6, 5);
                Check(color.A == 128 && color.R >= 254 && color.G == 0 && color.B == 0,
                    "reusing a video buffer preserves premultiplied alpha and replaces the old pixels");
            }
        }

        private static void LargeVideo(string path)
        {
            using (var form = new Form { ClientSize = new Size(1600, 810) })
            using (var canvas = new StyledCanvas { Dock = DockStyle.Fill })
            {
                form.Controls.Add(canvas);
                canvas.SetAppearance(new AppearanceStore(root), "free");
                ShowOffscreen(form);
                VideoBackground.TestForeground = delegate { return form; };
                var style = new BackgroundAppearance { fit = "cover", shade = 35 };
                try
                {
                    using (var video = new VideoBackground(canvas, path, style, 10))
                    {
                        Pump(1200);
                        Check(video.Fills(canvas.ClientSize) && video.Frames > 1 && video.Error == null,
                            "a large video prompt receives a full-sized frame");
                        using (var image = new Bitmap(canvas.Width, canvas.Height))
                        using (var g = Graphics.FromImage(image))
                        {
                            var before = g.CompositingMode;
                            video.Draw(g, canvas.ClientRectangle);
                            Check(g.CompositingMode == before && image.GetPixel(400, 270).A == 255,
                                "frame blit preserves text rendering state and opacity");
                        }
                        int frozen = video.Frames;
                        canvas.ShowMastery("consequently", false);
                        PaintCanvas(canvas);
                        Pump(125);
                        Check(video.Frames == frozen, "covered video avoids redundant frame readbacks");
                        canvas.DismissMastery();
                        Pump(360);
                        Check(video.Frames > frozen, "video resumes after input cancellation");
                        form.ClientSize = new Size(780, 380);
                        Pump(450);
                        Check(video.Error == null && !video.Fills(canvas.ClientSize) && video.Frames > frozen,
                            "small video prompts return to bounded decoding");
                        form.ClientSize = new Size(1613, 811);
                        Pump(730);
                        Check(video.Error == null && video.Fills(canvas.ClientSize),
                            "resizing back to a large odd-sized prompt reuses the video path");
                    }
                    form.Hide();
                    Pump(140);
                }
                finally { VideoBackground.TestForeground = null; }
            }
        }
        private static int Sample(VideoBackground video)
        {
            using (var image = new Bitmap(100, 60))
            using (var g = Graphics.FromImage(image))
            {
                video.Draw(g, new Rectangle(0,0,100,60));
                return image.GetPixel(30, 25).ToArgb();
            }
        }
        private static void Begin(MainForm form, bool retry)
        {
            GameEngine engine = Field<GameEngine>(form, "engine");
            engine.StartGame("book-test", new List<string> { "u1" }, "all", "sequential",
                true, false, true, new[] { "example", "spelling" }, false, retry);
            Field<PracticeStore>(form, "practice").Begin(engine);
            Call(form, "AskNextQuestion");
        }
        private static void Answer(MainForm form, string answer)
        {
            var input = Field<TextBox>(form, "inputLine");
            input.Text = answer;
            form.GetType().GetMethod("InputLineOnKeyDown", flags)
                .Invoke(form, new object[] { input, new KeyEventArgs(Keys.Enter) });
        }
        private static void Bench()
        {
            var watch = Stopwatch.StartNew();
            using (var form = new MainForm())
            {
                Console.WriteLine("initMs=" + watch.ElapsedMilliseconds);
                Memory("loaded");
                Begin(form, true);
                var times = new List<long>();
                foreach (string answer in new[] { "formulating","formulate","apple","apple","pear","pear" })
                {
                    watch.Restart();
                    Answer(form, answer);
                    times.Add(watch.ElapsedMilliseconds);
                    Memory("submit-" + times.Count);
                }
                Check(Field<GameEngine>(form,"engine").CurrentIndex == 6, "six correct submissions");
                Console.WriteLine("submitMs={0} medianMs={1}", string.Join(",", times),
                    times.OrderBy(x=>x).Skip(2).Take(2).Average());
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                Memory("after-collection");
            }
        }
        private static void Targeted()
        {
            string dir = Path.Combine(root, "targeted");
            Directory.CreateDirectory(Path.Combine(dir, "data"));
            var notebooks = new NotebookStore(dir);
            var loader = new DataLoader(Path.Combine(dir, "data"));
            var study = new StudyStore(dir, loader, notebooks);
            var engine = new GameEngine(loader, notebooks) { AnswerValidator = study.IsCorrect };
            var normal = new WordEntry { english = "dive into / in", chinese = "投入" };
            var cloze = new WordEntry { english = "go", chinese = "去", examples = "He [[goes]].；He [[went]]." };
            var known = new WordEntry { english = "eat", chinese = "吃", examples = "I [[eat]]." };
            var words = new[] { normal, cloze, known, normal };
            notebooks.Master(known);
            Check(engine.StartTargeted(words, "word") && engine.CurrentDeck.Count == 2
                && !engine.IsReviewMode && engine.CheckAnswer("dive in").Correct,
                "targeted words share phrase rules, exclude mastered, deduplicate");
            var current = engine.GetNextQuestion();
            Check(!engine.StartTargeted(new[] { known, normal }, "example")
                && engine.GetNextQuestion().Equals(current), "empty selection keeps prior deck");
            Check(engine.StartTargeted(words, "example") && engine.CurrentDeck.Count == 2 &&
                engine.QuestionMode == "example" && engine.GetExampleQuestion().answer == "goes",
                "targeted examples use every actual cloze form");
            var practice = new PracticeStore(dir);
            practice.Begin(engine,"coach");
            practice.SavePosition(engine, "goe", 1, false, true);
            var restored = new PracticeStore(dir);
            restored.Resume(engine);
            Check(restored.Current.kind == "coach" && restored.Current.input == "goe"
                && engine.GetExampleQuestion().answer == "goes" && engine.CheckAnswer("goes").Correct
                && engine.GetExampleQuestion().answer == "went" && !engine.CheckAnswer("go").Correct,
                "targeted pause, restart, no infinitive substitution");
            restored.FinishCurrent();
            engine.StartTargeted(words, "word");
            restored.Begin(engine, "adaptive");
            var time = DateTime.Now;
            var missed = engine.GetNextQuestion();
            var outcome = engine.CheckAnswer("dive too");
            restored.RecordAttempt(missed, "word", 0, outcome.Correct, time,
                new AnswerFeedback { input = "dive too", answer = missed.english, word = missed, mode = "word" });
            var plan = SmartReview.Build(study,restored,notebooks,loader,time);
            Check(plan.DueWords == 1 && plan.Select("word",SmartReview.Filter.Pending)
                .Single().Word.english == missed.english, "one miss enters adaptive plan");
            var corrected = time.AddSeconds(1);
            restored.RecordAttempt(missed,"word",0,true,corrected);
            Check(SmartReview.DueCount(study,restored,notebooks,loader,corrected) == 0
                && SmartReview.DueCount(study,restored,notebooks,loader,corrected.AddDays(1)) == 1,
                "correction deferred until next study day");
        }

        private static void Goals()
        {
            string dir = Path.Combine(root, "goals");
            Directory.CreateDirectory(Path.Combine(dir,"data/book-test"));
            File.Copy("data/book-test/u1.csv", Path.Combine(dir,"data/book-test/u1.csv"));
            var loader = new DataLoader(Path.Combine(dir,"data"));
            var notebooks = new NotebookStore(dir);
            var study = new StudyStore(dir,loader,notebooks);
            var practice = new PracticeStore(dir);
            var ledger = new LearningLedger(study,practice);
            var when = DateTime.Today.AddHours(4).AddSeconds(59);
            study.Settings.dailyWordGoal = 2;
            Check(!ledger.Snapshot(when).Reached, "no initial goal");
            var list = study.ExtractNew(new Dictionary<string,int>{{"book-test",2}},when);
            for (int i=0;i<6;i++) study.AdvancePreview();
            var first = study.CurrentTask().word;
            study.Submit(first.english,when);
            var second = study.CurrentTask().word;
            var after = when.AddSeconds(1);
            Check(ledger.Snapshot(when).Words == 1 && ledger.Snapshot(after).Words == 0,
                "04:01 goal rollover");
            study.ContinueCrossDay("new",after);
            study.Submit("miss",after);
            Check(ledger.Snapshot(after).Words == 0 && ledger.ForDay(after.Date).Practiced("new") == 1,
                "cross-day submission belongs to actual day, not creation date");
            study.Submit(second.english,after);
            Check(ledger.Snapshot(after).Streak == 2 && ledger.Snapshot(after).Words == 1,
                "correction earns one word and keeps activity streak");
            var summary = SessionSummary.FromStudy(list);
            Check(summary.recovered == 1 && summary.bestRun == 1 && summary.firstCorrect == 1, "session correction");
            var engine = new GameEngine(loader, notebooks);
            engine.StartGame("book-test", new List<string>{"u1"}, "all", "sequential",
                false, false, true, new[]{"spelling"}, false, true);
            practice.Begin(engine);
            practice.RecordAttempt(second,"word",1,true,after);
            Check(ledger.Snapshot(after).Words == 1, "duplicate in free practice counts once");
            practice.RecordAction(engine, notebooks, 5, delegate {
                engine.CheckAnswer(first.english);
                practice.RecordAttempt(first,"word",0,true,after);
            });
            Check(ledger.Snapshot(after).Reached, "both modes share daily goal");
            Check(practice.Undo(engine,notebooks,5) != null && !ledger.Snapshot(after).Reached,
                "undo reverses goal without modifying other history");
            study.SaveSettings();
            var restored = new LearningLedger(new StudyStore(dir,loader,notebooks),new PracticeStore(dir));
            Check(restored.Snapshot(after).Words == 1 && restored.Snapshot(after).Target == 2, "relaunch");
            Check(restored.Snapshot(after.AddDays(2)).Streak == 0, "activity gap");
            var stats = StudyStatistics.Calculate(study,practice,after.Date,after.Date);
            Check(stats.newWords == 1 && stats.freeAttempts == 1 && stats.attempts == 3,
                "calendar and daily counts use actual answer time");
            Check(ExamPace.Parse("bad") == null && ExamPace.Parse("2028-02-29").HasValue &&
                ExamPace.Describe(after.Date,after.Date.AddDays(3),10).Contains("4 词") &&
                ExamPace.Describe(after.Date,after.Date,10).Contains("今天") &&
                ExamPace.Describe(after.Date,after.Date.AddDays(-1),10).Contains("已过"),
                "exam pace rounds up and handles past / same day");
            Check(StudyStore.StudyDay(after.ToUniversalTime()) == after.Date
                && StudyStore.StudyDay(DateTime.MinValue) == DateTime.MinValue, "UTC and zero sentinel");
            using (var planner = new ProgressReviewForm(study,loader,ledger))
            {
                ShowOffscreen(planner);
                Field<NumericUpDown>(planner,"goal").Value = 33;
                var exam = Field<DateTimePicker>(planner,"exam");
                exam.Checked = true;
                exam.Value = after.Date.AddDays(10);
                Call(planner,"SavePlan");
            }
            var goalSettings = new StudyStore(dir,loader,notebooks).Settings;
            Check(goalSettings.dailyWordGoal == 33 && goalSettings.examBook == "book-test"
                && ExamPace.Parse(goalSettings.examDay) == after.Date.AddDays(10)
                && goalSettings.newCount == 20, "exam settings persist without changing extraction quota");
            var serializer = new JavaScriptSerializer();
            var info = serializer.Deserialize<BackupInfo>(serializer.Serialize(new BackupInfo { createdAt = after }));
            Check(info.createdAt == after, "backup interval uses the same time base after reload");
        }

        private static void Capture(Control c, string name)
        {
            using (var bitmap = new Bitmap(c.Width,c.Height))
            {
                c.DrawToBitmap(bitmap, new Rectangle(0,0,c.Width,c.Height));
                bitmap.Save(Path.Combine(root, name + ".png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        private static void ShowOffscreen(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-30000,-30000); form.ShowInTaskbar = false;
            form.Show(); Pump(120);
        }
        private static void Preview()
        {
            using (var form = new MainForm())
            {
                ShowOffscreen(form);
                var study = Field<StudyStore>(form,"study");
                var home = Field<HomeDashboardHost>(form,"homeDashboard");
                study.Settings.dailyWordGoal = 2;
                form.ClientSize = new Size(1100,720);
                Pump(220);
                Console.WriteLine(home.DebugState);
                home.SaveSnapshot(Path.Combine(root, "home-small.png"));
                Begin(form,true);
                Field<Button>(form, "freeStartButton").Visible = false;
                Field<Button>(form, "freePauseButton").Visible = true;
                Form freeForm = Field<Form>(form,"freePracticeWindow");
                ShowOffscreen(freeForm);
                freeForm.ClientSize = new Size(1300,800);
                Answer(form,"formulating"); Answer(form,"formulate");
                Pump(150); Capture(freeForm,"answer");
                Answer(form,"appl"); Pump(130); Capture(freeForm,"wrong");
                Call(form, "ContinueFreeFeedback");
                Answer(form,"apple"); Pump(250); Capture(freeForm,"recovered");
                Check(Field<GoalProgress>(form,"dashboardGoal").Reached, "corrected two distinct words");
                Call(form,"UpdateDailyButtons");
                form.ClientSize = new Size(1460,860);
                Pump(220); home.SaveSnapshot(Path.Combine(root, "home.png"));
                form.ClientSize = new Size(1920,1080);
                Pump(220); home.SaveSnapshot(Path.Combine(root, "home-wide.png"));
                freeForm.Hide();
                using (var center = new LearningCenterForm(study,Field<PracticeStore>(form,"practice"),
                    Field<NotebookStore>(form,"notebooks"), Field<DataLoader>(form,"loader"),
                    Field<LearningLedger>(form,"ledger"),Field<AppearanceStore>(form,"appearance")))
                {
                    ShowOffscreen(center); Capture(center,"center");
                    center.ClientSize = new Size(790, 528); Pump(120); Capture(center,"center-compact");
                }
                using (var insights = new ProgressReviewForm(study, Field<DataLoader>(form,"loader"),
                    Field<LearningLedger>(form,"ledger")))
                {
                    ShowOffscreen(insights); Capture(insights,"insights");
                    insights.ClientSize = new Size(790, 532); Pump(100); Capture(insights,"insights-compact");
                }
                using (var summary = new SessionSummaryView(
                    new SessionSummary { title = "本次学习完成", module = "历史列表复习", words = 20,
                        total = 32, firstCorrect = 28, recovered = 4, bestRun = 13, milliseconds = 359481 },
                    true, "second", new GoalProgress { Words = 23, Target = 20, Streak = 6 },true))
                {
                    using (var shell = new Form { ClientSize = new Size(1100,680) })
                    {
                        shell.Controls.Add(summary); ShowOffscreen(shell); Capture(summary, "summary");
                    }
                }
                form.Close();
            }
        }

        private static void Functional()
        {
            PhraseTests.Run(Path.Combine(root, "phrases"));
            SpellingCoachTests.Run(root);
            Check(true,"SpellingCoach module");
            Targeted();
            SmartReviewTests.Run(root);
            Check(true,"SmartReview module");
            WordbookStudioTests.Run(root);
            Check(true,"WordbookStudio module");
            Goals();
            BackupRecoveryTests.Run(root);
            Recovery();
            FreePractice();
            UndoLimits();
            Daily();
            LargeNotebook();
            Backups();
        }

        private static void Backups()
        {
            string dir = Path.Combine(root, "backup-validation");
            Directory.CreateDirectory(Path.Combine(dir,"data/book1"));
            File.WriteAllText(Path.Combine(dir,"main.exe"),"original");
            File.WriteAllText(Path.Combine(dir,"data/book1/u1.csv"),"english,chinese\none,一");
            File.WriteAllText(Path.Combine(dir,"practice_state.json"),"original");
            var backups = new BackupService(dir);
            var snapshot = backups.Create(true, 3);
            backups.CheckSnapshot(snapshot.path);
            Check(snapshot.sha256.Count == 3, "each backup file fingerprinted");
            string progress = Path.Combine(snapshot.path, "practice_state.json");
            File.WriteAllText(progress, "modified");
            bool rejected = false;
            try { backups.CheckSnapshot(snapshot.path); } catch (InvalidDataException) { rejected = true; }
            Check(rejected && File.ReadAllText(Path.Combine(dir,"practice_state.json")) == "original",
                "same-size corruption caught before restore");
            File.WriteAllText(progress, "original");
            snapshot.sha256 = null;
            File.WriteAllText(Path.Combine(snapshot.path, "backup_manifest.json"),
                new JavaScriptSerializer().Serialize(snapshot));
            backups.CheckSnapshot(snapshot.path);
            File.Delete(progress);
            rejected = false;
            try { backups.CheckSnapshot(snapshot.path); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "legacy backup count checked before restore");
        }

        private static WeakReference Cycle(StudyStore study, NotebookStore notebook, AppearanceStore appearance)
        {
            using (var form = new StudySessionForm(study, notebook, delegate { return false; }, appearance))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000,-30000);
                form.ShowInTaskbar = false;
                form.Show(); Pump(75);
                form.Close();
                return new WeakReference(form);
            }
        }

        private static void Soak()
        {
            string path = Path.Combine(root, "silent.avi");
            V134Tests.WriteTestAvi(path, 640, 360, 18, 9);
            var appearance = new AppearanceStore(root);
            var settings = appearance.CopySettings();
            string videoPath = appearance.ImportVideo(path);
            settings.backgrounds["main"].image = videoPath;
            settings.backgrounds["new"].image = videoPath;
            appearance.Save(settings);
            var notebooks = new NotebookStore(root);
            var loader = new DataLoader(Path.Combine(root, "data"));
            var study = new StudyStore(root,loader,notebooks);
            study.Settings.timerEnabled = false;
            study.ExtractNew(new Dictionary<string,int>{{"book-test",2}}, DateTime.Now);
            var retired = new List<WeakReference>();
            using (var form = new MainForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000,-30000); form.ShowInTaskbar = false;
                form.Show(); Pump(800);
                var host = Field<HomeDashboardHost>(form,"homeDashboard");
                var view = (HomeDashboardView)host.Child;
                host.SetPlaybackActive(true);
                Pump(600);
                var player = Field<object>(view,"player");
                Check(player != null && host.DebugState.Contains("opened=True"), "home decoder opened");
                Check(Field<bool>(view,"secondaryVisible"), "resume and end actions visible at startup");
                for (int i=0; i<5; i++)
                {
                    for (int j=0; j<6; j++)
                    {
                        host.SetAppearance(appearance);
                        form.ClientSize = j%2==0 ? new Size(1280,820) : new Size(1730,930);
                        var ev = new System.Windows.Input.MouseWheelEventArgs(
                            System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120);
                        ev.RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent;
                        view.RaiseEvent(ev);
                        Pump(50);
                        retired.Add(Cycle(study,notebooks,appearance));
                    }
                    Pump(750);
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    Memory("windows-" + retired.Count);
                    Console.WriteLine("retained=" + retired.Count(x => x.IsAlive));
                }
                Check(retired.Count(x => x.IsAlive) <= 1, "closed learning windows collectible");
                Check(object.ReferenceEquals(player,Field<object>(view,"player")), "unchanged home media reuses decoder");
                Check(Field<int>(view,"selectedIndex") == 2 && Field<double>(view,"wheelOffset") == 0,
                    "30 wheel events settle on expected mode");
                Check(host.SelectedKey == "problem_review" && Field<string>(view, "heading") == "攻克错词",
                    "visual selection matches invoked action");
                form.Close();
            }
            Pump(500);
            var instances = (System.Collections.IList)typeof(VideoBackground)
                .GetField("instances",BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            Check(instances.Count == 0, "all video owners released");
        }

        private static void Recovery()
        {
            string dir = Path.Combine(root, "recovery");
            string daily = Path.Combine(dir, "study_state.json");
            string notebook = Path.Combine(dir, "notebook_state.json");
            Directory.CreateDirectory(dir);
            using (var session = ProgressFiles.OpenSession(dir))
            {
                bool blocked = false;
                try { using (ProgressFiles.OpenSession(dir)) { } }
                catch (IOException) { blocked = true; }
                Check(blocked, "second writer blocked for same directory");
                using (ProgressFiles.OpenSession(root)) { }
            }
            using (ProgressFiles.OpenSession(dir)) { }
            ProgressFiles.AtomicWrite(daily, "old-a");
            ProgressFiles.AtomicWrite(notebook, "old-b");
            try
            {
                ProgressFiles.Save(dir, new object(), delegate
                {
                    ProgressFiles.Stage(daily, "aborted-a");
                    throw new InvalidDataException();
                }, null);
            }
            catch (InvalidDataException) { }
            ProgressFiles.Recover(dir);
            Check(File.ReadAllText(daily) == "old-a" && File.ReadAllText(notebook) == "old-b",
                "interruption before commit preserves both original files");

            bool staleWrite = false;
            try { ProgressFiles.Save(dir, new object(), delegate { ProgressFiles.Stage(daily, "stale"); }, null); }
            catch (IOException) { staleWrite = true; }
            Check(staleWrite && File.ReadAllText(daily) == "old-a",
                "failed action prevents a later partial close-time write");
            using (ProgressFiles.OpenSession(dir)) { ProgressFiles.Recover(dir); }
            // Force Replace to fail on the second file after the first was published.
            using (File.Open(notebook, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    ProgressFiles.Save(dir, new object(), delegate
                    {
                        ProgressFiles.Stage(daily, "new-a");
                        ProgressFiles.Stage(notebook, "new-b");
                    }, null);
                }
                catch (IOException) { }
            }
            string pending = Path.Combine(dir, "data/_progress-save");
            Check(File.ReadAllText(daily) == "new-a" && File.ReadAllText(notebook) == "old-b"
                && File.Exists(Path.Combine(pending, "commit.json")), "reproduced partial publish");
            string part = Path.Combine(pending, "1.next");
            File.WriteAllText(part, "damaged");
            bool detected = false;
            try { ProgressFiles.Recover(dir); } catch (InvalidDataException) { detected = true; }
            Check(detected && File.ReadAllText(notebook) == "old-b", "corrupt staged record blocked");
            File.WriteAllText(part, "new-b", new UTF8Encoding(false));
            File.WriteAllText(notebook, "newer-from-another-client",new UTF8Encoding(false));
            detected = false;
            try { ProgressFiles.Recover(dir); } catch (InvalidDataException) { detected = true; }
            Check(detected && File.ReadAllText(notebook) == "newer-from-another-client"
                && File.ReadAllText(part) == "new-b", "recovery retains both versions after a conflicting edit");
            File.WriteAllText(notebook, "old-b",new UTF8Encoding(false));
            ProgressFiles.Recover(dir);
            ProgressFiles.Recover(dir);
            Check(File.ReadAllText(daily) == "new-a" && File.ReadAllText(notebook) == "new-b"
                && !File.Exists(Path.Combine(pending, "commit.json")), "idempotent recovery of pending file");
        }

        private static void AnswerBindings()
        {
            const string path = "keybindings.json";
            const string skip = "action_skip_no_penalty";
            var legacy = new Dictionary<string, string> { { "a", skip }, { "A", skip }, { "/next", skip } };
            var json = new JavaScriptSerializer();
            File.WriteAllText(path, json.Serialize(legacy));
            string hash = ProgressFiles.Hash(path);
            using (var form = new MainForm())
            {
                var practice = Field<PracticeStore>(form, "practice");
                var engine = Field<GameEngine>(form, "engine");
                foreach (var prompt in new[] {
                    new { mode = "word", input = "a" },
                    new { mode = "example", input = " a " },
                    new { mode = "dictation", input = "A" }
                })
                {
                    engine.StartGame("book-test", new List<string> { "u1" }, "all", "sequential", prompt.mode, false, true);
                    practice.Begin(engine);
                    Call(form, "AskNextQuestion");
                    Answer(form, prompt.input);
                    var saved = new PracticeStore(root);
                    var feedback = saved.Current.feedback;
                    var attempts = saved.CurrentAttempts().ToList();
                    Check(engine.CurrentIndex == 0 && feedback != null && !feedback.correct
                        && feedback.input == prompt.input.Trim() && feedback.mode == prompt.mode
                        && attempts.Count == 1 && !attempts[0].correct,
                        "legacy a + Enter records one wrong answer and shows correction in " + prompt.mode);
                    Call(form, "ContinueFreeFeedback");
                    Answer(form, "/skip");
                    Check(engine.CurrentIndex == 1 && practice.CurrentAttempts().Count() == 1,
                        "explicit /skip still advances exactly once in " + prompt.mode);
                }
                var study = Field<StudyStore>(form, "study");
                study.Settings.fuzzyAnswers = true;
                study.SetAcceptedAnswers(engine.GetNextQuestion(), new[] { "a" });
                Answer(form, "a");
                Check(engine.CurrentIndex == 2 && practice.CurrentAttempts().Count() == 2
                    && practice.CurrentAttempts().Last().correct, "accepted a is counted as correct");
                Answer(form, "/next");
                Check(engine.CurrentIndex == 3 && practice.CurrentAttempts().Count() == 2,
                    "other custom skip commands still work");
            }
            Check(ProgressFiles.Hash(path) == hash, "loading legacy bindings leaves the original file intact");
            legacy["/skip"] = "action_clear_screen";
            File.WriteAllText(path, json.Serialize(legacy));
            using (var form = new MainForm())
            {
                var keys = Field<Dictionary<string, string>>(form, "keybindings");
                Check(keys["/skip"] == "action_clear_screen" && keys["/master"] == "action_master_word"
                    && !keys.ContainsKey("a"), "preserve an explicitly customized slash command");
            }
        }

        private static void FreePractice()
        {
            using (var form = new MainForm())
            {
                var practice = Field<PracticeStore>(form,"practice");
                var study = Field<StudyStore>(form,"study");
                var notebooks = Field<NotebookStore>(form,"notebooks");
                var engine = Field<GameEngine>(form,"engine");
                var input = Field<TextBox>(form,"inputLine");
                study.Settings.newSpelling = true;
                study.Settings.newDictation = study.Settings.newExample = false;
                StudyList list = study.ExtractNew(new Dictionary<string,int>{{"book-test",2}}, DateTime.Now);
                for (int i=0; i<6; i++) study.AdvancePreview();
                study.Submit("formulate", DateTime.Now);
                string daily = File.ReadAllText("study_state.json");
                Begin(form, true);
                Call(form,"UndoStudy");
                Check(study.Active.id == list.id && list.history.Count == 1,
                    "empty practice undo cannot touch active daily list");
                WordEntry first = engine.GetNextQuestion();
                Answer(form,"formulating");
                input.Text = "draft"; notebooks.ToggleFavorite(first);
                Call(form,"UndoStudy");
                var snapshot = engine.ExportState();
                Check(engine.CurrentIndex == 0 && engine.CurrentDeck.Count == 8
                    && snapshot.modes[0] == "word" && snapshot.modes[1] == "example"
                    && snapshot.examples[0] == null && snapshot.examples[1].answer == "formulating"
                    && input.Text == "draft" && practice.Attempts.Count == 0,
                    "free undo keeps draft, exact cloze pair and deck size");
                Check(notebooks.IsFavorite(first) && File.ReadAllText("study_state.json") == daily,
                    "free undo preserves favorites and daily progress");
                Answer(form,"formulate");
                Check(engine.GetExampleQuestion().answer == "formulating", "redo is the very next question");
                Answer(form,"bad");
                var disk = new PracticeStore(root);
                Check(disk.Current.feedback != null && !disk.Current.feedback.correct
                    && disk.Current.engine.currentIndex == 1 && disk.Attempts.Count == 2
                    && new NotebookStore(root).GetNotebook(first) == Notebooks.Wrong,
                    "attempt, retry, feedback and notebook agree on disk");
                Call(form, "UndoStudy");
                Check(engine.CurrentIndex == 1 && engine.GetExampleQuestion().answer == "formulating"
                    && practice.Attempts.Count == 1 && notebooks.GetNotebook(first) == Notebooks.None
                    && notebooks.IsFavorite(first) && practice.Current.feedback == null,
                    "undo a mistake without adding duplicate retry");
                Answer(form,"formulating");
                var reloaded = new PracticeStore(root);
                var words = new NotebookStore(root);
                var restored = new GameEngine(new DataLoader(Path.Combine(root,"data")),words);
                reloaded.Resume(restored);
                Check(reloaded.Undo(restored,words,5) != null && restored.CurrentIndex == 1
                    && restored.GetNextQuestion().english == "apple" && restored.ExportState().examples[2].answer == "formulating",
                    "undo survives restart and preserves next example");
            }
        }

        private static void UndoLimits()
        {
            using (var form = new MainForm())
            {
                var practice = Field<PracticeStore>(form, "practice");
                var study = Field<StudyStore>(form, "study");
                var engine = Field<GameEngine>(form,"engine");
                var notebooks = Field<NotebookStore>(form,"notebooks");
                study.Settings.undoLimit = 5;
                Begin(form, true);
                var first = engine.GetNextQuestion();
                Call(form, "MasterCurrentWord");
                Check(notebooks.GetNotebook(first) == Notebooks.Mastered && engine.CurrentIndex == 2,
                    "master skips all modes for the word");
                Check(Field<ModernProgressBar>(form, "freeProgress").AccessibleName.Contains("已掌握"),
                    "mastery feedback stays visible on the next question");
                Call(form, "UndoStudy");
                var queued = engine.ExportState();
                Check(queued.currentIndex == 0 && queued.deck[0].english == "apple"
                    && queued.deck[1].english == "formulate" && queued.examples[1].answer == "formulating"
                    && queued.deck[2].english == "formulate" && queued.modes[2] == "word",
                    "undo mastery requeues all skipped modes");
                Begin(form, true);
                int initial = practice.Attempts.Count;
                Answer(form, "bad"); Call(form, "ContinueFreeFeedback"); Answer(form, "formulating");
                Call(form, "UndoStudy"); Call(form, "UndoStudy");
                Check(practice.Attempts.Count == initial && engine.CurrentIndex == 0
                    && engine.CurrentDeck.Count == 8 && notebooks.GetNotebook(first) == Notebooks.None,
                    "consecutive undo removes correct retry and original error");
                Begin(form, true);
                foreach (string answer in new[] { "formulating","formulate","apple","apple","pear","pear" })
                    Answer(form, answer);
                for (int i=0; i<6; i++) Call(form,"UndoStudy");
                Check(practice.Attempts.Count == initial + 1 && engine.CurrentIndex == 1
                    && engine.CurrentDeck.Count == 8 && engine.GetNextQuestion().english == "book",
                    "five-step limit, active task and deck length preserved");
                study.Settings.undoLimit = 0;
                Begin(form,true);
                Answer(form, "formulating"); Call(form,"UndoStudy");
                Check(engine.CurrentIndex == 1 && practice.Attempts.Count == initial + 2, "zero disables undo");
                study.Settings.undoLimit = 5;
                Begin(form, false);
                foreach (string answer in new[] { "formulating","formulate","apple","apple","pear","pear","book" })
                    Answer(form, answer);
                Answer(form,"bad");
                Check(!practice.Current.active && practice.Current.feedback != null && engine.CurrentIndex == 8
                    && Field<Button>(form, "freeNextButton").Text == "查看结算",
                    "disabled retries show the last mistake without forcing another attempt");
                Call(form, "UndoStudy");
                Check(practice.Current.active && engine.CurrentIndex == 7 && practice.Current.feedback == null
                    && engine.GetNextQuestion().english == "book", "undo at final correction with retries disabled");
                engine.RetryOnWrong = true;
                Answer(form, "bad");
                Check(practice.Current.active && practice.Current.feedback != null && engine.CurrentIndex == 7,
                    "immediate retry also applies to the last question");
                Call(form, "ContinueFreeFeedback"); Answer(form,"book");
                string id = practice.Current.id;
                Check(!practice.Current.active && practice.Completed.Count(x=>x.id==id)==1,
                    "last retry completes exactly once");
                Call(form, "UndoStudy");
                Check(practice.Current.active && engine.CurrentIndex == 7
                    && practice.Completed.All(x=>x.id!=id) && practice.Attempts.Last().correct == false,
                    "undo just before summary reopens last task");
                Answer(form,"book");
                var disk = new PracticeStore(root);
                Check(!disk.Current.active && disk.Completed.Count(x=>x.id==id)==1
                    && disk.Attempts.Last().retry && disk.Attempts.Count==practice.Attempts.Count,
                    "re-completion preserves retry and archived sessions");
            }
        }

        private static void Daily()
        {
            string dir = Path.Combine(root, "daily");
            Directory.CreateDirectory(Path.Combine(dir,"data/book-test"));
            File.Copy("data/book-test/u1.csv", Path.Combine(dir, "data/book-test/u1.csv"));
            var loader = new DataLoader(Path.Combine(dir,"data"));
            var notebooks = new NotebookStore(dir);
            var study = new StudyStore(dir,loader,notebooks);
            study.Settings.timerEnabled = false;
            study.Settings.newExample = false;
            study.Settings.newDictation = false;
            study.Settings.newSpelling = true;
            var list = study.ExtractNew(new Dictionary<string,int>{{"book-test",2}},DateTime.Now);
            for (int i=0;i<6;i++) study.AdvancePreview();
            study.Submit("formulate",DateTime.Now);
            var word = study.CurrentTask().word;
            study.Submit("miss",DateTime.Now);
            Check(study.CurrentTask().replay && study.Undo().Equals(word) &&
                !study.CurrentTask().replay && study.Active.tasks.Count - study.Active.taskCursor == 1,
                "undo at retry boundary restores one original task");
            using (var form = new StudySessionForm(study,notebooks,delegate {return false;},new AppearanceStore(dir)))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000,-30000); form.ShowInTaskbar = false;
                form.Show(); Application.DoEvents();
                var answer = Field<TextBox>(form,"answer");
                answer.Text = "ap";
                Call(form,"TogglePause"); Call(form,"TogglePause");
                Check(answer.Text == "ap", "spelling draft survives pause");
                Call(form,"Previous"); Call(form,"NextViewedPage");
                Check(answer.Text == "ap", "spelling draft survives read-only history");
                Call(form,"Previous"); Call(form,"TogglePause"); form.Close();
            }
            var next = new StudyStore(dir,loader,new NotebookStore(dir));
            var resumed = next.Resume("new");
            Check(resumed.pausedInput == "ap" && resumed.pausedQuizReviewIndex == 0,
                "draft and history cursor stored separately");
            using (var form = new StudySessionForm(next,notebooks,delegate {return false;},new AppearanceStore(dir)))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000,-30000); form.ShowInTaskbar = false;
                form.Show(); Application.DoEvents();
                Call(form,"TogglePause"); Call(form,"NextViewedPage");
                var answer = Field<TextBox>(form,"answer");
                Check(answer.Text == "ap", "restart while looking at history restores live draft");
                answer.Text="apple"; Call(form,"Submit");
                Check(next.Active == null, "restored last question completes normally");
                form.Close();
            }
        }

        private static void LargeNotebook()
        {
            string dir = Path.Combine(root,"large");
            Directory.CreateDirectory(dir);
            var notebook = new NotebookStore(dir);
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            NotebookState state = json.Deserialize<NotebookState>(notebook.Snapshot());
            string example = new string('x',1500);
            for (int i=0; i<1400; i++)
                state.records.Add(new NotebookRecord { word = new WordEntry { english="word"+i,
                    chinese="测试", examples=example }, notebook=Notebooks.Wrong });
            string snapshot = json.Serialize(state);
            Check(snapshot.Length > 2097152, "notebook fixture exceeds old serializer limit");
            File.WriteAllText(Path.Combine(dir,"notebook_state.json"), snapshot);
            var loaded = new NotebookStore(dir);
            loaded.Master(loaded.Records[0].word);
            Check(new NotebookStore(dir).Records.Count == 1400, "large notebook saves and reloads intact");
        }
    }
}
