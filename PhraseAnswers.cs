using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EnglishDictationTool
{
    // Expand the dictionary's notation, never the learner's input. A slash normally
    // joins adjacent words, so "dive into / in" cannot be passed by typing "in".
    internal static class PhraseAnswers
    {
        private const int MaxLength = 512;
        private const int MaxChoices = 96;
        private static readonly Regex Parentheses = new Regex(@"\(([^()]*)\)");
        private static readonly Regex Dot = new Regex(@"\b(sb|sth)\.(?='s\b|\s|$|/|\))");
        private static readonly Regex Gaps = new Regex(@"\s+");
        private static readonly Regex Joint = new Regex(@"\s*/\s*");
        private static readonly Regex Dashes = new Regex(@"(?<=\w)[‐‑‒–—-](?=\w)");
        private static readonly string[] People = { "sb", "somebody", "someone", "s.o.", "me", "you",
            "him", "her", "us", "them" };
        private static readonly string[] Things = { "sth", "something", "it", "this", "that", "them" };
        private static readonly string[] Owners = { "one's", "ones", "sb's", "sbs", "somebody's",
            "someone's", "my", "your", "his", "her", "its", "our", "their" };
        private static readonly string[] Selves = { "oneself", "myself", "yourself", "yourselves",
            "himself", "herself", "itself", "ourselves", "themselves" };

        // Only typography, never a change to the word form actually hidden in a cloze.
        public static string Typography(string raw)
        {
            string text = StudyStore.NormalizeAnswer(raw);
            if (text.Length > MaxLength) return text;
            StringBuilder b = new StringBuilder(text.Length);
            foreach (char c in text)
                b.Append(c >= '\uff01' && c <= '\uff5e' ? (char)(c - 0xfee0) : c);
            text = b.ToString().ToLowerInvariant().Replace('’', '\'').Replace('‘', '\'')
                .Replace('ʼ', '\'').Replace("...", "…").Replace("…", " … ");
            text = Gaps.Replace(text, " ").Trim();
            text = text.Trim('“', '”', '"').TrimEnd('.', '?', '!', ',', '。', '，', ';', ':').Trim();
            return Dashes.Replace(Dot.Replace(text, "$1"), " ");
        }

        public static bool IsPhrase(string original)
        {
            return !string.IsNullOrEmpty(original) && original.Length <= MaxLength
                && Joint.Replace(StudyStore.NormalizeAnswer(original), "/").Contains(" ");
        }

        public static List<string> Expand(string original)
        {
            string literal = StudyStore.NormalizeAnswer(original);
            List<string> values = new List<string>();
            if (literal.Length == 0) return values;
            values.Add(literal);
            if (literal.Length > MaxLength) return values;
            string pattern = Typography(literal);
            // Limit expansion of user-imported material. Unbalanced or nested notation
            // keeps its literal reading rather than accepting unintended fragments.
            MatchCollection optional = Parentheses.Matches(pattern);
            if (optional.Count > 6 || optional.Count != pattern.Count(c => c == '(')
                || optional.Count != pattern.Count(c => c == ')')) return values;
            List<string> forms = new List<string> { pattern };
            foreach (Match item in optional)
            {
                List<string> next = new List<string>();
                foreach (string form in forms)
                {
                    Match m = Parentheses.Match(form);
                    next.Add(form.Remove(m.Index, m.Length));
                    next.Add(form.Remove(m.Index, m.Length).Insert(m.Index, m.Groups[1].Value));
                }
                forms = next;
            }
            foreach (string form in forms)
            {
                string compact = Gaps.Replace(form, " ").Trim();
                if (compact.Length == 0) continue;
                foreach (string choice in Choices(compact))
                {
                    if (choice.Length > 0 && !values.Contains(choice)) values.Add(choice);
                    if (values.Count >= MaxChoices) return values;
                }
            }
            return values;
        }

        private static IEnumerable<string> Choices(string form)
        {
            if (!form.Contains("/")) return new[] { form };
            string[] parts = Joint.Split(form);
            if (parts.Any(string.IsNullOrEmpty) || parts.Length > 12) return new string[0];
            // In "trick sb into sth / doing sth" the right branch repeats the object.
            if (parts.Length == 2 && parts[0].EndsWith(" sth", StringComparison.Ordinal)
                && parts[1] == "doing sth")
                return new[] { parts[0], parts[0].Substring(0, parts[0].Length - 3) + parts[1] };
            // Two complete, spaced alternatives (e.g. "simply put / to put it simply").
            // Verbs sharing a subject and object still form one local choice.
            if (parts.Length == 2 && parts[0].Contains(" ") && parts[1].Contains(" ")
                && form.Contains(" / ") && !parts[0].EndsWith("s", StringComparison.Ordinal)
                && !parts[0].EndsWith(" a chance", StringComparison.Ordinal))
                return parts;
            List<string> choices = new List<string> { "" };
            foreach (string token in Joint.Replace(form, "/").Split(' '))
            {
                string[] variants = token.Split('/');
                choices = (from prefix in choices from variant in variants
                    select prefix.Length == 0 ? variant : prefix + " " + variant).Take(MaxChoices).ToList();
            }
            return choices;
        }

        public static bool Matches(string input, IEnumerable<string> choices)
        {
            if (string.IsNullOrWhiteSpace(input) || input.Length > MaxLength) return false;
            string actual = Typography(input);
            if (actual.Length == 0) return false;
            string[] entered = actual.Split(' ');
            foreach (string variant in choices)
            {
                string phrase = Typography(variant);
                if (phrase == actual) return true;
                if (phrase.IndexOfAny(new[] { '(', ')', '/' }) >= 0) continue;
                string[] required = phrase.Split(' ');
                // Omitting a dictionary object must not make a single verb a complete answer.
                int fixedTokens = required.Count(t => !OptionalObject(t));
                if (entered.Length > required.Length || entered.Length < fixedTokens) continue;
                HashSet<int> positions = new HashSet<int> { 0 };
                foreach (string token in required)
                {
                    if (positions.Count == 0) break;
                    HashSet<int> next = new HashSet<int>();
                    foreach (int pos in positions)
                    {
                        if (fixedTokens >= 2 && OptionalObject(token)) next.Add(pos);
                        if (pos < entered.Length && AcceptToken(token, entered[pos])) next.Add(pos + 1);
                    }
                    positions = next;
                }
                if (positions.Contains(entered.Length)) return true;
            }
            return false;
        }

        private static bool OptionalObject(string token)
        {
            return token == "sb" || token == "sth" || token == "…";
        }

        private static bool AcceptToken(string expected, string typed)
        {
            if (expected == typed) return true;
            if (expected == "sb") return People.Contains(typed);
            if (expected == "sth") return Things.Contains(typed);
            if (expected == "sb's" || expected == "one's") return Owners.Contains(typed);
            if (expected == "oneself") return Selves.Contains(typed);
            if (expected == "…") return Things.Contains(typed) || People.Contains(typed);
            return false;
        }
    }
}
