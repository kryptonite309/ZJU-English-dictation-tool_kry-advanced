// .NET Framework 4.8, compiled separately from the release under test.
// The only external input is a copy of main.exe. Never point the probe at a live profile.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class FlowProbe
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static;
    private const int WmKeyDown = 0x100, WmChar = 0x102, WmPaint = 0x0f;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    private static readonly List<Sample> Samples = new List<Sample>();
    private static readonly Dictionary<string, object> Checks = new Dictionary<string, object>();
    private static readonly Dictionary<string, long> Sizes = new Dictionary<string, long>();
    private static string stage;
    private static Assembly program;
    private static int measured, warmup, history;
    private static int Switches { get { return measured + warmup; } }
    private const int Burst = 5;
    private static int Total { get { return Switches + Burst + 1; } }
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder name, int length, out int needed);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    private static Type AppType(string type) { return program.GetType("EnglishDictationTool." + type, true); }
    private static object Make(string type, params object[] args) { return Activator.CreateInstance(AppType(type), args); }
    private static object Read(object target, string name)
    {
        var type = target.GetType();
        var prop = type.GetProperty(name, Members);
        if (prop != null) return prop.GetValue(target, null);
        var field = type.GetField(name, Members);
        if (field == null) throw new MissingMemberException(type.Name, name);
        return field.GetValue(target);
    }
    private static object Call(object target, string name, params object[] args)
    {
        var type = target as Type ?? target.GetType();
        return type.GetMethods(Members).Single(m => m.Name == name && m.GetParameters().Length == args.Length)
            .Invoke(target is Type ? null : target, args);
    }
    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
    private static void Stage(string name)
    {
        stage = name;
        File.WriteAllText("stage.txt", name, Utf8);
    }

    // Every profile gets the same synthetic vocabulary, exercise and order. Include
    // space, hyphen and apostrophe input in addition to simple spelling answers.
    private static readonly string[] Words = ("sail|travel|autumn|come into view|re-enter|worker's|harbour|source|" +
        "on the way|summer|memory|sunrise|newspaper|beyond|update|focus|activity|in a moment|screen|pencil|" +
        "ocean|climb|rainbow|turn around|cloud|quiet|forest|clock|light|branch").Split('|');
    private static string Code(int i)
    {
        return new string(new[] { (char)('a' + i / 676 % 26), (char)('a' + i / 26 % 26), (char)('a' + i % 26) });
    }
    private static string English(int i) { return i < Words.Length ? Words[i] : "ribbon" + Code(i); }
    private static string Meaning(int i)
    {
        const string keys = "甲乙丙丁戊己庚辛壬癸";
        return "练习词" + keys[i / 100 % 10] + keys[i / 10 % 10] + keys[i % 10];
    }
    private static string Example(int i) { return "An example with [[" + English(i) + "]] in the middle."; }
    private static void Seed()
    {
        Directory.CreateDirectory("data/bench");
        Directory.CreateDirectory("data/archive");
        var live = new StringBuilder("english,chinese,examples\r\n");
        for (int i = 0; i < Total; i++)
            live.AppendLine(English(i) + "," + Meaning(i) + "," + Example(i));
        File.WriteAllText("data/bench/set.csv", live.ToString(), Utf8);
        var archive = new StringBuilder("english,chinese,examples\r\n");
        var vocabulary = Enumerable.Range(0, 1800).Select(i => new {
            english = "archive" + Code(i), chinese = "合成历史词条，练习记录 " + Code(i),
            examples = "It is useful to see [[archive" + Code(i) + "]] in an example before the spelling exercise.",
            partOfSpeech = ""
        }).ToArray();
        foreach (var w in vocabulary) archive.AppendLine(w.english + "," + w.chinese + "," + w.examples);
        File.WriteAllText("data/archive/set.csv", archive.ToString(), Utf8);
        object pronunciation = Make("PronunciationStore", Root);
        object settings = Read(pronunciation, "Settings");
        settings.GetType().GetProperty("enabled").SetValue(settings, false, null);
        Call(pronunciation, "Save", settings);

        // Use the release's defaults, including ordinary persistence, undo, timers
        // and motion. Historical lists carry complete tasks, attempts and feedback.
        var oldWords = new List<object>();
        var lists = new List<object>();
        var completed = new List<object>();
        var attempts = new List<object>();
        for (int start = 0; start < history; start += 20)
        {
            DateTime date = DateTime.Today.AddDays(-1 - (history - start - 1) / 20).AddHours(12);
            string day = date.ToString("yyyy-MM-dd"), id = "fixture_" + start;
            var deck = vocabulary.Skip(start).Take(Math.Min(history - start, 20)).ToArray();
            var items = new List<object>();
            var tasks = new List<object>();
            for (int t = 0; t < deck.Length; ++t)
            {
                var word = deck[t];
                var answeredAt = date.AddSeconds(t * 12 + 1);
                oldWords.Add(new { word, book = "archive", unit = "set", firstExtractedAt = date, acceptedAnswers = new string[0] });
                items.Add(new { word, sourceBook = "archive", sourceUnit = "set", firstAnsweredAt = answeredAt,
                    spellingComplete = true, exampleComplete = true, dictationComplete = true });
                tasks.Add(new { word, mode = "spelling", correct = true, submittedAnswer = word.english,
                    answeredAt, attempt = 1, notebookCounted = true });
                attempts.Add(new { sessionId = id, word = word.english, mode = "word", taskIndex = t, correct = true,
                    answeredAt = answeredAt.AddHours(1), feedback = new { word, mode = "word", correct = true,
                        input = word.english, answer = word.english, comparedWith = word.english } });
            }
            lists.Add(new { id, kind = "new", status = "completed", phase = "quiz", items, history = tasks,
                tasks, taskCursor = deck.Length, previewCursor = deck.Length, createdAt = date, studyDate = day,
                lastActiveStudyDate = day, pausedPreviewReviewIndex = -1, pausedQuizReviewIndex = -1,
                sourceListIds = new string[0], retries = new object[0], activeMilliseconds = 240000 });
            completed.Add(new { id, kind = "free", studyDate = day, createdAt = date.AddHours(1),
                active = false, activeMilliseconds = 240000, engine = new { deck, currentIndex = deck.Length,
                    examples = new object[deck.Length], modes = Enumerable.Repeat("word", deck.Length).ToArray() } });
        }
        File.WriteAllText("study_state.json", Json.Serialize(new {
            version = 1, settings = Call(AppType("StudySettings"), "Defaults"), words = oldWords,
            lists, priorityWords = new object[0], undo = new object[0]
        }), Utf8);
        File.WriteAllText("practice_state.json", Json.Serialize(new {
            version = 1, completed, attempts, undo = new object[0]
        }), Utf8);
        Sizes["studyBefore"] = new FileInfo("study_state.json").Length;
        Sizes["freeBefore"] = new FileInfo("practice_state.json").Length;
    }

    private sealed class Sample
    {
        public string mode { get; set; }
        public int index { get; set; }
        public bool warmup { get; set; }
        public double handlerMs { get; set; }
        public double paintMs { get; set; }
        public double readyMs { get; set; }
        public double usableMs { get; set; }
        public int gen0 { get; set; }
        public int gen1 { get; set; }
        public int gen2 { get; set; }
    }

    private static double Ms(long start, long end)
    {
        return Math.Round((end - start) * 1000d / Stopwatch.Frequency, 3);
    }

    // A Paint event can run before the control has drawn its text. Require an
    // actual non-empty paint, then time *after* the entire window procedure.
    // Never force a Refresh/Update or stand in for the real canvas with a bitmap.
    private sealed class PaintWatch : NativeWindow, IDisposable
    {
        private readonly Control canvas;
        private string expected;
        private int paints;
        public long drawn;
        public string Text { get { return (string)Read(canvas, "ContentText"); } }
        public PaintWatch(Control control)
        {
            canvas = control;
            AssignHandle(canvas.Handle);
            canvas.Paint += Painted;
        }
        private void Painted(object sender, PaintEventArgs e)
        {
            if (!e.ClipRectangle.IsEmpty) ++paints;
        }
        public void Arm(string value)
        {
            expected = value;
            drawn = 0;
        }
        protected override void WndProc(ref Message m)
        {
            int before = paints;
            base.WndProc(ref m);
            if (m.Msg != WmPaint || paints == before || expected == null || drawn != 0) return;
            long done = Stopwatch.GetTimestamp();
            if (Text.Contains(expected)) drawn = done;
        }
        public void Dispose()
        {
            canvas.Paint -= Painted;
            ReleaseHandle();
        }
    }

    // Mirror WinForms keyboard dispatch. PreProcessMessage routes shortcut keys
    // and previews through the form. Unconsumed Enter reaches TextBox.KeyDown.
    // WM_CHAR delivers text to the isolated control, never to the user's desktop.
    private static void Enter(Control target)
    {
        Message key = Message.Create(target.Handle, WmKeyDown, (IntPtr)Keys.Enter, (IntPtr)0x1c0001);
        if (!target.PreProcessMessage(ref key))
            SendMessage(key.HWnd, key.Msg, key.WParam, key.LParam);
    }
    private static void TypeRange(TextBox box, string value, int from, int to)
    {
        Require(box.Focused && box.Enabled && !box.ReadOnly, "The answer did not have keyboard focus.");
        for (int i = from; i < to; i++) SendMessage(box.Handle, WmChar, (IntPtr)value[i], (IntPtr)1);
        Require(box.Text == value.Substring(0, to), "Text mismatch for " + value + " (received '" + box.Text + "')");
    }
    private static void Switch(string mode, int i, Control target, PaintWatch watch, TextBox input,
        string nextText, string nextInput)
    {
        watch.Arm(nextText);
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long start = Stopwatch.GetTimestamp();
        Enter(target);
        long returned = Stopwatch.GetTimestamp();
        long ready = 0;
        do
        {
            if (ready == 0)
            {
                if (input == null)
                {
                    if (target.Focused && target.Enabled && watch.Text.Contains(nextText))
                        ready = Stopwatch.GetTimestamp();
                }
                else if (input.Focused && input.Enabled && !input.ReadOnly && input.TextLength == 0
                    && watch.Text.Contains(nextText))
                {
                    TypeRange(input, nextInput, 0, 1);
                    ready = Stopwatch.GetTimestamp();
                }
            }
            if (ready != 0 && watch.drawn != 0) break;
            if (Ms(start, Stopwatch.GetTimestamp()) > 10000)
                throw new TimeoutException("Missing input or paint at " + mode + "/" + i
                    + " target=" + nextText + " actual=" + watch.Text + " paint=" + watch.drawn
                    + " ready=" + ready + " focused=" + target.Focused + " visible=" + target.Visible);
            Application.DoEvents();
        } while (true);
        Samples.Add(new Sample { mode = mode, index = i, warmup = i < warmup,
            gen0 = GC.CollectionCount(0) - gen0, gen1 = GC.CollectionCount(1) - gen1,
            gen2 = GC.CollectionCount(2) - gen2, handlerMs = Ms(start, returned), readyMs = Ms(start, ready),
            paintMs = Ms(start, watch.drawn), usableMs = Ms(start, Math.Max(ready, watch.drawn)) });
    }

    private static void Quiz(Form window, Form main, bool free, object list)
    {
        string name = free ? "free" : "daily";
        Stage(name);
        object source = free ? Read(main, "engine") : list;
        var canvas = (Control)Read(window, free ? "logArea" : "display");
        var input = (TextBox)Read(window, free ? "inputLine" : "answer");
        var progress = Read(window, free ? "freeProgress" : "progress");
        string cursor = free ? "CurrentIndex" : "taskCursor";
        string current = free ? "currentWord" : "shown";
        using (var watch = new PaintWatch(canvas))
        {
            Application.DoEvents();
            Require((int)Read(progress, "Total") == (free ? Total : Total * 2)
                && (int)Read(progress, "Completed") == (free ? 0 : Total), "Unexpected starting progress in " + name);
            Require(input.Focused && watch.Text.Contains(Meaning(0)), "First prompt is not ready in " + name);
            TypeRange(input, English(0), 0, 1);
            for (int i = 0; i < Total - 1; i++)
            {
                string expected = English(i);
                Require((int)Read(source, cursor) == i && (string)Read(Read(window, current), "english") == expected
                    && watch.Text.Contains(Meaning(i)), "Skipped or repeated " + name + " prompt " + i);
                TypeRange(input, expected, 1, expected.Length);
                if (i < Switches)
                    Switch(name, i, input, watch, input, Meaning(i + 1), English(i + 1));
                else
                {
                    // Deliberately submit the remaining answers without pumping
                    // paint, adding sleeps or waiting for an animation to finish.
                    Enter(input);
                    TypeRange(input, English(i + 1), 0, 1);
                }
                Require((int)Read(source, cursor) == i + 1, "Wrong cursor after " + name + " " + i);
                Require((int)Read(progress, "Completed") == (free ? 0 : Total) + i + 1, "Wrong progress after " + name + " " + i);
            }
            Application.DoEvents();
            Require(watch.Text.Contains(Meaning(Total - 1)) && input.Text == English(Total - 1).Substring(0, 1),
                "Last draft lost after the burst in " + name);
        }
        Checks[name + "Correct"] = Total - 1;
        Checks[name + "Burst"] = Burst;
    }

    private static void Preview(Form daily, object list)
    {
        Stage("preview");
        var canvas = (Control)Read(daily, "display");
        object progress = Read(daily, "progress");
        using (var watch = new PaintWatch(canvas))
        {
            for (int i = 0; i < Total; i++)
            {
                Require((int)Read(progress, "Completed") == i && (int)Read(progress, "Total") == Total * 2,
                    "Wrong progress at preview " + i);
                Require((int)Read(list, "previewCursor") == i && (int)Read(list, "previewStage") == 0
                    && watch.Text.Contains(English(i)), "Unexpected preview " + i);
                for (int layer = 1; layer <= 2; layer++)
                {
                    Enter(canvas);
                    Application.DoEvents();
                    Require((int)Read(list, "previewStage") == layer &&
                        watch.Text.Contains(layer == 1 ? "in the middle" : Meaning(i)), "Missing preview layer " + layer);
                }
                if (i < Switches)
                    Switch("preview", i, canvas, watch, null, English(i + 1), null);
                else { Enter(canvas); Application.DoEvents(); }
            }
            Require((string)Read(list, "phase") == "quiz", "Preview did not reach quiz");
        }
        Checks["previewWords"] = Total;
        Checks["previewLayers"] = Total * 3;
    }

    private static void Exercise()
    {
        Stage("load");
        using (var main = (Form)Make("MainForm"))
        {
            Require(Path.GetFullPath((string)Read(main, "projectRoot")).TrimEnd('\\') == Root.TrimEnd('\\'),
                "Project root escaped the disposable fixture");
            main.Show();
            Application.DoEvents();
            object engine = Read(main, "engine"), study = Read(main, "study");
            var free = (Form)Read(main, "freePracticeWindow");
            Call(engine, "StartGame", "bench", new List<string> { "set" }, "all", "sequential", "word", false, true);
            Call(main, "BeginPreparedDeck", "free");
            Application.DoEvents();
            Quiz(main, main, true, null);
            free.Close();
            Application.DoEvents();
            Stage("new-list");
            object list = Call(study, "ExtractNew", new Dictionary<string, int> { { "bench", Total } }, DateTime.Now);
            Require(Call(study, "Resume", "new") != null, "New list failed to resume");
            using (Form daily = (Form)Make("StudySessionForm", study, Read(main, "notebooks"),
                null, Read(main, "appearance"), Read(main, "ledger")))
            {
                // Daily sessions run modally in the application. Wait for the form's
                // own OnShown to prepare the first prompt before taking control.
                Exception failure = null;
                daily.Shown += delegate
                {
                    daily.BeginInvoke((Action)delegate
                    {
                        try
                        {
                            Application.DoEvents();
                            Preview(daily, list);
                            Quiz(daily, main, false, list);
                        }
                        catch (Exception error) { failure = error; }
                        finally { daily.Close(); }
                    });
                };
                daily.ShowDialog(main);
                if (failure != null) throw new InvalidOperationException("Daily exercise failed.", failure);
            }
            Stage("close");
            main.Close();
            Application.DoEvents();
        }
    }

    private static void Reload()
    {
        Stage("verify-saved");
        var practice = Make("PracticeStore", Root);
        var study = Make("StudyStore", Root, Make("DataLoader", Path.Combine(Root, "data")), Make("NotebookStore", Root));
        object active = Read(study, "Active"), current = Read(practice, "Current");
        var daily = (IList)Read(active, "history");
        var regular = (IList)Read(practice, "Attempts");
        int answered = Total - 1;
        Require((int)Read(active, "taskCursor") == answered && (int)Read(Read(current, "engine"), "currentIndex") == answered,
            "Wrong cursors after restart");
        Require(daily.Count == answered && regular.Count == history + answered, "Wrong attempt counts after restart");
        string first = English(answered).Substring(0, 1);
        Require((string)Read(active, "pausedInput") == first && (string)Read(current, "input") == first,
            "Missing first letter of next draft after restart");
        for (int i = 0; i < answered; i++)
        {
            object entry = daily[i], attempt = regular[history + i];
            Require((bool)Read(entry, "correct") && (string)Read(entry, "submittedAnswer") == English(i)
                && (string)Read(Read(entry, "word"), "english") == English(i), "Wrong daily answer saved at " + i);
            Require((bool)Read(attempt, "correct") && (int)Read(attempt, "taskIndex") == i
                && (string)Read(attempt, "word") == English(i) && (string)Read(Read(attempt, "feedback"), "input") == English(i),
                "Wrong free answer saved at " + i);
        }
        Checks["savedAnswers"] = 2 * answered;
        Checks["savedDrafts"] = 2;
        Sizes["studyAfter"] = new FileInfo("study_state.json").Length;
        Sizes["freeAfter"] = new FileInfo("practice_state.json").Length;
    }

    private static object Stats(IEnumerable<double> series)
    {
        double[] values = series.OrderBy(x => x).ToArray();
        Func<double, double> percentile = p => values[(int)Math.Ceiling(p * values.Length) - 1];
        return new { p50 = percentile(.50), p95 = percentile(.95), p99 = percentile(.99),
            max = values.Last(), mean = Math.Round(values.Average(), 3),
            over50ms = values.Count(x => x > 50), over100ms = values.Count(x => x > 100) };
    }
    private static object Summary()
    {
        return Samples.Where(x => !x.warmup).GroupBy(x => x.mode).ToDictionary(g => g.Key, g => new {
            n = g.Count(), gen0 = g.Sum(x => x.gen0), gen1 = g.Sum(x => x.gen1), gen2 = g.Sum(x => x.gen2),
            handlerMs = Stats(g.Select(x => x.handlerMs)), readyMs = Stats(g.Select(x => x.readyMs)),
            paintMs = Stats(g.Select(x => x.paintMs)), usableMs = Stats(g.Select(x => x.usableMs)) });
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Guid token;
        if (args.Length != 4 || !Guid.TryParseExact(args[0], "N", out token)
            || !File.Exists(Path.Combine(Root, "isolated-build.txt"))
            || File.ReadAllText(Path.Combine(Root, "isolated-build.txt")) != "flow-" + args[0]
            || Directory.GetDirectories(Root).Length > 0
            || Directory.GetFiles(Root).Any(file => !new[] { "FlowProbe.exe", "main.exe", "isolated-build.txt" }
                .Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))) return 2;
        Directory.SetCurrentDirectory(Root);
        Environment.SetEnvironmentVariable("ENGLISH_DICTATION_PROJECT_ROOT", Root);
        try
        {
            Stage("isolation");
            measured = int.Parse(args[1]); warmup = int.Parse(args[2]); history = int.Parse(args[3]);
            Require(measured >= 12 && measured <= 120 && warmup > 0 && warmup <= 20 && history >= 0 && history <= 1800,
                "Invalid benchmark sizes");
            int needed;
            var name = new StringBuilder(100);
            Require(GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, name, name.Capacity * 2, out needed)
                && name.ToString() == "Flow" + args[0], "Probe was not launched on its private desktop.");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            program = Assembly.LoadFrom(Path.Combine(Root, "main.exe"));
            Type files = AppType("ProgressFiles");
            using ((IDisposable)Call(files, "OpenSession", Root))
            {
                Call(files, "Recover", Root);
                Call(files, "PrepareInstallation", Root);
                Stage("seed");
                Seed();
                Exercise();
                Reload();
            }
            Stage("done");
            File.WriteAllText("result.json", Json.Serialize(new {
                ok = true, stage, binary = program.FullName, measured, warmup, history, sizes = Sizes,
                timings = Summary(), checks = Checks, samples = Samples,
                method = new {
                    handlerMs = "Enter preprocessing through the return of the real key handler",
                    readyMs = "New prompt and first character accepted, or preview focused on next word",
                    paintMs = "First completed WM_PAINT containing next prompt on private desktop, excluding monitor scanout",
                    usableMs = "Later of first paint and input readiness",
                    gc = "Per-generation collections observed through message pumping, not a causal attribution",
                    percentiles = "Nearest rank, excluding warmup and the rapid burst",
                    motion = "Application defaults", audio = "Off", clockHz = Stopwatch.Frequency
                } }), Utf8);
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText("result.json", Json.Serialize(new {
                ok = false, stage, error = error.ToString(), samples = Samples }), Utf8);
            return 1;
        }
    }
}
