using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace EnglishDictationTool
{
    internal static class Theme
    {
        public static Color Background { get { return UiPalette.Current.Background; } }
        public static Color Surface { get { return UiPalette.Current.Surface; } }
        public static Color SurfaceRaised { get { return UiPalette.Current.Raised; } }
        public static Color Border { get { return UiPalette.Current.Border; } }
        public static Color Text { get { return UiPalette.Current.Text; } }
        public static Color MutedText { get { return UiPalette.Current.Muted; } }
        public static readonly Color Error = Color.FromArgb(255, 82, 82);
        public static readonly Color Correct = Color.FromArgb(70, 210, 105);
        // Answer meaning stays stable when the user changes the UI accent.
        internal static Color AnswerColor(bool correct, bool light = false)
        {
            if (light) return correct ? Color.FromArgb(6, 105, 58) : Color.FromArgb(174, 27, 54);
            return correct ? Color.FromArgb(100, 231, 159) : Color.FromArgb(255, 128, 137);
        }

        public static readonly Font UiFont = new Font("Segoe UI", 10.0f, FontStyle.Regular);
        public static readonly Font LogFont = new Font("Segoe UI", 12.0f, FontStyle.Regular);

        public static void Apply(Control root)
        {
            bool modern = root is ModernButton || root is ModernCard
                || root is ModernTabControl
                || root is ModernGroupBox || root is ModernMetric
                || root is ModernListView;
            if (!modern)
            {
                bool inCard = false;
                for (Control parent = root.Parent; parent != null; parent = parent.Parent)
                    if (parent is ModernCard || parent is ModernGroupBox)
                    { inCard = true; break; }
                root.BackColor = inCard ? ModernUI.Card : Background;
                root.ForeColor = Text;
                root.Font = UiFont;
            }
            else if (root is ModernGroupBox) root.BackColor = ModernUI.Card;

            // Native numeric editors own their borderless child text box.
            if (!(root is NumericUpDown))
                foreach (Control child in root.Controls) Apply(child);

            if (modern) return;

            Button button = root as Button;
            if (button != null)
            {
                button.BackColor = Surface;
                button.ForeColor = Text;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Border;
                button.FlatAppearance.MouseOverBackColor = UiPalette.Current.Hover;
                button.FlatAppearance.MouseDownBackColor = SurfaceRaised;
            }

            TextBox textBox = root as TextBox;
            if (textBox != null)
            {
                textBox.BackColor = Surface;
                textBox.ForeColor = Text;
                textBox.BorderStyle = BorderStyle.FixedSingle;
            }

            RichTextBox richTextBox = root as RichTextBox;
            if (richTextBox != null)
            {
                richTextBox.BackColor = Background;
                richTextBox.ForeColor = Text;
                richTextBox.BorderStyle = BorderStyle.FixedSingle;
            }

            CheckedListBox checkedList = root as CheckedListBox;
            if (checkedList != null)
            {
                checkedList.BackColor = Surface;
                checkedList.ForeColor = Text;
                checkedList.BorderStyle = BorderStyle.FixedSingle;
            }

            GroupBox groupBox = root as GroupBox;
            if (groupBox != null)
            {
                groupBox.BackColor = Background;
                groupBox.ForeColor = Text;
            }

            ComboBox comboBox = root as ComboBox;
            if (comboBox != null)
            {
                comboBox.BackColor = Surface;
                comboBox.ForeColor = Text;
                comboBox.FlatStyle = FlatStyle.Flat;
            }

            NumericUpDown number = root as NumericUpDown;
            if (number != null)
            {
                number.BackColor = Surface;
                number.ForeColor = Text;
            }
        }
    }

    internal sealed class WordEntry : IEquatable<WordEntry>
    {
        public string english { get; set; }
        public string chinese { get; set; }
        public string examples { get; set; }
        public string partOfSpeech { get; set; }

        public WordEntry()
        {
            english = string.Empty;
            chinese = string.Empty;
            examples = string.Empty;
            partOfSpeech = string.Empty;
        }

        public bool Equals(WordEntry other)
        {
            if (ReferenceEquals(other, null)) return false;
            return string.Equals(english, other.english, StringComparison.Ordinal)
                && string.Equals(chinese, other.chinese, StringComparison.Ordinal)
                && string.Equals(examples, other.examples, StringComparison.Ordinal)
                && string.Equals(partOfSpeech, other.partOfSpeech, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as WordEntry);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + (english ?? string.Empty).GetHashCode();
                hash = hash * 31 + (chinese ?? string.Empty).GetHashCode();
                hash = hash * 31 + (examples ?? string.Empty).GetHashCode();
                hash = hash * 31 + (partOfSpeech ?? string.Empty).GetHashCode();
                return hash;
            }
        }
    }

    internal static class PartOfSpeech
    {
        private static readonly string[] DisplayOrder =
        {
            "n.", "v.", "adj.", "adv.", "pron.", "prep.", "conj.",
            "interj.", "det.", "num.", "abbr."
        };

        private static readonly Regex LeadingTag = new Regex(
            @"^\s*(?:\d+\)\s*)?(?<tag>noun|verb|adjective|adverb|pronoun|preposition|conjunction|interjection|determiner|number|numeral|abbreviation|n\.|v\.|vt\.|vi\.|adj\.|a\.|adv\.|pron\.|prep\.|conj\.|interj\.|det\.|num\.|abbr\.)\s*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

        public static bool IsPhrase(string english)
        {
            return Regex.IsMatch(DataLoader.Sanitize(english), @"\s");
        }

        public static string Normalize(string raw)
        {
            HashSet<string> tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string value in Regex.Split((raw ?? string.Empty).ToLowerInvariant(), @"[/,;|\s]+"))
            {
                string token = Regex.Replace(value, @":\d+(?:\.\d+)?$", string.Empty)
                    .Trim().TrimEnd('.');
                string normalized = NormalizeToken(token);
                if (normalized.Length > 0) tags.Add(normalized);
            }
            return string.Join("/", DisplayOrder.Where(tags.Contains));
        }

        public static string Merge(params string[] values)
        {
            return Normalize(string.Join("/", values == null ? new string[0] : values));
        }

        public static string SelectForDefinition(string english, string chinese, string fallback)
        {
            if (IsPhrase(english)) return string.Empty;
            string explicitTags = ExtractLeading(chinese);
            if (explicitTags.Length > 0) return explicitTags;

            string source = chinese ?? string.Empty;
            if (Regex.IsMatch(source, @"(?i)\[(?:C|U)(?:\s*[,\]]|\s)")) return "n.";
            if (Regex.IsMatch(source, @"(?i)\((?:only|usu\.|usually|not)\s+before\s+noun\)"))
                return "adj.";

            string normalizedFallback = Normalize(fallback);
            if (Regex.IsMatch(DataLoader.Sanitize(english), @"(?i)ly$")
                && Contains(normalizedFallback, "adv.")) return "adv.";
            if (normalizedFallback.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Length <= 1)
                return normalizedFallback;

            string gloss = Regex.Replace(source, @"^\s*\d+\)\s*", string.Empty).Trim();
            if (Contains(normalizedFallback, "adv.") && Regex.IsMatch(gloss,
                @"(?i)^(?:in\s+(?:a|an|the)\s+.+?way\b|used\s+when\b|according\s+to\b|wrongly\b)"))
                return "adv.";
            if (Contains(normalizedFallback, "adj.") && Regex.IsMatch(gloss,
                @"(?i)^(?:able\b|based\b|belonging\b|connected\b|consisting\b|containing\b|done\b|existing\b|expected\b|feeling\b|full\b|having\b|involving\b|lasting\b|likely\b|made\b|making\b|not\b|relating\b|shared\b|showing\b|similar\b|suitable\b|used\b|wrong\b)"))
                return "adj.";
            if (Contains(normalizedFallback, "n.") && Regex.IsMatch(gloss,
                @"(?i)^(?:a|an|the|one|someone|somebody|something)\b")) return "n.";
            return normalizedFallback;
        }

        internal static string Definition(WordEntry word)
        {
            // Old saved sessions can still contain the shifted columns. Display their original
            // definition without rewriting the saved question, notebook entry or key.
            string definition = word.chinese ?? string.Empty;
            if (((definition == "etc." && (word.english == "cheat death / fate"
                || word.english == "rise to prominence / fame / power"))
                || (definition == "/meɪn/" && word.english == "Maine"))
                && !string.IsNullOrEmpty(word.examples) && !word.examples.Contains("[[")
                && Regex.IsMatch(word.examples, @"[\u4e00-\u9fff]"))
                return word.examples;
            return definition;
        }

        public static string DisplayChinese(WordEntry word)
        {
            if (word == null) return string.Empty;
            string chinese = Definition(word);
            if (IsPhrase(word.english)) return chinese;
            string part = Normalize(word.partOfSpeech);
            if (part.Length == 0) part = ExtractLeading(chinese);
            Match existing = LeadingTag.Match(chinese);
            bool beginsWithTag = existing.Success
                && string.IsNullOrWhiteSpace(chinese.Substring(0, existing.Index));
            if (part.Length == 0 || beginsWithTag) return chinese;
            return part + " " + chinese;
        }

        public static string DisplayPrefix(WordEntry word)
        {
            if (word == null || IsPhrase(word.english)) return string.Empty;
            string part = Normalize(word.partOfSpeech);
            return part.Length > 0 ? part : ExtractLeading(word.chinese);
        }

        public static bool HasLeadingTag(string text)
        {
            string value = text ?? string.Empty;
            Match existing = LeadingTag.Match(value);
            return existing.Success && string.IsNullOrWhiteSpace(value.Substring(0, existing.Index));
        }

        private static string ExtractLeading(string text)
        {
            List<string> tags = new List<string>();
            foreach (Match match in LeadingTag.Matches(text ?? string.Empty))
            {
                string normalized = NormalizeToken(match.Groups["tag"].Value);
                if (normalized.Length > 0) tags.Add(normalized);
            }
            return Normalize(string.Join("/", tags));
        }

        private static bool Contains(string normalized, string tag)
        {
            return (normalized ?? string.Empty).Split('/').Contains(tag);
        }

        private static string NormalizeToken(string token)
        {
            switch ((token ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant())
            {
                case "n": case "noun": return "n.";
                case "v": case "verb": case "vt": case "vi": return "v.";
                case "a": case "s": case "adj": case "adjective": return "adj.";
                case "r": case "ad": case "adv": case "adverb": return "adv.";
                case "pron": case "pronoun": return "pron.";
                case "prep": case "preposition": return "prep.";
                case "conj": case "conjunction": return "conj.";
                case "interj": case "interjection": return "interj.";
                case "det": case "determiner": case "article": case "art": return "det.";
                case "num": case "number": case "numeral": return "num.";
                case "abbr": case "abbreviation": return "abbr.";
                default: return string.Empty;
            }
        }
    }

    internal sealed class ExampleQuestion
    {
        public string prompt { get; set; }
        public string answer { get; set; }
        public List<string> answers { get; set; }

        public string Render(bool showFirstLetter)
        {
            string blank = "________";
            if (showFirstLetter && !string.IsNullOrWhiteSpace(answer))
            {
                string first = answer.Trim().Substring(0, 1);
                blank = first + "_______";
            }
            return (prompt ?? string.Empty).Replace("________", blank);
        }
    }

    internal static class ExampleRevealFlow
    {
        public static int LastRevealStage(bool firstLetterEnabled)
        {
            return firstLetterEnabled ? 2 : 1;
        }

        public static int NextStage(int current, bool firstLetterEnabled)
        {
            return Math.Min(LastRevealStage(firstLetterEnabled), Math.Max(0, current) + 1);
        }

        public static bool ShowsFirstLetter(int stage, bool firstLetterEnabled)
        {
            return firstLetterEnabled && stage >= 1;
        }

        public static bool ShowsMeaning(int stage, bool firstLetterEnabled)
        {
            return stage >= LastRevealStage(firstLetterEnabled);
        }

        public static bool ReadyToSubmit(int stage, bool firstLetterEnabled)
        {
            return stage >= LastRevealStage(firstLetterEnabled);
        }

        public static bool HasTypedAnswer(string input)
        {
            return !string.IsNullOrWhiteSpace(input);
        }
    }

    internal static class ExampleCloze
    {
        private static readonly Regex Marker = new Regex(@"\[\[(.*?)\]\]",
            RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex EnglishToken = new Regex(@"[A-Za-z]+(?:'[A-Za-z]+)?",
            RegexOptions.Compiled);

        public static List<ExampleQuestion> Questions(WordEntry word)
        {
            List<ExampleQuestion> result = new List<ExampleQuestion>();
            if (word == null || string.IsNullOrWhiteSpace(word.examples)) return result;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in word.examples.Split(new[] { '；' }, StringSplitOptions.RemoveEmptyEntries))
            {
                ExampleQuestion question = Create(word, raw.Trim());
                if (question == null) continue;
                string key = DataLoader.Sanitize(question.prompt) + "\u001f"
                    + DataLoader.Sanitize(question.answer);
                if (seen.Add(key)) result.Add(question);
            }
            return result;
        }

        // A task must survive for every eligible word even when its example
        // column is empty, unmarked, or contains no usable cloze.
        internal static bool NeedsSpelling(bool example, bool dictation, bool spelling, int clozes)
        {
            return example && !dictation && !spelling && clozes == 0;
        }

        public static ExampleQuestion First(WordEntry word)
        {
            return Questions(word).FirstOrDefault();
        }

        public static string PlainText(string sentence)
        {
            return Marker.Replace(sentence ?? string.Empty, "$1");
        }

        public static string HighlightedExamples(WordEntry word)
        {
            if (word == null || string.IsNullOrWhiteSpace(word.examples)) return "该单词暂时没有例句";
            return string.Join("\n", word.examples.Split(new[] { '；' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(raw => {
                    MatchCollection marks = Marker.Matches(raw);
                    if (marks.Count > 0)
                    {
                        List<string> tokens = Tokens(GameEngine.CleanEnglish(word));
                        return Marker.Replace(raw.Trim(), match => marks.Count == 1 || IsRelated(match.Groups[1].Value, tokens)
                            ? "[[" + match.Groups[1].Value + "]]" : match.Groups[1].Value);
                    }
                    string plain = PlainText(raw.Trim());
                    string head = GameEngine.CleanEnglish(word);
                    return string.IsNullOrWhiteSpace(head) ? plain : Regex.Replace(plain,
                        @"(?<![A-Za-z])" + Regex.Escape(head) + @"(?![A-Za-z])", "[[$0]]", RegexOptions.IgnoreCase);
                }));
        }

        private static ExampleQuestion Create(WordEntry word, string sentence)
        {
            MatchCollection all = Marker.Matches(sentence ?? string.Empty);
            if (all.Count == 0) return null;
            List<Match> selected = new List<Match>();
            if (all.Count == 1)
            {
                selected.Add(all[0]);
            }
            else
            {
                List<string> headTokens = Tokens(GameEngine.CleanEnglish(word));
                List<Match> related = all.Cast<Match>()
                    .Where(match => IsRelated(match.Groups[1].Value, headTokens)).ToList();
                if (related.Count == 0) return null;
                if (headTokens.Count <= 1)
                {
                    selected.Add(related[0]);
                }
                else
                {
                    Match wholePhrase = related.FirstOrDefault(match =>
                        Tokens(match.Groups[1].Value).Count > 1);
                    if (wholePhrase != null) selected.Add(wholePhrase);
                    else selected.AddRange(related);
                }
            }

            Match first = selected.First();
            Match last = selected.Last();
            int start = first.Index;
            int end = last.Index + last.Length;
            string answer = PlainText(sentence.Substring(start, end - start)).Trim();
            if (answer.Length == 0) return null;
            string prompt = PlainText(sentence.Substring(0, start)) + "________"
                + PlainText(sentence.Substring(end));
            return new ExampleQuestion
            {
                prompt = prompt,
                answer = answer,
                answers = new List<string> { answer }
            };
        }

        private static bool IsRelated(string marked, List<string> headTokens)
        {
            if (headTokens.Count == 0) return false;
            foreach (string markedToken in Tokens(marked))
                if (headTokens.Any(head => SameWordFamily(head, markedToken))) return true;
            return false;
        }

        private static List<string> Tokens(string text)
        {
            return EnglishToken.Matches(text ?? string.Empty).Cast<Match>()
                .Select(match => match.Value.ToLowerInvariant()).ToList();
        }

        private static bool SameWordFamily(string lemma, string form)
        {
            if (lemma == form) return true;
            Dictionary<string, string[]> irregular = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "be", new[] { "am", "is", "are", "was", "were", "been", "being" } },
                { "do", new[] { "does", "did", "done", "doing" } },
                { "go", new[] { "goes", "went", "gone", "going" } },
                { "come", new[] { "comes", "came", "coming" } },
                { "get", new[] { "gets", "got", "gotten", "getting" } },
                { "have", new[] { "has", "had", "having" } },
                { "make", new[] { "makes", "made", "making" } },
                { "run", new[] { "runs", "ran", "running" } },
                { "speak", new[] { "speaks", "spoke", "spoken", "speaking" } },
                { "take", new[] { "takes", "took", "taken", "taking" } },
                { "teach", new[] { "teaches", "taught", "teaching" } },
                { "write", new[] { "writes", "wrote", "written", "writing" } }
            };
            string[] forms;
            if (irregular.TryGetValue(lemma, out forms) && forms.Contains(form)) return true;
            HashSet<string> regular = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                lemma + "s", lemma + "es", lemma + "ed", lemma + "ing"
            };
            if (lemma.EndsWith("e", StringComparison.OrdinalIgnoreCase) && lemma.Length > 1)
            {
                regular.Add(lemma + "d");
                regular.Add(lemma.Substring(0, lemma.Length - 1) + "ing");
            }
            if (lemma.EndsWith("y", StringComparison.OrdinalIgnoreCase) && lemma.Length > 1)
            {
                regular.Add(lemma.Substring(0, lemma.Length - 1) + "ies");
                regular.Add(lemma.Substring(0, lemma.Length - 1) + "ied");
            }
            if (lemma.Length >= 3 && !"aeiou".Contains(lemma[lemma.Length - 1])
                && "aeiou".Contains(lemma[lemma.Length - 2]))
            {
                regular.Add(lemma + lemma[lemma.Length - 1] + "ing");
                regular.Add(lemma + lemma[lemma.Length - 1] + "ed");
            }
            return regular.Contains(form);
        }
    }

    internal static class AppPaths
    {
        // The restore helper is a copy launched by BackupService from a
        // fixed subdirectory. It must not accept a launcher root or search
        // for the nearest installation when invoked from an arbitrary path.
        internal static string PreviewRestoreRoot(string executable)
        {
            var file = new FileInfo(executable);
            var helper = file.Directory;
            if (!string.Equals(file.Name, "main.restore.exe", StringComparison.OrdinalIgnoreCase)
                || helper == null || !string.Equals(helper.Name, "restore-helper", StringComparison.OrdinalIgnoreCase)
                || helper.Parent == null || !string.Equals(helper.Parent.Name, "backups", StringComparison.OrdinalIgnoreCase)
                || helper.Parent.Parent == null)
                throw new InvalidOperationException("体验版恢复助手所在目录无效。");
            string parent = helper.Parent.Parent.FullName;
            if (!File.Exists(Path.Combine(parent, "isolated-build.txt"))
                || (helper.Attributes & FileAttributes.ReparsePoint) != 0
                || (helper.Parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("未找到对应的独立体验版，已停止恢复。");
            return parent;
        }

        public static string FindProjectRoot()
        {
            string isolated = AppDomain.CurrentDomain.BaseDirectory;
            // Never walk up to another installation or follow a launcher's
            // project-root override when the preview is moved on its own.
            if (UpdateService.IsolatedPreview)
            {
                if (!File.Exists(Path.Combine(isolated, "isolated-build.txt")))
                    throw new InvalidOperationException("体验版缺少独立存档标记。请从完整的体验版文件夹启动。");
                return isolated;
            }
            if (File.Exists(Path.Combine(isolated, "isolated-build.txt"))
                || (Directory.Exists(Path.Combine(isolated, "data"))
                    && File.Exists(Path.Combine(isolated, "backups", "restore-pending.json")))) return isolated;
            string configured = Environment.GetEnvironmentVariable("ENGLISH_DICTATION_PROJECT_ROOT");
            if (!string.IsNullOrWhiteSpace(configured)
                && Directory.Exists(Path.Combine(configured, "data")))
            {
                return Path.GetFullPath(configured);
            }
            DirectoryInfo current = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 8 && current != null; i++, current = current.Parent)
            {
                string data = Path.Combine(current.FullName, "data");
                if (IsWordDataDirectory(data) || (Directory.Exists(data)
                    && File.Exists(Path.Combine(current.FullName, "backups", "restore-pending.json"))))
                    return current.FullName;
            }

            return AppDomain.CurrentDomain.BaseDirectory;
        }

        private static bool IsWordDataDirectory(string directory)
        {
            if (!Directory.Exists(directory)) return false;
            try
            {
                return Directory.GetDirectories(directory).Any(
                    subdirectory => Directory.GetFiles(subdirectory, "*.csv").Length > 0);
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class NaturalStringComparer : IComparer<string>
    {
        public int Compare(string x, string y)
        {
            string[] left = Regex.Split(x ?? string.Empty, "([0-9]+)");
            string[] right = Regex.Split(y ?? string.Empty, "([0-9]+)");
            int length = Math.Min(left.Length, right.Length);

            for (int i = 0; i < length; i++)
            {
                int leftNumber;
                int rightNumber;
                if (int.TryParse(left[i], out leftNumber) && int.TryParse(right[i], out rightNumber))
                {
                    int numeric = leftNumber.CompareTo(rightNumber);
                    if (numeric != 0) return numeric;
                }
                else
                {
                    int textual = string.Compare(left[i], right[i], StringComparison.CurrentCultureIgnoreCase);
                    if (textual != 0) return textual;
                }
            }

            return left.Length.CompareTo(right.Length);
        }
    }

    internal sealed class DataLoader
    {
        private readonly string dataDirectory;
        private readonly NaturalStringComparer comparer = new NaturalStringComparer();
        private readonly Dictionary<string, string> defaultPartsOfSpeech;

        public string DataDirectory { get { return dataDirectory; } }

        public DataLoader(string directory)
        {
            dataDirectory = directory;
            if (!Directory.Exists(dataDirectory))
            {
                throw new DirectoryNotFoundException("未找到 data 目录：" + dataDirectory);
            }
            defaultPartsOfSpeech = LoadPartOfSpeechMap();
        }

        public List<string> GetAvailableBooks()
        {
            List<string> books = new List<string>();
            foreach (string directory in Directory.GetDirectories(dataDirectory))
            {
                if (Directory.GetFiles(directory, "*.csv").Length > 0)
                {
                    books.Add(Path.GetFileName(directory));
                }
            }
            books.Sort(comparer);
            return books;
        }

        public List<string> GetUnitsForBook(string book)
        {
            string bookPath = Path.Combine(dataDirectory, book ?? string.Empty);
            if (!Directory.Exists(bookPath)) return new List<string>();

            List<string> units = Directory.GetFiles(bookPath, "*.csv")
                .Select(Path.GetFileNameWithoutExtension)
                .ToList();
            units.Sort(comparer);
            return units;
        }

        public List<WordEntry> LoadWordList(string book, IEnumerable<string> units)
        {
            return MergeWordEntries(units.SelectMany(unit => ReadUnitRows(book, unit)));
        }

        // Read each selected CSV once. Free practice merges across all books
        // only after recording the first unit in which each word appeared.
        internal IEnumerable<WordEntry> ReadUnitRows(string book, string unit)
        {
            string file = Path.Combine(dataDirectory, book, unit + ".csv");
            if (!File.Exists(file)) yield break;

            string csv = ReadCsvText(file);
            List<List<string>> rows = ParseCsv(csv);
            if (rows.Count == 0) yield break;

            Dictionary<string, int> headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows[0].Count; i++)
            {
                headers[Sanitize(rows[0][i])] = i;
            }

            int englishIndex;
            int chineseIndex;
            int examplesIndex;
            int partOfSpeechIndex;
            if (!headers.TryGetValue("english", out englishIndex)
                || !headers.TryGetValue("chinese", out chineseIndex))
            {
                yield break;
            }
            bool hasExamples = headers.TryGetValue("examples", out examplesIndex);
            bool hasPartOfSpeech = headers.TryGetValue("part_of_speech", out partOfSpeechIndex)
                || headers.TryGetValue("pos", out partOfSpeechIndex);

            for (int rowIndex = 1; rowIndex < rows.Count; rowIndex++)
            {
                List<string> row = rows[rowIndex];
                string english = Sanitize(GetCell(row, englishIndex));
                if (string.IsNullOrWhiteSpace(english)) continue;
                string chinese = Sanitize(GetCell(row, chineseIndex));
                string examples = hasExamples ? Sanitize(GetCell(row, examplesIndex)) : string.Empty;
                // Three legacy rows in the bundled three-column format have an unquoted extra field.
                // Read the actual translation and original example without editing CSVs or old sessions.
                if (rows[0].Count == 3 && englishIndex == 0 && chineseIndex == 1 && hasExamples
                    && examplesIndex == 2 && !examples.Contains("[[") && Regex.IsMatch(examples, @"[\u4e00-\u9fff]"))
                {
                    if (row.Count == 4 && chinese == "etc." && (english == "cheat death / fate"
                        || english == "rise to prominence / fame / power") && row[3].Contains("[["))
                    {
                        chinese = examples;
                        examples = Sanitize(row[3]);
                    }
                    else if (row.Count == 3 && chinese == "/meɪn/" && english == "Maine")
                    {
                        chinese = examples;
                        examples = string.Empty;
                    }
                }
                string explicitPart = hasPartOfSpeech
                    ? PartOfSpeech.Normalize(GetCell(row, partOfSpeechIndex)) : string.Empty;
                string mappedPart;
                defaultPartsOfSpeech.TryGetValue(Regex.Replace(english, @"\s+", " ").Trim(),
                    out mappedPart);

                yield return new WordEntry
                {
                    english = english,
                    chinese = chinese,
                    examples = examples,
                    partOfSpeech = explicitPart.Length > 0
                        ? (PartOfSpeech.IsPhrase(english) ? string.Empty : explicitPart)
                        : PartOfSpeech.SelectForDefinition(english, chinese, mappedPart)
                };
            }
        }

        public static string WordKey(WordEntry word)
        {
            string english = word == null ? string.Empty : Sanitize(word.english);
            return Regex.Replace(english, @"\s+", " ").Trim().ToLowerInvariant();
        }

        public static List<WordEntry> MergeWordEntries(IEnumerable<WordEntry> words)
        {
            List<WordEntry> merged = new List<WordEntry>();
            Dictionary<string, WordEntry> byEnglish = new Dictionary<string, WordEntry>(
                StringComparer.OrdinalIgnoreCase);
            foreach (WordEntry source in words ?? Enumerable.Empty<WordEntry>())
            {
                string key = WordKey(source);
                if (key.Length == 0) continue;
                WordEntry target;
                if (!byEnglish.TryGetValue(key, out target))
                {
                    target = new WordEntry
                    {
                        english = Sanitize(source.english),
                        chinese = Sanitize(source.chinese),
                        examples = Sanitize(source.examples),
                        partOfSpeech = PartOfSpeech.IsPhrase(source.english) ? string.Empty
                            : PartOfSpeech.Normalize(source.partOfSpeech)
                    };
                    byEnglish[key] = target;
                    merged.Add(target);
                    continue;
                }
                target.chinese = MergeField(target.chinese, source.chinese, "\n");
                target.examples = MergeExamples(target.examples, source.examples);
                target.partOfSpeech = PartOfSpeech.IsPhrase(target.english) ? string.Empty
                    : PartOfSpeech.Merge(target.partOfSpeech, source.partOfSpeech);
            }
            return merged;
        }

        public static WordEntry MergeWordEntry(IEnumerable<WordEntry> words)
        {
            return MergeWordEntries(words).FirstOrDefault();
        }

        private static string MergeField(string current, string incoming, string separator)
        {
            current = Sanitize(current);
            incoming = Sanitize(incoming);
            if (incoming.Length == 0) return current;
            if (current.Length == 0) return incoming;
            if (string.Equals(current, incoming, StringComparison.Ordinal)) return current;
            var seen = new HashSet<string>(current.Split(new[] { separator }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()), StringComparer.Ordinal);
            var parts = incoming.Split(new[] { separator }, StringSplitOptions.RemoveEmptyEntries);
            var additions = parts.Where(x => x.Trim().Length > 0 && seen.Add(x.Trim())).ToArray();
            if (additions.Length == 0) return current;
            // Preserve embedded line endings in quoted CSV cells.
            return current + separator + (additions.Length == parts.Length ? incoming
                : string.Join(separator, additions.Select(x => x.Trim())));
        }

        private static string MergeExamples(string current, string incoming)
        {
            List<string> result = new List<string>();
            foreach (string value in new[] { current, incoming })
                foreach (string example in Sanitize(value).Split(new[] { '；' },
                    StringSplitOptions.RemoveEmptyEntries))
                {
                    string cleaned = example.Trim();
                    if (cleaned.Length > 0 && !result.Contains(cleaned)) result.Add(cleaned);
                }
            return string.Join("；", result);
        }

        private Dictionary<string, string> LoadPartOfSpeechMap()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            string file = Path.Combine(dataDirectory, "parts_of_speech.csv");
            if (!File.Exists(file)) return result;
            List<List<string>> rows = ParseCsv(ReadCsvText(file));
            if (rows.Count == 0) return result;
            Dictionary<string, int> headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < rows[0].Count; index++)
                headers[Sanitize(rows[0][index])] = index;
            int englishIndex;
            int partIndex;
            if (!headers.TryGetValue("english", out englishIndex)
                || (!headers.TryGetValue("part_of_speech", out partIndex)
                    && !headers.TryGetValue("pos", out partIndex))) return result;
            foreach (List<string> row in rows.Skip(1))
            {
                string english = Regex.Replace(Sanitize(GetCell(row, englishIndex)), @"\s+", " ").Trim();
                string part = PartOfSpeech.Normalize(GetCell(row, partIndex));
                if (english.Length == 0 || part.Length == 0 || PartOfSpeech.IsPhrase(english)) continue;
                string existing;
                result.TryGetValue(english, out existing);
                result[english] = PartOfSpeech.Merge(existing, part);
            }
            return result;
        }

        public int ValidateCsvFile(string file)
        {
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
                throw new FileNotFoundException("找不到所选 CSV 文件。", file);
            if (!string.Equals(Path.GetExtension(file), ".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("只支持导入 .csv 文件。");
            List<List<string>> rows = ParseCsv(ReadCsvText(file));
            if (rows.Count == 0) throw new InvalidDataException("CSV 文件为空。");
            Dictionary<string, int> headers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows[0].Count; i++) headers[Sanitize(rows[0][i])] = i;
            int englishIndex;
            int chineseIndex;
            if (!headers.TryGetValue("english", out englishIndex)
                || !headers.TryGetValue("chinese", out chineseIndex))
                throw new InvalidDataException("CSV 必须包含 english 和 chinese 两列，可另加 examples 和 part_of_speech（或 pos）列。");
            int count = rows.Skip(1).Count(row => !string.IsNullOrWhiteSpace(GetCell(row, englishIndex)));
            if (count == 0) throw new InvalidDataException("CSV 中没有可导入的英文词条。");
            return count;
        }

        public string ImportCsv(string sourceFile, string book, string unit, bool overwrite)
        {
            ValidateCsvFile(sourceFile);
            book = WordbookStudio.ValidateBookName(book);
            unit = ValidateDataName(unit, "单元名称");
            string bookPath = Path.Combine(dataDirectory, book);
            string destination = Path.Combine(bookPath, unit + ".csv");
            if (File.Exists(destination) && !overwrite)
                throw new IOException("目标单元已经存在：" + book + " / " + unit);
            Directory.CreateDirectory(bookPath);
            File.WriteAllText(destination, ReadCsvText(sourceFile), new UTF8Encoding(true));
            return destination;
        }

        public void RenameBook(string oldName, string newName)
        {
            oldName = ValidateDataName(oldName, "原词书名称");
            newName = WordbookStudio.ValidateBookName(newName);
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return;
            string source = Path.Combine(dataDirectory, oldName);
            string destination = Path.Combine(dataDirectory, newName);
            if (!Directory.Exists(source)) throw new DirectoryNotFoundException("找不到词书：" + oldName);
            if (Directory.Exists(destination)) throw new IOException("已存在同名词书：" + newName);
            Directory.Move(source, destination);
        }

        public static string ValidateDataName(string value, string label)
        {
            string name = (value ?? string.Empty).Trim();
            if (name.Length == 0) throw new ArgumentException(label + "不能为空。");
            if (name == "." || name == ".." || name.Length > 80
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || name.Contains(Path.DirectorySeparatorChar.ToString())
                || name.Contains(Path.AltDirectorySeparatorChar.ToString()))
                throw new ArgumentException(label + "包含无效字符或长度超过 80。");
            return name;
        }

        private static string ReadCsvText(string file)
        {
            byte[] bytes = File.ReadAllBytes(file);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Default.GetString(bytes).TrimStart('\uFEFF');
            }
        }

        private static string GetCell(List<string> row, int index)
        {
            return index >= 0 && index < row.Count ? row[index] : string.Empty;
        }

        public static string Sanitize(string text)
        {
            return (text ?? string.Empty)
                .Replace("\uFEFF", string.Empty)
                .Replace("\u200B", string.Empty)
                .Replace("\u00A0", " ")
                .Trim();
        }

        private static List<List<string>> ParseCsv(string text)
        {
            List<List<string>> rows = new List<List<string>>();
            List<string> row = new List<string>();
            StringBuilder field = new StringBuilder();
            bool quoted = false;

            for (int i = 0; i < text.Length; i++)
            {
                char current = text[i];
                if (quoted)
                {
                    if (current == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        field.Append(current);
                    }
                    continue;
                }

                if (current == '"')
                {
                    quoted = true;
                }
                else if (current == ',')
                {
                    row.Add(field.ToString());
                    field.Length = 0;
                }
                else if (current == '\r' || current == '\n')
                {
                    if (current == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString());
                    field.Length = 0;
                    if (row.Any(value => value.Length > 0)) rows.Add(row);
                    row = new List<string>();
                }
                else
                {
                    field.Append(current);
                }
            }

            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                if (row.Any(value => value.Length > 0)) rows.Add(row);
            }

            return rows;
        }
    }

    internal sealed class PracticeEngineSnapshot
    {
        public List<WordEntry> deck { get; set; }
        public List<ExampleQuestion> examples { get; set; }
        public List<string> modes { get; set; }
        public int currentIndex { get; set; }
        public bool showFirstLetter { get; set; }
        public bool retryOnWrong { get; set; }
        public bool reviewMode { get; set; }
        public bool favoriteMode { get; set; }
    }

    internal sealed class GameEngine
    {
        private readonly DataLoader loader;
        private readonly NotebookStore notebooks;
        private readonly Random random = new Random();
        private List<ExampleQuestion> exampleDeck;
        private List<string> modeDeck;

        public List<WordEntry> CurrentDeck { get; private set; }
        public int CurrentIndex { get; set; }
        public string QuestionMode { get; set; }
        public Func<WordEntry, string, string, IEnumerable<string>, bool> AnswerValidator { get; set; }
        public bool ShowFirstLetter { get; set; }
        public bool RetryOnWrong { get; internal set; }
        public bool IsReviewMode { get; private set; }
        public bool IsFavoriteMode { get; private set; }
        public List<WordEntry> WrongWords { get { return notebooks.GetWords(Notebooks.Wrong); } }

        public GameEngine(DataLoader dataLoader, NotebookStore notebookStore)
        {
            loader = dataLoader;
            notebooks = notebookStore;
            CurrentDeck = new List<WordEntry>();
            exampleDeck = new List<ExampleQuestion>();
            modeDeck = new List<string>();
            QuestionMode = "word";
        }

        public void StartGame(string book, List<string> units, string filterMode,
            string orderMode, string questionMode, bool showFirstLetter, bool retryOnWrong)
        {
            StartGame(book, units, filterMode, orderMode,
                questionMode == "example", questionMode == "dictation", questionMode == "word",
                new List<string> { questionMode == "word" ? "spelling" : questionMode },
                showFirstLetter, retryOnWrong);
        }

        public void StartGame(string book, List<string> units, string filterMode,
            string orderMode, bool example, bool dictation, bool spelling,
            IEnumerable<string> taskOrder, bool showFirstLetter, bool retryOnWrong)
        {
            StartRange(new[] { new FreeBookRange { book = book, units = units } },
                filterMode, orderMode, example, dictation, spelling, taskOrder, showFirstLetter, retryOnWrong);
        }

        public void StartRange(IEnumerable<FreeBookRange> ranges, string filterMode, string orderMode,
            bool example, bool dictation, bool spelling, IEnumerable<string> taskOrder,
            bool showFirstLetter, bool retryOnWrong)
        {
            StartDeck(RangeWords(ranges, filterMode, orderMode), example, dictation, spelling,
                taskOrder, showFirstLetter, retryOnWrong, false);
        }

        internal List<WordEntry> RangeWords(IEnumerable<FreeBookRange> ranges, string filterMode, string orderMode)
        {
            var firstUnit = orderMode == "unit_random" ? new Dictionary<string, int>() : null;
            var words = DataLoader.MergeWordEntries(ReadRange(ranges, firstUnit));
            var deck = Filter(words, filterMode);
            if (firstUnit != null)
            {
                // GroupBy preserves first appearance, so identical unit names
                // in separate books never share a shuffle group.
                var shuffled = new List<WordEntry>(deck.Count);
                foreach (var entries in deck.GroupBy(word => firstUnit[DataLoader.WordKey(word)]))
                {
                    var group = entries.ToList();
                    Shuffle(group);
                    shuffled.AddRange(group);
                }
                deck = shuffled;
            }
            else if (orderMode == "book_random" || orderMode == "random") Shuffle(deck);
            return deck;
        }

        private IEnumerable<WordEntry> ReadRange(IEnumerable<FreeBookRange> ranges,
            Dictionary<string, int> firstUnit)
        {
            int group = 0;
            foreach (var range in ranges)
                foreach (string unit in range.units)
                {
                    foreach (var row in loader.ReadUnitRows(range.book, unit))
                    {
                        if (firstUnit != null)
                        {
                            string key = DataLoader.WordKey(row);
                            if (!firstUnit.ContainsKey(key)) firstUnit.Add(key, group);
                        }
                        yield return row;
                    }
                    group++;
                }
        }

        public void StartFavorites(string filterMode, string orderMode, bool example,
            bool dictation, bool spelling, IEnumerable<string> taskOrder,
            bool showFirstLetter, bool retryOnWrong, string folderId = null)
        {
            StartDeck(FavoriteWords(filterMode, orderMode, folderId), example, dictation, spelling,
                taskOrder, showFirstLetter, retryOnWrong, true);
        }

        internal List<WordEntry> FavoriteWords(string filterMode, string orderMode, string folderId)
        {
            List<WordEntry> favorites = notebooks.GetFavoriteWords(folderId);
            HashSet<string> favoriteKeys = new HashSet<string>(favorites.Select(DataLoader.WordKey));
            List<WordEntry> vocabulary = new List<WordEntry>(favorites);
            foreach (string book in loader.GetAvailableBooks())
                vocabulary.AddRange(loader.LoadWordList(book, loader.GetUnitsForBook(book))
                    .Where(x => favoriteKeys.Contains(DataLoader.WordKey(x))));
            Dictionary<string, WordEntry> byKey = DataLoader.MergeWordEntries(vocabulary)
                .ToDictionary(DataLoader.WordKey);
            HashSet<string> seen = new HashSet<string>();
            List<WordEntry> deck = new List<WordEntry>();
            foreach (string book in loader.GetAvailableBooks())
                foreach (string unit in loader.GetUnitsForBook(book))
                {
                    List<WordEntry> group = loader.LoadWordList(book, new[] { unit })
                        .Where(x => byKey.ContainsKey(DataLoader.WordKey(x)))
                        .Select(x => byKey[DataLoader.WordKey(x)])
                        .Where(x => seen.Add(DataLoader.WordKey(x))).ToList();
                    group = Filter(group, filterMode, true);
                    if (orderMode == "unit_random") Shuffle(group);
                    deck.AddRange(group);
                }
            deck.AddRange(Filter(favorites.Where(x => seen.Add(DataLoader.WordKey(x))), filterMode, true));
            if (orderMode == "book_random" || orderMode == "random") Shuffle(deck);
            return deck;
        }

        public bool StartTargeted(IEnumerable<WordEntry> words, string mode)
        {
            if (words == null || (mode != "word" && mode != "example")) return false;
            bool cloze = mode == "example";
            var deck = DataLoader.MergeWordEntries(words.Where(w => w != null
                && DataLoader.WordKey(w).Length != 0))
                .Where(w => notebooks.GetNotebook(w) != Notebooks.Mastered
                    && (!cloze || ExampleCloze.First(w) != null)).ToList();
            if (deck.Count == 0) return false;
            StartDeck(deck, cloze, false, !cloze, null, false, true, false);
            return true;
        }

        internal void StartDeck(List<WordEntry> deck, bool example, bool dictation,
            bool spelling, IEnumerable<string> taskOrder, bool showFirstLetter,
            bool retryOnWrong, bool favoriteMode)
        {
            exampleDeck = new List<ExampleQuestion>();
            modeDeck = new List<string>();
            List<WordEntry> expanded = new List<WordEntry>();
            var ordered = StudyStore.NormalizeTaskOrder(taskOrder);
            foreach (WordEntry word in deck)
            {
                foreach (string mode in ordered)
                {
                    if (mode == "example" && example)
                    {
                        List<ExampleQuestion> questions = ExampleCloze.Questions(word);
                        if (ExampleCloze.NeedsSpelling(example, dictation, spelling, questions.Count))
                        {
                            expanded.Add(word); exampleDeck.Add(null); modeDeck.Add("word");
                        }
                        foreach (ExampleQuestion question in questions)
                        {
                            expanded.Add(word); exampleDeck.Add(question); modeDeck.Add("example");
                        }
                    }
                    else if (mode == "dictation" && dictation)
                    {
                        expanded.Add(word); exampleDeck.Add(null); modeDeck.Add("dictation");
                    }
                    else if (mode == "spelling" && spelling)
                    {
                        expanded.Add(word); exampleDeck.Add(null); modeDeck.Add("word");
                    }
                }
            }
            CurrentDeck = expanded;
            CurrentIndex = 0;
            QuestionMode = modeDeck.Count == 0 ? "word" : modeDeck[0];
            ShowFirstLetter = showFirstLetter;
            RetryOnWrong = retryOnWrong;
            IsReviewMode = false;
            IsFavoriteMode = favoriteMode;
            ClearExampleCache();
        }

        private List<WordEntry> Filter(IEnumerable<WordEntry> words, string filterMode,
            bool includeMastered = false)
        {
            IEnumerable<WordEntry> query = words.Where(item =>
                includeMastered || notebooks.GetNotebook(item) != Notebooks.Mastered);
            if (filterMode == "words_only") query = query.Where(item =>
                !Regex.IsMatch(CleanEnglish(item), @"\s"));
            else if (filterMode == "phrases_only") query = query.Where(item =>
                Regex.IsMatch(CleanEnglish(item), @"\s"));
            return query.ToList();
        }

        public bool StartReviewMode()
        {
            if (WrongWords.Count == 0) return false;
            CurrentDeck = new List<WordEntry>(WrongWords);
            CurrentIndex = 0;
            QuestionMode = "word";
            ShowFirstLetter = notebooks.ReviewFirstLetter;
            RetryOnWrong = false;
            IsReviewMode = true;
            IsFavoriteMode = false;
            exampleDeck = new List<ExampleQuestion>();
            modeDeck = CurrentDeck.Select(x => "word").ToList();
            ClearExampleCache();
            return true;
        }

        public bool StartProblemFreeMode(IEnumerable<WordEntry> words, bool example,
            bool dictation, bool spelling, IEnumerable<string> taskOrder,
            bool showFirstLetter, bool retryOnWrong)
        {
            List<WordEntry> source = (words ?? Enumerable.Empty<WordEntry>())
                .Where(x => x != null && notebooks.GetNotebook(x) != Notebooks.Mastered)
                .GroupBy(DataLoader.WordKey, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.First()).ToList();
            if (source.Count == 0) return false;
            Shuffle(source);
            StartDeck(source, example, dictation, spelling, taskOrder, showFirstLetter, retryOnWrong, false);
            IsReviewMode = true;
            return CurrentDeck.Count > 0;
        }

        public ExampleQuestion GetExampleQuestion()
        {
            if (QuestionMode != "example") return null;
            WordEntry current = GetNextQuestion();
            if (current == null) return null;
            if (CurrentIndex >= 0 && CurrentIndex < exampleDeck.Count)
                return exampleDeck[CurrentIndex];
            List<ExampleQuestion> questions = ExampleCloze.Questions(current);
            return questions.FirstOrDefault();
        }

        public WordEntry GetNextQuestion()
        {
            if (CurrentIndex < 0) CurrentIndex = 0;
            while (CurrentIndex < CurrentDeck.Count)
            {
                string notebook = notebooks.GetNotebook(CurrentDeck[CurrentIndex]);
                if (IsReviewMode && notebook != Notebooks.Wrong
                    && notebook != Notebooks.ErrorProne) CurrentIndex++;
                else if (!IsReviewMode && !IsFavoriteMode && notebook == Notebooks.Mastered) CurrentIndex++;
                else break;
            }
            if (CurrentIndex >= CurrentDeck.Count) return null;
            if (CurrentIndex < modeDeck.Count) QuestionMode = modeDeck[CurrentIndex];
            return CurrentDeck[CurrentIndex];
        }

        public AnswerOutcome CheckAnswer(string userInput)
        {
            return CheckAnswer(userInput, null, true);
        }

        public AnswerOutcome CheckAnswer(string userInput,
            Func<WordEntry, bool, string, bool, AnswerOutcome> recorder,
            bool firstAttempt)
        {
            WordEntry current = GetNextQuestion();
            if (current == null) return new AnswerOutcome();

            ExampleQuestion example = QuestionMode == "example" ? GetExampleQuestion() : null;
            IEnumerable<string> expected = example == null ? null : example.answers;
            bool correct = AnswerValidator != null
                ? AnswerValidator(current, userInput, QuestionMode, expected)
                : (QuestionMode == "example" && example != null
                    ? example.answers.Any(value => string.Equals(
                        DataLoader.Sanitize(userInput).ToLowerInvariant(),
                        DataLoader.Sanitize(value).ToLowerInvariant(), StringComparison.Ordinal))
                    : string.Equals(DataLoader.Sanitize(userInput).ToLowerInvariant(),
                        CleanEnglish(current).ToLowerInvariant(), StringComparison.Ordinal));

            string recordedMode = QuestionMode == "word" ? "spelling" : QuestionMode;
            AnswerOutcome outcome = recorder == null
                ? notebooks.RecordAnswer(current, correct, IsReviewMode)
                : recorder(current, correct, recordedMode, firstAttempt);
            outcome.CorrectAnswer = example == null ? CleanEnglish(current) : example.answer;
            CurrentIndex++;
            return outcome;
        }

        public WordEntry SkipWithoutPenalty(out bool removedFromWrongWords)
        {
            WordEntry current = GetNextQuestion();
            removedFromWrongWords = false;
            if (current == null) return null;
            removedFromWrongWords = notebooks.SkipWithoutPenalty(current);
            CurrentIndex++;
            return current;
        }

        public WordEntry MasterCurrent()
        {
            WordEntry current = GetNextQuestion();
            if (current == null) return null;
            notebooks.Master(current);
            CurrentIndex++;
            return current;
        }

        public void ClearWrongWordsCache()
        {
            notebooks.ClearWrongWords();
        }

        public int[] GetProgress()
        {
            return new[] { Math.Min(CurrentIndex + 1, CurrentDeck.Count), CurrentDeck.Count };
        }

        public PracticeEngineSnapshot ExportState()
        {
            return new PracticeEngineSnapshot
            {
                deck = new List<WordEntry>(CurrentDeck),
                examples = new List<ExampleQuestion>(exampleDeck),
                modes = new List<string>(modeDeck), currentIndex = CurrentIndex,
                showFirstLetter = ShowFirstLetter, retryOnWrong = RetryOnWrong,
                reviewMode = IsReviewMode, favoriteMode = IsFavoriteMode
            };
        }

        public void RestoreState(PracticeEngineSnapshot snapshot)
        {
            if (snapshot == null || snapshot.deck == null) throw new InvalidDataException("自由练习进度无效。");
            CurrentDeck = new List<WordEntry>(snapshot.deck);
            exampleDeck = snapshot.examples == null ? CurrentDeck.Select(x => (ExampleQuestion)null).ToList()
                : new List<ExampleQuestion>(snapshot.examples);
            modeDeck = snapshot.modes == null ? CurrentDeck.Select(x => "word").ToList()
                : new List<string>(snapshot.modes);
            while (exampleDeck.Count < CurrentDeck.Count) exampleDeck.Add(null);
            while (modeDeck.Count < CurrentDeck.Count) modeDeck.Add("word");
            CurrentIndex = Math.Max(0, Math.Min(snapshot.currentIndex, CurrentDeck.Count));
            ShowFirstLetter = snapshot.showFirstLetter;
            RetryOnWrong = snapshot.retryOnWrong;
            IsReviewMode = snapshot.reviewMode;
            IsFavoriteMode = snapshot.favoriteMode;
            GetNextQuestion();
        }

        // Reorder a single task, never the other questions of this word.
        // The caller updates the attempt and undo indices in the same save.
        internal void MoveTask(int from, int to)
        {
            if (from == to) return;
            MoveItem(CurrentDeck, from, to);
            MoveItem(modeDeck, from, to);
            MoveItem(exampleDeck, from, to);
        }

        private static void MoveItem<T>(List<T> items, int from, int to)
        {
            T item = items[from];
            items.RemoveAt(from);
            items.Insert(to, item);
        }

        public int RequeueAfterCurrent(int from)
        {
            if (from < 0 || from >= CurrentIndex || CurrentIndex >= CurrentDeck.Count)
                throw new InvalidOperationException("撤销题目位置无效。");
            // A mastery action may have skipped several modes of the same word.
            int count = 1;
            while (from + count < CurrentIndex &&
                DataLoader.WordKey(CurrentDeck[from + count]) == DataLoader.WordKey(CurrentDeck[from]))
                count++;
            MoveAfter(CurrentDeck, from, CurrentIndex, count);
            MoveAfter(modeDeck, from, CurrentIndex, count);
            MoveAfter(exampleDeck, from, CurrentIndex, count);
            CurrentIndex -= count;
            return count;
        }

        private static void MoveAfter<T>(List<T> values, int from, int to, int count)
        {
            List<T> block = values.GetRange(from, count);
            values.RemoveRange(from, count);
            values.InsertRange(to - count + 1, block);
        }

        // A paused cloze + dictation deck predates the current speech settings.
        // Retain one unattempted prompt if disabling speech would remove a whole word.
        internal void CoverMissingClozesBeforeOmittingDictation(Func<int, bool> attempted)
        {
            if (!modeDeck.Contains("example")) return;
            var covered = new HashSet<string>();
            for (int i = 0; i < CurrentDeck.Count; i++)
                if (i < CurrentIndex || modeDeck[i] != "dictation" || attempted(i))
                    covered.Add(DataLoader.WordKey(CurrentDeck[i]));
            for (int i = CurrentIndex; i < CurrentDeck.Count; i++)
            {
                WordEntry word = CurrentDeck[i];
                if (modeDeck[i] != "dictation" || !covered.Add(DataLoader.WordKey(word))) continue;
                if (ExampleCloze.First(word) == null) modeDeck[i] = "word";
            }
            GetNextQuestion();
        }

        public void RemoveRemainingMode(string mode)
        {
            for (int index = CurrentDeck.Count - 1; index >= CurrentIndex; index--)
            {
                string currentMode = index < modeDeck.Count ? modeDeck[index] : "word";
                if (!string.Equals(currentMode, mode, StringComparison.OrdinalIgnoreCase)) continue;
                CurrentDeck.RemoveAt(index);
                if (index < exampleDeck.Count) exampleDeck.RemoveAt(index);
                if (index < modeDeck.Count) modeDeck.RemoveAt(index);
            }
            GetNextQuestion();
        }

        public static string CleanEnglish(WordEntry word)
        {
            if (word == null) return string.Empty;
            return DataLoader.Sanitize((word.english ?? string.Empty).Split(',')[0]);
        }

        public static string ChineseHint(string text)
        {
            MatchCollection matches = Regex.Matches(text ?? string.Empty, @"[\u4e00-\u9fa5；，。（）]+");
            List<string> hints = matches.Cast<Match>()
                .Select(match => match.Value.Trim())
                .Where(value => value.Length > 0)
                .ToList();
            return hints.Count == 0 ? (text ?? string.Empty).Trim() : string.Join(" / ", hints);
        }

        public static string ChineseHint(WordEntry word)
        {
            if (word == null) return string.Empty;
            string hint = ChineseHint(PartOfSpeech.Definition(word));
            string prefix = PartOfSpeech.DisplayPrefix(word);
            return prefix.Length == 0 || hint.Length == 0 ? hint : prefix + " " + hint;
        }

        private void Shuffle(List<WordEntry> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                WordEntry temp = list[i];
                list[i] = list[other];
                list[other] = temp;
            }
        }

        private void ClearExampleCache()
        {
        }

    }

    internal sealed class DarkToolStripRenderer : ToolStripProfessionalRenderer
    {
        public DarkToolStripRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin { get { return Theme.Surface; } }
        public override Color ToolStripGradientMiddle { get { return Theme.Surface; } }
        public override Color ToolStripGradientEnd { get { return Theme.Surface; } }
        public override Color ButtonSelectedGradientBegin { get { return Theme.SurfaceRaised; } }
        public override Color ButtonSelectedGradientMiddle { get { return Theme.SurfaceRaised; } }
        public override Color ButtonSelectedGradientEnd { get { return Theme.SurfaceRaised; } }
        public override Color ButtonPressedGradientBegin { get { return Theme.Border; } }
        public override Color ButtonPressedGradientMiddle { get { return Theme.Border; } }
        public override Color ButtonPressedGradientEnd { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Theme.Border; } }
    }

    internal sealed class DarkComboBox : ComboBox
    {
        public DarkComboBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            // Owner drawing paints the closed selection too. A list cannot
            // acquire unrelated pasted text or an inactive blue edit selection.
            DropDownStyle = ComboBoxStyle.DropDownList;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            FlatStyle = FlatStyle.Flat;
            ItemHeight = Math.Max(30, TextRenderer.MeasureText("国Ag", Theme.UiFont).Height + 8);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool chosen = (e.State & DrawItemState.Selected) != 0;
            Color background = chosen ? UiPalette.Current.AccentSoft : Theme.Surface;
            using (SolidBrush brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index >= 0)
            {
                TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, e.Bounds,
                    Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
            e.DrawFocusRectangle();
        }
    }

    internal sealed class DarkCheckedListBox : CheckedListBox
    {
        public DarkCheckedListBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = Math.Max(34, TextRenderer.MeasureText("国Ag", Theme.UiFont).Height + 10);
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            BorderStyle = BorderStyle.FixedSingle;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Color background = (e.State & DrawItemState.Selected) != 0
                ? Theme.SurfaceRaised : Theme.Surface;
            using (SolidBrush brush = new SolidBrush(background))
                e.Graphics.FillRectangle(brush, e.Bounds);
            Rectangle checkRect = new Rectangle(e.Bounds.Left + 6,
                e.Bounds.Top + (e.Bounds.Height - 16) / 2, 16, 16);
            SettingsMark.Draw(e.Graphics, checkRect, GetItemChecked(e.Index), false, Enabled, false);
            Rectangle textRect = new Rectangle(e.Bounds.Left + 27, e.Bounds.Top,
                e.Bounds.Width - 30, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font,
                textRect, Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        }
    }

    internal sealed class FreePracticeForm : Form
    {
        public readonly Panel ToolbarHost;
        public readonly RowStyle ToolbarRow;
        public readonly Panel ContentHost;
        public Func<Keys, bool> ShortcutHandler;
        public Action HiddenRequested;
        public bool AllowClose;

        private readonly Label moduleLabel;
        public static string Module(string kind)
        {
            if (kind == "coverage") return "缺例句补练";
            if (kind == "coach") return "拼写巩固";
            if (kind == "adaptive") return "智能复习";
            if (kind == "problem_free") return "错题自由模式";
            if (kind == "favorites") return "收藏夹练习";
            return "自由练习";
        }

        public void SetModule(string kind)
        {
            moduleLabel.Text = Module(kind);
            Text = moduleLabel.Text + "  KRY 增强版 " + UpdateService.DisplayVersion;
        }

        public FreePracticeForm(Label timer)
        {
            ModernUI.ApplyAppIcon(this);
            Text = "自由练习  KRY 增强版 " + UpdateService.DisplayVersion;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = ModernUI.FitWindow(1320, 820);
            MinimumSize = new Size(920, 620);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            KeyPreview = true;

            TableLayoutPanel shell = new TableLayoutPanel { Dock = DockStyle.Fill,
                ColumnCount = 1, RowCount = 3, BackColor = Theme.Background,
                Padding = new Padding(24, 18, 24, 22) };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 124));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            Controls.Add(shell);

            moduleLabel = new Label { Text = "自由练习" };
            shell.Controls.Add(PracticeHeader.Build(moduleLabel, timer), 0, 0);
            PracticeHeader.Style(moduleLabel, timer, shell.RowStyles[0]);
            ToolbarRow = shell.RowStyles[1];
            ToolbarHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Theme.Background };
            shell.Controls.Add(ToolbarHost, 0, 1);

            ModernCard card = new ModernCard { Dock = DockStyle.Fill, Margin = Padding.Empty,
                Padding = new Padding(18) };
            ContentHost = new Panel { Dock = DockStyle.Fill, BackColor = ModernUI.Card };
            card.Controls.Add(ContentHost);
            shell.Controls.Add(card, 0, 2);
            FormClosing += OnPracticeClosing;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (ShortcutHandler != null && ShortcutHandler(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void OnPracticeClosing(object sender, FormClosingEventArgs e)
        {
            if (AllowClose) return;
            e.Cancel = true;
            Hide();
            if (HiddenRequested != null) HiddenRequested();
        }
    }

    internal sealed partial class MainForm : Form
    {
        private const int DwmUseImmersiveDarkMode = 20;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute,
            ref int value, int valueSize);

        private readonly string projectRoot;
        private readonly DataLoader loader;
        private readonly NotebookStore notebooks;
        private readonly GameEngine engine;
        private readonly StudyStore study;
        private readonly BackupService backups;
        private readonly AppearanceStore appearance;
        private readonly PracticeStore regularPractice;
        private PracticeStore practice;
        private readonly LearningLedger ledger;
        private GoalProgress dashboardGoal;
        private readonly UpdateService updater;
        private readonly Timer backupTimer;
        private readonly Random random = new Random();
        private Dictionary<string, string> keybindings;
        private WordEntry currentWord;
        private int exampleRevealStage;

        private Panel settingsPanel;
        private AppearanceBackgroundPanel mainBackground;
        private HomeDashboardHost homeDashboard;
        private TableLayoutPanel mainCenter;
        private FreePracticeForm freePracticeWindow;
        private string[] dailyMetrics = new[] { "0", "0", "0", "0" };
        private StyledCanvas logArea;
        private TextBox inputLine;
        private AnswerBar freeAnswerBar;
        private DarkComboBox freeSource;
        private DarkComboBox freeFavoriteFolder;
        private RadioButton contentAll;
        private RadioButton contentWords;
        private RadioButton contentPhrases;
        private RadioButton orderSequential;
        private RadioButton orderRandom;
        private RadioButton orderUnitRandom;
        private CheckBox questionWord;
        private CheckBox questionExample;
        private CheckBox questionDictation;
        private CheckBox showFirstLetter;
        private DarkComboBox freeRetryChoice;
        private Button reviewButton;
        private string[] folderLabels;
        private Control[] unitOptions, favoriteOptions;
        private Button freeStartButton;
        private Label freeTimerLabel;
        private Button freePauseButton;
        private PauseOverlay freePauseOverlay;
        private LearningTimer freeLearningTimer;
        private bool freePaused;
        private bool freeDictationMeaningShown;
        private bool freeDictationTemporarilyDisabled;
        private WordEntry lastFreeDictationSpoken;
        private WordPronouncer freePronouncer;
        private PronunciationSettings freePronunciationSettings;
        private ModernProgressBar freeProgress;
        private AnswerFeedback freeFeedback;
        private SessionSummaryView freeSummary;
        private bool awaitingFreeSummary;
        private Button freeReplayButton, freeNextButton, freeEndButton;
        private Button freePreviousButton, freeFavoriteButton;
        private readonly ToolTip freeFavoriteTip = new ToolTip();
        private FavoriteShortcutFilter freeFavoriteShortcuts;
        private int freeHistoryIndex = -1;
        private OnboardingController onboarding;

        public MainForm()
        {
            ModernUI.ApplyAppIcon(this);
            projectRoot = AppPaths.FindProjectRoot();
            loader = new DataLoader(Path.Combine(projectRoot, "data"));
            notebooks = new NotebookStore(projectRoot);
            engine = new GameEngine(loader, notebooks);
            study = new StudyStore(projectRoot, loader, notebooks);
            UiPalette.Select(study.Settings.uiPalette);
            engine.AnswerValidator = study.IsCorrect;
            backups = new BackupService(projectRoot);
            appearance = new AppearanceStore(projectRoot) { HideWallpapers = study.Settings.hideWallpapers };
            practice = regularPractice = new PracticeStore(projectRoot);
            ledger = new LearningLedger(study, practice);
            updater = new UpdateService(projectRoot, backups);
            freePronunciationSettings = new PronunciationStore(projectRoot).Settings;
            freePronouncer = new WordPronouncer(freePronunciationSettings, this, FreeSpeechUnavailable);
            keybindings = LoadKeybindings();

            Text = "大英默写器  KRY 增强版 " + UpdateService.DisplayVersion;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = ModernUI.FitWindow(1540, 920);
            MinimumSize = new Size(1100, 720);
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.UiFont;
            AutoScaleMode = AutoScaleMode.Dpi;

            BuildInterface();
            onboarding = new OnboardingController(this, homeDashboard, projectRoot,
                delegate
                {
                    var guideSettings = new StudySettingsForm(study, notebooks, loader, backups,
                        appearance, settingsPanel, CollectFreeSettingsControls);
                    guideSettings.PreviewOnly = true;
                    return guideSettings;
                }, delegate { return study.Settings; });
            settingsPanel.ParentChanged += delegate { UpdateReviewButtonCount(); };
            notebooks.Changed += delegate
            {
                UpdateReviewButtonCount();
                UpdateDailyButtons();
                UpdateFreeFavoriteButton();
                RefreshFavoriteFolderChoices(false);
            };
            study.Changed += delegate { UpdateDailyButtons(); };
            PopulateBooks();
            UpdateReviewButtonCount();
            UpdateDailyButtons();
            Theme.Apply(this);
            Theme.Apply(settingsPanel);
            ApplyAppearance();
            logArea.ClearContent();
            AppendToLog("欢迎使用大英默写器！", "normal");
            AppendToLog("请先选择学习方式。自由练习选项可在顶部设置中调整。", "normal");
            RestoreFreePracticeIfNeeded();
            backupTimer = new Timer { Interval = 60000 };
            backupTimer.Tick += delegate
            {
                study.SettleCrossDay(DateTime.Now);
                if (dashboardGoal == null || dashboardGoal.Day != StudyStore.StudyDay(DateTime.Now)) UpdateDailyButtons();
                try
                {
                    if (backups.AutoDue(study.Settings.autoBackupMinutes))
                    {
                        SaveForBackup();
                        backups.Create(false, study.Settings.autoBackupKeep);
                    }
                }
                catch (Exception error) { AppendToLog("自动备份失败：" + error.Message, "error"); }
            };
            backupTimer.Start();
            Shown += delegate
            {
                UpdateService.ShowPriorResult(this, projectRoot);
                bool guideStarted = Environment.GetCommandLineArgs().Length == 1
                    && onboarding != null && onboarding.ShouldStart();
                if (guideStarted) onboarding.Begin(false);
                if (!guideStarted && !UpdateService.IsolatedPreview && study.Settings.checkUpdatesOnStartup
                    && Environment.GetCommandLineArgs().Length == 1)
                    updater.CheckAsync(this, true);
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int enabled = 1;
            try
            {
                int result = DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref enabled, sizeof(int));
                if (result != 0) DwmSetWindowAttribute(Handle, 19, ref enabled, sizeof(int));
            }
            catch { }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (freeLearningTimer != null) freeLearningTimer.Refresh();
            if (homeDashboard != null) homeDashboard.SetPlaybackActive(false);
            base.OnDeactivate(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (freeLearningTimer != null) freeLearningTimer.Refresh();
            if (homeDashboard != null) homeDashboard.SetPlaybackActive(WindowState != FormWindowState.Minimized);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (homeDashboard != null)
                homeDashboard.SetPlaybackActive(WindowState != FormWindowState.Minimized && ActiveForm == this);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (onboarding != null && onboarding.Active)
                onboarding.NotifyApplicationClosing();
            if (freePracticeWindow != null && !freePracticeWindow.IsDisposed)
                freePracticeWindow.AllowClose = true;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (practice.Current != null && practice.Current.active)
            {
                practice.SavePosition(engine, freeHistoryIndex >= 0 ? practice.Current.input
                    : inputLine == null ? string.Empty : inputLine.Text,
                    exampleRevealStage, freeDictationMeaningShown, true);
                ArchiveStaleProblemFreeSession();
            }
            if (freeLearningTimer != null) freeLearningTimer.Dispose();
            if (freePronouncer != null) freePronouncer.Dispose();
            if (freeFavoriteShortcuts != null) freeFavoriteShortcuts.Dispose();
            freeFavoriteTip.Dispose();
            if (freePracticeWindow != null && !freePracticeWindow.IsDisposed)
            {
                freePracticeWindow.AllowClose = true;
                freePracticeWindow.Close();
            }
            if (onboarding != null)
            {
                onboarding.Dispose();
                onboarding = null;
            }
            backupTimer.Stop(); backupTimer.Dispose();
            base.OnFormClosed(e);
        }

        internal void PrepareColorPreview()
        {
            logArea.ClearContent();
            AppendToLog("普通说明文字", "normal");
            AppendToLog("答错提示", "error");
            AppendToLog("答对提示", "correct");
            AppendToLog("已斩提示", "mastered");
        }

        internal void FocusEndButtonPreview()
        {
            if (homeDashboard != null) homeDashboard.Focus();
        }

        internal void PrepareForProgramUpdate()
        {
            if (practice.Current != null && practice.Current.active)
                practice.SavePosition(engine, freeHistoryIndex >= 0 ? practice.Current.input : inputLine.Text,
                    exampleRevealStage, freeDictationMeaningShown, true);
            if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
        }

        internal void ForcePausePreview()
        {
            if (practice.Current != null && practice.Current.active)
                BeginFreePauseOverlay(false);
        }

        internal string PausePreviewState()
        {
            return freePauseOverlay == null ? "null" : string.Format(
                "visible={0}; bounds={1}; parent={2}; index={3}; paused={4}",
                freePauseOverlay.Visible, freePauseOverlay.Bounds,
                freePauseOverlay.Parent == null ? "null" : freePauseOverlay.Parent.GetType().Name,
                freePauseOverlay.Parent == null ? -1 : freePauseOverlay.Parent.Controls.GetChildIndex(freePauseOverlay),
                freePaused);
        }

        internal Control PausePreviewControl { get { return freePauseOverlay; } }

        internal string HomeLayoutReport()
        {
            string child = homeDashboard == null || homeDashboard.Child == null ? "null"
                : homeDashboard.Child.RenderSize.Width + "x"
                    + homeDashboard.Child.RenderSize.Height;
            return "form=" + ClientSize + "; background="
                + (mainBackground == null ? "null" : mainBackground.Bounds.ToString())
                + "; host=" + (homeDashboard == null ? "null" : homeDashboard.Bounds.ToString())
                + "; child=" + child + "; media="
                + (homeDashboard == null ? "null" : homeDashboard.DebugState);
        }

        internal void SaveSettingsPreview(string outputFile)
        {
            using (StudySettingsForm form = new StudySettingsForm(study, notebooks, loader,
                backups, appearance, settingsPanel, CollectFreeSettingsControls))
            {
                try
                {
                    form.EnableFreeStart(regularPractice, options => SelectedFreeWords(options, true),
                        SaveRoundBeforeSwitch, SaveForBackup);
                    form.SelectTab("自由练习");
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-20000, -20000);
                    form.Show();
                    Application.DoEvents();
                    using (Bitmap image = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                        image.Save(outputFile, ImageFormat.Png);
                    }
                    form.Close();
                }
                finally { form.DetachFreeSettings(); }
            }
        }

        internal void PrepareSettingsBottomPreview()
        {
            if (settingsPanel.Parent is ScrollableControl)
            {
                ScrollableControl page = (ScrollableControl)settingsPanel.Parent;
                page.AutoScrollPosition = new Point(0, page.DisplayRectangle.Height);
            }
        }

        internal void SaveFreePracticePreview(string outputFile)
        {
            freePracticeWindow.StartPosition = FormStartPosition.Manual;
            freePracticeWindow.Location = new Point(-20000, -20000);
            freePracticeWindow.Show();
            Application.DoEvents();
            using (Bitmap image = new Bitmap(freePracticeWindow.Width, freePracticeWindow.Height))
            {
                freePracticeWindow.DrawToBitmap(image,
                    new Rectangle(Point.Empty, freePracticeWindow.Size));
                image.Save(outputFile, ImageFormat.Png);
            }
            freePracticeWindow.Hide();
        }

        private void BuildInterface()
        {
            mainBackground = new AppearanceBackgroundPanel { Dock = DockStyle.Fill };
            Controls.Add(mainBackground);

            // Shared by the actual settings window and the tutorial. Keep a
            // single set of range and mode controls even while changing pages.
            settingsPanel = new Panel { Height = 560, Margin = Padding.Empty, BackColor = ModernUI.Card };
            FlowLayoutPanel selectionColumn = SettingsColumn();
            FlowLayoutPanel answerColumn = SettingsColumn();
            settingsPanel.Controls.Add(selectionColumn);
            settingsPanel.Controls.Add(answerColumn);
            Panel coverage = null;
            settingsPanel.Resize += delegate
            {
                int w = Math.Max(300, (settingsPanel.Width - 20) / 2);
                int top = coverage == null ? 0 : coverage.Height;
                if (coverage != null) coverage.SetBounds(0, 0, settingsPanel.ClientSize.Width, top);
                int height = Math.Max(1, settingsPanel.Height - top);
                selectionColumn.SetBounds(0, top, w, height);
                answerColumn.SetBounds(w + 20, top, w, height);
                foreach (var column in new[] { selectionColumn, answerColumn })
                    foreach (Control item in column.Controls)
                        if (!item.AutoSize) item.Width = w - item.Margin.Horizontal;
            };
            selectionColumn.Controls.Add(MakeLabel("练习来源"));
            freeSource = new DarkComboBox { Width = 340 };
            freeSource.Items.AddRange(new object[] { "词书与单元", "收藏夹" });
            freeSource.SelectedIndex = study.Settings.freeSource == "favorites" ? 1 : 0;
            freeSource.SelectedIndexChanged += delegate { UpdateFreeSourceControls(); };
            selectionColumn.Controls.Add(freeSource);
            freeFavoriteFolder = new DarkComboBox { Width = 340 };
            selectionColumn.Controls.Add(freeFavoriteFolder);
            RefreshFavoriteFolderChoices(true);
            Button manageFavorites = MakeButton("管理收藏夹");
            manageFavorites.Width = 340;
            manageFavorites.Click += delegate
            {
                using (FavoriteManagerForm manager = new FavoriteManagerForm(loader, notebooks, (Keys)study.Settings.favoriteKey))
                    manager.ShowDialog(settingsPanel.FindForm() ?? this);
                RefreshFavoriteFolderChoices(false);
            };
            selectionColumn.Controls.Add(manageFavorites);

            selectionColumn.Controls.Add(BuildFreeRangePanel());
            favoriteOptions = new Control[] { freeFavoriteFolder, manageFavorites };
            UpdateFreeSourceControls();

            contentAll = MakeRadio("全部（单词 + 短语）",
                study.Settings.freeContentMode == "all");
            contentWords = MakeRadio("仅单词",
                study.Settings.freeContentMode == "words_only");
            contentPhrases = MakeRadio("仅短语",
                study.Settings.freeContentMode == "phrases_only");
            selectionColumn.Controls.Add(MakeRadioGroup("练习内容", contentAll, contentWords, contentPhrases));

            orderSequential = MakeRadio("顺序", study.Settings.freeQuestionOrder == "sequential");
            orderUnitRandom = MakeRadio("单元内随机", study.Settings.freeQuestionOrder == "unit_random");
            orderRandom = MakeRadio("范围内随机", study.Settings.freeQuestionOrder == "book_random");
            answerColumn.Controls.Add(MakeRadioGroup("出题顺序", orderSequential,
                orderUnitRandom, orderRandom));

            questionWord = MakeCheckBox("普通拼写（中文 → 英文）", study.Settings.freeSpelling);
            questionExample = MakeCheckBox("例句填空", study.Settings.freeExample);
            questionDictation = MakeCheckBox("听写", study.Settings.freeDictation);
            answerColumn.Controls.Add(MakeCheckGroup("题型 · 可多选",
                questionExample, questionDictation, questionWord));

            showFirstLetter = MakeCheckBox("普通拼写直接显示首字母",
                study.Settings.freeShowFirstLetter);
            answerColumn.Controls.Add(BuildFreeAnswerOptions());

            freeStartButton = MakeButton("开始自由练习");
            ((ModernButton)freeStartButton).Primary = true;
            freeStartButton.Click += delegate { StartGame(); };
            freePauseButton = MakeButton("暂停练习");
            ((ModernButton)freePauseButton).Subtle = true;
            freePauseButton.Visible = false;
            freePauseButton.Click += delegate { ToggleFreePause(); };
            homeDashboard = new HomeDashboardHost { Dock = DockStyle.Fill };
            homeDashboard.ModeRequested += DisplayMode;
            homeDashboard.PrimaryRequested += delegate
            {
                ExecuteHomeAction(false);
            };
            homeDashboard.SecondaryRequested += delegate
            {
                ExecuteHomeAction(true);
            };
            homeDashboard.SettingsRequested += delegate
            {
                if (onboarding != null && onboarding.HandleHomeSettingsRequested()) return;
                OpenStudySettings();
            };
            homeDashboard.HelpPageRequested += delegate { ShowHelp(); };
            homeDashboard.InsightsRequested += OpenLearningCenter;
            homeDashboard.GithubRequested += delegate
            {
                OpenContact("https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced");
            };
            homeDashboard.EmailRequested += delegate
            {
                OpenContact("mailto:1242532684@qq.com");
            };
            mainBackground.Controls.Add(homeDashboard);
            homeDashboard.BringToFront();
            RefreshModeSelection();
            freeTimerLabel = MakeLabel(string.Empty);
            freeTimerLabel.Width = 260; freeTimerLabel.Height = 58;
            freeTimerLabel.TextAlign = ContentAlignment.MiddleCenter;
            freeTimerLabel.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            freeTimerLabel.ForeColor = Theme.Text;
            reviewButton = MakeButton("错题自由模式");
            reviewButton.Click += delegate
            {
                StudySettingsForm owner = settingsPanel.FindForm() as StudySettingsForm;
                if (owner != null) owner.RequestReview();
            };
            answerColumn.Controls.Add(reviewButton);
            coverage = BuildCoveragePanel();
            settingsPanel.Controls.Add(coverage);
            settingsPanel.Height = coverage.Height + Math.Max(560,
                Math.Max(selectionColumn.Controls.Cast<Control>().Where(c => !favoriteOptions.Contains(c))
                    .Sum(c => c.Height + c.Margin.Vertical),
                    answerColumn.Controls.Cast<Control>().Sum(c => c.Height + c.Margin.Vertical)));

            Button masterButton = MakeButton("斩当前单词 → 已掌握");
            masterButton.Text = "斩当前词";
            masterButton.Width = 170;
            masterButton.Click += delegate { MasterCurrentWord(); };

            TableLayoutPanel center = new TableLayoutPanel();
            center.Dock = DockStyle.Fill;
            center.ColumnCount = 1;
            center.RowCount = 3;
            center.Padding = Padding.Empty;
            center.BackColor = ModernUI.Card;
            center.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            center.RowStyles.Add(new RowStyle(SizeType.Absolute, 57f));
            center.RowStyles.Add(new RowStyle(SizeType.Absolute, 62f));
            mainCenter = center;

            logArea = new StyledCanvas();
            logArea.Dock = DockStyle.Fill;
            logArea.BackColor = Theme.Background;
            logArea.ForeColor = Theme.Text;
            center.Controls.Add(logArea, 0, 0);

            inputLine = new TextBox();
            inputLine.Dock = DockStyle.Fill;
            inputLine.AutoSize = false;
            inputLine.Enabled = false;
            inputLine.BackColor = ModernUI.CardRaised;
            inputLine.ForeColor = Theme.Text;
            inputLine.KeyDown += InputLineOnKeyDown;
            inputLine.TextChanged += delegate { if (inputLine.TextLength > 0) logArea.DismissMastery(); };
            freeAnswerBar = new AnswerBar(inputLine) { Margin = new Padding(0, 8, 0, 0) };
            freeAnswerBar.Resting("开始练习后，在这里输入答案", "");
            center.Controls.Add(freeAnswerBar, 0, 1);
            freeProgress = new ModernProgressBar { Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0), Visible = false };
            freeProgress.ResetFeedback(ledger.Snapshot(DateTime.Now));
            center.Controls.Add(freeProgress, 0, 2);

            freePracticeWindow = new FreePracticeForm(freeTimerLabel);
            freePracticeWindow.ShortcutHandler = HandleFreePracticeShortcut;
            freePracticeWindow.HiddenRequested = SaveFreePracticeWindowState;
            freePracticeWindow.ContentHost.Controls.Add(center);

            // Start and pause occupy the same slot throughout a practice.
            var startSlot = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            freeStartButton.Dock = freePauseButton.Dock = DockStyle.Fill;
            startSlot.Controls.Add(freeStartButton);
            startSlot.Controls.Add(freePauseButton);
            var freeSettings = new ModernButton { Text = "练习设置", Subtle = true };
            freeSettings.Click += delegate { ShowSettingsPage("自由练习"); };
            freeReplayButton = MakeButton("重听单词");
            freeReplayButton.Click += delegate { ReplayFreeWord(); };
            freeNextButton = MakeButton("下一题");
            freeNextButton.Click += delegate { ContinueFreeFeedback(); };
            freeEndButton = MakeButton("结束列表");
            freeEndButton.Click += delegate { EndFreeList(); };
            freePreviousButton = MakeButton("上一页");
            freePreviousButton.Click += delegate { PreviousFreePage(); };
            freeFavoriteButton = MakeButton("收藏单词");
            freeFavoriteButton.Click += delegate { EditFreeFavoriteFolders(); };
            foreach (Button extra in new[] { freeReplayButton, freeNextButton, freeEndButton,
                freePreviousButton, freeFavoriteButton }) extra.Enabled = false;
            var freeToolbar = new PracticeActions(freePracticeWindow.ToolbarRow,
                startSlot, freePreviousButton, freeNextButton, freeReplayButton,
                masterButton, freeFavoriteButton, freeSettings, freeEndButton);
            freePracticeWindow.ToolbarHost.Controls.Add(freeToolbar);
            freeFavoriteShortcuts = new FavoriteShortcutFilter(freePracticeWindow,
                delegate { return (Keys)study.Settings.favoriteKey; }, ToggleFreeFavorite);
            freePauseOverlay = new PauseOverlay { Visible = false };
            freePauseOverlay.ResumeRequested += delegate { ResumeFreePractice(); };
            freePracticeWindow.Controls.Add(freePauseOverlay);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (HandleFreePracticeShortcut(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private bool HandleFreePracticeShortcut(Keys keyData)
        {
            if (freePracticeWindow == null || !freePracticeWindow.ContainsFocus) return false;
            if (freeSummary != null)
            {
                if (keyData == Keys.Escape) { freePracticeWindow.Hide(); ClearFreeSummary(); }
                return true;
            }
            if (practice.Current != null
                && keyData == (Keys)study.Settings.pauseKey)
            {
                ToggleFreePause();
                return true;
            }
            if (freePaused) return true;
            if (keyData == (Keys)study.Settings.favoriteKey) { ToggleFreeFavorite(); return true; }
            if (keyData == (Keys)study.Settings.previousPageKey) { PreviousFreePage(); return true; }
            if (keyData == (Keys)study.Settings.nextPageKey) { NextFreePage(); return true; }
            if (freeHistoryIndex >= 0)
            {
                if (keyData == Keys.Enter) { NextFreePage(); return true; }
                if (keyData == (Keys)freePronunciationSettings.replayKey) ReplayFreeWord();
                return true;
            }
            if (freeFeedback != null)
            {
                if (keyData == Keys.Enter) { ContinueFreeFeedback(); return true; }
                if (keyData == (Keys)study.Settings.undoKey) { UndoStudy(); return true; }
                if (keyData == (Keys)freePronunciationSettings.replayKey) { ReplayFreeWord(); return true; }
                return true;
            }
            if (awaitingFreeSummary && currentWord == null && practice.Current != null && !practice.Current.active && keyData == Keys.Enter)
            { ShowFreeSummary(false); return true; }
            if (IsFreeExampleActive() && keyData == Keys.Enter
                && ExampleRevealFlow.HasTypedAnswer(inputLine.Text))
            {
                exampleRevealStage = ExampleRevealFlow.LastRevealStage(
                    study.Settings.exampleFirstLetterHints);
                SubmitAnswer();
                return true;
            }
            if (IsFreeExampleActive() && keyData == (Keys)study.Settings.exampleHintKey)
            {
                AdvanceFreeExampleOrSubmit();
                return true;
            }
            if (IsFreeDictationActive() && keyData == (Keys)study.Settings.exampleHintKey
                && !ExampleRevealFlow.HasTypedAnswer(inputLine.Text))
            {
                RevealFreeDictationMeaning();
                return true;
            }
            if (currentWord != null && keyData == (Keys)freePronunciationSettings.replayKey)
            {
                string error;
                if (!freePronouncer.Speak(GameEngine.CleanEnglish(currentWord), out error)
                    && !string.IsNullOrWhiteSpace(error)) AppendToLog(error, "error");
                return true;
            }
            if (keyData == notebooks.MasteryShortcut)
            {
                MasterCurrentWord();
                return true;
            }
            if (keyData == (Keys)study.Settings.undoKey)
            {
                UndoStudy();
                return true;
            }
            if (keyData == (Keys)study.Settings.manualBackupKey)
            {
                ManualBackup();
                return true;
            }
            return false;
        }

        private void OpenFreePracticeWindow()
        {
            SelectPractice(regularPractice);
            ShowPracticeWindow();
        }

        private void ShowPracticeWindow()
        {
            if (freePracticeWindow == null || freePracticeWindow.IsDisposed) return;
            if (!freePracticeWindow.Visible) freePracticeWindow.Show(this);
            if (freePracticeWindow.WindowState == FormWindowState.Minimized)
                freePracticeWindow.WindowState = FormWindowState.Normal;
            freePracticeWindow.Activate();
            freePracticeWindow.BringToFront();
            if (practice.Current != null && practice.Current.active && currentWord == null)
                RestoreFreePracticeIfNeeded();
            if (freePaused && practice.Current != null && practice.Current.active)
                BeginFreePauseOverlay(false);
            else if (inputLine != null && inputLine.Enabled) inputLine.Focus();
            if (freeLearningTimer != null) freeLearningTimer.Refresh();
        }

        private void SaveFreePracticeWindowState()
        {
            if (practice.Current != null && practice.Current.active && freeHistoryIndex < 0)
                practice.SavePosition(engine, inputLine == null ? string.Empty : inputLine.Text,
                    exampleRevealStage, freeDictationMeaningShown, freePaused);
            if (freePronouncer != null) freePronouncer.Stop();
            if (freeLearningTimer != null) freeLearningTimer.Refresh();
            ArchiveStaleProblemFreeSession();
        }

        private bool ArchiveStaleProblemFreeSession()
        {
            PracticeSessionState session = practice.Current;
            if (session == null || !session.active || session.kind != "problem_free"
                || string.Equals(session.studyDate, StudyStore.StudyDayKey(DateTime.Now),
                    StringComparison.Ordinal)) return false;
            if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
            practice.FinishCurrent();
            practice.SaveFeedback(null);
            freeFeedback = null;
            currentWord = null;
            freePaused = false;
            if (freePauseButton != null) freePauseButton.Visible = false;
            if (freeStartButton != null) freeStartButton.Visible = true;
            if (freeEndButton != null) freeEndButton.Enabled = false;
            if (freeProgress != null) freeProgress.Visible = false;
            if (logArea != null)
            {
                logArea.ClearContent();
                AppendToLog("上一学习日的错题自由模式已按实际作答记录自动归档。", "normal");
            }
            RefreshModeSelection();
            return true;
        }

        private void UpdateDailyButtons()
        {
            if (homeDashboard == null) return;
            dashboardGoal = ledger.Snapshot(DateTime.Now);
            LearningDay day = ledger.ForDay(dashboardGoal.Day);
            dailyMetrics[0] = day.Practiced("new").ToString();
            dailyMetrics[1] = day.Practiced("list_review").ToString();
            dailyMetrics[2] = day.Practiced("problem_review").ToString();
            dailyMetrics[3] = day.Practiced("free").ToString();
            RefreshModeSelection();
        }

        internal void OpenFreeSettings()
        {
            if (IsDisposed || Disposing) return;
            DisplayMode("free");
            OpenStudySettings();
        }

        private void OpenStudySettings()
        {
            ShowSettingsPage(homeDashboard.SelectedKey == "free" ? "自由练习" : "每日计划");
        }

        private void ShowSettingsPage(string page)
        {
            bool review, coverage;
            GameEngine prepared;
            Form owner = freePracticeWindow != null && freePracticeWindow.Visible && freePracticeWindow.ContainsFocus
                ? (Form)freePracticeWindow : this;
            using (StudySettingsForm form = new StudySettingsForm(study, notebooks, loader,
                backups, appearance, settingsPanel, CollectFreeSettingsControls))
            {
                form.BookChanged += RefreshPracticeBooks;
                form.ClearWrongRequested += ClearWrongWords;
                form.EnableFreeStart(regularPractice, options => SelectedFreeWords(options, true),
                    SaveRoundBeforeSwitch, SaveForBackup);
                form.SelectTab(page);
                try { form.ShowDialog(owner); }
                finally { form.DetachFreeSettings(); }
                review = form.ReviewRequested;
                coverage = form.CoverageRequested;
                prepared = form.PreparedPractice;
            }
            if (prepared != null) ResetPracticeWindow(regularPractice, false);
            RefreshAfterSettings();
            if (prepared != null) ShowSavedRound(prepared);
            else if (coverage) StartCoveragePractice();
            else if (review) StartReview();
            else if (owner == freePracticeWindow && !freePaused && freeFeedback == null
                && freeHistoryIndex < 0 && inputLine.CanFocus) inputLine.Focus();
        }

        private AppearanceSettings appliedAppearance;

        private void RefreshAfterSettings()
        {
            UiPalette.Select(study.Settings.uiPalette, this, freePracticeWindow, settingsPanel);
            if (!ReferenceEquals(appliedAppearance, appearance.Settings)
                || appearance.HideWallpapers != study.Settings.hideWallpapers)
            {
                appearance.HideWallpapers = study.Settings.hideWallpapers;
                ApplyAppearance();
                if (freeSummary != null) freeSummary.SetAppearance(appearance, "free");
                if (freePaused && freePauseOverlay.Visible) RefreshFreePauseOverlay();
            }
            PopulateBooks();
            ApplyFreeSettingsControls();
            if (UsesFreeRetrySettings) engine.RetryOnWrong = study.Settings.freeRetryOnWrong;
            if (freePronouncer != null) freePronouncer.Dispose();
            freePronunciationSettings = new PronunciationStore(projectRoot).Settings;
            freePronouncer = new WordPronouncer(freePronunciationSettings, this, FreeSpeechUnavailable);
            if (!freePaused && freeFeedback == null && freeHistoryIndex < 0 && currentWord != null
                && practice.Current != null && practice.Current.active)
                DisplayedFreeTaskIsCurrent();
            UpdateDailyButtons();
        }

        private void OpenStudySession(string kind)
        {
            if (!EnsureDictationAvailable(kind, false)) return;
            if (study.Resume(kind) == null) { UpdateDailyButtons(); return; }
            using (StudySessionForm form = new StudySessionForm(study, notebooks, ManualBackup, appearance, ledger))
                form.ShowDialog(this);
            UpdateDailyButtons();
            UpdateReviewButtonCount();
        }

        private void ApplyFreeSettingsControls()
        {
            if (questionWord == null) return;
            questionWord.Checked = study.Settings.freeSpelling;
            questionExample.Checked = study.Settings.freeExample;
            questionDictation.Checked = study.Settings.freeDictation;
            orderSequential.Checked = study.Settings.freeQuestionOrder == "sequential";
            orderUnitRandom.Checked = study.Settings.freeQuestionOrder == "unit_random";
            orderRandom.Checked = study.Settings.freeQuestionOrder == "book_random";
            contentAll.Checked = study.Settings.freeContentMode == "all";
            contentWords.Checked = study.Settings.freeContentMode == "words_only";
            contentPhrases.Checked = study.Settings.freeContentMode == "phrases_only";
            showFirstLetter.Checked = study.Settings.freeShowFirstLetter;
            SelectRetryChoice();
            freeSource.SelectedIndex = study.Settings.freeSource == "favorites" ? 1 : 0;
            RefreshFavoriteFolderChoices(true);
            UpdateFreeSourceControls();
        }

        private void CollectFreeSettingsControls(StudySettings target, bool includePracticeChoices)
        {
            if (target == null || bookList == null) return;
            SaveFreeRange(target);
            target.freeSource = freeSource.SelectedIndex == 1 ? "favorites" : "units";
            FavoriteFolder favoriteFolder = freeFavoriteFolder.SelectedItem as FavoriteFolder;
            target.freeFavoriteFolderId = favoriteFolder == null ? string.Empty : favoriteFolder.id;
            target.freeContentMode = contentWords.Checked ? "words_only"
                : contentPhrases.Checked ? "phrases_only" : "all";
            target.freeShowFirstLetter = showFirstLetter.Checked;
            target.freeRetryOnWrong = freeRetryChoice.SelectedIndex != 2;
            target.freeRetryAtEnd = freeRetryChoice.SelectedIndex == 1;
            if (!includePracticeChoices) return;
            target.freeExample = questionExample.Checked;
            target.freeDictation = questionDictation.Checked;
            target.freeSpelling = questionWord.Checked;
            target.freeQuestionOrder = orderUnitRandom.Checked ? "unit_random"
                : orderRandom.Checked ? "book_random" : "sequential";
        }

        private bool EnsureDictationAvailable(string kind, bool free)
        {
            bool resuming = free && practice.Current != null && practice.Current.active;
            bool enabled = free ? resuming || (questionDictation != null && questionDictation.Checked)
                : study.DictationEnabled(kind);
            if (!enabled) return true;
            PronunciationSettings settings = new PronunciationStore(projectRoot).Settings;
            if (settings.enabled && WordPronouncer.HasVoices()) return true;
            bool hasAlternative = free
                ? (resuming ? practice.Current.engine.modes.Any(x => x != "dictation")
                    : questionExample.Checked || questionWord.Checked)
                : kind == "new" ? study.Settings.newExample || study.Settings.newSpelling
                : kind == "list_review" ? study.Settings.listExample || study.Settings.listSpelling
                : study.Settings.problemExample || study.Settings.problemSpelling;
            if (!ConfirmDictationFallback(settings.enabled, hasAlternative, resuming, free)) return false;
            if (free) freeDictationTemporarilyDisabled = true;
            else study.TemporarilyDisableDictation(kind);
            return true;
        }

        private void StartDailyNew()
        {
            try
            {
                if (!ResolveCrossDay("new")) return;
                if (!EnsureDictationAvailable("new", false)) return;
                if (study.ActiveFor("new") != null) { OpenStudySession("new"); return; }
                using (QuotaForm form = new QuotaForm(study, loader))
                {
                    if (form.ShowDialog(this) != DialogResult.OK) return;
                    study.ExtractNew(form.Quotas, DateTime.Now);
                }
                OpenStudySession("new");
            }
            catch (Exception error) { ShowDarkDialog("新学无法开始", error.Message, false); }
        }

        private void StartDailyList()
        {
            if (!ResolveCrossDay("list_review")) return;
            if (!EnsureDictationAvailable("list_review", false)) return;
            if (study.ActiveFor("list_review") != null) { OpenStudySession("list_review"); return; }
            try
            {
                using (ListReviewSelectionForm form = new ListReviewSelectionForm(study))
                {
                    if (form.ShowDialog(this) != DialogResult.OK) return;
                    if (form.UseAutomatic) study.StartListReview(DateTime.Now);
                    else study.StartSelectedListReview(form.SelectedIds, DateTime.Now);
                }
                OpenStudySession("list_review");
            }
            catch (Exception error) { ShowDarkDialog("列表复习无法开始", error.Message, false); }
        }

        private void StartDailyProblems()
        {
            if (!ResolveCrossDay("problem_review")) return;
            if (!EnsureDictationAvailable("problem_review", false)) return;
            if (study.ActiveFor("problem_review") != null) { OpenStudySession("problem_review"); return; }
            try { study.StartProblemReview(DateTime.Now); OpenStudySession("problem_review"); }
            catch (Exception error) { ShowDarkDialog("错题复习无法开始", error.Message, false); }
        }

        private void EndDaily(string kind)
        {
            StudyList active = study.ActiveFor(kind);
            if (active == null) return;
            string title = kind == "new" ? "新学" : kind == "list_review" ? "历史列表复习" : "错题复习";
            string message = "确定手动结束“" + title + "”当前列表吗？\n\n"
                + (kind == "new"
                    ? "已经完成本部分全部要求的单词会保留；未完成单词回到普通未抽取池，不额外提高优先级。"
                    : kind == "list_review"
                    ? "本次作答记录会保留，未完成部分回归原列表。以后手动选择该列表时，完整列表会一起出现。"
                    : "本次临时抽取列表会结束；单词仍按当前归属留在错题本或易错本中。")
                + (study.Settings.backupBeforeManualEnd
                    ? "\n\n执行前会自动创建一份手动备份；可在设置中关闭。"
                    : "\n\n当前已关闭结束前自动备份；可在设置中重新开启。" );
            if (MessageBox.Show(this, message, "结束当前列表", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes) return;
            ExecuteEndDaily(kind);
        }

        private bool ResolveCrossDay(string kind)
        {
            StudyList active = study.ActiveFor(kind);
            if (active == null || !study.IsCrossDay(active, DateTime.Now)) return true;
            string title = kind == "new" ? "新学" : kind == "list_review"
                ? "历史列表复习" : "错题复习";
            string detail = kind == "new"
                ? "结束后，未完成单词回到普通未抽取池。"
                : kind == "list_review"
                ? "结束后，未完成部分回归原列表；以后选择该列表时仍按完整列表复习。"
                : "结束后，本次临时列表关闭；单词仍保留在错题本或易错本。";
            DialogResult choice = MessageBox.Show(this,
                "检测到跨学习日未完成的“" + title + "”列表。\n\n"
                + "选择“是”：继续原列表\n选择“否”：结束当前列表\n选择“取消”：稍后处理\n\n"
                + detail,
                "跨日未完成列表", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.Yes)
            {
                study.ContinueCrossDay(kind, DateTime.Now);
                return true;
            }
            if (choice == DialogResult.No) ExecuteEndDaily(kind);
            return false;
        }

        private void ExecuteEndDaily(string kind)
        {
            if (study.Settings.backupBeforeManualEnd && !ManualBackup()) return;
            try
            {
                StudyEndResult result = study.EndActive(kind, DateTime.Now);
                string resultText = kind == "new"
                    ? "保留已完成单词 " + result.kept + " 个；未完成单词 " + result.released
                        + " 个已回到普通未抽取池。"
                    : kind == "list_review"
                    ? "本次记录已保存。完整列表共 " + (result.kept + result.released)
                        + " 个单词，其中 " + result.kept + " 个已完成、" + result.released
                        + " 个未完成；以后可重新选择整份列表。"
                    : "本次错题复习已结束。已完成 " + result.kept + " 个，未完成 "
                        + result.released + " 个；单词本归属保持不变。";
                ShowDarkDialog("列表已结束", resultText, false);
                UpdateDailyButtons();
            }
            catch (Exception error) { ShowDarkDialog("无法结束列表", error.Message, false); }
        }

        internal void SaveForBackup()
        {
            ProgressFiles.Run(projectRoot, delegate
            {
                if (practice.Current != null && practice.Current.active)
                {
                    if (freeLearningTimer != null) freeLearningTimer.Checkpoint();
                    practice.SavePosition(engine, freeHistoryIndex >= 0 ? practice.Current.input : inputLine.Text,
                        exampleRevealStage, freeDictationMeaningShown, freePaused);
                }
                foreach (var session in Application.OpenForms.OfType<StudySessionForm>().ToList())
                    session.SaveForBackup(study);
            });
        }

        private bool ManualBackup()
        {
            try
            {
                SaveForBackup();
                BackupInfo info = backups.Create(true, study.Settings.autoBackupKeep);
                AppendToLog("手动备份完成：" + info.createdAt.ToString("yyyy-MM-dd HH:mm:ss"), "correct");
                return true;
            }
            catch (Exception error)
            {
                ShowDarkDialog("手动备份失败", error.Message, false);
                return false;
            }
        }

        private void UndoStudy()
        {
            if (freeSummary != null || freePaused) return;
            if (freeHistoryIndex >= 0 || practice.Current == null) return;
            bool atEnd = !practice.Current.active && engine.CurrentIndex == engine.CurrentDeck.Count
                && ((awaitingFreeSummary && currentWord == null) || freeFeedback != null);
            if (!practice.Current.active && !atEnd) return;
            var restore = practice.MasteryToUndo(notebooks);
            WordEntry word = logArea.ChangeWithMastery(restore, study.Settings.reduceMotion,
                delegate { return ApplyFreeUndo(atEnd); }, logArea.ReversalTime);
            if (word != null)
            {
                if (restore == null) logArea.DismissMastery();
                UpdateFreeProgress();
                freeProgress.ResetFeedback(ledger.Snapshot(DateTime.Now));
                UpdateDailyButtons();
                UpdateFreeHistoryButtons();
            }
            AppendToLog(word == null ? "当前练习没有可安全撤销的操作。" :
                "已撤销：" + GameEngine.CleanEnglish(word), "normal");
        }

        private WordEntry ApplyFreeUndo(bool atEnd)
        {
            WordEntry word = null;
            ProgressFiles.Run(projectRoot, delegate
            {
                word = practice.Undo(engine, notebooks, study.Settings.undoLimit, atEnd);
                if (word == null) return;
                if (atEnd)
                {
                    freeEndButton.Enabled = true;
                    freePauseButton.Visible = true;
                    freeStartButton.Visible = false;
                    StartFreeTimer(practice.Current.activeMilliseconds);
                    RefreshModeSelection();
                }
                if (freeFeedback != null || atEnd)
                {
                    freeFeedback = null;
                    AskNextQuestion();
                }
                else practice.SavePosition(engine, inputLine.Text, exampleRevealStage,
                    freeDictationMeaningShown, false);
            });
            return word;
        }

        private static string ShortcutText(Keys shortcut)
        {
            if (shortcut == Keys.Enter) return "Enter";
            if (shortcut == Keys.Escape) return "Esc";
            return new KeysConverter().ConvertToString(shortcut);
        }

        private void MasterCurrentWord()
        {
            if (freeHistoryIndex >= 0) return;
            if (freeFeedback != null || freePaused || freeSummary != null) return;
            if (!DisplayedFreeTaskIsCurrent()) return;
            freePronouncer.Stop();
            WordEntry mastered = logArea.ChangeWithMastery(currentWord, study.Settings.reduceMotion, delegate
            {
                WordEntry word = null;
                practice.RecordAction(engine, notebooks, study.Settings.undoLimit, delegate
                {
                    word = engine.MasterCurrent();
                    AskNextQuestion();
                });
                return word;
            });
            if (mastered == null)
            {
                AppendToLog("当前没有可斩的单词。", "normal");
                return;
            }
            freeProgress.ShowMastered(appearance.MasteryDetail(mastered), ledger.Snapshot(DateTime.Now),
                study.Settings.reduceMotion);
        }

        private static FlowLayoutPanel SettingsColumn()
        {
            return new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Margin = Padding.Empty, BackColor = ModernUI.Card };
        }

        private static Label MakeLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.Width = 340;
            label.Height = 34;
            label.TextAlign = ContentAlignment.BottomLeft;
            label.ForeColor = Theme.Text;
            label.BackColor = Theme.Background;
            return label;
        }

        private GroupBox BuildFreeAnswerOptions()
        {
            var caption = MakeLabel("答错后");
            caption.TextAlign = ContentAlignment.MiddleLeft;
            caption.AutoSize = false;
            freeRetryChoice = new DarkComboBox { AccessibleName = "答错后如何重练" };
            freeRetryChoice.Items.AddRange(new object[] { "立即重练", "列表末尾重练", "不再重练" });
            SelectRetryChoice();
            var box = MakeChoices("答题选项", showFirstLetter);
            box.Controls.Add(caption);
            box.Controls.Add(freeRetryChoice);
            int y = 37 + Math.Max(31, Theme.UiFont.Height + 10);
            int label = TextRenderer.MeasureText(caption.Text, Theme.UiFont).Width + 8;
            box.Height = y + freeRetryChoice.Height + 14;
            box.Layout += delegate
            {
                int height = freeRetryChoice.Height;
                caption.SetBounds(15, y, label, height);
                freeRetryChoice.SetBounds(15 + label, y, Math.Max(80, box.Width - label - 32), height);
            };
            freeFavoriteTip.SetToolTip(freeRetryChoice,
                "保存后从下一次作答生效。选列表末尾重练时，原题会移到队尾，再错就再次排到队尾。");
            return box;
        }

        private void SelectRetryChoice()
        {
            freeRetryChoice.SelectedIndex = !study.Settings.freeRetryOnWrong ? 2
                : study.Settings.freeRetryAtEnd ? 1 : 0;
        }

        private static RadioButton MakeRadio(string text, bool isChecked)
        {
            RadioButton radio = new SettingsRadio();
            radio.Text = text;
            radio.Checked = isChecked;
            radio.AutoSize = true;
            radio.ForeColor = Theme.Text;
            radio.BackColor = Theme.Background;
            return radio;
        }

        private static CheckBox MakeCheckBox(string text, bool isChecked)
        {
            CheckBox checkBox = new SettingsCheck();
            checkBox.Text = text;
            checkBox.Checked = isChecked;
            checkBox.AutoSize = true;
            checkBox.ForeColor = Theme.Text;
            checkBox.BackColor = Theme.Background;
            return checkBox;
        }

        private static GroupBox MakeRadioGroup(string title, params RadioButton[] radios)
        {
            return MakeChoices(title, radios);
        }

        private static GroupBox MakeCheckGroup(string title, params CheckBox[] checks)
        {
            return MakeChoices(title, checks);
        }

        private static GroupBox MakeChoices(string title, params Control[] options)
        {
            int line = Math.Max(31, Theme.UiFont.Height + 10);
            GroupBox group = new ModernGroupBox { Text = title, Width = 340,
                Height = 50 + options.Length * line, ForeColor = Theme.Text, BackColor = ModernUI.Card };
            for (int i = 0; i < options.Length; i++)
            {
                options[i].Location = new Point(15, 37 + i * line);
                group.Controls.Add(options[i]);
            }
            return group;
        }

        private static Button MakeButton(string text)
        {
            ModernButton button = new ModernButton();
            button.Text = text;
            button.Width = 340;
            button.Height = 46;
            button.Margin = new Padding(3, 6, 3, 0);
            return button;
        }

        // The WPF dashboard owns mode selection. Rendering the same state in a
        // second, hidden WinForms tree used to trigger layout on every answer.
        private void RefreshModeSelection()
        {
            if (homeDashboard != null) DisplayMode(homeDashboard.SelectedKey);
        }

        private void DisplayMode(string key)
        {
            bool free = key == "free";
            bool active = free ? regularPractice.Active != null
                : study.ActiveFor(key) != null;
            string eyebrow, title, description, status, action;
            switch (key)
            {
                case "list_review":
                    eyebrow = "02  REVIEW";
                    title = "回顾列表";
                    description = "按时间回看最近学过的单词。";
                    status = active ? "上次的列表可以继续，也可以手动结束" : "从历史列表中按设定数量开始复习";
                    action = active ? "继续列表复习" : "开始复习（" + study.Settings.listCount + " 列表）";
                    break;
                case "problem_review":
                    eyebrow = "03  FOCUS";
                    title = "攻克错词";
                    description = "集中练习错题与易错词。";
                    status = active ? "上次的错词复习可以继续，也可以手动结束" : "按优先级混合抽取错题本与易错本";
                    action = active ? "继续错词复习" : "开始复习（" + study.Settings.problemCount + " 词）";
                    break;
                case "free":
                    eyebrow = "04  FREE PRACTICE";
                    title = "自由练习";
                    description = "可跨词书勾选单元，自选顺序和题型。";
                    status = active ? (regularPractice.Active.paused ? "已暂停，回来后可以继续" : "自由练习进行中")
                        : (study.Settings.freeSource == "favorites" ? "练习来源  ·  收藏夹" : FreeRangeSummary());
                    action = active ? "继续自由练习" : "打开自由练习";
                    break;
                default:
                    eyebrow = "01  NEW WORDS";
                    title = "学习新词";
                    description = "按词书抽取，先看后练。";
                    status = active ? "上次的新学列表可以继续，也可以手动结束" : "完成预习后进入所选题型练习";
                    action = active ? "继续新学" : "开始新学（" + study.Settings.newCount + " 词）";
                    break;
            }
            homeDashboard.SetGoal(dashboardGoal, study.Settings.reduceMotion);
            homeDashboard.UpdateState(dailyMetrics, key, eyebrow, title, description, status,
                action, true, free ? "练习设置" : "结束列表", free || active);
        }

        private void ExecuteHomeAction(bool secondary)
        {
            if (homeDashboard == null) return;
            string key = homeDashboard.SelectedKey;
            if (secondary)
            {
                if (key == "free")
                {
                    if (onboarding == null || !onboarding.HandleHomeSettingsRequested()) OpenStudySettings();
                    return;
                }
                StudyList active = study.ActiveFor(key);
                if (active != null && key != "free") EndDaily(key);
                return;
            }
            if (key == "list_review") StartDailyList();
            else if (key == "problem_review") StartDailyProblems();
            else if (key == "free") OpenFreePracticeWindow();
            else StartDailyNew();
        }

        private void UpdateFreeSourceControls()
        {
            bool byUnits = freeSource == null || freeSource.SelectedIndex != 1;
            if (unitOptions != null)
                foreach (var item in unitOptions) item.Visible = item.Enabled = byUnits;
            if (favoriteOptions != null)
                foreach (var item in favoriteOptions) item.Visible = item.Enabled = !byUnits;
        }

        private void RefreshFavoriteFolderChoices(bool fromSettings)
        {
            if (freeFavoriteFolder == null) return;
            var labels = notebooks.FavoriteFolders.SelectMany(x => new[] { x.id, x.name }).ToArray();
            if (!fromSettings && folderLabels != null && labels.SequenceEqual(folderLabels)) return;
            folderLabels = labels;
            FavoriteFolder previous = freeFavoriteFolder.SelectedItem as FavoriteFolder;
            string selected = fromSettings || previous == null ? study.Settings.freeFavoriteFolderId : previous.id;
            freeFavoriteFolder.BeginUpdate();
            try
            {
                freeFavoriteFolder.Items.Clear();
                freeFavoriteFolder.Items.Add(new FavoriteFolder { id = string.Empty, name = "全部收藏（去重）" });
                foreach (FavoriteFolder folder in notebooks.FavoriteFolders) freeFavoriteFolder.Items.Add(folder);
                int index = freeFavoriteFolder.Items.Cast<FavoriteFolder>().ToList().FindIndex(x => x.id == selected);
                freeFavoriteFolder.SelectedIndex = index < 0 ? 0 : index;
            }
            finally { freeFavoriteFolder.EndUpdate(); }
        }

        private Dictionary<string, string> LoadKeybindings()
        {
            Dictionary<string, string> defaults = new Dictionary<string, string>
            {
                { "/skip", "action_skip_no_penalty" },
                { "/clc", "action_clear_cache" },
                { "/clear", "action_clear_screen" },
                { "/review", "action_start_review" },
                { "/master", "action_master_word" }
            };

            string file = Path.Combine(projectRoot, "keybindings.json");
            try
            {
                if (!File.Exists(file))
                {
                    ProgressFiles.AtomicWrite(file, new JavaScriptSerializer().Serialize(defaults));
                    return defaults;
                }

                Dictionary<string, string> loaded = new JavaScriptSerializer()
                    .Deserialize<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8));
                if (loaded == null) return defaults;
                if (!loaded.ContainsKey("/master")) loaded["/master"] = defaults["/master"];

                // Older profiles bound a bare "a" to skip. It must be graded even
                // when wrong. Retire only that alias, without rewriting the file.
                foreach (string alias in new[] { "a", "A" })
                {
                    string action;
                    if (!loaded.TryGetValue(alias, out action) || action != defaults["/skip"]) continue;
                    loaded.Remove(alias);
                    if (!loaded.ContainsKey("/skip")) loaded["/skip"] = action;
                }
                return loaded;
            }
            catch
            {
                return defaults;
            }
        }

        private void StartGame()
        {
            SelectPractice(regularPractice);
            ClearFreeSummary();
            if (practice.Current != null && practice.Current.active)
            {
                if (!ArchiveStaleProblemFreeSession())
                {
                    RestoreFreePracticeIfNeeded();
                    if (freePaused) ResumeFreePractice();
                    return;
                }
            }
            bool favorites = freeSource.SelectedIndex == 1;
            if (!favorites && !freeBooks.Any(book => book.Selected.Count > 0))
            {
                ShowDarkDialog("提示", "请在「练习设置」中勾选至少一个单元，可以跨词书选择。", false);
                return;
            }
            if (!questionExample.Checked && !questionDictation.Checked && !questionWord.Checked)
            {
                ShowDarkDialog("提示", "请至少启用一种自由练习题型。", false);
                return;
            }
            freeDictationTemporarilyDisabled = false;
            if (!EnsureDictationAvailable("free", true)) return;

            CollectFreeSettingsControls(study.Settings, true);
            study.SaveSettings();
            engine.StartDeck(SelectedFreeWords(study.Settings, true), questionExample.Checked,
                questionDictation.Checked && !freeDictationTemporarilyDisabled, questionWord.Checked,
                study.Settings.freeTaskOrder, showFirstLetter.Checked, study.Settings.freeRetryOnWrong, favorites);

            if (engine.CurrentDeck.Count == 0)
            {
                ShowDarkDialog("无法开始", "所选范围内没有符合条件的题目。", false);
                return;
            }
            BeginPreparedDeck(favorites ? "favorites" : "free");
        }

        private void StartReview()
        {
            SelectPractice(regularPractice);
            ClearFreeSummary();
            if (practice.Current != null && practice.Current.active)
            {
                if (!ArchiveStaleProblemFreeSession())
                {
                    RestoreFreePracticeIfNeeded();
                    return;
                }
            }
            bool problemDictation = study.Settings.problemFreeDictation;
            if (problemDictation && !EnsureProblemFreeDictationAvailable(ref problemDictation)) return;
            if (!engine.StartProblemFreeMode(notebooks.GetProblemWords(),
                study.Settings.problemFreeExample, problemDictation,
                study.Settings.problemFreeSpelling, study.Settings.problemFreeTaskOrder,
                study.Settings.problemFreeShowFirstLetter,
                study.Settings.problemFreeRetryOnWrong))
            {
                ShowDarkDialog("提示", "错题本和易错本中没有可练习的单词。", false);
                return;
            }
            BeginPreparedDeck("problem_free");
        }

        private bool EnsureProblemFreeDictationAvailable(ref bool includeDictation)
        {
            if (!includeDictation) return true;
            PronunciationSettings settings = new PronunciationStore(projectRoot).Settings;
            if (settings.enabled && WordPronouncer.HasVoices()) return true;
            bool hasAlternative = study.Settings.problemFreeExample
                || study.Settings.problemFreeSpelling;
            if (!ConfirmDictationFallback(settings.enabled, hasAlternative, false, true)) return false;
            includeDictation = false;
            return true;
        }

        private bool ConfirmDictationFallback(bool speechEnabled, bool hasAlternative, bool resuming, bool free)
        {
            Form owner = free && freePracticeWindow != null && freePracticeWindow.Visible
                ? freePracticeWindow : (Form)this;
            string confirm = hasAlternative ? "“是”" : "“确定”";
            string message = speechEnabled
                ? "Windows 暂无可用的英语语音。选择" + confirm + "打开系统语音设置。"
                : "单词朗读已关闭。选择" + confirm + "打开设置，在「单词朗读」中启用朗读。";
            if (hasAlternative)
                message += free ? "\n选择“否”关闭本轮听写。只剩例句填空时，缺例句的词改练拼写。" : "\n选择“否”在本次运行中关闭该模块的听写。";
            else
                message += resuming ? "\n这轮只有听写题。恢复语音后可以从原题继续。"
                    : "\n当前只启用了听写。也可返回设置，启用其他题型。";
            DialogResult choice = MessageBox.Show(owner, message, "听写语音不可用",
                hasAlternative ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning, hasAlternative ? MessageBoxDefaultButton.Button3 : MessageBoxDefaultButton.Button2);
            if (choice == DialogResult.Yes || choice == DialogResult.OK)
            {
                if (!speechEnabled) ShowSettingsPage("单词朗读");
                else
                {
                    try { Process.Start(new ProcessStartInfo("ms-settings:speech") { UseShellExecute = true }); }
                    catch { ShowDarkDialog("语音设置", "无法打开系统设置，请手动安装 Windows 英语语音。", false); }
                }
            }
            return hasAlternative && choice == DialogResult.No;
        }

        private void UpdateFreeProgress()
        {
            // The deck cursor also advances after skips and non-retried errors.
            // Count each successfully answered task once, including after reload.
            freeProgress.Completed = practice.Current == null ? 0 : practice.CurrentAttempts()
                .Where(x => x.correct)
                .Select(x => x.taskIndex).Distinct().Count();
        }

        private void AskNextQuestion()
        {
            freePronouncer.Stop();
            freeHistoryIndex = -1;
            freeFeedback = null; freeNextButton.Enabled = false; freeNextButton.Text = "下一题"; freeReplayButton.Enabled = false;
            inputLine.Enabled = true;
            logArea.ClearContent();
            currentWord = engine.GetNextQuestion();
            awaitingFreeSummary = currentWord == null;
            UpdateFreeFavoriteButton();
            UpdateFreeHistoryButtons();
            exampleRevealStage = 0;
            freeDictationMeaningShown = false;
            if (currentWord == null)
            {
                if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
                if (practice.Current != null && practice.Current.active) practice.FinishCurrent();
                logArea.Topic("本轮完成", "");
                logArea.Add("所有题目已完成", "correct");
                freeAnswerBar.Resting("查看本轮结算", "Enter");
                freeNextButton.Enabled = true; freeNextButton.Text = "查看结算";
                freeEndButton.Enabled = false;
                inputLine.Clear();
                inputLine.Enabled = false;
                freePauseButton.Visible = false;
                freeStartButton.Visible = true;
                freeStartButton.Text = "自由练习";
                RefreshModeSelection();
                freeProgress.Visible = true;
                freeProgress.Total = Math.Max(1, engine.CurrentDeck.Count);
                UpdateFreeProgress();
                UpdateReviewButtonCount();
                return;
            }

            if (engine.QuestionMode == "example")
            {
                int scanned = 0;
                while (currentWord != null && engine.GetExampleQuestion() == null)
                {
                    engine.CurrentIndex++;
                    scanned++;
                    if (scanned >= engine.CurrentDeck.Count) break;
                    currentWord = engine.GetNextQuestion();
                }

                if (currentWord == null || scanned >= engine.CurrentDeck.Count)
                {
                    AppendToLog("\n--- 错误：当前牌组中没有有效的例句数据！---", "error");
                    AppendToLog("请检查 CSV 文件中的 examples 列，确保包含 [[ 标记。", "normal");
                    inputLine.Enabled = false;
                    return;
                }
            }

            int[] progress = engine.GetProgress();
            freeProgress.Visible = true;
            freeProgress.Total = Math.Max(1, progress[1]);
            UpdateFreeProgress();
            ReprintCurrentQuestion();
            logArea.EnterQuestion(study.Settings.reduceMotion);
            if (engine.QuestionMode == "dictation")
            {
                string speechError;
                if (!freePronouncer.Speak(GameEngine.CleanEnglish(currentWord), out speechError)
                    && !string.IsNullOrWhiteSpace(speechError))
                    AppendToLog("  听写朗读失败：" + speechError, "error");
                lastFreeDictationSpoken = currentWord;
            }

            freeReplayButton.Enabled = currentWord != null && freePronunciationSettings.enabled;
            if (inputLine.TextLength > 0) inputLine.Clear();
            if (!inputLine.Focused) inputLine.Focus();
            if (practice.Current != null && practice.Current.active)
                practice.SavePosition(engine, inputLine.Text, exampleRevealStage,
                    freeDictationMeaningShown, freePaused);
        }

        private static string ExtractChineseHint(WordEntry word)
        {
            return GameEngine.ChineseHint(word);
        }

        private bool IsFreeExampleActive()
        {
            return freeHistoryIndex < 0 && freeFeedback == null && currentWord != null && engine.QuestionMode == "example"
                && engine.GetExampleQuestion() != null;
        }

        private bool IsFreeDictationActive()
        {
            return freeHistoryIndex < 0 && freeFeedback == null && currentWord != null && engine.QuestionMode == "dictation";
        }

        private void RevealFreeDictationMeaning()
        {
            if (!IsFreeDictationActive() || !study.Settings.dictationMeaningHint
                || ExampleRevealFlow.HasTypedAnswer(inputLine.Text) || freeDictationMeaningShown) return;
            freeDictationMeaningShown = true;
            logArea.ClearContent();
            ReprintCurrentQuestion();
            logArea.ScrollToBottom();
            if (practice.Current != null && practice.Current.active)
                practice.SavePosition(engine, inputLine.Text, exampleRevealStage, true, freePaused);
            inputLine.Focus();
        }

        private void AdvanceFreeExampleOrSubmit()
        {
            if (!IsFreeExampleActive()) return;
            bool firstLetter = study.Settings.exampleFirstLetterHints;
            if (ExampleRevealFlow.ReadyToSubmit(exampleRevealStage, firstLetter))
            {
                SubmitAnswer();
                return;
            }

            exampleRevealStage = ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter);
            logArea.ClearContent();
            ReprintCurrentQuestion();
            if (ExampleRevealFlow.ShowsMeaning(exampleRevealStage, firstLetter)) logArea.ScrollToBottom();
            else logArea.KeepScrollPosition();
            if (practice.Current != null && practice.Current.active)
                practice.SavePosition(engine, inputLine.Text, exampleRevealStage,
                    freeDictationMeaningShown, freePaused);
            inputLine.Focus();
        }

        private void InputLineOnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            if (IsFreeExampleActive())
            {
                if (ExampleRevealFlow.HasTypedAnswer(inputLine.Text))
                {
                    exampleRevealStage = ExampleRevealFlow.LastRevealStage(
                        study.Settings.exampleFirstLetterHints);
                    SubmitAnswer();
                }
                return;
            }
            if (IsFreeDictationActive() && !ExampleRevealFlow.HasTypedAnswer(inputLine.Text))
            {
                RevealFreeDictationMeaning();
                return;
            }
            SubmitAnswer();
        }

        private bool DisplayedFreeTaskIsCurrent()
        {
            if (currentWord == null) return false;
            int displayed = engine.CurrentIndex;
            if (currentWord.Equals(engine.GetNextQuestion()) && displayed == engine.CurrentIndex) return true;
            // Editing a notebook may move the engine to the next word. Show it
            // before applying an answer, shortcut or mastery to that new word.
            AskNextQuestion();
            return false;
        }

        private void SubmitAnswer()
        {
            if (freeHistoryIndex >= 0 || freeFeedback != null || freePaused || freeSummary != null) return;
            if (IsFreeExampleActive() && !ExampleRevealFlow.ReadyToSubmit(exampleRevealStage,
                study.Settings.exampleFirstLetterHints)) return;
            if (!DisplayedFreeTaskIsCurrent()) return;
            string userInput = inputLine.Text.Trim();
            string action;
            if (keybindings.TryGetValue(userInput, out action)
                && !IsTypedAnswer(userInput))
            {
                inputLine.Clear();
                HandleAction(action);
                return;
            }

            if (currentWord == null)
            {
                inputLine.Clear();
                return;
            }

            practice.RecordAction(engine, notebooks, study.Settings.undoLimit,
                delegate { RecordFreeAnswer(userInput); });
        }

        private bool IsTypedAnswer(string text)
        {
            // An accepted answer takes priority over a custom non-slash command.
            if (currentWord == null || text.StartsWith("/", StringComparison.Ordinal)) return false;
            ExampleQuestion question = engine.QuestionMode == "example" ? engine.GetExampleQuestion() : null;
            return study.IsCorrect(currentWord, text, engine.QuestionMode, question == null ? null : question.answers);
        }

        private bool UsesFreeRetrySettings
        {
            get
            {
                var session = practice.Current;
                return session != null && session.active && (session.kind == "coverage"
                    || (practice == regularPractice && (string.IsNullOrEmpty(session.kind)
                        || session.kind == "free" || session.kind == "favorites")));
            }
        }

        private void RecordFreeAnswer(string userInput)
        {
            if (freeLearningTimer != null) freeLearningTimer.Checkpoint();
            int answeredIndex = engine.CurrentIndex;
            string answeredMode = engine.QuestionMode;
            WordEntry answeredWord = currentWord;
            ExampleQuestion example = answeredMode == "example" ? engine.GetExampleQuestion() : null;
            bool problemFree = practice.Current != null
                && practice.Current.kind == "problem_free";
            bool firstAttempt = !practice.HasAttempt(answeredIndex);
            DateTime answeredAt = DateTime.Now;
            GoalProgress before = ledger.Snapshot(answeredAt);
            AnswerOutcome outcome = problemFree
                ? engine.CheckAnswer(userInput, delegate(WordEntry word, bool correct,
                    string mode, bool first)
                {
                    return notebooks.RecordStudyAnswer(word, correct, mode, first,
                        study.Settings.exampleCorrectTarget,
                        study.Settings.dictationCorrectTarget,
                        study.Settings.spellingCorrectTarget, answeredAt);
                }, firstAttempt)
                : engine.CheckAnswer(userInput);
            AnswerFeedback answeredFeedback = AnswerFeedback.Create(answeredWord, userInput,
                answeredMode, outcome, outcome.Correct ? null : example != null
                    ? (IEnumerable<string>)example.answers : study.AcceptedAnswers(answeredWord));
            if (practice.Current != null && practice.Current.active)
                practice.RecordAttempt(answeredWord, answeredMode, answeredIndex,
                    outcome.Correct, answeredAt, answeredFeedback);
            if (problemFree)
                notebooks.RecordProblemReviewActivity(answeredWord, outcome.Correct,
                    outcome.Correct && ProblemFreeWordCompleted(answeredWord, answeredIndex),
                    answeredAt);
            bool deferred = !outcome.Correct && UsesFreeRetrySettings && engine.RetryOnWrong
                && study.Settings.freeRetryAtEnd;
            if (deferred)
                practice.DeferWrongAnswer(engine, answeredIndex);
            else if (!outcome.Correct && (engine.RetryOnWrong
                || (!UsesFreeRetrySettings && engine.GetNextQuestion() == null)))
                engine.CurrentIndex = answeredIndex;
            freeFeedback = answeredFeedback;
            practice.SavePosition(engine, string.Empty, 0, false, false);
            practice.SaveFeedback(freeFeedback);
            if (engine.GetNextQuestion() == null)
            {
                if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
                practice.FinishCurrent();
            }
            UpdateReviewButtonCount();
            UpdateDailyButtons();
            if (outcome.Correct)
            {
                int streak = LearningLedger.TrailingRun(practice.CurrentAttempts().Select(a => a.correct));
                freeProgress.ShowResult(before, dashboardGoal, streak, !firstAttempt, study.Settings.reduceMotion);
                freePronouncer.Stop(); freeFeedback = null; practice.SaveFeedback(null);
                AskNextQuestion();
                return;
            }
            ShowFreeFeedback();
            UpdateFreeProgress();
            if (deferred) freePronouncer.Stop();
            else ReplayFreeWord();
        }

        private bool ProblemFreeWordCompleted(WordEntry word, int currentTaskIndex)
        {
            if (practice.Current == null || practice.Current.kind != "problem_free") return false;
            string key = DataLoader.WordKey(word);
            List<int> planned = engine.CurrentDeck.Select((entry, index) => new { entry, index })
                .Where(x => x.entry != null && DataLoader.WordKey(x.entry) == key)
                .Select(x => x.index).Distinct().ToList();
            HashSet<int> correct = new HashSet<int>(practice.Attempts.Where(x =>
                    x.sessionId == practice.Current.id && x.correct)
                .Select(x => x.taskIndex));
            correct.Add(currentTaskIndex);
            return planned.Count > 0 && planned.All(correct.Contains);
        }

        private void OpenContact(string address)
        {
            try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
            catch (Exception error) { ShowDarkDialog("无法打开链接", error.Message, false); }
        }

        private List<PracticeAttempt> FreeHistory()
        {
            return practice.CurrentAttempts().ToList();
        }

        private WordEntry FreeDisplayedWord()
        {
            if (freeHistoryIndex < 0) return freeFeedback == null ? currentWord : freeFeedback.word;
            List<PracticeAttempt> history = FreeHistory();
            if (freeHistoryIndex >= history.Count) return null;
            PracticeAttempt attempt = history[freeHistoryIndex];
            if (attempt.feedback != null) return attempt.feedback.word;
            WordEntry word = engine.CurrentDeck.FirstOrDefault(x => GameEngine.CleanEnglish(x) == attempt.word);
            return word ?? notebooks.Records.Select(x => x.word)
                .FirstOrDefault(x => GameEngine.CleanEnglish(x) == attempt.word)
                ?? new WordEntry { english = attempt.word, chinese = string.Empty, examples = string.Empty };
        }

        private void UpdateFreeFavoriteButton()
        {
            if (freeFavoriteButton == null) return;
            WordEntry word = FreeDisplayedWord();
            freeFavoriteButton.Enabled = word != null && !freePaused && freeSummary == null;
            freeFavoriteButton.Text = FavoriteUi.ButtonText(notebooks, word);
            freeFavoriteTip.SetToolTip(freeFavoriteButton, "点击多选收藏归属；"
                + ShortcutText((Keys)study.Settings.favoriteKey) + " 快捷操作“"
                + notebooks.GetFavoriteFolder(notebooks.DefaultFavoriteFolderId).name
                + "”\n当前归属：" + notebooks.FavoriteFolderNames(word));
        }

        private void ToggleFreeFavorite()
        {
            if (freePaused || freeSummary != null) return;
            WordEntry word = FreeDisplayedWord();
            if (word == null) return;
            bool added = notebooks.ToggleFavorite(word);
            UpdateFreeFavoriteButton();
            if (freePracticeWindow.Visible) freeFavoriteTip.Show((added ? "已加入“" : "已移出“")
                + notebooks.GetFavoriteFolder(notebooks.DefaultFavoriteFolderId).name + "”", freeFavoriteButton, 1800);
        }

        private void EditFreeFavoriteFolders()
        {
            if (freePaused || freeSummary != null) return;
            WordEntry word = FreeDisplayedWord(); if (word == null) return;
            FavoriteUi.EditWord(freePracticeWindow, notebooks, word); UpdateFreeFavoriteButton();
            if (inputLine.Enabled) inputLine.Focus();
        }

        private void UpdateFreeHistoryButtons()
        {
            if (freePreviousButton == null) return;
            freePreviousButton.Enabled = !freePaused && (freeHistoryIndex < 0
                ? practice.CurrentAttempts().Any() : freeHistoryIndex > 0);
            if (freeHistoryIndex >= 0)
            { freeNextButton.Enabled = true; freeNextButton.Text = "下一页"; }
        }

        private void PreviousFreePage()
        {
            if (freePaused || freeSummary != null) return;
            List<PracticeAttempt> history = FreeHistory();
            if (history.Count == 0 || freeHistoryIndex == 0) return;
            if (freeHistoryIndex < 0)
            {
                if (practice.Current.active) practice.SavePosition(engine, inputLine.Text,
                    exampleRevealStage, freeDictationMeaningShown, freePaused);
                freeHistoryIndex = history.Count - 1;
            }
            else freeHistoryIndex--;
            ShowFreeHistory();
        }

        private void NextFreePage()
        {
            if (freePaused || freeHistoryIndex < 0) return;
            if (freeHistoryIndex + 1 < FreeHistory().Count)
            { freeHistoryIndex++; ShowFreeHistory(); }
            else ReturnToLiveFreePage();
        }

        private void ShowFreeHistory()
        {
            List<PracticeAttempt> history = FreeHistory();
            if (freeHistoryIndex < 0 || freeHistoryIndex >= history.Count)
            { ReturnToLiveFreePage(); return; }
            freePronouncer.Stop();
            PracticeAttempt attempt = history[freeHistoryIndex];
            WordEntry word = FreeDisplayedWord();
            if (attempt.feedback != null) attempt.feedback.Render(logArea, appearance);
            else
            {
                logArea.ClearContent();
                logArea.Add(GameEngine.CleanEnglish(word), "word");
                logArea.AddExample(word);
                logArea.Add(PartOfSpeech.DisplayChinese(word), "meaning");
                logArea.Add(attempt.correct ? "本题答对" : "本题答错", attempt.correct ? "correct" : "error");
            }
            freeAnswerBar.Resting("只读回看，继续向后翻页", "Enter");
            logArea.Add("只读回看 " + (freeHistoryIndex + 1) + " / " + history.Count
                + "\n返回当前题继续作答，不修改进度或记录。", "normal");
            inputLine.Clear(); inputLine.Enabled = false;
            freeReplayButton.Enabled = freePronunciationSettings.enabled;
            practice.SetViewedAttempt(freeHistoryIndex);
            UpdateFreeHistoryButtons(); UpdateFreeFavoriteButton();
        }

        private void ReturnToLiveFreePage()
        {
            freeHistoryIndex = -1; practice.SetViewedAttempt(-1);
            freeNextButton.Text = "下一题";
            if (freeFeedback != null) ShowFreeFeedback();
            else if (currentWord == null) AskNextQuestion();
            else
            {
                logArea.ClearContent(); ReprintCurrentQuestion();
                inputLine.Enabled = !freePaused;
                inputLine.Text = practice.Current.input ?? string.Empty;
                inputLine.SelectionStart = inputLine.TextLength;
                freeNextButton.Enabled = false;
                freeReplayButton.Enabled = freePronunciationSettings.enabled;
                if (inputLine.Enabled) inputLine.Focus();
            }
            UpdateFreeHistoryButtons(); UpdateFreeFavoriteButton();
        }

        private void FreeSpeechUnavailable(string error)
        {
            if (freePaused || freeFeedback != null || freeSummary != null) return;
            if (IsFreeDictationActive())
            {
                freeDictationMeaningShown = true;
                ReprintCurrentQuestion();
                AppendToLog(error + " 本题请按中文释义拼写。", "normal");
            }
            else AppendToLog(error, "normal");
        }

        private void ReplayFreeWord()
        {
            if (freePaused || !freePronunciationSettings.enabled) return;
            WordEntry word = FreeDisplayedWord();
            if (word == null) return;
            string error;
            if (!freePronouncer.Speak(GameEngine.CleanEnglish(word), out error) && !string.IsNullOrEmpty(error))
                AppendToLog(error, "normal");
        }

        private void ShowFreeFeedback()
        {
            if (freeFeedback == null) return;
            currentWord = freeFeedback.word;
            freeFeedback.Render(logArea, appearance);
            if (!freeFeedback.correct) freeProgress.ShowIncorrect(ledger.Snapshot(DateTime.Now));
            inputLine.Clear(); inputLine.Enabled = false;
            freeReplayButton.Enabled = freePronunciationSettings.enabled;
            freeNextButton.Enabled = true;
            bool atEnd = engine.GetNextQuestion() == null;
            PracticeAttempt previous = practice.CurrentAttempts().LastOrDefault();
            bool retry = !atEnd && !freeFeedback.correct && previous != null
                && previous.taskIndex == engine.CurrentIndex;
            bool deferred = !atEnd && !freeFeedback.correct && previous != null
                && previous.taskIndex > engine.CurrentIndex;
            freeNextButton.Text = atEnd ? "查看结算" : retry ? "再试一次" : "下一题";
            freeAnswerBar.Resting(atEnd ? "查看本轮结算" : retry ? "再试一次"
                : deferred ? "原题已排到列表末尾，继续下一题" : "继续下一题", "Enter");
            if (atEnd) freePauseButton.Visible = false;
            freeEndButton.Enabled = practice.Current != null && practice.Current.active;
            freeNextButton.Focus();
            UpdateFreeFavoriteButton(); UpdateFreeHistoryButtons();
        }

        private void ContinueFreeFeedback()
        {
            if (freePaused) return;
            if (freeHistoryIndex >= 0) { NextFreePage(); return; }
            freePronouncer.Stop();
            bool atEnd = engine.GetNextQuestion() == null;
            ProgressFiles.Run(projectRoot, delegate
            {
                freeFeedback = null;
                practice.SaveFeedback(null);
                freeProgress.ResetFeedback(ledger.Snapshot(DateTime.Now));
                if (!atEnd) AskNextQuestion();
            });
            if (atEnd) ShowFreeSummary(false);
        }

        private void EndFreeList()
        {
            if (freePaused || practice.Current == null || !practice.Current.active) return;
            if (freeHistoryIndex >= 0) ReturnToLiveFreePage();
            string modeName = FreePracticeForm.Module(practice.Current.kind);
            string message = "确定结束当前“" + modeName + "”列表并查看结算吗？"
                + (study.Settings.backupBeforeManualEnd ? "\n结束前将创建手动备份，可在设置中关闭。" : "");
            if (MessageBox.Show(freePracticeWindow, message, "结束列表", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (study.Settings.backupBeforeManualEnd && !ManualBackup()) return;
            ShowFreeSummary(true);
        }

        private void ShowFreeSummary(bool manual)
        {
            if (practice.Current == null || freeSummary != null) return;
            awaitingFreeSummary = false;
            ProgressFiles.Run(projectRoot, delegate
            {
                if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
                practice.SavePosition(engine, string.Empty, 0, false, false);
                practice.FinishCurrent(); practice.SaveFeedback(null);
                freeFeedback = null; freePronouncer.Stop();
                freeHistoryIndex = -1; practice.SetViewedAttempt(-1);
            });
            freeSummary = new SessionSummaryView(SessionSummary.FromPractice(practice.Current, practice.Attempts, manual),
                study.Settings.timerEnabled, study.Settings.timerPrecision,
                ledger.Snapshot(DateTime.Now), study.Settings.reduceMotion);
            freeSummary.SetAppearance(appearance, "free");
            foreach (Control control in freePracticeWindow.Controls) control.Visible = false;
            freePracticeWindow.Controls.Add(freeSummary); freeSummary.BringToFront(); freeSummary.Focus();
            freeSummary.Visible = true;
            RefreshModeSelection();
        }

        private void ClearFreeSummary()
        {
            if (freeSummary == null) return;
            freePracticeWindow.Controls.Remove(freeSummary); freeSummary.Dispose(); freeSummary = null;
            foreach (Control control in freePracticeWindow.Controls)
                if (control != freePauseOverlay) control.Visible = true;
            freeStartButton.Visible = true; freePauseButton.Visible = false;
        }

        private void HandleAction(string action)
        {
            if (action == "action_skip_no_penalty")
            {
                bool removed = false;
                WordEntry skipped = null;
                practice.RecordAction(engine, notebooks, study.Settings.undoLimit, delegate
                {
                    skipped = engine.SkipWithoutPenalty(out removed);
                    if (skipped != null)
                        AppendToLog("  ⏩ 已跳过 " + GameEngine.CleanEnglish(skipped), "normal");
                    AskNextQuestion();
                });
                if (skipped == null)
                {
                    AppendToLog("游戏尚未开始。", "normal");
                    return;
                }
                UpdateReviewButtonCount();
            }
            else if (action == "action_clear_cache")
            {
                ClearWrongWords();
            }
            else if (action == "action_clear_screen")
            {
                logArea.ClearContent();
                ReprintCurrentQuestion();
            }
            else if (action == "action_start_review")
            {
                StartReview();
            }
            else if (action == "action_master_word")
            {
                MasterCurrentWord();
            }
            else
            {
                AppendToLog("未知的动作: '" + action + "'。请检查 keybindings.json。", "error");
            }
        }

        private void ReprintCurrentQuestion()
        {
            if (currentWord == null)
            {
                AppendToLog("已清屏。请在右侧开始新游戏。", "normal");
                return;
            }

            int[] progress = engine.GetProgress();
            int pending = practice.PendingRetries(engine.CurrentIndex);
            string counter = Math.Min(progress[0] + pending, progress[1]) + " / " + progress[1];
            if (pending > 0)
                counter = practice.HasAttempt(engine.CurrentIndex)
                    ? "错题重练  ·  本轮剩余 " + (progress[1] - engine.CurrentIndex) + " 题"
                    : counter + "  ·  待重练 " + pending + " 题";
            if (engine.QuestionMode == "example")
            {
                ExampleQuestion example = engine.GetExampleQuestion();
                bool firstLetter = study.Settings.exampleFirstLetterHints;
                string blanked = example == null ? string.Empty : example.Render(
                    ExampleRevealFlow.ShowsFirstLetter(exampleRevealStage, firstLetter));
                logArea.Topic("例句填空", counter);
                logArea.Add(blanked, "example");
                if (ExampleRevealFlow.ShowsMeaning(exampleRevealStage, firstLetter))
                    logArea.Add("中文释义：" + GameEngine.ChineseHint(currentWord), "meaning");
                int nextStage = ExampleRevealFlow.NextStage(exampleRevealStage, firstLetter);
                string nextAction = ExampleRevealFlow.ReadyToSubmit(exampleRevealStage, firstLetter)
                    ? " 提交答案。" : ExampleRevealFlow.ShowsFirstLetter(nextStage, firstLetter)
                        && !ExampleRevealFlow.ShowsMeaning(nextStage, firstLetter)
                        ? " 显示首字母提示。" : " 显示中文释义。";
                logArea.AddHint("按 " + ShortcutText((Keys)study.Settings.exampleHintKey) + nextAction);
            }
            else if (engine.QuestionMode == "dictation")
            {
                logArea.Topic("听写", counter);
                logArea.Add("听发音，写出英文", "normal");
                if (freeDictationMeaningShown)
                    logArea.Add("中文释义：" + PartOfSpeech.DisplayChinese(currentWord), "meaning");
                else if (study.Settings.dictationMeaningHint)
                    logArea.AddHint("输入框为空时按 " + ShortcutText((Keys)study.Settings.exampleHintKey)
                        + " 显示中文释义。");
            }
            else
            {
                string hint = ExtractChineseHint(currentWord);
                logArea.Topic("看释义拼写", counter);
                logArea.Add(string.IsNullOrEmpty(hint)
                    ? PartOfSpeech.DisplayChinese(currentWord) : hint, "meaning");
                if (engine.ShowFirstLetter)
                {
                    string answer = GameEngine.CleanEnglish(currentWord);
                    if (answer.Length > 0) logArea.AddHint("首字母提示: " + answer.Substring(0, 1));
                }
            }
        }

        private void RestoreFreePracticeIfNeeded()
        {
            PracticeSessionState session = practice.Current;
            if (session == null || !session.active || session.engine == null) return;
            if (session.kind == "problem_free"
                && !string.Equals(session.studyDate, StudyStore.StudyDayKey(DateTime.Now),
                    StringComparison.Ordinal))
            {
                practice.FinishCurrent();
                return;
            }
            practice.Resume(engine);
            if (UsesFreeRetrySettings) engine.RetryOnWrong = study.Settings.freeRetryOnWrong;
            freePracticeWindow.SetModule(session.kind);
            freeFeedback = session.feedback;
            freeEndButton.Enabled = true;
            currentWord = engine.GetNextQuestion();
            if (currentWord == null)
            {
                practice.FinishCurrent();
                return;
            }
            exampleRevealStage = session.revealStage;
            freeDictationMeaningShown = session.dictationMeaningShown;
            freePaused = session.paused;
            logArea.ClearContent();
            AppendToLog("继续" + FreePracticeForm.Module(session.kind), "normal");
            ReprintCurrentQuestion();
            inputLine.Enabled = !freePaused;
            inputLine.Text = session.input ?? string.Empty;
            inputLine.SelectionStart = inputLine.TextLength;
            freeStartButton.Visible = false;
            freePauseButton.Visible = true;
            freePauseButton.Text = freePaused ? "继续练习" : "暂停练习";
            DisplayMode("free");
            int[] current = engine.GetProgress();
            freeProgress.Visible = true;
            freeProgress.Total = Math.Max(1, current[1]);
            UpdateFreeProgress();
            StartFreeTimer(session.activeMilliseconds);
            if (freeFeedback != null) ShowFreeFeedback();
            if (!freePaused && freePracticeWindow != null && freePracticeWindow.Visible)
                inputLine.Focus();
            freeHistoryIndex = session.viewedAttemptIndex ?? -1;
            if (freeHistoryIndex >= 0) ShowFreeHistory();
            UpdateFreeFavoriteButton(); UpdateFreeHistoryButtons();
        }

        private void StartFreeTimer(long initialMilliseconds)
        {
            if (freeLearningTimer != null) freeLearningTimer.Dispose();
            freeLearningTimer = new LearningTimer(freePracticeWindow ?? (Control)this,
                freeTimerLabel, initialMilliseconds,
                study.Settings.timerEnabled, study.Settings.timerPrecision,
                delegate { return !freePaused && practice.Current != null
                    && practice.Current.active && currentWord != null; },
                delegate(long delta) { practice.AddActiveMilliseconds(delta); });
        }

        private void ToggleFreePause()
        {
            if (practice.Current == null || freeSummary != null) return;
            if (freePaused) ResumeFreePractice();
            else BeginFreePauseOverlay(true);
        }

        private void BeginFreePauseOverlay(bool persist)
        {
            logArea.DismissMastery();
            if (practice.Current == null || freeSummary != null) return;
            ProgressFiles.Run(projectRoot, delegate
            {
                if (persist) practice.SavePosition(engine, freeHistoryIndex < 0 ? inputLine.Text : practice.Current.input,
                    exampleRevealStage, freeDictationMeaningShown, true);
                if (freeLearningTimer != null) freeLearningTimer.StopAndCommit();
            });
            freePronouncer.Stop();
            freePaused = true;
            inputLine.Enabled = false;
            RefreshFreePauseOverlay();
            freePauseButton.Text = "继续练习";
            RefreshModeSelection();
            if (freeLearningTimer != null) freeLearningTimer.Refresh();
        }

        private void RefreshFreePauseOverlay()
        {
            freePauseOverlay.Visible = false;
            freePauseOverlay.Prepare(freePracticeWindow ?? (Form)this, appearance, "free");
            freePauseOverlay.Visible = true;
            freePauseOverlay.BringToFront();
        }

        private void ResumeFreePractice()
        {
            if (practice.Current == null || freeSummary != null) return;
            bool includesDictation = practice.Current.engine != null
                && practice.Current.engine.modes != null
                && practice.Current.engine.modes.Skip(engine.CurrentIndex).Any(x => x == "dictation");
            if (includesDictation && !freeDictationTemporarilyDisabled && !EnsureDictationAvailable("free", true)) return;
            ResumeFreeDeck(includesDictation && freeDictationTemporarilyDisabled);
        }

        private void ResumeFreeDeck(bool omitDictation)
        {
            int before = engine.CurrentIndex;
            if (omitDictation) engine.CoverMissingClozesBeforeOmittingDictation(practice.HasAttempt);
            bool removed = omitDictation && engine.QuestionMode == "dictation";
            if (omitDictation) practice.RemoveRemainingMode(engine, "dictation");
            WordEntry next = engine.GetNextQuestion();
            bool moved = removed || before != engine.CurrentIndex || next == null;
            currentWord = next;
            freePaused = false;
            freePauseOverlay.Visible = false;
            freePauseButton.Text = "暂停练习";
            RefreshModeSelection();
            inputLine.Enabled = freeHistoryIndex < 0;
            if (moved)
            {
                ProgressFiles.Run(projectRoot, delegate
                {
                    practice.SetViewedAttempt(-1);
                    practice.SaveFeedback(null);
                    practice.SavePosition(engine, string.Empty, 0, false, false);
                    AskNextQuestion();
                });
                if (freeLearningTimer != null) freeLearningTimer.Refresh();
                return;
            }
            practice.SavePosition(engine, freeHistoryIndex < 0 ? inputLine.Text : practice.Current.input, exampleRevealStage,
                freeDictationMeaningShown, false);
            if (freeHistoryIndex >= 0) ShowFreeHistory();
            else if (freeFeedback != null) ShowFreeFeedback();
            else { logArea.ClearContent(); ReprintCurrentQuestion(); }
            if (freeLearningTimer != null) freeLearningTimer.Refresh();
            if (inputLine.Enabled) inputLine.Focus();
        }

        private void ClearWrongWords()
        {
            Form owner = settingsPanel.FindForm() ?? (freePracticeWindow != null && freePracticeWindow.Visible
                ? (Form)freePracticeWindow : this);
            if (MessageBox.Show(owner, "确定清空错题本吗？将先备份，再移出全部错题并重置连续答对次数。作答历史、累计错误次数和收藏会保留。",
                "确认清空错题本", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            try
            {
                SaveForBackup();
                backups.Create(true, study.Settings.autoBackupKeep);
                engine.ClearWrongWordsCache();
                UpdateReviewButtonCount();
                AppendToLog("已备份并清空错题本，保留作答历史和收藏。", "normal");
                if (currentWord != null && engine.IsReviewMode) AskNextQuestion();
            }
            catch (Exception error)
            {
                MessageBox.Show(owner, "未能完成清空操作。\n" + error.Message,
                    "错题本", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void UpdateReviewButtonCount()
        {
            if (reviewButton != null && settingsPanel.Parent != null) reviewButton.Text = "错题自由模式 ("
                + notebooks.GetProblemWords().Count + ")";
        }

        private void AppendToLog(string message, string kind)
        {
            logArea.Add(message, kind);
            logArea.ScrollToBottom();
        }

        private void ApplyAppearance()
        {
            if (mainBackground != null)
                mainBackground.SetAppearance(homeDashboard == null ? appearance : null, "main");
            if (homeDashboard != null)
            {
                homeDashboard.SetAppearance(appearance);
                homeDashboard.SetPlaybackActive(ContainsFocus && WindowState != FormWindowState.Minimized);
            }
            logArea.PrepareMastery(study.Settings.reduceMotion, delegate { return currentWord; });
            logArea.SetAppearance(appearance, "free");
            TextAppearance input = appearance.Settings.text["normal"];
            freeAnswerBar.Apply(input);
            appliedAppearance = appearance.Settings;
            if (mainCenter != null)
                mainCenter.RowStyles[1].Height = Math.Max(68,
                    TextRenderer.MeasureText("Ag", inputLine.Font).Height + 30);
        }

        private void ShowHelp()
        {
            var keys = study.Settings;
            string help = "大英默写器   " + UpdateService.DisplayVersion + "\n\n"
                + "开始练习\n"
                + "• 滚轮或上下键选择模块，按 Enter 进入。每种日常练习独立保存，可跨天继续。\n"
                + "• 「设置 → 自由练习」按住 Shift 可跨书连选。Ctrl+Enter 保存并开始，Ctrl+S 仅保存。有未完成题单时，确认结算后才会开新一轮。\n"
                + "• 输入答案后按 Enter。例句留空时按 " + ShortcutText((Keys)keys.exampleHintKey) + " 可分步看提示，有内容则直接提交。\n"
                + "• 词组默认接受斜线变体、可选括号和代词，例如 dive into / in 可答 dive in。例句要用句中词形。\n"
                + "• 设置中的“答题与归档”可以关闭词组宽松判定，也可添加手动答案。\n\n"
                + "学习中心   Ctrl + J\n"
                + "• 智能复习按作答时间和题型安排练习，拼写复盘可按错因挑词。两者共用专项进度，保留普通自由练习。\n"
                + "• 学习足迹显示近 12 周的记录，还可设置每日目标和考试日期。每天 04:01 开始，答对的词去重计数，订正也算。\n"
                + "• 自建词库支持 TXT、CSV 和 XLSX，先预览再导入，或给已有词书增加单元。\n\n"
                + "常用操作\n"
                + "• " + ShortcutText((Keys)keys.pauseKey) + " 暂停或继续，" + ShortcutText((Keys)keys.undoKey)
                + " 撤销，" + ShortcutText((Keys)keys.favoriteKey) + " 收藏，"
                + ShortcutText((Keys)keys.previousPageKey) + " / " + ShortcutText((Keys)keys.nextPageKey) + " 回看和返回。\n"
                + "• 只选例句时，缺少有效填空的词自动改为拼写。点「只补缺例句词」可单独补练，不中断自由练习。\n"
                + "• 设置 → 自由练习 → 答错后，可选立即重练、列表末尾重练或不再重练。保存后从下次作答生效。\n"
                + "• 自由练习中输入 /skip 跳过，/master 标记已掌握，/review 进入错题自由模式。\n"
                + "• /clear 清空画面，/clc 经确认并备份后清空错题本。\n"
                + "• 手动结束新学时，未完成词回到候选范围，已提交的答案仍保留。\n"
                + "• 设置里按 Ctrl + F 搜索，Ctrl + S 保存。打开“外观”可预览四套配色并编辑字体与壁纸。\n"
                + "• " + ShortcutText(notebooks.MasteryShortcut) + " 斩词。字母会在题面中央被切开，撤销斩词时会重新拼合。可直接输入下一题。\n"
                + "• 在“每日计划 → 计时与动效”打开“减少动效”，斩词和还原改用静态提示，答对和达标提示仍会保留。\n\n"
                + "离线和备份\n"
                + "日常学习、复盘和词书导入均在本机运行。听写自带美音和英音。" + ShortcutText((Keys)keys.manualBackupKey) + " 可手动备份，"
                + "迁移电脑前请先退出并复制整个程序目录。\n\n"
                + (UpdateService.IsolatedPreview ? "体验版单独保存进度和设置，不会写回正式版。\n\n" : "")
                + "项目与联系\n"
                + "GitHub  https://github.com/kryptonite309/ZJU-English-dictation-tool_kry-advanced\n"
                + "QQ 邮箱  1242532684@qq.com";
            using (HelpCenterForm dialog = new HelpCenterForm(help))
            {
                dialog.ShowDialog(this);
                if (dialog.ReplayRequested && onboarding != null)
                    onboarding.Begin(true);
            }
        }

        private void ShowDarkDialog(string title, string message, bool large)
        {
            using (Form dialog = new Form())
            {
                ModernUI.ApplyAppIcon(dialog);
                dialog.Text = title;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = false;
                dialog.MaximizeBox = false;
                dialog.ShowInTaskbar = false;
                dialog.BackColor = Theme.Background;
                dialog.ForeColor = Theme.Text;
                dialog.Font = Theme.UiFont;
                dialog.ClientSize = large ? new Size(620, 470) : new Size(460, 190);

                RichTextBox messageBox = new RichTextBox();
                messageBox.Multiline = true;
                messageBox.ReadOnly = true;
                messageBox.DetectUrls = true;
                messageBox.BorderStyle = BorderStyle.None;
                messageBox.BackColor = Theme.Background;
                messageBox.ForeColor = Theme.Text;
                messageBox.Text = message;
                messageBox.ScrollBars = large ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.None;
                messageBox.LinkClicked += delegate(object sender, LinkClickedEventArgs e)
                {
                    try { Process.Start(e.LinkText); }
                    catch { }
                };
                messageBox.Location = new Point(22, 22);
                messageBox.Size = new Size(dialog.ClientSize.Width - 44, dialog.ClientSize.Height - 82);
                dialog.Controls.Add(messageBox);

                Button ok = MakeButton("确定");
                ok.Width = 96;
                ok.Height = 34;
                ok.Location = new Point(dialog.ClientSize.Width - 118, dialog.ClientSize.Height - 50);
                ok.DialogResult = DialogResult.OK;
                dialog.Controls.Add(ok);
                dialog.AcceptButton = ok;
                Theme.Apply(dialog);
                dialog.ShowDialog(settingsPanel.FindForm() ?? this);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length >= 4 && args[0] == "--restore-from" && args[2] == "--wait-pid")
                {
                    int waitPid;
                    if (!int.TryParse(args[3], out waitPid)) return 2;
                    string target = UpdateService.IsolatedPreview
                        ? AppPaths.PreviewRestoreRoot(Application.ExecutablePath) : AppPaths.FindProjectRoot();
                    new BackupService(target).CompleteRestore(args[1], waitPid);
                    return 0;
                }
                if (args.Length >= 2 && args[0] == "--backup-manual")
                {
                    string backupRoot = AppPaths.FindProjectRoot();
                    using (ProgressFiles.OpenSession(backupRoot))
                    {
                        if (OlderWindowStillOpen() || File.Exists(Path.Combine(backupRoot, "backups", "restore-pending.json")))
                            throw new IOException("目录正在使用或恢复中，请完成恢复并退出学习窗口后重试。");
                        ProgressFiles.Recover(backupRoot);
                        BackupInfo backup = new BackupService(backupRoot).Create(true, int.MaxValue);
                        File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(backup), new UTF8Encoding(false));
                    }
                    return 0;
                }
                if (UpdateService.IsolatedPreview && args.Length > 0
                    && (args[0] == "--install-after-exit" || args[0] == "--apply-update")) return 2;
                if (args.Length >= 4 && args[0] == "--install-after-exit")
                {
                    return InstallAfterExit(args[1], args[2], args[3]);
                }
                if (args.Length >= 6 && args[0] == "--apply-update")
                {
                    int waitPid;
                    if (!int.TryParse(args[4], out waitPid)) return 2;
                    return UpdateService.ApplyUpdate(args[1], args[2], args[3], waitPid, args[5]);
                }
                if (args.Length >= 2 && args[0] == "--self-test")
                {
                    return RunSelfTest(args[1]);
                }

#if REGRESSION
                if (args.Length > 0 && !File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "isolated-build.txt"))) throw new InvalidOperationException("开发测试仅允许在隔离副本中进行。");
                if (args.Length >= 3 && args[0] == "--test-notebooks")
                {
                    return NotebookTests.Run(args[1], args[2]);
                }

                if (args.Length >= 3 && args[0] == "--test-study")
                {
                    return StudyTests.Run(args[1], args[2]);
                }

                if (args.Length >= 2 && args[0] == "--test-v131")
                    return V131Tests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--test-v134")
                    return V134Tests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--test-v135")
                    return V135Tests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--test-v136")
                    return V136Tests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--test-v137")
                    return V137Tests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--test-v140")
                    return V140Tests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--test-favorite-folders")
                    return FavoriteFolderTests.Run(args[1]);

                if (args.Length >= 2 && args[0] == "--check-v140-state")
                    return V140Tests.CheckCopiedState(args[1]);

                if (args.Length >= 3 && args[0] == "--test-v120")
                {
                    return V120Tests.Run(args[1], args[2]);
                }

                if (args.Length >= 2 && args[0] == "--audit-examples")
                {
                    return AuditExamples(args[1]);
                }

                if (args.Length >= 2 && args[0] == "--audit-parts-of-speech")
                {
                    return AuditPartsOfSpeech(args[1]);
                }

                if (args.Length >= 2 && args[0] == "--migrate")
                {
                    return MigrateNotebooks(args[1]);
                }

#endif
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
#if REGRESSION
                if (args.Length >= 2 && args[0] == "--render-preview")
                {
                    return RenderPreview(args[1], args.Length >= 3 ? args[2] : null);
                }

                if (args.Length >= 3 && args[0] == "--render-onboarding")
                {
                    return RenderOnboarding(args[1], args[2]);
                }

                if (args.Length >= 2 && args[0] == "--layout-report")
                {
                    using (MainForm form = new MainForm())
                    {
                        form.StartPosition = FormStartPosition.Manual;
                        form.Location = new Point(-30000, -30000);
                        form.ClientSize = new Size(1280, 820);
                        form.Show();
                        Application.DoEvents();
                        File.WriteAllText(args[1], form.HomeLayoutReport());
                        form.Close();
                    }
                    return 0;
                }

                if (args.Length >= 2 && args[0] == "--render-main-settings")
                {
                    using (MainForm form = new MainForm()) form.SaveSettingsPreview(args[1]);
                    return 0;
                }

                if (args.Length >= 2 && args[0] == "--render-free-practice")
                {
                    using (MainForm form = new MainForm()) form.SaveFreePracticePreview(args[1]);
                    return 0;
                }

                if (args.Length >= 2 && args[0] == "--render-manager-preview")
                {
                    return RenderManagerPreview(args[1]);
                }

                if (args.Length >= 3 && args[0] == "--render-utility")
                {
                    return RenderUtility(args[1], args[2]);
                }

                if (args.Length >= 2 && args[0] == "--render-study-settings")
                {
                    return RenderStudySettings(args[1], args.Length >= 3 ? args[2] : null);
                }

                if (args.Length >= 2 && args[0] == "--render-appearance")
                {
                    return RenderAppearance(args[1], args.Length >= 3 ? args[2] : null);
                }

                if (args.Length >= 2 && args[0] == "--render-study-session")
                {
                    int revealSteps = 0;
                    if (args.Length >= 3) int.TryParse(args[2], out revealSteps);
                    return RenderStudySession(args[1], revealSteps,
                        args.Length >= 4 ? args[3] : null);
                }

                if (args.Length >= 2 && args[0] == "--render-statistics")
                {
                    return RenderStatistics(args[1], args.Length >= 3 ? args[2] : null);
                }

#endif
                bool openFree = args.Length == 1 && args[0] == "--free-settings";
                if (!openFree && args.Length > 0 && args[0].StartsWith("--", StringComparison.Ordinal)) return 2;
                string project = AppPaths.FindProjectRoot();
                if (OlderWindowStillOpen())
                {
                    MessageBox.Show("本目录的默写器窗口仍在运行，请先关闭原窗口再启动。", "大英默写器");
                    return 0;
                }
                FileStream session;
                try { session = ProgressFiles.OpenSession(project); }
                catch (IOException error)
                {
                    if ((error.HResult & 0xffff) != 32) throw;
                    MessageBox.Show("此目录的默写器已在运行，请切换到原窗口继续学习。",
                        "大英默写器", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                using (session)
                {
                    if (new BackupService(project).ResumePendingRestore()) return 0;
                    ProgressFiles.Recover(project);
                    ProgressFiles.PrepareInstallation(project);
                    using (var main = new MainForm())
                    {
                        ProgressFiles.Interrupted += delegate(Exception error)
                        {
                            if (main.IsDisposed || !main.IsHandleCreated) return;
                            main.BeginInvoke((Action)delegate
                            {
                                ProgressFiles.ClosingAfterFailure = true;
                                MessageBox.Show(main, "学习记录未能完整保存，已停止后续写入。请检查可用空间和文件占用，然后重新启动默写器。"
                                    + "\n\n" + error.Message, "保存中断", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                Application.Exit();
                            });
                        };
                        if (openFree)
                            main.Shown += delegate { main.BeginInvoke((Action)main.OpenFreeSettings); };
                        Application.Run(main);
                    }
                }
                return 0;
            }
            catch (Exception error)
            {
                try
                {
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "main-error.log"),
                        error.ToString(), Encoding.UTF8);
                }
                catch { }
                if (args.Length == 0 || args[0] == "--restore-from" || args[0] == "--free-settings")
                    MessageBox.Show("程序无法继续运行。请保留当前目录和 main-error.log。\n" + error.Message,
                        "大英默写器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static bool OlderWindowStillOpen()
        {
            // A v1.4.3 process may still have this installation open when the
            // executable is updated. Older builds have no session.lock.
            using (Process current = Process.GetCurrentProcess())
            {
                foreach (Process candidate in Process.GetProcessesByName(current.ProcessName))
                using (candidate)
                {
                    try
                    {
                        if (candidate.Id != current.Id && candidate.MainWindowHandle != IntPtr.Zero
                            && string.Equals(candidate.MainModule.FileName, Application.ExecutablePath,
                                StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            return false;
        }

        private static int RunSelfTest(string outputFile)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            List<string> books = loader.GetAvailableBooks();
            int unitCount = 0;
            int wordCount = 0;
            foreach (string book in books)
            {
                List<string> units = loader.GetUnitsForBook(book);
                unitCount += units.Count;
                wordCount += loader.LoadWordList(book, units).Count;
            }

            Dictionary<string, object> report = new Dictionary<string, object>
            {
                { "ok", books.Count > 0 && unitCount > 0 && wordCount > 0 },
                { "projectRoot", root },
                { "books", books.Count },
                { "units", unitCount },
                { "words", wordCount },
                { "background", ColorTranslator.ToHtml(Theme.Background) },
                { "text", ColorTranslator.ToHtml(Theme.Text) },
                { "error", ColorTranslator.ToHtml(Theme.Error) },
                { "correct", ColorTranslator.ToHtml(Theme.Correct) }
            };
            File.WriteAllText(outputFile, new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
            return (bool)report["ok"] ? 0 : 2;
        }

#if REGRESSION
        private static int AuditExamples(string outputFile)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            int words = 0;
            int rowsWithMarkers = 0;
            int questions = 0;
            int changedForms = 0;
            List<string> invalid = new List<string>();
            List<string> changedSamples = new List<string>();
            foreach (string book in loader.GetAvailableBooks())
            {
                foreach (string unit in loader.GetUnitsForBook(book))
                {
                    foreach (WordEntry word in loader.LoadWordList(book, new[] { unit }))
                    {
                        words++;
                        if (string.IsNullOrWhiteSpace(word.examples) || !word.examples.Contains("[[")) continue;
                        rowsWithMarkers++;
                        List<ExampleQuestion> found = ExampleCloze.Questions(word);
                        questions += found.Count;
                        if (found.Count == 0)
                        {
                            if (invalid.Count < 50) invalid.Add(book + "/" + unit + ": " + word.english);
                            continue;
                        }
                        foreach (ExampleQuestion question in found)
                        {
                            if (string.IsNullOrWhiteSpace(question.answer)
                                || string.IsNullOrWhiteSpace(question.prompt)
                                || !question.prompt.Contains("________"))
                            {
                                if (invalid.Count < 50) invalid.Add(book + "/" + unit + ": " + word.english);
                                continue;
                            }
                            if (!string.Equals(StudyStore.NormalizeAnswer(question.answer),
                                StudyStore.NormalizeAnswer(GameEngine.CleanEnglish(word)),
                                StringComparison.Ordinal))
                            {
                                changedForms++;
                                if (changedSamples.Count < 50)
                                    changedSamples.Add(word.english + " => " + question.answer);
                            }
                        }
                    }
                }
            }
            Dictionary<string, object> report = new Dictionary<string, object>
            {
                { "ok", invalid.Count == 0 }, { "words", words },
                { "rowsWithMarkers", rowsWithMarkers }, { "validQuestions", questions },
                { "changedForms", changedForms }, { "invalid", invalid },
                { "changedSamples", changedSamples }
            };
            File.WriteAllText(outputFile, new JavaScriptSerializer().Serialize(report),
                new UTF8Encoding(false));
            return invalid.Count == 0 ? 0 : 3;
        }

        private static int AuditPartsOfSpeech(string outputFile)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            List<WordEntry> rows = new List<WordEntry>();
            foreach (string book in loader.GetAvailableBooks())
            {
                foreach (string unit in loader.GetUnitsForBook(book))
                    rows.AddRange(loader.LoadWordList(book, new[] { unit }));
            }

            List<WordEntry> words = DataLoader.MergeWordEntries(rows);
            List<string> missing = words
                .Where(word => !PartOfSpeech.IsPhrase(word.english)
                    && string.IsNullOrWhiteSpace(word.partOfSpeech))
                .Select(word => word.english)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToList();
            List<string> phraseWithPart = words
                .Where(word => PartOfSpeech.IsPhrase(word.english)
                    && !string.IsNullOrWhiteSpace(word.partOfSpeech))
                .Select(word => word.english + " => " + word.partOfSpeech)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToList();
            List<string> missingDisplayPrefix = words
                .Where(word => !PartOfSpeech.IsPhrase(word.english)
                    && !PartOfSpeech.HasLeadingTag(PartOfSpeech.DisplayChinese(word))
                    && !PartOfSpeech.DisplayChinese(word).TrimStart().StartsWith(
                        PartOfSpeech.DisplayPrefix(word), StringComparison.OrdinalIgnoreCase))
                .Select(word => word.english + " => " + PartOfSpeech.DisplayChinese(word))
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToList();
            List<string> samples = words
                .Where(word => !PartOfSpeech.IsPhrase(word.english))
                .Take(20)
                .Select(word => word.english + " => " + PartOfSpeech.DisplayChinese(word))
                .ToList();
            WordEntry apple = words.FirstOrDefault(word => string.Equals(word.english,
                "apple", StringComparison.OrdinalIgnoreCase));
            if (apple != null) samples.Insert(0, apple.english + " => "
                + PartOfSpeech.DisplayChinese(apple));

            int phraseCount = words.Count(word => PartOfSpeech.IsPhrase(word.english));
            int singleWordCount = words.Count - phraseCount;
            Dictionary<string, object> report = new Dictionary<string, object>
            {
                { "ok", missing.Count == 0 && phraseWithPart.Count == 0
                    && missingDisplayPrefix.Count == 0 },
                { "projectRoot", root },
                { "sourceRows", rows.Count },
                { "uniqueEntries", words.Count },
                { "singleWords", singleWordCount },
                { "singleWordsWithPartOfSpeech", singleWordCount - missing.Count },
                { "phrases", phraseCount },
                { "missing", missing },
                { "phrasesWithPartOfSpeech", phraseWithPart },
                { "missingDisplayPrefix", missingDisplayPrefix },
                { "samples", samples }
            };
            File.WriteAllText(outputFile, new JavaScriptSerializer().Serialize(report),
                new UTF8Encoding(false));
            return (bool)report["ok"] ? 0 : 4;
        }

#endif
        private static int InstallAfterExit(string targetFile, string processId, string reportFile)
        {
            try
            {
                string root = AppPaths.FindProjectRoot();
                string expected = Path.GetFullPath(Path.Combine(root, "main.exe"));
                string target = Path.GetFullPath(targetFile);
                if (!string.Equals(expected, target, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("安装目标不属于当前项目。");
                int pid;
                if (!int.TryParse(processId, out pid) || pid <= 0)
                    throw new ArgumentException("无效的运行程序编号。");
                try
                {
                    using (Process active = Process.GetProcessById(pid)) active.WaitForExit();
                }
                catch (ArgumentException) { }

                foreach (Process candidate in Process.GetProcessesByName("main"))
                {
                    using (candidate)
                    {
                        try
                        {
                            if (string.Equals(Path.GetFullPath(candidate.MainModule.FileName), target,
                                StringComparison.OrdinalIgnoreCase)) candidate.WaitForExit();
                        }
                        catch (InvalidOperationException) { }
                    }
                }

                BackupInfo backup = new BackupService(root).Create(true, int.MaxValue);
                if (backup.fileCount < 1 || !File.Exists(Path.Combine(backup.path, "main.exe")))
                    throw new InvalidOperationException("完整备份未通过检查，程序没有被替换。");
                string source = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "main.exe"));
                if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("安装来源不能是正在替换的程序。");
                ProgressFiles.AtomicCopy(source, target);
                string builtHash, installedHash;
                using (SHA256 hash = SHA256.Create())
                using (FileStream input = File.OpenRead(source)) builtHash = Convert.ToBase64String(hash.ComputeHash(input));
                using (SHA256 hash = SHA256.Create())
                using (FileStream input = File.OpenRead(target)) installedHash = Convert.ToBase64String(hash.ComputeHash(input));
                if (builtHash != installedHash)
                    throw new IOException("安装后文件校验失败，请从备份恢复原程序。");
                File.WriteAllText(reportFile, new JavaScriptSerializer().Serialize(new {
                    ok = true, backup = backup.path, target = target, hash = installedHash
                }), new UTF8Encoding(false));
                return 0;
            }
            catch (Exception error)
            {
                File.WriteAllText(reportFile, new JavaScriptSerializer().Serialize(new {
                    ok = false, error = error.ToString()
                }), new UTF8Encoding(false));
                return 1;
            }
        }

#if REGRESSION
        private static int MigrateNotebooks(string outputFile)
        {
            string root = AppPaths.FindProjectRoot();
            NotebookStore notebooks = new NotebookStore(root);
            Dictionary<string, object> report = new Dictionary<string, object>
            {
                { "ok", true },
                { "projectRoot", root },
                { "wrong", notebooks.Count(Notebooks.Wrong) },
                { "errorProne", notebooks.Count(Notebooks.ErrorProne) },
                { "mastered", notebooks.Count(Notebooks.Mastered) },
                { "migrationBackupExists", File.Exists(Path.Combine(root, "wrong_words.pre-migration.json")) }
            };
            File.WriteAllText(outputFile, new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
            return 0;
        }

        private static int RenderPreview(string outputFile, string mode)
        {
            using (MainForm form = new MainForm())
            {
                form.PrepareColorPreview();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                if (mode == "compact") form.ClientSize = new Size(1100, 720);
                else if (mode == "wide") form.Size = new Size(2560, 1600);
                form.Show();
                Application.DoEvents();
                if (mode == "bottom")
                {
                    form.PrepareSettingsBottomPreview();
                    Application.DoEvents();
                }
                else if (mode == "focus-end")
                {
                    form.FocusEndButtonPreview();
                    Application.DoEvents();
                }
                else if (mode == "pause")
                {
                    form.ForcePausePreview();
                    Application.DoEvents();
                    File.WriteAllText(outputFile + ".debug.txt", form.PausePreviewState());
                }
                Control rendered = mode == "pause" ? form.PausePreviewControl : (Control)form;
                using (Bitmap image = new Bitmap(rendered.Width, rendered.Height))
                {
                    rendered.DrawToBitmap(image, new Rectangle(Point.Empty, rendered.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }

        private static int RenderManagerPreview(string outputFile)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            NotebookStore notebooks = new NotebookStore(root);
            using (NotebookManagerForm manager = new NotebookManagerForm(loader, notebooks))
            {
                manager.StartPosition = FormStartPosition.Manual;
                manager.Location = new Point(-20000, -20000);
                manager.Show();
                Application.DoEvents();
                using (Bitmap image = new Bitmap(manager.Width, manager.Height))
                {
                    manager.DrawToBitmap(image, new Rectangle(Point.Empty, manager.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                manager.Close();
            }
            return 0;
        }

        private static int RenderUtility(string outputFile, string kind)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            NotebookStore notebooks = new NotebookStore(root);
            StudyStore study = new StudyStore(root, loader, notebooks);
            Form form;
            if (kind == "quota") form = new QuotaForm(study, loader);
            else if (kind == "answers") form = new AcceptedAnswersForm(study, loader);
            else if (kind == "list")
            {
                StudyList list = study.Lists.FirstOrDefault();
                if (list == null) throw new InvalidOperationException("没有可预览的学习列表。");
                form = new StudyListViewerForm(list);
            }
            else throw new ArgumentException("未知的界面类型：" + kind);
            using (form)
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                using (Bitmap image = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }

        private static int RenderStudySettings(string outputFile, string tab)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            NotebookStore notebooks = new NotebookStore(root);
            StudyStore study = new StudyStore(root, loader, notebooks);
            using (StudySettingsForm form = new StudySettingsForm(study, notebooks, loader,
                new BackupService(root), new AppearanceStore(root)))
            {
                if (!string.IsNullOrEmpty(tab)) form.SelectTab(tab);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                using (Bitmap image = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }

        private static int RenderOnboarding(string outputFile, string kind)
        {
            OnboardingStep[] steps = OnboardingController.StepsForTests();
            string screen = (kind ?? string.Empty).ToLowerInvariant();
            int index = screen == "welcome" ? 0 : screen == "action" ? 2
                : screen == "replay-skip" ? 3 : steps.Length - 1;
            Form form = new GuideCalloutForm(steps[index], index, steps.Length,
                OnboardingController.ChapterCount, screen == "replay-skip", true);
            using (form)
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                using (Bitmap image = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }

        private static int RenderAppearance(string outputFile, string tab)
        {
            using (AppearanceSettingsForm form = new AppearanceSettingsForm(
                new AppearanceStore(AppPaths.FindProjectRoot())))
            {
                if (!string.IsNullOrEmpty(tab)) form.SelectTab(tab);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                using (Bitmap image = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }

        private static int RenderStatistics(string outputFile, string mode)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            NotebookStore notebooks = new NotebookStore(root);
            StudyStore study = new StudyStore(root, loader, notebooks);
            using (StatisticsForm form = new StatisticsForm(study, new PracticeStore(root),
                new AppearanceStore(root)))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                if (mode == "calendar" || mode == "calendar-small")
                    form.SelectCalendarForTests();
                if (mode == "calendar-small")
                {
                    form.MinimumSize = Size.Empty;
                    form.ClientSize = new Size(1280, 640);
                }
                form.Show(); Application.DoEvents();
                using (Bitmap image = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }

        private static int RenderStudySession(string outputFile, int revealSteps, string timerPrecision)
        {
            string root = AppPaths.FindProjectRoot();
            DataLoader loader = new DataLoader(Path.Combine(root, "data"));
            NotebookStore notebooks = new NotebookStore(root);
            StudyStore study = new StudyStore(root, loader, notebooks);
            if (timerPrecision == "minute" || timerPrecision == "millisecond")
            {
                study.Settings.timerPrecision = timerPrecision;
                study.Settings.timerEnabled = true;
                study.SaveSettings();
            }
            if (study.Active == null)
            {
                string book = loader.GetAvailableBooks().First();
                study.ExtractNew(new Dictionary<string, int> { { book, 1 } }, DateTime.Now);
            }
            using (StudySessionForm form = new StudySessionForm(study, notebooks, null,
                new AppearanceStore(root)))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();
                for (int step = 0; step < Math.Max(0, revealSteps); step++)
                {
                    form.RevealExampleForPreview();
                    Application.DoEvents();
                }
                if (string.IsNullOrWhiteSpace(form.VisibleText))
                    throw new InvalidOperationException("每日学习窗口未呈现题目文字。");
                using (Bitmap image = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(outputFile, ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }
#endif
    }
}
