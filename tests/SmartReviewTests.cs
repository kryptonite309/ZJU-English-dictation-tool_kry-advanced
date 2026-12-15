using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    // Fixtures live in a fresh sibling of every other test's data. No installed
    // project or user history is required, even when running the tests repeatedly.
    internal static class SmartReviewTests
    {
        private static void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException("SmartReview: " + description);
        }

        private static bool EqualState(object first, object second)
        {
            var map = first as IDictionary<string, object>;
            if (map != null)
            {
                var other = second as IDictionary<string, object>;
                return other != null && map.Count == other.Count &&
                    map.All(pair => other.ContainsKey(pair.Key) && EqualState(pair.Value, other[pair.Key]));
            }
            var items = first as object[];
            if (items == null) return object.Equals(first, second);
            var values = second as object[];
            return values != null && items.Length == values.Length
                && items.Select((item, i) => EqualState(item, values[i])).All(same => same);
        }

        private static WordEntry Word(string name)
        {
            return new WordEntry { english = name, chinese = "合成释义",
                examples = "Use [[" + name + "]] here.；Try [[" + name + "]] again." };
        }

        private static StudyTask Task(WordEntry word, DateTime time, bool correct, int example = -1)
        {
            var task = new StudyTask { word = word, answeredAt = time, correct = correct,
                mode = example < 0 ? "spelling" : "example", attempt = 1 };
            if (example >= 0)
            {
                var question = ExampleCloze.Questions(word)[example];
                task.examplePrompt = question.prompt;
                task.exampleAnswer = question.answer;
            }
            return task;
        }

        private static PracticeAttempt Attempt(string name, DateTime time, bool correct, bool retry = false)
        {
            return new PracticeAttempt { word = name, mode = "word", answeredAt = time,
                correct = correct, retry = retry, sessionId = "archived" };
        }

        public static void Run(string root)
        {
            string dir = Path.Combine(root, "review-" + Guid.NewGuid().ToString("N"));
            string book = Path.Combine(dir, "data", "synthetic");
            Directory.CreateDirectory(book);
            File.WriteAllText(Path.Combine(book, "unit.csv"),
                "english,chinese,examples\r\nanchor,锚,An [[anchor]].\r\ngo,去,Please [[go]].\r\n", Encoding.UTF8);
            var now = new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Local);
            DateTime today = now.Date, yesterday = now.AddDays(-1);
            var notebooks = new NotebookStore(dir);
            var loader = new DataLoader(Path.Combine(dir, "data"));
            var study = new StudyStore(dir, loader, notebooks);
            var list = study.ExtractNew(new Dictionary<string, int> { { "synthetic", 1 } }, now);
            var atlas = Word("Atlas");
            var bridge = Word("bridge");
            var cherry = Word("cherry");
            var fox = Word("fox");
            var hope = Word("hope");
            var retry = Task(atlas, yesterday.AddMinutes(1), true);
            retry.replay = true; retry.attempt = 2;
            var skipped = Task(Word("skipped"), now, false, 0);
            skipped.skipped = true;
            var mastered = Task(Word("shortcut"), now, false);
            mastered.mastered = true;
            list.history.AddRange(new[]
            {
                null, skipped, Task(mastered.word, yesterday, false), mastered,
                new StudyTask(), Task(Word("missing"), DateTime.MinValue, false),
                Task(Word("future"), now.AddSeconds(1), false),
                Task(atlas, yesterday, false), retry,
                Task(atlas, now.AddHours(-1), false, 0), Task(atlas, now, true, 1),
                Task(bridge, yesterday, true), Task(bridge, now.AddDays(-3), true),
                Task(bridge, now.AddDays(-2), true), Task(bridge, yesterday.AddMinutes(1), true),
                Task(cherry, yesterday.AddDays(-1), false),
                Task(Word("drift"), now.AddDays(-2), false), Task(Word("drift"), now, false),
                Task(fox, yesterday, false), Task(fox, yesterday, false, 0),
                Task(Word("look at"), yesterday, true),
                new StudyTask { word = Word("unknown"), mode = "unknown", answeredAt = now },
                new StudyTask { word = new WordEntry { english = "jump", examples = "No cloze" },
                    mode = "example", answeredAt = now }
            });
            notebooks.Master(fox);
            notebooks.MoveToNotebook(Word("no history"), Notebooks.Wrong);
            var dictation = Attempt("go", today.AddHours(4), true);
            dictation.mode = "dictation";
            var exampleAttempt = Attempt("hope", now, true, true);
            exampleAttempt.mode = null;
            exampleAttempt.sessionId = "current";
            var cross = Attempt(" CHERRY ", yesterday.AddDays(-1).AddMinutes(2), true, true);
            cross.feedback = new AnswerFeedback { word = cherry, mode = "word" };
            var session = new PracticeSessionState { active = true, paused = true, id = "current",
                input = "保留未提交内容", engine = new PracticeEngineSnapshot
                {
                    deck = new List<WordEntry> { hope }, modes = new List<string> { "example" },
                    examples = ExampleCloze.Questions(hope)
                } };
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            File.WriteAllText(Path.Combine(dir, "practice_state.json"), json.Serialize(new PracticeState
            {
                version = 1, current = session, attempts = new List<PracticeAttempt>
                {
                    new PracticeAttempt(), cross, dictation, exampleAttempt, Attempt("LOOK   AT", now, false),
                    Attempt("irrecoverable", now, false), Attempt("fox", now, false)
                }
            }), Encoding.UTF8);
            var practice = new PracticeStore(dir);
            Func<string> state = () => json.Serialize(new { study.Lists, study.Settings, practice.Current,
                practice.Attempts, records = json.DeserializeObject(notebooks.Snapshot()) });
            string memory = state();
            var disk = Directory.GetFiles(dir, "*.json").ToDictionary(x => x, File.ReadAllBytes);
            Func<SmartReview.Plan> build = () => SmartReview.Build(study, practice, notebooks, loader, now);
            var plan = build();
            Func<string, string, SmartReview.Item> row = (key, mode) =>
                plan.Rows.Single(x => x.Key == key && x.Mode == mode);
            Check(plan.Rows.Count == 8 && plan.Unavailable == 2,
                "skip mastered, skipped, undated, future, unknown or incomplete records");
            Check(plan.DueWords == 5 && SmartReview.DueCount(study, practice, notebooks, loader, now) == 5,
                "one due count per word shared by both dimensions");
            Check(row("atlas", "word").Repaired && row("atlas", "word").Due == today,
                "daily correction due next study day");
            Check(row("atlas", "example").Pending == 1 && row("atlas", "example").Questions == 2,
                "a different sentence must not erase the incorrect one");
            Check(row("bridge", "word").Early && row("bridge", "word").Successes == 2 &&
                row("bridge", "word").Due == today.AddDays(1), "unordered, early and same-day successes");
            Check(row("cherry", "word").Repaired && row("cherry", "word").Due == today.AddDays(-1),
                "mixed study and practice correction");
            Check(row("hope", "example").Repaired && row("hope", "example").Due == today.AddDays(1),
                "an isolated retry is not a first-try success, recover mode from paused deck");
            Check(row("go", "word").Word.chinese == "去" && row("go", "word").LastDay == today.AddDays(-1),
                "recover archived names from local book and restore UTC to local time");
            Check(row("look at", "word").Pending == 1, "case and whitespace normalization");
            Check(plan.Select("word", SmartReview.Filter.Due).Select(x => x.Key).SequenceEqual(
                new[] { "drift", "look at", "cherry", "atlas", "go" }),
                "pending first, then oldest due, repaired, then lexical tie break");
            Check(plan.Select("word", SmartReview.Filter.Pending).Count == 2 &&
                plan.Select("word", SmartReview.Filter.Repaired).Count == 2 &&
                plan.Select("example", SmartReview.Filter.Upcoming).Count == 1 &&
                plan.Select("word", SmartReview.Filter.All).Count == 6, "filter groups");
            row("atlas", "word").Word.chinese = "修改返回副本";
            // Reflection metadata can be rebuilt in a different property order
            // after GC. Compare all values and array positions in memory, while
            // retaining the byte-for-byte disk check below.
            Check(EqualState(json.DeserializeObject(memory), json.DeserializeObject(state()))
                && disk.All(x => File.ReadAllBytes(x.Key).SequenceEqual(x.Value)),
                "building, counting and editing returned copies preserve settings, lists, notebooks and practice");

            list.history.Add(Task(atlas, now, true, 0));
            plan = build();
            Check(row("atlas", "example").Repaired && row("atlas", "example").Due == today.AddDays(1),
                "same example eventually corrected");
            notebooks.MoveToNotebook(fox, Notebooks.None);
            Check(build().DueWords == 6, "manual unmaster is respected immediately");
            study.Settings.reviewDays = new[] { 4, 2, 0, 4 };
            var custom = Word("custom");
            list.history.Add(Task(custom, now, true));
            plan = build();
            Check(plan.Steps.SequenceEqual(new[] { 2, 4 }) && row("custom", "word").Due == today.AddDays(2)
                && study.Settings.reviewDays.SequenceEqual(new[] { 4, 2, 0, 4 }), "non-mutating interval settings");
            study.Settings.reviewDays = new[] { 0 };
            plan = build();
            Check(row("custom", "word").Interval == 1, "all-zero interval has a safe one-day floor");
            Check(SmartReview.DueCount(null, null, null, null, now) == 0, "empty profile");

            var arrive = Word("arrive");
            arrive.examples = "We [[arrived]] there.；We [[arrive]] there.";
            list.history.Add(Task(arrive, yesterday, false, 0));
            list.history.Add(Task(arrive, now, true, 1));
            plan = build();
            Check(row("arrive", "example").Pending == 1 && row("arrive", "example").Due == yesterday.Date,
                "same prompt but a different expected word form does not erase an outstanding error");
            list.history.Add(Task(arrive, now, true, 0));
            Check(build().Select("example", SmartReview.Filter.Pending).All(x => x.Key != "arrive"),
                "matching example resolves the prior error");
            notebooks.MoveToNotebook(mastered.word, Notebooks.None);
            Check(build().Rows.Any(x => x.Key == "shortcut"),
                "current unmaster overrides surviving archived mastery");
            var single = Word("spread");
            single.examples = "They [[spread]] out.";
            var other = Word("spread");
            other.examples = "We [[spread]] a blanket.";
            list.history.Add(Task(single, yesterday, false, 0));
            list.history.Add(Task(other, now, true, 0));
            plan = build();
            Check(row("spread", "example").Questions == 2 && row("spread", "example").Pending == 1,
                "combine usable examples from partial snapshots without mutating either");
            Check(single.examples == "They [[spread]] out." && other.examples == "We [[spread]] a blanket.",
                "history snapshots remain unchanged");

            var before = SmartReview.Build(study, practice, notebooks, loader, today.AddHours(4));
            var after = SmartReview.Build(study, practice, notebooks, loader, today.AddHours(4).AddMinutes(1));
            Check(before.Select("word", SmartReview.Filter.Due).All(x => x.Key != "go") &&
                after.Select("word", SmartReview.Filter.Due).Any(x => x.Key == "go"), "04:01 rollover");
            CheckUndo(Path.Combine(dir, "undo"), Path.Combine(book, "unit.csv"));
        }

        private static void CheckUndo(string dir, string vocabulary)
        {
            string book = Path.Combine(dir, "data", "book");
            Directory.CreateDirectory(book);
            File.Copy(vocabulary, Path.Combine(book, "unit.csv"));
            var loader = new DataLoader(Path.Combine(dir, "data"));
            var notebooks = new NotebookStore(dir);
            var study = new StudyStore(dir, loader, notebooks);
            var practice = new PracticeStore(dir);
            DateTime now = DateTime.Now;
            Func<int> due = () => SmartReview.DueCount(study, practice, notebooks, loader, now);
            study.ExtractNew(new Dictionary<string, int> { { "book", 1 } }, now);
            for (int i = 0; i < 3; i++) study.AdvancePreview();
            study.Submit("incorrect", now);
            Check(due() == 1 && study.Undo() != null && due() == 0, "undo a real daily answer");

            var engine = new GameEngine(loader, notebooks);
            engine.StartGame("book", new List<string> { "unit" }, "all", "sequential", "word", false, false);
            practice.Begin(engine);
            practice.RecordAction(engine, notebooks, 5, delegate
            {
                int index = engine.CurrentIndex;
                WordEntry word = engine.GetNextQuestion();
                AnswerOutcome outcome = engine.CheckAnswer("incorrect");
                practice.RecordAttempt(word, "word", index, outcome.Correct, now);
            });
            Check(due() == 1 && practice.Undo(engine, notebooks, 5) != null && due() == 0,
                "undo a real free answer without changing the daily plan");
        }
    }
}
