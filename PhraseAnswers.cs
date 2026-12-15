using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EnglishDictationTool
{
    // The dictionary is a pattern. Learner input is always a complete answer,
    // never another pattern that can introduce alternatives or remove words.
    internal static class PhraseAnswers
    {
        private const int MaxLength = 512;
        private const int MaxChoices = 96;
        private static readonly Regex Parentheses = new Regex(@"\(([^()]*)\)");
        private static readonly Regex Gaps = new Regex(@"\s+");
        private static readonly Regex Joint = new Regex(@"\s*/\s*");
        private static readonly Regex Dashes = new Regex(@"(?<=\w)\s*[‐‑‒–—-]\s*(?=\w)");
        private static readonly Regex Ellipsis = new Regex(@"(?:[⋯…]+|\.{3,}|[·•]{3,})");
        private static readonly Regex Person = new Regex(@"\b(?:s\.?b|s\.o)\.?(?=\s*'\s*s\b|\s|$|/|\))");
        private static readonly Regex Thing = new Regex(@"\bs\.?t\.?h\.?(?=\s*'\s*s\b|\s|$|/|\))");
        private static readonly Regex Possessive = new Regex(@"\b(sb|sth|one|someone|somebody)\s*'\s*s\b");
        private static readonly Regex InlineSlot = new Regex(@"(?<=\w)[(（](?:sb\.?|sth\.?|oneself)[)）](?=\w)");
        private static readonly Regex Initial = new Regex(@"(?<!\w)([a-z])\.(?=(?:[a-z]\.)|\s+[a-z])");
        private static readonly Regex ShortBe = new Regex(@"\b(?:(i)'m|(we|you|they)'re|(he|she|it)'s)\b");
        private static readonly string[] People = { "sb", "somebody", "someone", "me", "you", "him", "her", "us", "them" };
        private static readonly string[] Things = { "sth", "something", "it", "this", "that", "them", "these", "those" };
        private static readonly string[] Owners = { "one's", "ones", "sb's", "sbs", "somebody's",
            "someone's", "my", "your", "his", "her", "its", "our", "their" };
        private static readonly string[] Selves = { "oneself", "myself", "yourself", "yourselves",
            "himself", "herself", "itself", "ourselves", "themselves" };
        private static readonly HashSet<string> Particles = new HashSet<string>(
            ("about above across after against along among around as at away back before behind below beside between " +
             "beyond by down for from in into of off on onto out over round through throughout to towards under " +
             "up upon with without").Split(' '), StringComparer.Ordinal);

        // Also used for cloze grading. Never expand contractions, notation, slots
        // or inflections here: a cloze must retain the actual hidden wording.
        public static string Typography(string raw)
        {
            string text = StudyStore.NormalizeAnswer(raw);
            if (text.Length > MaxLength || text.All(c => c == ' ' || c < 128 && char.IsLetterOrDigit(c))) return text;
            StringBuilder b = new StringBuilder(text.Length);
            foreach (char c in text)
                b.Append(c >= '\uff01' && c <= '\uff5e' ? (char)(c - 0xfee0) : c);
            text = b.ToString().ToLowerInvariant().Replace('’', '\'').Replace('‘', '\'')
                .Replace('ʼ', '\'').Replace('“', '"').Replace('”', '"');
            text = Ellipsis.Replace(text, " … ");
            text = TrimEnd(text);
            if (text.Length >= 2 && (text[0] == '"' || text[0] == '\'') && text[0] == text[text.Length - 1])
                text = TrimEnd(text.Substring(1, text.Length - 2));
            return Gaps.Replace(Dashes.Replace(text, " "), " ").Trim();
        }

        private static string TrimEnd(string text)
        {
            return text.Trim().TrimEnd('.', '?', '!', ',', '。', '，', ';', ':', '、').Trim();
        }

        // These substitutions belong only to ordinary phrase answers.
        private static string Notation(string text)
        {
            if (text.IndexOf('.') >= 0)
            {
                text = Thing.Replace(Person.Replace(text, "sb"), "sth");
                if (text.IndexOf('.') >= 0) text = Gaps.Replace(Initial.Replace(text, "$1 "), " ").Trim();
            }
            if (text.IndexOf('\'') >= 0) text = Possessive.Replace(text, "$1's");
            return text.IndexOf('/') < 0 ? text : Joint.Replace(text, " / ").Trim();
        }

        public static bool IsPhrase(string original)
        {
            if (string.IsNullOrEmpty(original) || original.Length > MaxLength) return false;
            string text = StudyStore.NormalizeAnswer(original).Replace('／', '/');
            // A space on either side of the slash in "colour / color" does not
            // turn a pair of dictionary spellings into a multiword expression.
            if (text.IndexOf('/') >= 0) text = Joint.Replace(text, "/");
            if (text.IndexOf(' ') >= 0 || InlineSlot.IsMatch(text)) return true;
            return Ellipsis.IsMatch(text) && Ellipsis.Replace(text, " ").Trim().Contains(" ");
        }

        public static List<string> Expand(string original)
        {
            string literal = StudyStore.NormalizeAnswer(original);
            var values = new List<string>();
            if (literal.Length == 0) return values;
            values.Add(literal);
            if (original.Length > MaxLength) return values;
            if (!IsPhrase(literal))
            {
                // The separate opt-in for single words permits slash variants,
                // not arbitrary punctuation, missing hyphens, or optional letters.
                string[] spellings = Joint.Split(literal.Replace('／', '/'));
                if (spellings.Length > 1 && spellings.Length <= 12 && spellings.All(x => x.Length != 0))
                    values.AddRange(spellings.Distinct());
                return values;
            }

            string pattern = Notation(Typography(literal));
            MatchCollection optional = Parentheses.Matches(pattern);
            if (optional.Count > 6 || optional.Count != pattern.Count(c => c == '(')
                || optional.Count != pattern.Count(c => c == ')') || pattern.Count(c => c == '/') > 11)
                return values;

            // Expand branches inside each optional group first so a slash cannot
            // consume the prefix or suffix outside that group. Attached suffixes
            // such as water(s) stay attached, while a slot like put(sth.)on
            // denotes a word boundary even when the book omitted the spaces.
            var forms = new List<string> { "" };
            int start = 0;
            foreach (Match m in optional)
            {
                string prefix = pattern.Substring(start, m.Index - start);
                string inner = m.Groups[1].Value.Trim();
                bool split = Slot(inner) || inner == "oneself" || inner == "one's" || inner == "sb's"
                    || inner.Contains(" ");
                string pad = split ? " " : "";
                var variants = Choices(inner, true).Select(x => pad + x + pad).ToList();
                if (variants.Count == 0) return values;
                variants.Insert(0, pad);
                forms = (from form in forms from value in variants
                    select form + prefix + value).Take(MaxChoices).ToList();
                start = m.Index + m.Length;
            }
            string tail = pattern.Substring(start);
            var seen = new HashSet<string>(values, StringComparer.Ordinal);
            foreach (string form in forms)
            {
                string compact = Gaps.Replace(form + tail, " ").Trim();
                foreach (string choice in Choices(compact, false))
                {
                    if (choice.Any(char.IsLetterOrDigit) && seen.Add(choice)) values.Add(choice);
                    if (values.Count >= MaxChoices) return values;
                }
            }
            return values;
        }

        private static IEnumerable<string> Choices(string form, bool scoped)
        {
            if (form.Length == 0) return new string[0];
            if (!form.Contains("/")) return new[] { form };
            string[] parts = Joint.Split(form);
            if (parts.Any(string.IsNullOrEmpty) || parts.Length > 12) return new string[0];
            string[][] branches = parts.Select(x => x.Split(' ')).ToArray();
            if (branches.Length == 2)
            {
                string[] left = branches[0], right = branches[1];
                // A final object and a gerund/infinitive with that same object
                // are alternative complements of the *same* preceding phrase.
                if (Slot(left.Last()) && left.Last() == right.Last())
                {
                    int lhs = ComplementSize(left), rhs = ComplementSize(right);
                    if (rhs == right.Length && (lhs > 1 || rhs > 1) && left.Length > lhs)
                        return new[] { parts[0], string.Join(" ", left.Take(left.Length - lhs)) + " " + parts[1] };
                }
            }
            if (branches.All(x => x.Length > 1) && (scoped || CompleteAlternatives(branches)))
            {
                // Parallel prepositional complements after a shared copula:
                // "be afraid of / proud of" keeps "be" on the second branch.
                if (branches[0][0] == "be" && branches.All(x => x.Last() == branches[0].Last()
                    && Particles.Contains(x.Last())))
                    for (int i = 1; i < parts.Length; i++)
                        if (branches[i][0] != "be") parts[i] = "be " + parts[i];
                return parts;
            }

            // Default to a local choice and keep both shared sides. This covers
            // multiple independent choices, regardless of the final letter of
            // either word or spaces around the slash.
            var choices = new List<string> { "" };
            foreach (string token in Joint.Replace(form, "/").Split(' '))
            {
                string[] variants = token.Split('/');
                // Multiple explicit possessives indicate a variable owner.
                // A fixed expression such as "in my book" stays fixed.
                if (variants.Length > 1 && variants.Distinct().Count(x => Owners.Contains(x)) >= 2)
                    variants = variants.Concat(new[] { "one's" }).Distinct().ToArray();
                choices = (from prefix in choices from variant in variants
                    select prefix.Length == 0 ? variant : prefix + " " + variant).Take(MaxChoices).ToList();
            }
            return choices;
        }

        private static int ComplementSize(string[] words)
        {
            if (words.Length >= 3 && words[words.Length - 3] == "to" && words[words.Length - 2] == "do") return 3;
            if (words.Length >= 2 && words[words.Length - 2] == "doing") return 2;
            return 1;
        }

        private static bool CompleteAlternatives(string[][] branches)
        {
            // Evidence for independent phrases: the same opening word, reordered
            // content ("simply put / to put it simply"), or two phrasal verbs
            // ending in particles ("look after / care for"). No guess from "-s".
            string[] first = branches[0];
            if (branches.All(x => x[0] == first[0])) return true;
            if (branches.Skip(1).All(x => x.Intersect(first).Count(t => !Slot(t)
                && t != "the" && t != "a" && t != "an" && !Particles.Contains(t)) >= 2)) return true;
            return branches.All(x =>
            {
                int end = x.Length - 1;
                if (Slot(x[end])) end -= ComplementSize(x);
                return end > 0 && Particles.Contains(x[end]) && !Particles.Contains(x[0]);
            });
        }

        private static string WithSubject(string text)
        {
            if (!text.Contains("'")) return text;
            return ShortBe.Replace(text, m => m.Groups[1].Success ? "i am" :
                m.Groups[2].Success ? m.Groups[2].Value + " are" : m.Groups[3].Value + " is");
        }

        public static bool Matches(string input, IEnumerable<string> choices)
        {
            if (choices == null || string.IsNullOrWhiteSpace(input) || input.Length > MaxLength) return false;
            string actual = WithSubject(Notation(Typography(input)));
            if (actual.Length == 0 || !actual.Any(char.IsLetterOrDigit)) return false;
            string[] entered = actual.Split(' ');
            foreach (string variant in choices)
            {
                if (string.IsNullOrWhiteSpace(variant) || variant.Length > MaxLength) continue;
                string phrase = WithSubject(Notation(Typography(variant)));
                if (phrase == actual) return true;
                if (phrase.IndexOfAny(new[] { '(', ')', '/' }) >= 0) continue;
                if (MatchTokens(entered, phrase.Split(' '))) return true;
            }
            return false;
        }

        // positions[n] means that the pattern so far can consume exactly n
        // input words. Update backwards so one slot cannot consume two words.
        private static bool MatchTokens(string[] entered, string[] required)
        {
            int fixedTokens = required.Count(t => !Slot(t));
            if (entered.Length > required.Length || entered.Length < fixedTokens) return false;
            var positions = new bool[entered.Length + 1];
            positions[0] = true;
            for (int i = 0; i < required.Length; i++)
            {
                string token = required[i];
                string verb = i + 1 < required.Length ? required[i + 1] : "";
                bool subject = (token == "sb" || token == "sth")
                    && (verb == "is" || verb == "was" || verb == "does" || verb == "has");
                // Dropping dictionary objects must not leave just one verb, or
                // a clause without the subject of a finite verb.
                bool skip = fixedTokens >= 2 && Slot(token) && !subject && (token == "…" || i != 0);
                bool matched = false;
                for (int p = Math.Min(i, entered.Length); p >= 0; p--)
                {
                    if (!positions[p]) continue;
                    positions[p] = skip;
                    if (subject)
                    {
                        if (p + 1 >= entered.Length || !SubjectPair(token, verb, entered[p], entered[p + 1])) continue;
                        positions[p + 2] = true;
                    }
                    else
                    {
                        if (p >= entered.Length || !AcceptToken(token, entered[p])) continue;
                        positions[p + 1] = true;
                    }
                    matched = true;
                }
                if (!matched && !skip) return false;
                if (subject) i++;
            }
            return positions[entered.Length];
        }

        private static bool SubjectPair(string slot, string verb, string subject, string actual)
        {
            bool person = slot == "sb";
            bool singular = person ? subject == "sb" || subject == "someone" || subject == "somebody"
                || subject == "he" || subject == "she"
                : subject == "sth" || subject == "something" || subject == "it" || subject == "this" || subject == "that";
            if (singular) return actual == verb;
            bool first = person && subject == "i";
            bool plural = subject == "they" || (person ? subject == "we" || subject == "you"
                : subject == "these" || subject == "those");
            if (!first && !plural) return false;
            return actual == (verb == "is" ? (first ? "am" : "are") : verb == "was" ? (first ? "was" : "were")
                : verb == "has" ? "have" : "do");
        }

        private static bool Slot(string token)
        {
            return token == "sb" || token == "sth" || token == "…";
        }

        private static bool AcceptToken(string expected, string typed)
        {
            if (expected == typed) return true;
            if (expected == "sb") return typed == "…" || People.Contains(typed);
            if (expected == "sth") return typed == "…" || Things.Contains(typed);
            if (expected == "sb's" || expected == "one's") return Owners.Contains(typed);
            if (expected == "sth's") return typed == "its" || typed == "their" || typed == "something's";
            if (expected == "oneself") return Selves.Contains(typed);
            if (expected == "…") return Things.Contains(typed) || People.Contains(typed);
            return false;
        }
    }
}
