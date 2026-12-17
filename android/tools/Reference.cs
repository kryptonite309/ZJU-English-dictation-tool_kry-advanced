using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

namespace EnglishDictationTool
{
    // This is a build-time adapter for the desktop code, never used in the APK.
    internal static class AndroidReference
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly List<object> Tests = new List<object>();
        static StudyStore store;
        static void Check(WordEntry entry, string typed, string expected)
        {
            bool ok = expected == null ? store.IsCorrect(entry, typed)
                : store.IsCorrect(entry, typed, "example", new[] { expected });
            Tests.Add(new object[] {entry.english, typed, expected, ok});
        }
        static void Write(string path, object obj)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Json.Serialize(obj) + "\n", new UTF8Encoding(false));
        }
        static void Main(string[] args)
        {
            var root = args[0];
            var folder = Path.Combine(root, "android");
            var loader = new DataLoader(Path.Combine(root, "data"));
            var tmp = args[1];
            store = new StudyStore(tmp, new DataLoader(Path.Combine(tmp,"data")), new NotebookStore(tmp));
            var all = new List<WordEntry>();
            var catalog = new List<object>();
            var clozes = new List<object>();
            foreach (var book in new[] { "book2", "book3" })
            {
                foreach (var unit in loader.GetUnitsForBook(book))
                {
                    var rows = new List<object>();
                    foreach (var w in loader.LoadWordList(book, new[] { unit }))
                    {
                        all.Add(w);
                        var q = ExampleCloze.Questions(w).Select(x => new[] { x.prompt, x.answer }).ToArray();
                        // Three malformed CSV rows in the supplied books shift the definition.
                        // Keep desktop fixtures untouched. Only repair the Android display/quiz rows.
                        string meaning = w.chinese, examples = w.examples;
                        if (w.english == "Maine" && meaning == "/meɪn/")
                        {
                            meaning = examples;
                            examples = "";
                        }
                        if (meaning == "etc." && (w.english == "rise to prominence / fame / power"
                            || w.english == "cheat death / fate"))
                        {
                            meaning = examples;
                            examples = w.english.StartsWith("rise", StringComparison.Ordinal)
                                ? "e.g. She played an important supporting role in the family as her husband [[rose to fame]] as an actor."
                                : "e.g. Could you explain to us how you [[cheated]] death at every stage of the journey?";
                        }
                        var mobile = new WordEntry {english = w.english, chinese = meaning, examples = examples};
                        var sample = ExampleCloze.Questions(mobile).Select(x => new[] { x.prompt, x.answer }).ToArray();
                        rows.Add(new object[] { w.english, meaning, w.partOfSpeech, sample, examples });
                        clozes.Add(new object[] { w.english, w.examples, q });
                    }
                    catalog.Add(new object[] {book, unit, rows});
                }
            }
            var words = DataLoader.MergeWordEntries(all).OrderBy(DataLoader.WordKey, StringComparer.Ordinal).ToList();
            if (catalog.Count != 32 || words.Count != 1544) throw new InvalidDataException("Unexpected book digest");
            var speak = new List<object>();
            var editsFile = Path.Combine(folder,"tools","readings.json");
            var edits = File.Exists(editsFile)
                ? Json.Deserialize<Dictionary<string,string>>(File.ReadAllText(editsFile))
                : new Dictionary<string,string>();
            foreach (var w in words)
            {
                var key = DataLoader.WordKey(w);
                var choices = store.AcceptedAnswers(w);
                var read = edits.ContainsKey(key) ? edits[key] : w.english;
                if (!store.IsCorrect(w, read)) throw new InvalidDataException("Unacceptable dictation: "+w.english+" => "+read);
                speak.Add(new object[] {key, read, w.partOfSpeech, choices});
                Check(w, "a", null);
                Check(w, w.english, null);
                foreach (var ans in choices.Skip(1)) Check(w, ans, null);
                if (read != w.english) Check(w, read, null);
                foreach (var q in ExampleCloze.Questions(w))
                {
                    Check(w, q.answer, q.answer);
                    Check(w, w.english, q.answer);
                }
            }
            var cases = File.ReadAllText(Path.Combine(root,"tests","PhraseTests.cs"));
            const string item = "\\s*,\\s*\"((?:[^\"\\\\]|\\\\.)*)\"";
            foreach (Match t in Regex.Matches(cases, @"Cases\(store"+item+item+item+@"\s*\);"))
            {
                var head = Regex.Unescape(t.Groups[1].Value);
                var w = new WordEntry { english=head, chinese="test" };
                foreach (var typed in (Regex.Unescape(t.Groups[2].Value)+"|"+Regex.Unescape(t.Groups[3].Value)).Split('|'))
                    Check(w, typed, null);
            }
            Write(Path.Combine(folder, "app/src/main/assets/catalog.json"),catalog);
            Write(Path.Combine(folder, "app/src/test/resources/desktop-answers.json"),Tests);
            Write(Path.Combine(folder, "app/src/test/resources/desktop-clozes.json"),clozes);
            Write(Path.Combine(folder, "tools/lexicon.json"),speak);
            Console.WriteLine("Units = {0}, word keys = {1}, desktop checks = {2}, cloze sets = {3}",catalog.Count,words.Count,Tests.Count,clozes.Count);
        }
    }
}
