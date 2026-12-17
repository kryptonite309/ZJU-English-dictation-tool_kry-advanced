using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

// This probe references neither build. Every step loads exactly one real
// executable in a new process, using a generated, isolated study directory.
internal static class UpgradeRoundTrip
{
    private static Assembly app;
    private static string root;
    private static Type AppType(string name) { return app.GetType("EnglishDictationTool." + name, true); }
    private static object Make(string name, params object[] args)
    { return Activator.CreateInstance(AppType(name), args); }
    private static object Get(object target, string name)
    { return target.GetType().GetProperty(name).GetValue(target, null); }
    private static object Call(object target, string name, params object[] args)
    {
        var type = target as Type ?? target.GetType();
        return type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(m => m.Name == name && m.GetParameters().Length == args.Length)
            .Invoke(target is Type ? null : target, args);
    }
    private static object[] Items(object obj)
    { return ((IEnumerable)obj).Cast<object>().ToArray(); }
    private static void Check(bool valid, string reason)
    { if (!valid) throw new InvalidDataException(reason); }
    private static string Hash(string name)
    {
        using (var input = File.OpenRead(name))
        using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(input));
    }

    [STAThread] public static int Main(string[] args)
    {
        root = AppDomain.CurrentDomain.BaseDirectory;
        if (!File.Exists(Path.Combine(root, "isolated-build.txt")) ||
            !File.Exists(Path.Combine(root, "roundtrip-test-only.flag"))) return 2;
        Directory.SetCurrentDirectory(root);
        Environment.SetEnvironmentVariable("ENGLISH_DICTATION_PROJECT_ROOT", root);
        app = Assembly.LoadFrom(Path.Combine(root, "main.exe"));
        try
        {
            int step = int.Parse(args[0]);
            string version = (string)AppType("UpdateService").GetField("CurrentVersion").GetRawConstantValue();
            bool modern = step % 2 == 1;
            Check(modern ? version == "2.2.2" : version == "2.2.1" || version == "2.2.0" || version == "2.1.2" || version == "1.4.3" || version == "2.0.0" || version == "2.1.0" || version == "2.1.1",
                "unexpected executable " + version);
            Type files = modern ? AppType("ProgressFiles") : null;
            using (var session = modern ? (IDisposable)Call(files, "OpenSession", root) : null)
            {
                if (modern)
                {
                    var prior = Directory.GetFiles(root, "*.json").Concat(Directory.GetFiles("study_lists")).ToDictionary(f => f, Hash);
                    Check(!(bool)Call(Make("BackupService",root), "ResumePendingRestore"), "unexpected pending restore");
                    Call(files, "Recover", root);
                    Call(files, "PrepareInstallation", root);
                    var copies = Directory.GetDirectories("backups/manual");
                    Check(copies.Length == 1, "upgrade should make one manual checkpoint");
                    if (step == 1)
                        foreach (var pair in prior)
                            Check(pair.Value == Hash(Path.Combine(copies[0], Path.GetFullPath(pair.Key).Substring(root.Length))),
                                "unmodified pre-upgrade checkpoint " + pair.Key);
                    Check(File.Exists("data/preserve-archived-progress-v1.4.0.flag"), "missing preservation marker");
                }
                var loader = Make("DataLoader", Path.Combine(root,"data"));
                var notebook = Make("NotebookStore",root);
                var daily = Make("StudyStore",root,loader,notebook);
                var practice = Make("PracticeStore",root);
                var engine = Make("GameEngine",loader,notebook);
                object[] words = Items(Call(loader,"LoadWordList","book1",new[]{"unit1"}));
                if (step == 0)
                {
                    Call(daily, "ExtractNew", new Dictionary<string,int>{{ "book1", 8 }}, DateTime.Now);
                    for (int i=0;i<24;i++) Call(daily,"AdvancePreview");
                    Call(notebook,"ToggleFavorite",words[0]);
                    Call(notebook,"Master",words[8]);
                    Call(engine, "StartGame", "book1", new List<string>{"unit1"}, "all", "sequential", "word", false, true);
                    Call(practice,"Begin",engine,"free");
                    Call(practice,"SavePosition",engine,"private draft",1,false,true);
                }
                object active = Get(daily,"Active");
                object current = Get(practice,"Current");
                Check((bool)Get(current,"active") && (bool)Get(current,"paused")
                    && (string)Get(current,"input") == "private draft" && (int)Get(current,"revealStage") == 1,
                    "practice draft changed");
                Call(practice,"Resume",engine);
                Check((int)Get(engine,"CurrentIndex") == 0 && (long)Get(current,"activeMilliseconds") == step * 1000,
                    "practice cursor or time changed");
                Check((bool)Call(notebook,"IsFavorite",words[0])
                    && (string)Call(notebook,"GetNotebook",words[8]) == "mastered", "favorite or manual mastery lost");
                Check(active != null && (int)Get(active,"taskCursor") == step
                    && Items(Get(active,"history")).Length == step, "lost or duplicate attempt");
                if (step > 0)
                {
                    Check((bool)Get(active,"paused") && (string)Get(active,"pausedInput") == "draft " + step,
                        "daily draft changed");
                    if (version == "1.4.3") Check((int)Get(daily,"UndoCount") == 0, "partial snapshots exposed to 1.x");
                    foreach (var item in Items(Get(active,"history")))
                        Check((bool)Get(item,"correct") && (string)Get(item,"submittedAnswer") ==
                            (string)Get(Get(item,"word"),"english"),"archived answer changed");
                }
                object task = Call(daily,"CurrentTask");
                string expected = (string)Get(words[step],"english");
                Check((string)Get(Get(task,"word"),"english") == expected, "order changed across versions");
                Check((bool)Get(Call(daily,"Submit",expected,DateTime.Now),"Correct"), "could not submit");
                Call(daily,"SaveSessionState",Get(active,"id"),"draft " + (step+1),0,-1,-1,true);
                Call(practice,"AddActiveMilliseconds",1000L);
                Console.WriteLine("PASS step {0} v{1}  history={2}, drafts, order, favorites, mastery and active time",step,version,step+1);
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
