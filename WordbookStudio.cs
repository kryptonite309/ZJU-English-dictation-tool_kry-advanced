using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;

namespace EnglishDictationTool
{
    // Preview is an in-memory snapshot. Neither browsing nor exporting invokes a study store.
    internal static class WordbookStudio
    {
        private const int MaxBytes = 8 * 1024 * 1024;
        private const int MaxRows = 10000;
        private const int MaxColumns = 32;
        private const int MaxField = 8192;
        private const string Header = "english,chinese,examples,part_of_speech";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(true, true);
        private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;

        public static bool Show(Form owner, DataLoader loader, string dataRoot, string existingBook = null)
        {
            try
            {
                string root = CheckRoot(loader, dataRoot);
                using (var window = new StudioForm(loader, root, existingBook))
                    return window.ShowDialog(owner) == DialogResult.OK && window.CreatedBook;
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, ex.Message, "无法打开自建词库", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        internal sealed class Preview
        {
            internal readonly List<WordEntry> Words = new List<WordEntry>();
            internal readonly List<int> Lines = new List<int>();
            internal readonly List<Issue> Issues = new List<Issue>();
            internal int Merged, Skipped;
            internal string Source;

            internal void Report(int row, string english, string action, string message)
            {
                Issues.Add(new Issue { Line = row, English = english, Action = action, Message = message });
                if (action == "跳过") Skipped++;
                if (action == "合并") Merged++;
            }
        }

        internal sealed class Issue
        {
            internal int Line;
            internal string English, Action, Message;
        }

        private sealed class Row
        {
            internal int Number;
            internal readonly List<string> Cells = new List<string>();
            internal string Error;
            internal string Cell(int column)
            {
                return column >= 0 && column < Cells.Count ? DataLoader.Sanitize(Cells[column]) : "";
            }

            internal void Add(string value)
            {
                if (Cells.Count >= MaxColumns) throw new InvalidDataException("最多支持 32 列，请删除多余的列。");
                if (value.Length > MaxField) throw new InvalidDataException("第 " + Number + " 行含超过 8192 字的单元格。");
                Cells.Add(value);
            }
        }

        internal static Preview ReadFile(string path)
        {
            path = LocalPath(path, true);
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".csv" && extension != ".txt" && extension != ".xlsx")
                throw new InvalidDataException("请选择 CSV、TXT 或 XLSX 文件。旧版 XLS 请先另存为 XLSX。");
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length == 0 || input.Length > MaxBytes)
                    throw new InvalidDataException("请选择非空文件，单个文件不超过 8 MB。");
                var result = new Preview { Source = Path.GetFileName(path) };
                if (extension == ".xlsx")
                {
                    try { ReadWorkbook(input, result); }
                    catch (XmlException ex) { throw new InvalidDataException("工作表 XML 无效，请另存为新的 XLSX。", ex); }
                    return result;
                }

                string encoding;
                string data;
                using (var bytes = new BinaryReader(input, Utf8, true))
                    data = Decode(bytes.ReadBytes((int)input.Length), out encoding);
                result.Source += "  ·  " + encoding;
                if (data.IndexOf('\0') >= 0) throw new InvalidDataException("文件含二进制内容，请另存为 UTF-8 文本。");
                bool text = extension == ".txt";
                string first = data.TrimStart(' ', '\r', '\n').Split(new[] { '\n', '\r' }, 2)[0];
                char separator = first.Contains("\t") ? '\t' : first.Contains("|") && text ? '|'
                    : first.Contains(";") && !first.Contains(",") ? ';' : ',';
                bool plain = text && separator == ',' && !first.Contains(",");
                Parse(plain ? PlainLines(data) : Delimited(data, separator), text, result);
                return result;
            }
        }

        private static string Decode(byte[] bytes, out string label)
        {
            try
            {
                if (bytes.Length >= 2 && ((bytes[0] == 255 && bytes[1] == 254) ||
                    (bytes[0] == 254 && bytes[1] == 255)))
                {
                    label = "UTF-16";
                    return new UnicodeEncoding(bytes[0] == 254, true, true).GetString(bytes, 2, bytes.Length - 2);
                }
                label = "UTF-8";
                try { return Utf8.GetString(bytes).TrimStart('\uFEFF'); }
                catch (DecoderFallbackException)
                {
                    if (bytes.Length >= 3 && bytes[0] == 239 && bytes[1] == 187 && bytes[2] == 191) throw;
                    label = "GB18030";
                    return Encoding.GetEncoding(54936, EncoderFallback.ExceptionFallback,
                        DecoderFallback.ExceptionFallback).GetString(bytes);
                }
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException("无法识别文本编码，请另存为 UTF-8。", ex);
            }
        }

        // TXT supports "take off 起飞" as well as tabular input. Prefer an unambiguous boundary.
        private static IEnumerable<Row> PlainLines(string data)
        {
            using (var input = new StringReader(data))
            {
                int line = 0;
                string value;
                while ((value = input.ReadLine()) != null)
                {
                    var row = new Row { Number = ++line };
                    value = value.Trim();
                    if (value.Length > MaxField * 2) throw new InvalidDataException("第 " + line + " 行过长。");
                    Match divider = Regex.Match(value, @"\s*[:：]\s*|\s+[-–—]\s+|\s{2,}|\s+(?=[\u3400-\u9fff])");
                    if (!divider.Success) divider = Regex.Match(value, @"\s+");
                    if (divider.Success)
                    {
                        row.Add(value.Substring(0, divider.Index));
                        row.Add(value.Substring(divider.Index + divider.Length));
                    }
                    else row.Add(value);
                    yield return row;
                }
            }
        }

        // Unlike splitting lines, this preserves quoted commas, escaped quotes, CRLF and source line numbers.
        private static IEnumerable<Row> Delimited(string data, char delimiter)
        {
            int line = 1;
            var row = new Row { Number = line };
            var value = new StringBuilder();
            bool quoted = false, closed = false;
            for (int i = 0; i <= data.Length; i++)
            {
                bool end = i == data.Length;
                char c = end ? '\n' : data[i];
                bool newline = c == '\n' || c == '\r';
                bool crlf = c == '\r' && i + 1 < data.Length && data[i + 1] == '\n';
                if (quoted)
                {
                    if (end) throw new InvalidDataException("第 " + row.Number + " 行的引号未闭合。");
                    if (c == '"')
                    {
                        if (i + 1 < data.Length && data[i + 1] == '"') { value.Append('"'); i++; }
                        else { quoted = false; closed = true; }
                    }
                    else
                    {
                        value.Append(c);
                        if (crlf) { value.Append('\n'); i++; }
                        if (newline) line++;
                    }
                }
                else if (c == delimiter || newline)
                {
                    row.Add(value.ToString());
                    value.Length = 0;
                    closed = false;
                    if (newline)
                    {
                        yield return row;
                        if (crlf) i++;
                        row = new Row { Number = ++line };
                    }
                }
                else if (closed)
                {
                    if (!char.IsWhiteSpace(c)) throw new InvalidDataException("第 " + line + " 行的引号后有多余字符。");
                }
                else if (c == '"' && value.Length == 0) quoted = true;
                else if (c == '"' && delimiter == ',')
                    throw new InvalidDataException("第 " + line + " 行的双引号格式有误。请用表格软件另存为 CSV。");
                else value.Append(c);
                if (value.Length > MaxField) throw new InvalidDataException("第 " + row.Number + " 行字段过长。");
            }
        }

        private static int HeaderIndex(string name)
        {
            switch (DataLoader.Sanitize(name).ToLowerInvariant())
            {
                case "english": case "word": case "英文": case "单词": case "英语": case "词条": return 0;
                case "chinese": case "meaning": case "definition": case "中文": case "中文释义": case "释义": return 1;
                case "examples": case "example": case "例句": return 2;
                case "part_of_speech": case "partofspeech": case "pos": case "词性": return 3;
                default: return -1;
            }
        }

        private static void Parse(IEnumerable<Row> rows, bool optionalHeader, Preview result)
        {
            var byWord = new Dictionary<string, int>(IgnoreCase);
            var definitions = new Dictionary<int, HashSet<string>>();
            int[] columns = null;
            int width = 0, count = 0, chars = 0, scanned = 0;
            foreach (Row row in rows)
            {
                if (++scanned > MaxRows * 5) throw new InvalidDataException("空行过多，请删除空行后重试。");
                if (row.Error == null && row.Cells.All(string.IsNullOrWhiteSpace)) continue;
                chars += row.Cells.Sum(x => x.Length);
                if (chars > MaxBytes) throw new InvalidDataException("展开后的文字量过大，请拆分文件。");
                if (columns == null)
                {
                    columns = new[] { -1, -1, -1, -1 };
                    width = row.Cells.Count;
                    int repeated = -1;
                    for (int i = 0; i < width; i++)
                    {
                        int index = HeaderIndex(row.Cell(i));
                        if (index < 0) continue;
                        if (columns[index] >= 0) repeated = i;
                        columns[index] = i;
                    }
                    if (repeated >= 0 && (!optionalHeader || (columns[0] >= 0 && columns[1] >= 0)))
                        throw new InvalidDataException("表头重复，请检查第 " + (repeated + 1) + " 列。");
                    if (row.Error == null && columns[0] >= 0 && columns[1] >= 0)
                    {
                        if (row.Cells.Any(x => x.Trim().Length > 0 && HeaderIndex(x) < 0))
                            result.Report(row.Number, "表头", "提示", "仅保留英文、中文、例句、词性四列。");
                        continue;
                    }
                    if (!optionalHeader)
                        throw new InvalidDataException("首行需包含 english（英文）和 chinese（中文）。可点击“保存模板”查看示例。");
                    width = 4;
                    columns = new[] { 0, 1, 2, 3 };
                }
                if (++count > MaxRows) throw new InvalidDataException("最多读取 10,000 行词条，请拆分文件。");
                string english = row.Cell(columns[0]), meaning = row.Cell(columns[1]);
                string example = row.Cell(columns[2]), tag = row.Cell(columns[3]);
                string error = row.Error;
                if (error == null && row.Cells.Skip(width).Any(x => !string.IsNullOrWhiteSpace(x)))
                    error = "列数过多，含逗号的字段请用双引号包住。";
                if (error == null) error = InvalidEntry(english, meaning, example, tag);
                if (error != null)
                {
                    result.Report(row.Number, english, "跳过", error);
                    continue;
                }
                var word = new WordEntry { english = english, chinese = meaning, examples = example,
                    partOfSpeech = PartOfSpeech.IsPhrase(english) ? "" : PartOfSpeech.Normalize(tag) };
                if (tag.Length > 0 && word.partOfSpeech.Length == 0)
                    result.Report(row.Number, english, "提示", PartOfSpeech.IsPhrase(english)
                        ? "短语不标注词性。" : "未识别的词性将留空。");
                string key = DataLoader.WordKey(word);
                int indexOfWord;
                if (!byWord.TryGetValue(key, out indexOfWord))
                {
                    byWord.Add(key, result.Words.Count);
                    result.Words.Add(word);
                    result.Lines.Add(row.Number);
                    continue;
                }

                WordEntry first = result.Words[indexOfWord];
                HashSet<string> seen;
                if (!definitions.TryGetValue(indexOfWord, out seen))
                    definitions.Add(indexOfWord, seen = new HashSet<string> { first.chinese });
                if (!seen.Add(meaning)) word.chinese = "";
                if (seen.Count > 64) throw new InvalidDataException("同一英文的释义过多，请整理后重试。");
                WordEntry merged = DataLoader.MergeWordEntry(new[] { first, word });
                if (merged.chinese.Length > MaxField || merged.examples.Length > MaxField)
                    throw new InvalidDataException("第 " + row.Number + " 行合并后过长，请精简重复内容。");
                if (merged.examples.Count(c => c == '；') > 64)
                    throw new InvalidDataException("同一英文的例句过多，请拆分后重试。");
                result.Words[indexOfWord] = merged;
                result.Report(row.Number, english, "合并", "并入第 " + result.Lines[indexOfWord] + " 行，保留不同释义和例句。");
            }
            if (count == 0) throw new InvalidDataException("文件内没有词条，请在表头下方填写英文和中文。");
        }

        private static bool UnsafeText(string value)
        {
            string clean = DataLoader.Sanitize(value);
            return (clean.Length > 0 && "=+-@＝＋－＠".IndexOf(clean[0]) >= 0) ||
                clean.Any(c => (char.IsControl(c) && c != '\n' && c != '\r' && c != '\t') ||
                    (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069'));
        }

        private static string InvalidEntry(string english, string meaning, string examples, string tag)
        {
            if (english.Length == 0) return "缺少英文。";
            if (meaning.Length == 0) return "缺少中文释义。";
            if (UnsafeText(english) || UnsafeText(meaning) || UnsafeText(examples) || UnsafeText(tag))
                return "字段像公式或含控制字符，请改为普通文本。";
            if (english.Length > 160 || tag.Length > 80) return "英文限 160 字，词性限 80 字。";
            if (!Regex.IsMatch(english.Split(',')[0], "[a-zA-Z]") || english.Any(char.IsControl))
                return "请填写英文单词或短语，避免换行。";
            if (examples.Count(c => c == '；') > 64) return "例句过多，请拆分后重试。";
            if (examples.Contains("[[") || examples.Contains("]]"))
            {
                foreach (string example in examples.Split('；'))
                {
                    bool marked = false;
                    int start = 0;
                    for (int i = 0; i + 1 < example.Length; i++)
                    {
                        if (example[i] == '[' && example[i + 1] == '[')
                        {
                            if (marked) return "例句标记嵌套，请检查 [[答案]]。";
                            marked = true;
                            start = i + 2;
                            i++;
                        }
                        else if (example[i] == ']' && example[i + 1] == ']')
                        {
                            if (!marked || string.IsNullOrWhiteSpace(example.Substring(start, i - start)))
                                return "例句标记有误，请检查 [[答案]]。";
                            marked = false;
                            i++;
                        }
                    }
                    if (marked) return "例句缺少右侧的 ]]。";
                }
            }
            return null;
        }

        // SpreadsheetML is read directly. Do not unpack archives, evaluate formulas, or visit link targets.
        private static void ReadWorkbook(Stream input, Preview result)
        {
            using (var zip = new ZipArchive(input, ZipArchiveMode.Read, true))
            {
                if (zip.Entries.Count > 256) throw new InvalidDataException("XLSX 内文件过多，请仅保留词表。");
                var names = new HashSet<string>(IgnoreCase);
                long total = 0;
                foreach (var part in zip.Entries)
                {
                    string name = part.FullName;
                    if (!names.Add(name) || name.Length > 256 || name.StartsWith("/") ||
                        name.IndexOfAny(new[] { '\\', ':' }) >= 0 || name.Split('/').Any(x => x == ".." || x == "."))
                        throw new InvalidDataException("XLSX 内含重复或不安全的路径。");
                    if (part.Length > 16 * 1024 * 1024 || (total += part.Length) > 32 * 1024 * 1024)
                        throw new InvalidDataException("XLSX 解压后过大，请拆分词表。");
                }
                string id = null, nameOfSheet = null, target = null;
                using (XmlReader xml = XmlPart(zip, "xl/workbook.xml"))
                {
                    while (Next(xml))
                    {
                        if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "sheet" || id != null) continue;
                        string state = xml.GetAttribute("state");
                        if (state != null && state != "visible") continue;
                        nameOfSheet = xml.GetAttribute("name");
                        id = xml.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                            ?? xml.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships");
                        if (string.IsNullOrEmpty(id)) throw new InvalidDataException("首张可见工作表缺少关联信息。");
                    }
                }
                if (id == null) throw new InvalidDataException("未找到可见的工作表。");
                using (XmlReader xml = XmlPart(zip, "xl/_rels/workbook.xml.rels"))
                {
                    while (Next(xml))
                    {
                        if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "Relationship" ||
                            xml.GetAttribute("Id") != id) continue;
                        string path = xml.GetAttribute("Target") ?? "";
                        if (path.StartsWith("/xl/", StringComparison.Ordinal)) path = path.Substring(4);
                        if (target != null || (xml.GetAttribute("TargetMode") ?? "Internal") != "Internal" ||
                            !(xml.GetAttribute("Type") ?? "").EndsWith("/worksheet", StringComparison.Ordinal) ||
                            !Regex.IsMatch(path, @"\Aworksheets/[a-zA-Z0-9_.-]+\.xml\z"))
                            throw new InvalidDataException("工作表必须位于本地 XLSX 内，请另存为标准 XLSX。");
                        target = "xl/" + path;
                    }
                }
                if (target == null) throw new InvalidDataException("找不到第一张可见工作表。");
                var shared = new List<string>();
                if (zip.GetEntry("xl/sharedStrings.xml") != null)
                    using (XmlReader xml = XmlPart(zip, "xl/sharedStrings.xml"))
                        while (Next(xml))
                            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si")
                            {
                                if (shared.Count >= MaxRows * 6) throw new InvalidDataException("共享文本过多，请拆分词表。");
                                using (XmlReader part = xml.ReadSubtree()) shared.Add(ReadCell(part, null));
                            }
                result.Source += "  ·  首张可见表 " + nameOfSheet;
                using (XmlReader sheet = XmlPart(zip, target))
                    Parse(SheetRows(sheet, shared), false, result);
            }
        }

        private static XmlReader XmlPart(ZipArchive zip, string name)
        {
            ZipArchiveEntry part = zip.GetEntry(name);
            if (part == null) throw new InvalidDataException("XLSX 结构不完整，请另存为新的 XLSX 文件。");
            var settings = new XmlReaderSettings {
                CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = 16 * 1024 * 1024, MaxCharactersFromEntities = 1024
            };
            return XmlReader.Create(part.Open(), settings);
        }

        private static bool Next(XmlReader xml)
        {
            if (!xml.Read()) return false;
            if (xml.Depth > 48 || xml.AttributeCount > 128)
                throw new InvalidDataException("工作表结构过于复杂，请仅保留纯文本。");
            return true;
        }

        private static int Column(string reference, int fallback)
        {
            if (string.IsNullOrEmpty(reference)) return fallback;
            int value = 0;
            foreach (char c in reference)
            {
                if (c >= '0' && c <= '9') break;
                char letter = char.ToUpperInvariant(c);
                if (letter < 'A' || letter > 'Z') throw new InvalidDataException("工作表单元格位置无效。");
                value = value * 26 + letter - 'A' + 1;
                if (value > MaxColumns) throw new InvalidDataException("工作表最多支持 32 列。");
            }
            if (value == 0) throw new InvalidDataException("工作表单元格位置无效。");
            return value - 1;
        }

        private static IEnumerable<Row> SheetRows(XmlReader sheet, List<string> shared)
        {
            int previous = 0;
            while (Next(sheet))
            {
                if (sheet.NodeType != XmlNodeType.Element || sheet.LocalName != "row") continue;
                int number = previous + 1;
                string line = sheet.GetAttribute("r");
                if (line != null && (!int.TryParse(line, out number) || number <= previous || number > 1048576))
                    throw new InvalidDataException("Excel 行号异常。");
                previous = number;
                var row = new Row { Number = number };
                using (XmlReader cells = sheet.ReadSubtree())
                {
                    while (Next(cells))
                    {
                        if (cells.NodeType != XmlNodeType.Element || cells.LocalName != "c") continue;
                        int position = Column(cells.GetAttribute("r"), row.Cells.Count);
                        if (position < row.Cells.Count) throw new InvalidDataException("工作表列顺序有误，请另存为新工作簿。");
                        while (row.Cells.Count < position) row.Add("");
                        string type = cells.GetAttribute("t") ?? "n";
                        string value;
                        using (XmlReader part = cells.ReadSubtree()) value = ReadCell(part, row);
                        if (type == "s")
                        {
                            int index;
                            if (!int.TryParse(value, out index) || index < 0 || index >= shared.Count)
                                throw new InvalidDataException("第 " + number + " 行的共享文本索引无效。");
                            value = shared[index];
                        }
                        else if (type == "e") row.Error = "含 Excel 错误值，请修正后重试。";
                        else if (value.Length > 0 && type != "inlineStr" && type != "str" && type != "n")
                            row.Error = "含非文本单元格，请先转换为纯文本。";
                        row.Add(value);
                    }
                }
                yield return row;
            }
        }

        private static string ReadCell(XmlReader part, Row row)
        {
            var text = new StringBuilder();
            while (Next(part))
            {
                if (part.NodeType != XmlNodeType.Element) continue;
                if (part.LocalName == "f")
                {
                    if (row == null) throw new InvalidDataException("共享文本格式异常。");
                    row.Error = "含公式，请先复制并粘贴为值。";
                }
                else if (part.LocalName == "rPh")
                {
                    // Phonetic guides in a rich string are not part of the displayed word.
                    using (XmlReader guide = part.ReadSubtree()) while (Next(guide)) { }
                }
                else if (part.LocalName == "t" || part.LocalName == "v")
                {
                    text.Append(part.ReadString());
                    if (text.Length > MaxField) throw new InvalidDataException("工作表单元格内容过长。");
                }
            }
            return text.ToString();
        }

        private static string CheckRoot(DataLoader loader, string dataRoot)
        {
            string root = LocalPath(dataRoot, true);
            if (loader == null || !IgnoreCase.Equals(root, LocalPath(loader.DataDirectory, true)) || !Directory.Exists(root))
                throw new IOException("词书目录与当前词库不一致。");
            return root;
        }

        private static bool DeviceName(string name)
        {
            return Regex.IsMatch(name.Split('.')[0].TrimEnd(),
                @"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Reject UNC/device names, alternate streams, mapped drives and links before opening the leaf.
        private static string LocalPath(string path, bool mustExist)
        {
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith("\\") || path.StartsWith("/") ||
                path.IndexOf(':', Math.Min(2, path.Length)) >= 0)
                throw new IOException("请选择本机磁盘上的文件或目录。");
            string full = Path.GetFullPath(path);
            if (!Regex.IsMatch(full, @"^[A-Za-z]:\\") || new DriveInfo(full.Substring(0, 3)).DriveType == DriveType.Network)
                throw new IOException("请先把文件复制到本机磁盘。");
            if (full.Length > 3) full = full.TrimEnd('\\');
            string current = full.Substring(0, 3);
            foreach (string component in full.Substring(3).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (DeviceName(component) || component.EndsWith(".") || component.EndsWith(" "))
                    throw new IOException("请使用普通的本地文件名。");
                current = Path.Combine(current, component);
                if (!mustExist && IgnoreCase.Equals(current, full)) break;
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("请选择实际文件或目录，不支持快捷链接和重解析点。");
            }
            return full;
        }

        private static string DataName(string value, string label)
        {
            string name = DataLoader.ValidateDataName(value, label);
            if (name.StartsWith(".", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal) || DeviceName(name) ||
                name.Any(x => char.GetUnicodeCategory(x) == UnicodeCategory.Format))
                throw new ArgumentException(label + "无效，请换用普通文件名。");
            return name;
        }

        internal static string ValidateBookName(string book)
        {
            book = DataName(book, "词书名称");
            // BackupService excludes transient directories at the top level of data.
            if (book.StartsWith("_", StringComparison.Ordinal) || IgnoreCase.Equals(book, "tmp") || IgnoreCase.Equals(book, "source"))
                throw new ArgumentException("词书名称不能以下划线开头，也不能使用 tmp 或 source。");
            return book;
        }

        internal static string NewDestination(string dataRoot, string book, string unit)
        {
            string root = LocalPath(dataRoot, true);
            book = ValidateBookName(book);
            unit = DataName(unit, "单元名称");
            string directory = Path.Combine(root, book);
            if (File.Exists(directory) || Directory.Exists(directory))
                throw new IOException("已存在同名词书或文件，请更换词书名称。");
            return Path.Combine(directory, unit + ".csv");
        }

        internal static string NewUnitDestination(string dataRoot, string book, string unit)
        {
            book = DataName(book, "已有词书名称");
            unit = DataName(unit, "单元名称");
            string folder = LocalPath(Path.Combine(LocalPath(dataRoot,true), book),true);
            if (book.StartsWith("_", StringComparison.Ordinal) || IgnoreCase.Equals(book,"tmp")
                || IgnoreCase.Equals(book,"source") || !Directory.EnumerateFiles(folder, "*.csv").Any())
                throw new IOException("请选择已有词书。");
            string path = Path.Combine(folder, unit + ".csv");
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException("此单元已存在，请填写新的单元名。");
            return path;
        }

        internal static string AddUnit(string dataRoot, string book, string unit, Preview preview)
        {
            string path = NewUnitDestination(dataRoot, book, unit);
            string temp = Path.Combine(Path.GetDirectoryName(path), ".new-unit-" + Guid.NewGuid().ToString("N") + ".tmp");
            StageCsv(temp, preview.Words, delegate { File.Move(temp,path); });
            return path;
        }

        private static string CsvField(string value)
        {
            if (UnsafeText(value)) throw new InvalidDataException("词条含疑似公式或控制字符，已停止写入。");
            return "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        }

        private static void StageCsv(string path, IList<WordEntry> words, Action publish)
        {
            if (words == null || words.Count == 0) throw new InvalidDataException("没有可写入的词条。");
            // Do not enter cleanup unless we actually won exclusive creation of this file.
            var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output)
                using (var writer = new StreamWriter(output, Utf8))
                {
                    writer.WriteLine(Header);
                    foreach (WordEntry word in words)
                    {
                        writer.WriteLine(string.Join(",", CsvField(word.english), CsvField(word.chinese),
                            CsvField(word.examples), CsvField(word.partOfSpeech)));
                        if (output.Position > MaxBytes) throw new InvalidDataException("CSV 超过 8 MB，请减少词条后重试。");
                    }
                    writer.Flush();
                    if (output.Position > MaxBytes) throw new InvalidDataException("CSV 超过 8 MB，请减少词条后重试。");
                    output.Flush(true);
                }
                publish();
            }
            catch
            {
                TryRemove(path, false);
                throw;
            }
        }

        // A nested stage is invisible to GetAvailableBooks, even if power fails before the move.
        // The same-volume directory rename is the only operation that publishes a book.
        internal static string Commit(string dataRoot, string book, string unit, Preview preview)
        {
            string destination = NewDestination(dataRoot, book, unit);
            string root = Path.GetDirectoryName(Path.GetDirectoryName(destination));
            string stage = Path.Combine(root, "_wordbook-" + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(stage, "book");
            string csv = Path.Combine(folder, Path.GetFileName(destination));
            if (Directory.Exists(stage) || File.Exists(stage)) throw new IOException("无法新建临时目录。");
            bool moved = false;
            try
            {
                Directory.CreateDirectory(folder);
                LocalPath(folder, true);
                StageCsv(csv, preview.Words, delegate { Directory.Move(folder, Path.GetDirectoryName(destination)); });
                moved = true;
                return destination;
            }
            finally
            {
                if (!moved) TryRemove(folder, true);
                TryRemove(stage, true);
            }
        }

        private static void TryRemove(string path, bool directory)
        {
            // Never recursively remove a directory or follow a relocated staging path.
            try
            {
                LocalPath(path, true);
                if (directory) Directory.Delete(path, false);
                else File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string ExportPath(string dataRoot, string path)
        {
            string root = LocalPath(dataRoot, true);
            path = LocalPath(path, false);
            if (!IgnoreCase.Equals(Path.GetExtension(path), ".csv"))
                throw new IOException("请使用 .csv 扩展名。");
            if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("请保存到 data 目录之外，以免影响现有词书。");
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("文件已存在，请使用新文件名。");
            return path;
        }

        internal static void ExportCsv(string dataRoot, string path, IList<WordEntry> words)
        {
            path = ExportPath(dataRoot, path);
            string temp = Path.Combine(Path.GetDirectoryName(path), ".wordbook-" + Guid.NewGuid().ToString("N") + ".tmp");
            StageCsv(temp, words, delegate { File.Move(temp, path); });
        }

        internal static List<WordEntry> Template()
        {
            return new List<WordEntry> {
                new WordEntry { english = "glimpse", chinese = "一瞥", examples = "I caught a [[glimpse]] of the sea.", partOfSpeech = "n." },
                new WordEntry { english = "take off", chinese = "起飞", examples = "The plane will [[take off]] soon." }
            };
        }

        internal static Preview ReadExisting(DataLoader loader, string book, string unit)
        {
            string root = CheckRoot(loader, loader.DataDirectory);
            book = DataName(book, "词书名称");
            if (unit != null) unit = DataName(unit, "单元名称");
            string folder = LocalPath(Path.Combine(root, book), true);
            var units = unit == null ? loader.GetUnitsForBook(book) : new List<string> { unit };
            long bytes = 0;
            foreach (string item in units)
            {
                string path = LocalPath(Path.Combine(folder, DataName(item, "单元名称") + ".csv"), true);
                bytes += new FileInfo(path).Length;
                if (bytes > MaxBytes) throw new InvalidDataException("词书超过 8 MB，请按单元导出。");
            }
            var result = new Preview { Source = book + "  /  " + (unit ?? "全部单元") };
            // Export exactly the study view, including the app's POS lookup and cross-unit merging.
            result.Words.AddRange(loader.LoadWordList(book, units));
            if (result.Words.Count == 0) throw new InvalidDataException("没有可导出的词条，请检查选择的词书。");
            for (int i = 0; i < result.Words.Count; i++) result.Lines.Add(i + 1);
            return result;
        }

        private static Color Accent { get { return UiPalette.Current.Accent; } }
        private static Color Warning { get { return UiPalette.Current.Warning; } }

        // ModernButton suppresses focus. These controls keep standard Tab, Space and Enter behavior.
        private sealed class StudioButton : Button
        {
            internal bool Primary, Selected;
            private bool hot;

            internal StudioButton(string caption, EventHandler click)
            {
                Text = caption;
                Font = Theme.UiFont;
                Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                UseVisualStyleBackColor = false;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
                Click += click;
            }

            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Parent.BackColor);
                if (Width < 5 || Height < 5) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color fill = !Enabled ? Theme.Surface : Primary ? Accent : Selected ?
                    UiPalette.Current.AccentSoft : ModernUI.CardRaised;
                Color ink = !Enabled ? ModernUI.Muted : Primary ? UiPalette.Current.OnAccent : Selected ? Accent : Theme.Text;
                if (hot && Enabled) fill = ModernUI.Blend(fill, ink, .08f);
                using (GraphicsPath path = ModernUI.Round(new Rectangle(1, 1, Width - 3, Height - 3), Height / 4))
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(Focused || Selected ? Accent : Primary && Enabled ? fill : Theme.Border,
                    Focused ? 2f : 1f))
                {
                    e.Graphics.FillPath(brush, path);
                    e.Graphics.DrawPath(pen, path);
                }
                if (Focused && Primary) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -5, -5), ink, fill);
                TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ink,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private sealed class PreviewTable : DataGridView
        {
            internal PreviewTable()
            {
                DoubleBuffered = true;
                BorderStyle = BorderStyle.None;
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
                BackgroundColor = ModernUI.Card;
                GridColor = Theme.Border;
                RowHeadersVisible = EnableHeadersVisualStyles = MultiSelect = false;
                AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = false;
                ReadOnly = VirtualMode = StandardTab = true;
                SelectionMode = DataGridViewSelectionMode.FullRowSelect;
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
                DefaultCellStyle = new DataGridViewCellStyle { BackColor = ModernUI.Card, ForeColor = Theme.Text,
                    Font = Theme.UiFont, Padding = new Padding(8, 0, 4, 0), WrapMode = DataGridViewTriState.False,
                    SelectionBackColor = UiPalette.Current.AccentSoft, SelectionForeColor = Theme.Text };
                AlternatingRowsDefaultCellStyle.BackColor = ModernUI.Blend(Theme.Background, ModernUI.Card, .6f);
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle(DefaultCellStyle) {
                    BackColor = Theme.SurfaceRaised, ForeColor = ModernUI.Muted, SelectionBackColor = Theme.SurfaceRaised,
                    SelectionForeColor = ModernUI.Muted
                };
                AccessibleName = "词条与检查明细";
            }

            internal void AddColumn(string caption, int weight, Color color)
            {
                var column = new DataGridViewTextBoxColumn {
                    HeaderText = caption, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable };
                column.DefaultCellStyle.ForeColor = color;
                Columns.Add(column);
            }
        }

        internal sealed class StudioForm : Form
        {
            private readonly DataLoader loader;
            private readonly string root;
            private readonly string existingBook;
            private readonly List<WordEntry> sample = Template();
            private readonly ModernCard source = new ModernCard();
            private readonly PreviewTable table = new PreviewTable();
            private readonly ToolTip tips = new ToolTip { AutoPopDelay = 12000 };
            private readonly TextBox book = new TextBox { MaxLength = 80, AccessibleName = "新词书名称" };
            private readonly TextBox unit = new TextBox { MaxLength = 80, Text = "unit1", AccessibleName = "单元名称" };
            private readonly DarkComboBox books = new DarkComboBox { AccessibleName = "导出词书", DropDownStyle = ComboBoxStyle.DropDownList };
            private readonly DarkComboBox units = new DarkComboBox { AccessibleName = "导出单元", DropDownStyle = ComboBoxStyle.DropDownList };
            private readonly TextBox details = new TextBox { Multiline = true, BorderStyle = BorderStyle.None,
                ReadOnly = true, TabStop = false, AccessibleName = "当前行完整内容" };
            private readonly StudioButton importMode, exportMode, template, open, toggleIssues, save, confirm, cancel;
            private readonly Label heading, caption, bookLabel, unitLabel, fileLabel, fileName, status, counts, hint, guide;
            private readonly Font titleFont = new Font("Microsoft YaHei UI", 18f, FontStyle.Bold);
            private readonly Font emphasis = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            private float scale = 1f;
            private Preview preview;
            private bool exporting, reviewing, busy, initialized, changing;
            private string previousPath, selectedPath;
            private Preview pending;
            internal bool CreatedBook { get; private set; }

            private static Label LabelFor(Control parent, string content, Color color)
            {
                var label = new Label { Text = content, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = color, BackColor = Color.Transparent, UseMnemonic = false, Font = Theme.UiFont };
                parent.Controls.Add(label);
                return label;
            }

            internal StudioForm(DataLoader loader, string root, string existingBook = null)
            {
                this.loader = loader;
                this.root = root;
                this.existingBook = existingBook;
                if (existingBook != null)
                {
                    book.Text = existingBook;
                    book.ReadOnly = true;
                    book.AccessibleName = "当前词书";
                }
                SuspendLayout();
                Text = "自建词库";
                Font = Theme.UiFont;
                AutoScaleMode = AutoScaleMode.None;
                BackColor = Theme.Background;
                ForeColor = Theme.Text;
                StartPosition = FormStartPosition.CenterParent;
                ShowInTaskbar = false;
                MinimizeBox = false;
                DoubleBuffered = true;
                ModernUI.ApplyAppIcon(this);
                AllowDrop = true;

                heading = LabelFor(this, "自建词库", Theme.Text);
                heading.Font = titleFont;
                caption = LabelFor(this, "在本机整理词条，确认后新建词书。", ModernUI.Muted);
                importMode = new StudioButton("导入文件", delegate { SetMode(false); });
                exportMode = new StudioButton("导出词书", delegate { SetMode(true); });
                template = new StudioButton("保存模板", delegate { SaveCsv(true); });
                source.Padding = Padding.Empty;
                bookLabel = LabelFor(source, "新词书名称", ModernUI.Muted);
                unitLabel = LabelFor(source, "单元名称", ModernUI.Muted);
                fileLabel = LabelFor(source, "本地文件", ModernUI.Muted);
                fileName = LabelFor(source, "", Theme.Text);
                open = new StudioButton("选择文件", delegate { ChooseFile(); });
                foreach (TextBox field in new[] { book, unit })
                {
                    field.BorderStyle = BorderStyle.FixedSingle;
                    field.BackColor = ModernUI.Card;
                    field.ForeColor = Theme.Text;
                    field.Font = Theme.UiFont;
                    field.TextChanged += delegate { UpdateActions(); };
                }
                source.Controls.AddRange(new Control[] { open, book, unit, books, units });
                books.SelectedIndexChanged += delegate { if (!changing && exporting) SetUnits(); };
                units.SelectedIndexChanged += delegate { if (!changing && exporting) LoadExisting(); };
                status = LabelFor(this, "", Theme.Text);
                status.Font = emphasis;
                counts = LabelFor(this, "", Accent);
                toggleIssues = new StudioButton("检查明细", delegate { reviewing = !reviewing; RenderTable(); });
                table.CellValueNeeded += ProvideCell;
                table.CurrentCellChanged += delegate { ShowDetails(); };
                guide = LabelFor(table, "", ModernUI.Muted);
                guide.TextAlign = ContentAlignment.MiddleCenter;
                guide.BackColor = ModernUI.Card;
                guide.Text = "英文、中文为必填列，例句和词性可选。\r\n"
                    + "TXT 每行一个词条，英文与中文之间用制表符或空格分隔。\r\n"
                    + "XLSX 读取首张可见表。请把公式粘贴为值。";
                details.BackColor = Theme.Background;
                details.ForeColor = ModernUI.Muted;
                hint = LabelFor(this, "", ModernUI.Muted);
                confirm = new StudioButton(existingBook == null ? "新建词书" : "添加单元", delegate { CreateBook(); }) { Primary = true };
                save = new StudioButton("导出 CSV", delegate { SaveCsv(false); });
                cancel = new StudioButton("关闭", delegate { Close(); });
                CancelButton = cancel;
                Controls.AddRange(new Control[] { importMode, exportMode, template, source, toggleIssues,
                    table, details, save, confirm, cancel });
                tips.SetToolTip(open, "Ctrl+O 选择文件，也可拖入单个 CSV、TXT 或 XLSX");
                tips.SetToolTip(save, "Ctrl+S 将当前预览另存为 CSV");
                tips.SetToolTip(confirm, "Ctrl+Enter 核对并保存");
                tips.SetToolTip(template, "保存带两条示例的 UTF-8 CSV 模板");
                DragEnter += delegate(object sender, DragEventArgs e) {
                    if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
                };
                DragDrop += delegate(object sender, DragEventArgs e) {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (busy || files == null) return;
                    if (files.Length != 1) { Warn("每次请拖入一个文件。"); return; }
                    SetMode(false);
                    LoadSource(files[0]);
                };
                using (Graphics graphics = CreateGraphics()) scale = graphics.DpiX / 96f;
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                MinimumSize = new Size(Math.Min(D(790), area.Width), Math.Min(D(530), area.Height));
                Size = new Size(Math.Min(D(1090), area.Width - 30), Math.Min(D(756), area.Height - 34));
                initialized = true;
                SetMode(false);
                ResumeLayout(true);
            }

            private int D(int logical) { return (int)Math.Round(scale * logical); }

            private void Place(Control control, int x, int y, int width, int height)
            {
                control.SetBounds(D(x), D(y), Math.Max(1, D(width)), Math.Max(1, D(height)));
            }

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                if (!initialized || scale <= 0) return;
                int w = (int)(ClientSize.Width / scale), h = (int)(ClientSize.Height / scale);
                int left = w < 850 ? 16 : 24, right = w - left, content = right - left;
                int top = h < 620 ? 73 : 91;
                Place(heading, left - 1, top - 82 + (h < 620 ? 11 : 0), content - 355, 44);
                Place(caption, left, top - 38, content - 354, 30);
                Place(importMode, right - 333, (top - 39) / 2, 103, 39);
                Place(exportMode, right - 225, (top - 39) / 2, 103, 39);
                Place(template, right - 105, (top - 39) / 2, 105, 39);
                Place(source, left, top, content, 91);
                int field = exporting ? (content - 60) / 3 : (content - 65) / 4;
                int a = exporting ? 20 : content - field * 2 - 32;
                int b = a + field + 10;
                Place(bookLabel, a, 9, field, 26);
                Place(unitLabel, b, 9, field, 26);
                Place(book, a, 42, field, 33);
                Place(unit, b, 42, field, 33);
                Place(books, a, 40, field, 35);
                Place(units, b, 40, field, 35);
                Place(open, 17, 25, 117, 41);
                int fileLeft = exporting ? b + field + 15 : 147;
                int fileWidth = exporting ? content - 22 - fileLeft : a - 14 - fileLeft;
                Place(fileLabel, fileLeft, 9, fileWidth, 27);
                Place(fileName, fileLeft, 38, fileWidth, 33);
                Place(status, left, top + 97, 103, 44);
                Place(counts, left + 107, top + 97, content - 252, 44);
                Place(toggleIssues, right - 140, top + 102, 140, 34);
                int bottom = h - (h < 620 ? 111 : 133);
                int tableHeight = Math.Max(72, bottom - top - 147);
                Place(table, left, top + 147, content, tableHeight);
                Place(guide, 10, 124, content - 20, tableHeight - 131);
                guide.Visible = !busy && !exporting && preview == null && tableHeight >= 214;
                Place(details, left + 2, bottom + 9, content - 4, h < 620 ? 40 : 50);
                int actions = h - (h < 620 ? 56 : 64);
                Place(hint, left, actions - 4, content - (exporting ? 260 : 387), 49);
                Place(cancel, right - 91, actions, 91, 41);
                Place(confirm, right - 224, actions, 124, 41);
                Place(save, right - (exporting ? 224 : 354), actions, 121, 41);
            }

            protected override void WndProc(ref Message message)
            {
                base.WndProc(ref message);
                if (message.Msg == 0x02E0 && initialized) // WM_DPICHANGED
                {
                    scale = Math.Max(.75f, ((long)message.WParam & 0xffff) / 96f);
                    PerformLayout();
                    RenderTable();
                }
            }

            private void SetMode(bool export)
            {
                if (busy) return;
                exporting = export;
                reviewing = false;
                exportMode.Selected = save.Primary = exporting;
                importMode.Selected = !exporting;
                importMode.Invalidate();
                exportMode.Invalidate();
                save.Invalidate();
                book.Visible = unit.Visible = open.Visible = confirm.Visible = !exporting;
                books.Visible = units.Visible = exporting;
                bookLabel.Text = exporting || existingBook != null ? "现有词书" : "新词书名称";
                unitLabel.Text = exporting ? "导出范围" : "单元名称";
                fileLabel.Text = exporting ? "文件内容" : "本地文件";
                caption.Text = exporting ? "只导出词条，不含学习进度和个人设置。" : existingBook == null ? "在本机整理词条，确认后新建词书。" : "为当前词书添加新单元，已有单元保持不变。";
                PerformLayout();
                if (!exporting)
                {
                    preview = pending;
                    reviewing = preview != null && preview.Words.Count == 0;
                    RenderTable();
                    return;
                }
                preview = null;
                changing = true;
                try
                {
                    books.Items.Clear();
                    var names = Directory.EnumerateDirectories(root)
                        .Where(x => (File.GetAttributes(x) & FileAttributes.ReparsePoint) == 0
                            && Directory.EnumerateFiles(x, "*.csv").Any())
                        .Select(Path.GetFileName).OrderBy(x => x, new NaturalStringComparer()).ToArray();
                    books.Items.AddRange(names);
                    if (books.Items.Count > 0) books.SelectedIndex = 0;
                }
                catch (Exception ex) { Warn(ex.Message); }
                finally { changing = false; }
                SetUnits();
            }

            private void SetUnits()
            {
                changing = true;
                try
                {
                    units.Items.Clear();
                    units.Items.Add("全部单元");
                    string name = books.SelectedItem as string;
                    if (name != null)
                    {
                        LocalPath(Path.Combine(root, DataName(name, "词书名称")), true);
                        units.Items.AddRange(loader.GetUnitsForBook(name).Cast<object>().ToArray());
                    }
                    units.SelectedIndex = 0;
                }
                catch (Exception ex) { Warn(ex.Message); }
                finally { changing = false; }
                LoadExisting();
            }

            private void LoadExisting()
            {
                string name = books.SelectedItem as string;
                string selected = units.SelectedIndex <= 0 ? null : units.SelectedItem as string;
                if (name == null || units.SelectedIndex < 0)
                {
                    preview = null;
                    RenderTable();
                    return;
                }
                LoadSnapshot(delegate { return ReadExisting(loader, name, selected); }, null);
            }

            private void ChooseFile()
            {
                if (busy) return;
                using (var picker = new OpenFileDialog { Filter = "词表文件|*.csv;*.txt;*.xlsx|CSV 文件|*.csv|文本文件|*.txt|Excel 工作簿|*.xlsx",
                    Title = "选择词表文件", RestoreDirectory = true, DereferenceLinks = false })
                {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    SetMode(false);
                    LoadSource(picker.FileName);
                }
            }

            private void LoadSource(string path)
            {
                selectedPath = path;
                pending = null;
                LoadSnapshot(delegate { return ReadFile(path); }, path);
            }

            private void LoadSnapshot(Func<Preview> read, string path)
            {
                if (busy) return;
                busy = true;
                reviewing = false;
                preview = null;
                RenderTable();
                // A mixed WPF/WinForms host may install a non-UI synchronization context.
                // Always marshal through this window and discard results after it closes.
                Task.Run(delegate
                {
                    Preview result = null;
                    string error = null;
                    try { result = read(); }
                    catch (Exception ex) { error = ex.Message; }
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            if (IsDisposed || Disposing) return;
                            preview = result;
                            if (result != null && !exporting)
                            {
                                pending = result;
                                if (!IgnoreCase.Equals(path, previousPath))
                                {
                                    string suggestion = Path.GetFileNameWithoutExtension(path);
                                    suggestion = suggestion.Substring(0, Math.Min(80, suggestion.Length));
                                    if (existingBook == null) book.Text = suggestion;
                                    unit.Text = existingBook == null ? "unit1" : suggestion;
                                }
                                previousPath = path;
                                reviewing = preview.Words.Count == 0;
                            }
                            busy = false;
                            RenderTable();
                            if (error != null) Warn(error);
                        });
                    }
                    catch (InvalidOperationException) { /* Window closed while the file was being read. */ }
                });
            }

            private void RenderTable()
            {
                changing = true;
                table.SuspendLayout();
                try
                {
                    importMode.Enabled = exportMode.Enabled = template.Enabled = source.Enabled = !busy;
                    fileName.Text = busy ? "正在读取…" : preview != null ? preview.Source :
                        exporting ? "没有可导出的词条" : "拖入 CSV、TXT 或 XLSX";
                    tips.SetToolTip(fileName, fileName.Text);
                    bool sampleMode = !busy && !exporting && preview == null;
                    status.Text = reviewing ? "检查明细" : sampleMode ? "模板示例" : exporting ? "导出预览" : "导入预览";
                    counts.ForeColor = preview != null && preview.Skipped > 0 ? Warning : Accent;
                    counts.Text = busy ? "正在检查词条…" : sampleMode ? "示例仅供参考，不会自动导入" :
                        preview == null ? "暂无词条" : exporting ? preview.Words.Count + " 个词条  ·  UTF-8 CSV" :
                        preview.Words.Count + " 个词条     合并 " + preview.Merged +
                        " 行     跳过 " + preview.Skipped + " 行";
                    toggleIssues.Visible = preview != null && preview.Issues.Count > 0;
                    toggleIssues.Text = reviewing ? "返回词条" : "检查明细  " + (preview == null ? 0 : preview.Issues.Count);
                    toggleIssues.Selected = reviewing;
                    toggleIssues.Invalidate();
                    table.Columns.Clear();
                    table.RowTemplate.Height = D(37);
                    table.ColumnHeadersHeight = D(36);
                    table.AddColumn(exporting || sampleMode ? "序号" : "行号", 9, ModernUI.Muted);
                    table.AddColumn("英文", 22, Accent);
                    if (reviewing)
                    {
                        table.AddColumn("处理", 13, Warning);
                        table.AddColumn("原因", 56, Theme.Text);
                    }
                    else
                    {
                        table.AddColumn("中文释义", 24, Theme.Text);
                        table.AddColumn("词性", 12, ModernUI.Muted);
                        table.AddColumn("例句", 42, Theme.Text);
                    }
                    table.RowCount = sampleMode ? sample.Count : preview == null ? 0 :
                        reviewing ? preview.Issues.Count : preview.Words.Count;
                    if (sampleMode) table.ClearSelection();
                }
                finally { table.ResumeLayout(); changing = false; }
                PerformLayout();
                ShowDetails();
                UpdateActions();
            }

            private void ProvideCell(object sender, DataGridViewCellValueEventArgs e)
            {
                int i = e.RowIndex;
                if (i < 0 || e.ColumnIndex < 0 || e.ColumnIndex >= (reviewing ? 4 : 5)) return;
                if (reviewing && preview != null)
                {
                    if (i >= preview.Issues.Count) return;
                    Issue issue = preview.Issues[i];
                    e.Value = new object[] { issue.Line, issue.English, issue.Action, issue.Message }[e.ColumnIndex];
                    return;
                }
                var entries = preview == null ? sample : preview.Words;
                if (i >= entries.Count) return;
                WordEntry word = entries[i];
                e.Value = new object[] { preview == null ? i + 1 : preview.Lines[i], word.english,
                    word.chinese.Replace("\r\n", " / ").Replace("\n", " / ").Replace("\r", " / "),
                    word.partOfSpeech, word.examples }[e.ColumnIndex];
            }

            private void ShowDetails()
            {
                if (changing) return;
                int i = table.CurrentCell == null ? -1 : table.CurrentCell.RowIndex;
                string message = exporting ? "导出词条按程序的学习视图合并同一英文。" :
                    "用 [[答案]] 标出例句填空位置，多条例句用全角分号“；”分隔。";
                if (busy) message = "文件只在本机读取。";
                else if (preview != null && i >= 0)
                {
                    if (reviewing && i < preview.Issues.Count)
                    {
                        Issue issue = preview.Issues[i];
                        message = "第 " + issue.Line + " 行  ·  " + issue.Action + "    " + issue.English + "    " + issue.Message;
                    }
                    else if (!reviewing && i < preview.Words.Count)
                    {
                        WordEntry word = preview.Words[i];
                        message = word.english + "    " + word.partOfSpeech + "    " + word.chinese +
                            (word.examples.Length == 0 ? "" : "\r\n" + word.examples);
                    }
                }
                details.Text = Regex.Replace(message, @"\r?\n", "\r\n");
                details.SelectionStart = 0;
                details.ScrollToCaret();
                tips.SetToolTip(details, message.Substring(0, Math.Min(message.Length, 700)));
            }

            private string Destination()
            {
                return existingBook == null ? NewDestination(root,book.Text,unit.Text)
                    : NewUnitDestination(root,existingBook,unit.Text);
            }

            private void UpdateActions()
            {
                if (!initialized) return;
                bool ready = !busy && preview != null && preview.Words.Count > 0;
                save.Enabled = ready;
                confirm.Enabled = !exporting && ready;
                hint.ForeColor = ModernUI.Muted;
                hint.Text = busy ? "正在生成预览…" : exporting ? "Ctrl+S 导出到新文件，不含学习记录。" :
                    "Ctrl+O 选择文件    ·    单个文件最多 8 MB，10,000 行";
                if (exporting || busy || preview == null) return;
                hint.Text = "Ctrl+Enter 确认保存    ·    不会覆盖已有文件";
                if (!ready || preview.Skipped > 0)
                {
                    hint.ForeColor = Warning;
                    hint.Text = !ready ? "没有有效词条，修正源文件后按 F5 重读。" :
                        "将跳过 " + preview.Skipped + " 行。修正源文件后按 F5 重读。";
                }
                if (ready)
                {
                    try { Destination(); }
                    catch (Exception ex)
                    {
                        confirm.Enabled = false;
                        hint.Text = ex.Message;
                        hint.ForeColor = Warning;
                    }
                }
            }

            private void SaveCsv(bool useTemplate)
            {
                if (busy || (!useTemplate && !save.Enabled)) return;
                using (var dialog = new SaveFileDialog {
                    Title = useTemplate ? "另存 CSV 模板" : "另存预览中的词条",
                    FileName = useTemplate ? "词表模板.csv" : (exporting ? (string)books.SelectedItem :
                        Path.GetFileNameWithoutExtension(previousPath)) + "-导出.csv",
                    RestoreDirectory = true, DereferenceLinks = false, DefaultExt = "csv",
                    Filter = "CSV 文件|*.csv", AddExtension = true, OverwritePrompt = false })
                {
                    dialog.FileOk += delegate(object sender, System.ComponentModel.CancelEventArgs e)
                    {
                        try { ExportPath(root, dialog.FileName); }
                        catch (Exception ex) { e.Cancel = true; Warn(ex.Message); }
                    };
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try
                    {
                        ExportCsv(root, dialog.FileName, useTemplate ? sample : preview.Words);
                        MessageBox.Show(this, (useTemplate ? "模板已保存。请替换两条例词后再导入。" :
                            "已导出 " + preview.Words.Count + " 个词条。") + "\n" + dialog.FileName,
                            "保存完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex) { Warn(ex.Message); }
                }
            }

            private void CreateBook()
            {
                if (!confirm.Enabled || exporting || busy || preview == null) return;
                try
                {
                    string target = Destination();
                    string message = "将“" + Path.GetFileName(previousPath) + "”导入以下位置\n\n"
                        + book.Text.Trim() + "  /  " + unit.Text.Trim() + "\n"
                        + preview.Words.Count + " 个词条，合并 " + preview.Merged + " 行，跳过 " + preview.Skipped + " 行。\n\n"
                        + target + "\n\n保留已有词书和学习记录。确认新建吗？";
                    if (MessageBox.Show(this, message, existingBook == null ? "确认新建词书" : "确认添加单元", MessageBoxButtons.YesNo,
                        preview.Skipped > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    if (existingBook == null) Commit(root, book.Text, unit.Text, preview);
                    else AddUnit(root, existingBook, unit.Text, preview);
                    CreatedBook = true;
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex) { Warn(ex.Message); UpdateActions(); }
            }

            private void Warn(string message)
            {
                MessageBox.Show(this, message, "自建词库", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == (Keys.Control | Keys.O)) { ChooseFile(); return true; }
                if (keyData == (Keys.Control | Keys.S)) { SaveCsv(false); return true; }
                if (keyData == (Keys.Control | Keys.Enter)) { CreateBook(); return true; }
                if (keyData == (Keys.Control | Keys.Tab)) { SetMode(!exporting); return true; }
                if (keyData == Keys.F5 && !busy)
                {
                    if (exporting) LoadExisting();
                    else if (selectedPath != null) LoadSource(selectedPath);
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { tips.Dispose(); titleFont.Dispose(); emphasis.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
