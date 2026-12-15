using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EnglishDictationTool
{
    internal static class SpellingCoachTests
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("SpellingCoach: " + message);
        }

        private static WordEntry Word(string name, string meaning, string example = "")
        {
            return new WordEntry { english = name, chinese = meaning, examples = example };
        }

        public static void Run(string root)
        {
            var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Local);
            var run = Word("run", "跑步", "She is [[running]].；He [[ran]] away.");
            var receive = Word("receive", "收到");
            var old = Word("book", "书");
            var cases = new[] {
                new[] { "adress", "address", "双写字母" },
                new[] { "adddress", "address", "双写字母" },
                new[] { "recieve", "receive", "顺序颠倒" },
                new[] { "shortterm", "short-term", "空格与标点" },
                new[] { "look up", "lookup", "空格与标点" },
                new[] { "up look", "look up", "词序" },
                new[] { "clod", "cloud", "漏写" },
                new[] { "wordx", "word", "多写" },
                new[] { "bake", "bike", "字符替换" },
                new[] { "bear", "boat", "片段差异" },
                new[] { " ", "book", "留空" },
                new[] { null, "book", "记录不全" },
                new[] { "a", null, "记录不全" },
                new[] { " Take    A ", "take a", "无可见差异" }
            };
            foreach (var t in cases)
            {
                var d = SpellingCoach.Compare(t[0], t[1], "word", null);
                Check(d.Kind == t[2] && d.Prefix + d.Suffix <= Math.Min(d.Actual.Length, d.Expected.Length),
                    "difference " + t[0] + " / " + t[1]);
            }
            Check(SpellingCoach.Hint("run", "ran", "example", run).Contains("例句词形"), "headword in a cloze");
            Check(SpellingCoach.Hint(null, "book", "word", old) == ""
                && SpellingCoach.Hint(" Book ", "book", "word", old) == "", "avoid baseless hints");
            Check(SpellingCoach.Collect(null, null, null, null, now).Count == 0, "empty stores");
            var tasks = new List<StudyTask> {
                null, new StudyTask(), new StudyTask { word = old, answeredAt = now, mastered = true },
                new StudyTask { word = old, answeredAt = now, skipped = true },
                new StudyTask { word = old, answeredAt = now.AddHours(2) },
                new StudyTask { word = old, answeredAt = DateTime.MinValue },
                new StudyTask { word = run, mode = "example", exampleAnswer = "running",
                    examplePrompt = "She is ________.", answeredAt = now.AddDays(-3), submittedAnswer = "run" },
                new StudyTask { word = run, mode = "example", exampleAnswer = "running", replay = true,
                    answeredAt = now.AddDays(-2), submittedAnswer = "runing" },
                new StudyTask { word = run, mode = "example", exampleAnswer = "ran", correct = true,
                    answeredAt = now.AddDays(-1), submittedAnswer = "ran" },
                new StudyTask { word = receive, mode = "dictation", submittedAnswer = "recieve",
                    answeredAt = now.AddHours(-2).ToUniversalTime() },
                new StudyTask { word = old, mode = "spelling", submittedAnswer = "bok",
                    answeredAt = now.AddDays(-6).Date.AddHours(4) },
                new StudyTask { word = old, mode = "spelling", submittedAnswer = "bok",
                    answeredAt = now.AddDays(-6).Date.AddHours(4).AddMinutes(1) }
            };
            var lists = new[] { null, new StudyList(), new StudyList { kind = "new", history = tasks,
                tasks = tasks, retries = tasks } };
            var attempts = new List<PracticeAttempt> {
                null, new PracticeAttempt(), new PracticeAttempt { answeredAt = now },
                new PracticeAttempt { word = "run", answeredAt = now.AddMinutes(-60), correct = true, mode = "word" },
                new PracticeAttempt { word = "RECEIVE", answeredAt = now.AddMinutes(-50), correct = true, mode = "word" },
                new PracticeAttempt { word = "Run", retry = true, answeredAt = now.AddMinutes(-30),
                    sessionId = "s", mode = "example", feedback = new AnswerFeedback { word = run, input = "runnig" } },
                new PracticeAttempt { word = "archive", answeredAt = now.AddMinutes(-10), sessionId = "s", mode = "example" }
            };
            var session = new PracticeSessionState { id = "s", kind = "favorites",
                engine = new PracticeEngineSnapshot { deck = new List<WordEntry> { run },
                    examples = ExampleCloze.Questions(run) } };
            var notes = new[] { new NotebookRecord { word = old, notebook = Notebooks.Mastered } };
            var history = SpellingCoach.Build(lists, attempts, new[] { session, session }, notes, null, now);
            Check(history.Count == 7, "only answered history, no pending tasks, skip and mastery excluded");
            Check(history.Single(x => x.Key == "archive").Diff.Expected == "", "no unrelated indexed cloze");
            Check(history.Single(x => x.Key == "receive").CorrectedAt == now.AddMinutes(-50),
                "correction crosses sources, modes and UTC storage");
            var rows = SpellingCoach.Group(history, now, 7, null, null, null);
            var r = rows.First();
            Check(r.Key == "run" && r.Errors.Count == 3 && r.Unresolved == 3 && r.Days == 3,
                "one word, three attempts, correct lemma and other form do not resolve");
            Check(r.FocusRecord("runing") == 1 && r.FocusRecord("run") == 0,
                "searching a previous miss opens that attempt");
            Check(r.Errors.First().Source == "收藏夹练习" && r.Errors.First().Prompt == "She is ________."
                && r.Errors.First().Diff.Expected == "running", "archived index restores example");
            Check(rows.Single(x => x.Key == "book").Errors.Count == 1, "04:01 study-day boundary");
            Check(SpellingCoach.Group(history, now, 0, "example", "例句词形", "跑").Single().Errors.Count == 1,
                "compound filters");
            Check(SpellingCoach.Group(history, now, 0, null, null, "RECIEVE").Single().Status == "已改正",
                "search submitted spelling");
            Check(SpellingCoach.Training(rows, null, "word").Single().english == "run", "pending only");
            var manual = new HashSet<string> { "book", "receive", "not-visible" };
            Check(SpellingCoach.Training(rows, manual, "word").Single().english == "receive",
                "manual corrected, no mastered or hidden words");
            Check(SpellingCoach.Training(rows, manual, "example").Count == 0, "no unusable examples");
            var copy = SpellingCoach.Training(rows, null, "example").Single();
            copy.english = "changed";
            Check(run.english == "run" && r.Word.english == "run", "training detached from saved entries");
            attempts.Add(new PracticeAttempt { word = "run", mode = "example", correct = true, answeredAt = now,
                feedback = new AnswerFeedback { word = run, answer = "running", input = "running" } });
            history = SpellingCoach.Build(lists, attempts, new[] { session }, notes, null, now);
            Check(history.Where(x => x.Key == "run").All(x => x.Resolved), "correct cloze resolves all prior misses");
            var mixed = new SpellingCoach.Row { Status = "待巩固", Errors = new List<SpellingCoach.Miss> {
                history.First(x => x.Key == "run"), r.Errors[1] } };
            Check(mixed.FocusRecord("") == 1, "open an unresolved form when a more recent one is resolved");
            tasks.Add(new StudyTask { word = run, mode = "example", exampleAnswer = "running",
                answeredAt = now.AddMinutes(1), submittedAnswer = "runn" });
            var again = SpellingCoach.Build(lists, attempts, null, notes, null, now.AddMinutes(2));
            Check(again.Count(x => x.Key == "run" && !x.Resolved) == 2,
                "missing example target never invented, new miss reopens practice");

            // Allocate a private child even if the test runner shares its root.
            string dir = Path.Combine(root, "coach-" + Guid.NewGuid().ToString("N"));
            string data = Path.Combine(dir, "data");
            Directory.CreateDirectory(Path.Combine(data, "sample"));
            File.WriteAllText(Path.Combine(data, "sample", "u.csv"),
                "english,chinese,examples\r\narchive,存档,An [[archive]].\r\n", new UTF8Encoding(false));
            var loader = new DataLoader(data);
            var notebooks = new NotebookStore(dir);
            var study = new StudyStore(dir, loader, notebooks);
            var practice = new PracticeStore(dir);
            var engine = new GameEngine(loader, notebooks);
            practice.Begin(engine);
            practice.RecordAttempt(Word("archive", ""), "word", 0, false, now.AddHours(-2));
            for (int j = 0; j < 12; j++)
            {
                var w = Word("apple" + j, "苹果");
                practice.RecordAttempt(w, "word", j + 1, false, now.AddMinutes(-j),
                    new AnswerFeedback { word = w, answer = w.english, input = "apple" });
            }
            practice.FinishCurrent();
            var before = Directory.GetFiles(dir, "*.json").ToDictionary(x => x, File.ReadAllText);
            history = SpellingCoach.Collect(study, new PracticeStore(dir), notebooks, loader, now);
            Check(history.Count == 13 && history.Single(x => x.Key == "archive").Word.chinese == "存档",
                "legacy feedback and real store roundtrip");
            rows = SpellingCoach.Group(history, now, 30, null, null, null);
            Check(SpellingCoach.Training(rows, null, "word").Count == 10, "short recommendation");
            Check(SpellingCoach.Training(rows, new HashSet<string>(rows.Select(x => x.Key)), "word").Count == 13,
                "manual choice has no recommendation limit");
            Check(before.All(x => File.ReadAllText(x.Key) == x.Value), "no progress writes");
        }
    }
}
