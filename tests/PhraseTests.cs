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
            // Always use an isolated child; strict settings saved by one run
            // must not affect a second run or a caller's existing state.
            count = 0;
            root = Path.Combine(root, "fixture-" + Guid.NewGuid().ToString("N"));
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
            // A shared beginning AND ending must survive even when both sides
            // contain spaces. Neither a trailing s nor slash spacing gives scope.
            Cases(store, "it is incumbent upon / on sb. to do sth.",
                "it is incumbent upon him to do it|it’s incumbent on someone to do something|it is incumbent on sb to do sth",
                "it is incumbent upon|on sb to do sth|it is incumbent|it is incumbent upon someone|it is incumbent to do sth");
            Cases(store, "we rely / depend on each other",
                "we rely on each other|we depend on each other", "we rely|depend on each other|we rely each other");
            Cases(store, "we meet / gather every week",
                "we meet every week|we gather every week", "we meet|gather every week|we meet week");
            Cases(store, "look after / care for", "look after|care for", "look|care|look for|look care for");
            Cases(store, "take care of sb. / look after sb.",
                "take care of him|look after her", "look care of him|after someone|take care");
            Cases(store, "put off / put aside", "put off|put aside", "put|aside|put off aside");
            Cases(store, "be afraid of / proud of", "be afraid of|be proud of", "be afraid|proud of|be afraid of of");
            Cases(store, "be/get used to sth./doing sth.",
                "be used to it|get used to doing something|get used to sth", "be|get|used to doing|doing sth|be used it");
            Cases(store, "prefer to do sth. / doing sth.",
                "prefer to do it|prefer doing something", "prefer|doing something|prefer to doing sth");
            Cases(store, "in (the long / the short) term",
                "in term|in the long term|in the short term", "in the long|the short term|in long term|in the term");
            Cases(store, "get (sb.) through sth.",
                "get through|get him through it|get someone through something", "get|get through him|get him it");
            Cases(store, "put(sth.)on", "put on|put it on|put something on", "put|on|puton|put him on");
            Cases(store, "turn（sth.）on／off", "turn it on|turn it off|turn off", "off|turn|turn it");
            Cases(store, "sb.'s heart skips/misses a beat",
                "my heart skips a beat|someone’s heart misses a beat", "misses a beat|her heart skips");
            Cases(store, "as far as sb. is concerned",
                "as far as I am concerned|as far as I’m concerned|as far as we are concerned|as far as he is concerned|as far as someone is concerned",
                "as far as is concerned|as far as me is concerned|as far as they is concerned|as far as I are concerned|as far as he concerned");
            Cases(store, "sb. has a point", "I have a point|she has a point|they have a point",
                "has a point|her has a point|you has a point|she have a point|she has point");
            Cases(store, "(it's) no wonder (that)", "it is no wonder|it’s no wonder that|no wonder that",
                "it no wonder|its no wonder|it is wonder|no");
            Cases(store, "on the / your / its way", "on the way|on my way|on their way|on its way",
                "on way|on his|its way|on him way");
            Cases(store, "in my book", "IN MY BOOK", "in one's book|in your book|in book");
            Cases(store, "take sth. out on sb.",
                "take s.th. out on s.o.|take s.t.h. out on s.b.|take … out on …|take sth. out on someone",
                "take her out on it|take mystery out on him|take something on him|take ... on ...");
            Cases(store, "follow in sb.'s footsteps",
                "follow in s.b.’s footsteps|follow in sb. 's footsteps|follow in their footsteps",
                "follow in sb footsteps|follow in someone footsteps|follow in the footsteps");
            Cases(store, "do sth.", "do it|do something", "do|do anybody|doing it");
            Cases(store, "no more … than",
                "no more……than|no more ⋯ than|no more ··· than|no more...than|no more it than",
                "no more anything than|no … than|no less than|no more...");
            Cases(store, "go ahead", "“go ahead!”|go - ahead|ＧＯ　ＡＨＥＡＤ！|go‑ahead",
                "go...|go a head|go ahead please|go…ahead|go (ahead)|go / ahead");
            Cases(store, "G. H. Lewes", "G H Lewes|G.H. Lewes", "G Lewes|H Lewes|G H Lewis");
            Cases(store, "a long-term plan", "a long term plan|a long–term plan", "a longterm plan|long term plan");
            Cases(store, "e-commerce", "E-commerce", "e commerce|ecommerce|e-commerce!");
            Cases(store, "colour / color", "colour / color", "colour|color");
            var w = new WordEntry { english = "dive into / in" };
            string[] sentence = { "dived in" };
            Expect(store.IsCorrect(w, "DIVED  IN!", "example", sentence), "cloze typography");
            Expect(!store.IsCorrect(w, "dive in", "example", sentence), "no infinitive leakage");
            Expect(!store.IsCorrect(w, "dived into", "example", sentence), "no alternative leakage");
            Expect(!store.IsCorrect(w, "dived.", "example", new[] { "dived" }), "single cloze remains strict");
            Expect(!store.IsCorrect(w, "my point", "example", new[] { "your point" }), "no possessive swap in cloze");
            Expect(!store.IsCorrect(w, "it is true", "example", new[] { "it's true" }), "no contraction expansion in cloze");
            Expect(!store.IsCorrect(w, "takes out on", "example", new[] { "takes it out on" }), "no omitted object in cloze");
            Expect(!store.IsCorrect(w, "she has a point", "example", new[] { "they have a point" }), "no subject swap in cloze");
            Expect(!store.IsCorrect(w, "ran", "example", null), "missing cloze data");
            Expect(!store.IsCorrect(w, null), "null input");
            Expect(!store.IsCorrect(w, "in / into") && !store.IsCorrect(w, "dive (in)"), "do not expand the response");
            store.Settings.fuzzyAnswers = true;
            Cases(store, "colour / color", "colour|color", "colur|color.|coloured");
            Cases(store, "self-centered", "SELF-CENTERED", "self centered|selfcentered|self-centered!");
            Cases(store, "word(s)", "word(s)", "word|words");
            store.SetAcceptedAnswers(w, new[] { "jump right in" });
            Expect(store.IsCorrect(w, "jump right in"), "manual aliases");
            Expect(!store.IsCorrect(w, "jump right in", "example", sentence), "no manual alias for different inflection");
            Expect(store.IsCorrect(w, "jump right in", "example", new[] { w.english }), "manual alias for complete headword");
            Expect(!store.IsCorrect(w, "in"), "no isolated preposition with manual aliases enabled");
            store.Settings.strictPhrases = true;
            store.SaveSettings();
            var reopened = new StudyStore(root, loader, notebooks);
            Expect(reopened.IsCorrect(w, w.english) && !reopened.IsCorrect(w, "dive in"), "strict after restart");
            Expect(!reopened.IsCorrect(w, "DIVED IN!", "example", sentence), "strict example");
            Expect(reopened.IsCorrect(w, "jump right in"), "explicit override in strict mode");
            Expect(!reopened.IsCorrect(new WordEntry { english = "go away" }, "go-away"), "strict punctuation");
            Expect(!reopened.IsCorrect(new WordEntry { english = "take sth. out on sb." }, "take it out on him"), "strict slots");
            Expect(reopened.IsCorrect(new WordEntry { english = "color/colour" }, "colour"), "single-word opt-in independent of phrase setting");
            Expect(!PhraseAnswers.Matches(null, null) && !PhraseAnswers.Matches("go away", null), "missing choices");
            Expect(PhraseAnswers.Expand("go ((very) far) away").Count == 1, "nested notation literal");
            Expect(PhraseAnswers.Expand("go // away").Count == 1, "empty slash branch literal");
            Expect(PhraseAnswers.Expand("go " + new string('z', 1024) + "/away").Count == 1, "oversized dictionary entry");
            Expect(!PhraseAnswers.Matches(new string('x', 16384), new[] { "go away" }), "oversized input");
            Expect(PhraseAnswers.Expand("a/b c/d e/f g/h i/j k/l m/n (x) (y)").Count <= 96, "bounded Cartesian product");
            Expect(PhraseAnswers.Expand(String.Concat(Enumerable.Repeat("a/b/c ", 40))).Count <= 96, "bounded choices");
            Expect(PhraseAnswers.Expand("go " + new string('(', 100) + "far").Count == 1, "malformed notation");
            Expect(SpellingDifference.Report(new string('x', 16384), new[] { "answer" }).Length < 100, "long input bounded");
            Console.WriteLine("PASS {0} phrase assertions", count);
        }
    }
}
