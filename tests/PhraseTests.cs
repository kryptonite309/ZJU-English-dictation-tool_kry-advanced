using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace EnglishDictationTool
{
    internal static class PhraseTests
    {
        private static int count;
        private static void Expect(bool ok, string reason)
        {
            if (!ok) throw new Exception("Phrase: " + reason);
            count++;
        }

        private static void Cases(StudyStore store, string head, string yes, string no)
        {
            var entry = new WordEntry { english = head, chinese = "测试" };
            foreach (string input in yes.Split('|').Concat(new[] { head }))
            {
                Expect(store.IsCorrect(entry, input), head + " should accept " + input);
                Expect(store.IsCorrect(entry, input, "dictation", null), "dictation " + input);
            }
            foreach (string input in no.Split('|').Concat(new[] { "", "    ", "..." }))
                Expect(!store.IsCorrect(entry, input), head + " should reject " + input);
        }

        public static void Run(string root)
        {
            Directory.CreateDirectory(Path.Combine(root, "data"));
            var loader = new DataLoader(Path.Combine(root, "data"));
            var notebooks = new NotebookStore(root);
            var store = new StudyStore(root, loader, notebooks);
            Cases(store, "dive into / in", "dive into|DIVE   in。|ｄｉｖｅ　ｉｎ|dive in", "in|into|dive|div in|in dive|dive to");
            Cases(store, "in the long / short / medium term", "in the long term|in the short term|in the medium term", "short|in the long|medium term|in short term");
            Cases(store, "during / in / throughout / over the course of sth.", "during the course of sth|in the course of|over the course of something|throughout the course of it", "during|over the course|the course of");
            Cases(store, "stand / have a chance / hope (of doing sth.)", "stand a chance|have a hope of doing|stand a hope of doing something", "stand|have a|hope|stand chance|have a hope doing");
            Cases(store, "(it's) no / small / little wonder (that)", "no wonder|it’s little wonder that|small wonder", "wonder|little|it's wonder");
            Cases(store, "in / by contrast (to / with)", "in contrast|by contrast to|by contrast with|in contrast with", "to|in|contrast to");
            Cases(store, "test the water(s)", "test the water|test the waters", "the waters|test water|test the waterr");
            Cases(store, "shut / close the door on sth.", "close the door on|shut the door on something", "shut|close the door|close door on");
            Cases(store, "be sick (and tired) of", "be sick of|be sick and tired of", "be sick|sick of|be tired of");
            Cases(store, "take sth. out on sb.", "take sth out on sb|take it out on him|take something out on someone|take out on", "take it on him|take out|take him out on it");
            Cases(store, "follow in sb.'s footsteps", "follow in someone's footsteps|follow in sb’s footsteps|follow in your footsteps", "follow in footsteps|follow my footsteps");
            Cases(store, "keep sth. to oneself", "keep it to yourself|keep to myself|keep sth to oneself", "keep to|keep it myself");
            Cases(store, "at one's disposal", "at one’s disposal|at my disposal|at ones disposal", "at the disposal|at my disposel");
            Cases(store, "sb.'s heart skips / misses a beat", "my heart skips a beat|her heart misses a beat", "my heart skips|misses a beat");
            Cases(store, "set sail (from / to / for …)", "set sail|set sail for|set sail from ...", "set|from|set from");
            Cases(store, "no more … than", "no more than|no more ... than|no more sth than", "no more|more than|not more than");
            Cases(store, "trick sb. into sth. / doing sth.", "trick someone into doing something|trick him into it|trick sb into doing sth", "trick|doing sth|into doing");
            Cases(store, "simply put / to put it simply", "simply put|to put it simply", "simply|simply to put it simply|put");
            Cases(store, "go away", "go away!|go-away", "goaway|go|go awa|went away");
            Cases(store, "apple", "APPLE", "apple.|apples|appel|ａｐｐｌｅ");
            var w = new WordEntry { english = "dive into / in" };
            string[] sentence = { "dived in" };
            Expect(store.IsCorrect(w, "DIVED  IN!", "example", sentence), "cloze typography");
            Expect(!store.IsCorrect(w, "dive in", "example", sentence), "no infinitive leakage");
            Expect(!store.IsCorrect(w, "dived into", "example", sentence), "no alternative leakage");
            Expect(!store.IsCorrect(w, "dived.", "example", new[] { "dived" }), "single cloze remains strict");
            store.Settings.fuzzyAnswers = true;
            store.SetAcceptedAnswers(w, new[] { "jump right in" });
            Expect(store.IsCorrect(w, "jump right in"), "manual aliases");
            Expect(!store.IsCorrect(w, "in"), "no isolated preposition with manual aliases enabled");
            store.Settings.strictPhrases = true;
            store.SaveSettings();
            var reopened = new StudyStore(root, loader, notebooks);
            Expect(reopened.IsCorrect(w, w.english) && !reopened.IsCorrect(w, "dive in"), "strict after restart");
            Expect(!reopened.IsCorrect(w, "DIVED IN!", "example", sentence), "strict example");
            Expect(reopened.IsCorrect(w, "jump right in"), "explicit override in strict mode");
            Expect(PhraseAnswers.Expand(String.Concat(Enumerable.Repeat("a/b/c ", 40))).Count <= 96, "bounded choices");
            Expect(PhraseAnswers.Expand("go " + new string('(', 100) + "far").Count == 1, "malformed notation");
            Expect(SpellingDifference.Report(new string('x', 16384), new[] { "answer" }).Length < 100, "long input bounded");
            Console.WriteLine("PASS {0} phrase assertions", count);
        }
    }
}
