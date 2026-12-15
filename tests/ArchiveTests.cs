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
    internal static partial class StabilityTests
    {
        private static void Archives()
        {
            IndependentDrills();
            PoolAndDrafts();
            LongPractice();
            ConflictingEdits();
            ArchiveGuard();
        }

        private static void IndependentDrills()
        {
            using (var form = new MainForm())
            {
                ShowOffscreen(form);
                Form free = Field<Form>(form,"freePracticeWindow");
                ShowOffscreen(free);
                var regular = Field<PracticeStore>(form,"regularPractice");
                var loader = Field<DataLoader>(form,"loader");
                var books = Field<NotebookStore>(form,"notebooks");
                var ledger = Field<LearningLedger>(form,"ledger");
                var study = Field<StudyStore>(form,"study");
                var engine = Field<GameEngine>(form,"engine");
                var input = Field<TextBox>(form,"inputLine");
                var selected = loader.LoadWordList("book-test",new[]{"u1"}).Skip(1).ToList();
                Begin(form,true);
                Answer(form,"formulating");
                input.Text = "formu";
                Call(form,"PreviousFreePage");
                form.PrepareForProgramUpdate();
                Check(new PracticeStore(root).Current.input == "formu","updating during history preserves live draft");
                Call(form,"ReturnToLiveFreePage");
                form.GetType().GetMethod("BeginFreePauseOverlay",flags).Invoke(form,new object[]{true});
                string hash = ProgressFiles.Hash("practice_state.json");
                var drill = regular.Drills;
                bool ok = (bool)form.GetType().GetMethod("PrepareDrill",flags)
                    .Invoke(form,new object[]{selected,"word","coach"});
                Check(ok && Field<PracticeStore>(form,"practice") == drill
                    && engine.GetNextQuestion().english == "apple", "drill starts alongside a paused exercise");
                Answer(form,"apple");
                input.Text = "pea";
                Check(ledger.Snapshot(DateTime.Now).Words == 2 && regular.AllSessions.Count() == 2
                    && regular.AllAttempts.Count() == 2 && ProgressFiles.Hash("practice_state.json") == hash,
                    "drill counts once without touching the regular file");
                bool overwritten = (bool)form.GetType().GetMethod("PrepareDrill",flags)
                    .Invoke(form,new object[]{selected,"word","adaptive"});
                Check(!overwritten && input.Text == "pea" && drill.Current.kind == "coach",
                    "another drill cannot replace the active one");
                Call(form,"OpenFreePracticeWindow");
                Call(form,"ResumeFreePractice");
                Check(input.Text == "formu" && engine.CurrentIndex == 1 &&
                    engine.GetNextQuestion().english == "formulate" && drill.Current.paused,
                    "return to the same normal question");
                var snapshot = new PracticeStore(root);
                Check(snapshot.Drills.Current.input == "pea" && snapshot.Drills.Current.engine.currentIndex == 1
                    && snapshot.Current.input == "formu" && snapshot.AllAttempts.Count() == 2,
                    "both drafts and cursors survive reload");
                string drillHash = ProgressFiles.Hash("drill_state.json");
                Call(form,"UndoStudy");
                Check(regular.Attempts.Count == 0 && drill.Attempts.Count == 1
                    && ledger.Snapshot(DateTime.Now).Words == 1 && ProgressFiles.Hash("drill_state.json") == drillHash,
                    "normal undo only affects the normal slot");
                form.GetType().GetMethod("SelectPractice",flags).Invoke(form,new object[]{drill});
                Call(form,"ResumeFreePractice");
                Check(engine.GetNextQuestion().english == "pear" && input.Text == "pea",
                    "resume drill at its own draft");
                Call(form,"UndoStudy");
                Check(ledger.Snapshot(DateTime.Now).Words == 0 && drill.Attempts.Count == 0,
                    "drill undo uses its own history");
                using (var hub = new LearningCenterForm(study,regular,books,loader,ledger,
                    Field<AppearanceStore>(form,"appearance")))
                {
                    ShowOffscreen(hub);
                    hub.ClientSize = new Size(790,528); Pump(100);
                    Capture(hub,"center-resume");
                    var resume = hub.Controls.OfType<Button>().FirstOrDefault(x => x.Text.Contains("继续拼写巩固"));
                    Check(resume != null && resume.Bottom < hub.ClientSize.Height - 55, "resume link accessible");
                    resume.PerformClick();
                    Check(hub.Kind == "resume","resume link selects drill");
                }
                Call(form,"OpenFreePracticeWindow");
                Call(form,"ResumeFreePractice");
                Begin(form,false);
                Answer(form,"wrong");
                Call(form,"ContinueFreeFeedback");
                var bar = Field<ModernProgressBar>(form,"freeProgress");
                Check(engine.CurrentIndex == 1 && bar.Completed == 0,
                    "non-retried mistake does not advance correct-answer progress");
                Answer(form,"formulate");
                Check(bar.Completed == 1, "correct task counted once after an error");
                input.Text = "apple draft";
                form.SaveForBackup();
                Check(new PracticeStore(root).Current.input == "apple draft","active input persisted before backup");
                var task = new PracticeEngineSnapshot { deck = selected.Take(2).ToList(),
                    modes = new List<string>{"dictation","word"},currentIndex=0 };
                engine.RestoreState(task);
                regular.Begin(engine);
                input.Text = "dictation draft";
                form.GetType().GetMethod("ResumeFreeDeck",flags).Invoke(form,new object[]{true});
                Check(engine.CurrentDeck.Count==1 && engine.QuestionMode=="word" && input.Text==""
                    && regular.Current.input=="", "removed dictation does not leak its draft to next word");
                task.modes = new List<string>{"word","dictation"};
                task.currentIndex=1;
                engine.RestoreState(task);
                regular.Begin(engine);
                form.GetType().GetMethod("ResumeFreeDeck",flags).Invoke(form,new object[]{true});
                Check(!regular.Current.active && Field<bool>(form,"awaitingFreeSummary"),
                    "removing last dictation reaches summary");
                form.Close();
            }
        }

        private static void ConflictingEdits()
        {
            string dir = Path.Combine(root,"changed-settings");
            Directory.CreateDirectory(Path.Combine(dir,"data","book-test"));
            File.Copy("data/book-test/u1.csv",Path.Combine(dir,"data","book-test","u1.csv"));
            var loader = new DataLoader(Path.Combine(dir,"data"));
            var books = new NotebookStore(dir);
            var study = new StudyStore(dir,loader,books);
            var list = study.ExtractNew(new Dictionary<string,int>{{"book-test",2}},DateTime.Now);
            for(int i=0;i<6;i++) study.AdvancePreview();
            study.Submit("formulate",DateTime.Now);
            study.SaveSessionState(list.id,"apple",1,-1,-1,true);
            var changed = StudySettings.Defaults();
            changed.newSpelling=false; changed.newExample=true;
            study.UpdateSettings(changed);
            Check(study.Undo() == null && study.CurrentTask().mode=="example" && list.history.Count==1,
                "earlier undo cannot reverse change of task type");
            WordEntry word = study.MasterCurrent(DateTime.Now);
            books.MoveToNotebook(word, Notebooks.None);
            books.Master(word);
            var reloaded = new StudyStore(dir,loader,new NotebookStore(dir));
            Check(reloaded.Undo()==null && books.GetNotebook(word)==Notebooks.Mastered,
                "undo honors later manual membership even when it returns to the same value");
            Check(StudySettings.UsesAnswerCharacter((int)Keys.A) && StudySettings.UsesAnswerCharacter((int)Keys.Space)
                && !StudySettings.UsesAnswerCharacter((int)Keys.Escape)
                && !StudySettings.UsesAnswerCharacter((int)(Keys.Control|Keys.A)),
                "answer characters cannot become global pause keys");
        }

        private static void PoolAndDrafts()
        {
            string dir = Path.Combine(root,"cross-book");
            foreach (string name in new[]{"alpha","beta"})
            {
                string path = Path.Combine(dir,"data",name);
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path,"unit1.csv"),"english,chinese\none,一\ntwo,二\n",new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(path,"unit2.csv"),"english,chinese\none,单个\n",new UTF8Encoding(false));
            }
            var loader = new DataLoader(Path.Combine(dir,"data"));
            var books = new NotebookStore(dir);
            var study = new StudyStore(dir,loader,books);
            var one = study.AllWords().First().word;
            study.Settings.fuzzyAnswers = true;
            study.SetAcceptedAnswers(one,new[]{"single"});
            var now = DateTime.Now;
            var a = study.ExtractNew(new Dictionary<string,int>{{"alpha",1}},now);
            for (int i=0;i<3;i++) study.AdvancePreview();
            study.Submit("single",now);
            Check(a.status == "completed" && study.AvailableCounts()["alpha"] == 1 &&
                study.AvailableCounts()["beta"] == 2, "same word kept independent across books");
            var b = study.ExtractNew(new Dictionary<string,int>{{"beta",2}},now);
            Check(b.items[0].sourceBook == "beta" && !study.AvailableCounts().ContainsKey("beta"),
                "bookless alias binds once without taking the other quota");
            for (int i=0;i<6;i++) study.AdvancePreview();
            study.SaveSessionState(b.id,"old draft",2,-1,-1,true);
            var engine = new GameEngine(loader,books);
            engine.StartGame("alpha",new List<string>{"unit1"},"all","sequential","word",false,true);
            var practice = new PracticeStore(dir);
            practice.Begin(engine);
            practice.SavePosition(engine,"one-draft",2,true,true);
            books.Master(one);
            study = new StudyStore(dir,loader,books);
            Check(study.CurrentTask().word.english == "two" && study.Active.pausedInput == ""
                && study.Active.pausedRevealStage == 0,"daily skips a mastered task without carrying its draft");
            practice = new PracticeStore(dir);
            practice.Resume(engine);
            Check(engine.GetNextQuestion().english == "two" && practice.Current.input == ""
                && practice.Current.revealStage == 0 && !practice.Current.dictationMeaningShown,
                "free practice skips a mastered task without carrying its hints");
            for(int i=0;i<4;i++) Check(study.AllWords().First().word.chinese == "一\n单个",
                "repeated library queries do not duplicate meanings");
            foreach (var invalid in new[]{"_temp","tmp","source","nul","bad."})
            {
                bool blocked = false;
                try { loader.RenameBook("alpha",invalid); }
                catch (ArgumentException) { blocked = true; }
                Check(blocked && loader.GetAvailableBooks().Contains("alpha"),"reject reserved book name " + invalid);
            }
            WordEntry two = study.CurrentTask().word;
            books.RecordAnswer(two,false,false);
            books.SkipWithoutPenalty(two);
            Check(books.GetNotebook(two) == Notebooks.Wrong && books.GetRecord(two).errorCount == 1,
                "skip preserves prior errors");
            books.ClearWrongWords();
            var restored = new NotebookStore(dir);
            Check(restored.GetNotebook(two) == Notebooks.None && restored.GetRecord(two).errorCount == 1,
                "clear wrong list preserves historical counts");
        }

        private static void LongPractice()
        {
            string dir = Path.Combine(root,"long-practice");
            Directory.CreateDirectory(dir);
            var json = new JavaScriptSerializer{MaxJsonLength=int.MaxValue};
            var p = new PracticeState
            {
                version=1, completed=Enumerable.Range(0,500).Select(i => new PracticeSessionState
                    {id="old-"+i,activeMilliseconds=i+1}).ToList(),
                current = new PracticeSessionState { id="new",active=true,activeMilliseconds=501,
                    engine = new PracticeEngineSnapshot { currentIndex=1,
                        deck=new List<WordEntry> { new WordEntry { english="test", chinese="测试" } } } }
            };
            File.WriteAllText(Path.Combine(dir,"practice_state.json"),json.Serialize(p));
            new PracticeStore(dir).FinishCurrent();
            var loaded = new PracticeStore(dir);
            Check(loaded.Completed.Count == 501 && loaded.Completed.First().id == "old-0"
                && loaded.Completed.Sum(x=>x.activeMilliseconds) == 125751,"501st session preserves earliest history and time");
        }

        private static void ArchiveGuard()
        {
            string dir = Path.Combine(root,"archive-guard");
            Directory.CreateDirectory(Path.Combine(dir,"data"));
            using (ProgressFiles.OpenSession(dir))
            {
                ProgressFiles.PrepareInstallation(dir);
                Check(!Directory.Exists(Path.Combine(dir,"backups","manual")), "fresh installation needs no empty snapshot");
                var books = new NotebookStore(dir);
                var store = new StudyStore(dir,new DataLoader(Path.Combine(dir,"data")),books);
                Check(!store.Settings.checkUpdatesOnStartup,"new installations start offline");
                string path = Path.Combine(dir,"study_state.json");
                File.Move(path,path+".test");
                bool blocked = false;
                try { ProgressFiles.PrepareInstallation(dir); } catch (InvalidDataException) { blocked = true; }
                Check(blocked && !File.Exists(path),"missing history cannot result in an empty replacement");
                File.Move(path+".test",path);
            }
        }
    }
}
