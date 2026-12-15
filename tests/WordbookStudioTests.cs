using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EnglishDictationTool
{
    // Synthetic files only. The caller owns the isolated test root.
    internal static class WordbookStudioTests
    {
        private static void Check(bool success, string description)
        {
            if (!success) throw new InvalidOperationException("词库测试未通过：" + description);
            Console.WriteLine("PASS WordbookStudio " + description);
        }

        private static void Refuse(Action attempted, string description)
        {
            try { attempted(); }
            catch (Exception ex)
            {
                if (!(ex is InvalidDataException || ex is IOException || ex is ArgumentException)) throw;
                Check(true, description);
                return;
            }
            throw new InvalidOperationException("本应拒绝：" + description);
        }

        public static void Run(string root)
        {
            string lab = Path.Combine(root, "studio-" + Guid.NewGuid().ToString("N"));
            string data = Path.Combine(lab, "data");
            Directory.CreateDirectory(Path.Combine(data, "book2"));
            Directory.CreateDirectory(Path.Combine(data, "book3"));
            string old = Path.Combine(data, "book2", "u1.csv");
            string state = Path.Combine(lab, "study_state.json");
            string source = Path.Combine(lab, "练习.csv");
            string copy = Path.Combine(lab, "导出.csv");
            string oldContent = "english,chinese,examples,pos\r\nform,形态,An old [[form]].,n.\r\n";
            File.WriteAllText(old, oldContent);
            File.WriteAllText(Path.Combine(data, "book2", "u2.csv"),
                "english,chinese,examples,pos\r\nform,形成,They [[form]] a team.,v.\r\nidea,想法,,n.");
            File.WriteAllText(Path.Combine(data, "book3", "u1.csv"), oldContent);
            File.WriteAllText(Path.Combine(data, "parts_of_speech.csv"), "english,pos\r\napple,n.");
            File.WriteAllText(state, "{\"sentinel\":42}");
            var loader = new DataLoader(data);
            string fixture = "中文,英文,词性,例句\r\n" +
                "\"构想, 想法\r\n想象\",idea,noun,\"I said, \"\"good [[idea]]!\"\"\"\r\n" +
                "主意, IDEA ,n.,A new [[idea]].\r\n" +
                "主意,idea,n.,A new [[idea]].\r\n" +
                "起飞,take off,,They [[took off]].；We [[take off]] now.\r\n" +
                "缺少英文,,v.,\r\n" +
                ",missing,,\r\n" +
                "危险,=DDE(),,\r\n" +
                "苹果,apple,,\r\n" +
                "错误,miss,,A [[miss].\r\n" +
                "\"=1+1\",bad,,\r\n" +
                "异常,too,,many,columns\r\n";
            File.WriteAllText(source, fixture, new UTF8Encoding(true));
            var preview = WordbookStudio.ReadFile(source);
            Check(preview.Words.Count == 3 && preview.Skipped == 6 && preview.Merged == 2 &&
                preview.Lines.SequenceEqual(new[] { 2, 6, 10 }), "行号、异常与重复分开统计");
            Check(preview.Words[0].chinese == "构想, 想法\r\n想象\n主意" &&
                preview.Words[0].examples == "I said, \"good [[idea]]!\"；A new [[idea]]." &&
                preview.Words[0].partOfSpeech == "n.", "中文表头、换行、引号及例句去重");
            Check(preview.Issues.Any(x => x.Line == 7 && x.Action == "跳过") &&
                preview.Issues.Any(x => x.Line == 4 && x.Action == "合并"), "明细定位到原文件");
            Check(Directory.GetDirectories(data).Length == 2 && File.ReadAllText(source) == fixture,
                "仅预览不改变学习目录或源文件");

            string template = Path.Combine(lab, "example.csv");
            WordbookStudio.ExportCsv(data, template, WordbookStudio.Template());
            Check(WordbookStudio.ReadFile(template).Words.SequenceEqual(WordbookStudio.Template()),
                "模板可直接回读");
            WordbookStudio.ExportCsv(data, copy, preview.Words);
            byte[] saved = File.ReadAllBytes(copy);
            Check(saved.Take(3).SequenceEqual(new byte[] { 239, 187, 191 }) &&
                WordbookStudio.ReadFile(copy).Words.SequenceEqual(preview.Words), "UTF-8 BOM 导出后无损回读");
            Refuse(() => WordbookStudio.ExportCsv(data, copy, WordbookStudio.Template()), "不覆盖同名个人文件");
            Check(File.ReadAllBytes(copy).SequenceEqual(saved), "冲突后保留完整原文件");
            Refuse(() => WordbookStudio.ExportCsv(data, Path.Combine(data, "book2", "other.csv"), preview.Words),
                "禁止从导出入口改动词库");
            Refuse(() => WordbookStudio.ExportCsv(data, Path.Combine(lab, "wrong.exe"), preview.Words), "仅导出 CSV");
            Refuse(() => WordbookStudio.ExportCsv(data, Path.Combine(lab, "formula.csv"), new List<WordEntry> {
                    new WordEntry { english = "word", chinese = " \t@SUM(1)" }
                }), "阻止导出疑似公式");
            Check(!File.Exists(Path.Combine(lab, "formula.csv")) && !Directory.EnumerateFiles(lab, "*.tmp").Any(),
                "导出失败清理临时文件");
            Refuse(() => WordbookStudio.Commit(data, "BOOK2", "different", preview), "已有词书即使单元不同也不覆盖");
            Refuse(() => WordbookStudio.Commit(data, "parts_of_speech.csv", "u1", preview), "同名普通文件受保护");
            foreach (string name in new[] { "../evil", "ab\\cd", "CON.csv", "aux", "LPT1", "X:", "name.", ".git",
                "_progress-save", "tmp", "   ", "bad\u202ename" })
                Refuse(() => WordbookStudio.Commit(data, name, "u1", preview), "拒绝异常词书名 " + name.Replace("\u202e", ""));
            Refuse(() => WordbookStudio.Commit(data, "safe", "..\\u1", preview), "非法单元名");
            Refuse(() => WordbookStudio.Commit(data, "empty", "u1", new WordbookStudio.Preview()), "拒绝空词书");
            Check(!Directory.Exists(Path.Combine(data, "empty")) && !Directory.EnumerateDirectories(data, "_wordbook-*").Any(),
                "失败时无空词书或遗留暂存目录");

            string created = WordbookStudio.Commit(data, "我的词书", "第一单元", preview);
            var actual = loader.LoadWordList("我的词书", loader.GetUnitsForBook("我的词书"));
            Check(loader.ValidateCsvFile(created) == 3 && actual.Count == 3 &&
                actual[0].Equals(preview.Words[0]) && actual[2].partOfSpeech == "n." &&
                ExampleCloze.Questions(actual[1]).Count == 2, "真实 DataLoader 兼容、词性回填及例句填空");
            Refuse(() => WordbookStudio.Commit(data, "我的词书", "第一单元", preview), "重复提交不覆盖");
            string oldText = File.ReadAllText(created);
            WordbookStudio.AddUnit(data, "我的词书", "第二单元", preview);
            Check(File.ReadAllText(created) == oldText && loader.GetUnitsForBook("我的词书").Count == 2,
                "添加新单元保留原单元");
            Refuse(() => WordbookStudio.AddUnit(data,"我的词书","第一单元",preview),"已有单元不可覆盖");
            Refuse(() => WordbookStudio.Commit(data,"source","u1",preview),"源码目录受保护");
            var all = WordbookStudio.ReadExisting(loader, "book2", null);
            var single = WordbookStudio.ReadExisting(loader, "book2", "u2");
            Check(all.Words.Count == 2 && all.Words[0].partOfSpeech == "n./v." &&
                single.Words[0].chinese == "形成" && ExampleCloze.Questions(all.Words[0]).Count == 2,
                "整书或单元导出采用学习视图");
            string race = Path.Combine(lab, "race.csv");
            Check(Compete(() => WordbookStudio.Commit(data, "race", "unit", preview)) == 1 &&
                Compete(() => WordbookStudio.ExportCsv(data, race, preview.Words)) == 1 &&
                WordbookStudio.ReadFile(race).Words.SequenceEqual(preview.Words) &&
                loader.LoadWordList("race", new[] { "unit" }).Count == 3, "并发提交与导出仅一个成功，文件完整");

            string text = Path.Combine(lab, "list.txt");
            File.WriteAllText(text, "take off 起飞\r\napple 苹果\r\nlook up：查阅", Encoding.GetEncoding(936));
            var plain = WordbookStudio.ReadFile(text);
            Check(plain.Words.Count == 3 && plain.Words[0].english == "take off" &&
                plain.Words[2].chinese == "查阅", "GBK 文本支持短语、空格及冒号");
            File.WriteAllText(text, "word\tmeaning\texample\tpos\nform\t形成\tA [[form]].\tv.", Encoding.Unicode);
            var tab = WordbookStudio.ReadFile(text);
            Check(tab.Words.Single().partOfSpeech == "v." && tab.Words[0].examples.Contains("[[form]]"),
                "UTF-16 TXT 制表符表头与例句");
            File.WriteAllText(text, "watch\t看\tThey [[watch]] it.\tverb\njump\t跳");
            Check(WordbookStudio.ReadFile(text).Words.Count == 2, "无表头 TXT");
            File.WriteAllText(text, "word 单词\nEnglish 英语\ntrain 火车");
            Check(WordbookStudio.ReadFile(text).Words.Count == 3, "无表头 TXT 以 word 开头时不误判");
            File.WriteAllText(text, "apple|苹果|A fresh [[apple]].|n.\npear|梨||n.");
            Check(WordbookStudio.ReadFile(text).Words.Count == 2, "竖线分隔 TXT");
            string bad = Path.Combine(lab, "bad.csv");
            File.WriteAllText(bad, "english;chinese;pos;notes\r\nitem;条目;n.;原备注");
            var semicolon = WordbookStudio.ReadFile(bad);
            Check(semicolon.Words.Count == 1 && semicolon.Issues.Single().Action == "提示",
                "分号 CSV 保留有效列，提示额外列");
            File.WriteAllText(bad, "english,chinese\nword, \t+SUM(1)\nword,\u200b＝SUM()\n@DDE,危险\n-1,异常\nok,正常");
            var safe = WordbookStudio.ReadFile(bad);
            Check(safe.Words.Count == 1 && safe.Skipped == 4, "可疑公式、全角符号及前导空白不进入词库");
            File.WriteAllText(bad, "english,chinese\nempty,\n,缺少英文");
            var none = WordbookStudio.ReadFile(bad);
            Check(none.Words.Count == 0 && none.Issues.Count == 2, "全无效文件仍返回检查明细");
            Refuse(() => WordbookStudio.Commit(data, "无效", "u", none), "全无效文件无法创建词书");
            File.WriteAllText(bad, "english,chinese\nlong," + new string('a', 8193));
            Refuse(() => WordbookStudio.ReadFile(bad), "字段长度上限");
            File.WriteAllText(bad, "english,chinese," + new string(',', 31) + "\nword,词");
            Refuse(() => WordbookStudio.ReadFile(bad), "列数上限");
            using (var writer = new StreamWriter(bad, false, new UTF8Encoding(false)))
            {
                writer.WriteLine("english,chinese");
                for (int i = 0; i < 10000; i++) writer.WriteLine("item" + i + ",词条" + i);
            }
            var maximum = WordbookStudio.ReadFile(bad);
            Check(maximum.Words.Count == 10000 && maximum.Lines.Last() == 10001, "10,000 行上限可完整预览");
            File.WriteAllText(bad, "english,chinese\nword,\"unterminated");
            Refuse(() => WordbookStudio.ReadFile(bad), "拒绝未闭合 CSV");
            File.WriteAllText(bad, "english,word,meaning\nword,a,b");
            Refuse(() => WordbookStudio.ReadFile(bad), "拒绝重复表头");
            File.WriteAllText(bad, "english,examples\nword,example");
            Refuse(() => WordbookStudio.ReadFile(bad), "拒绝缺失表头");
            File.WriteAllText(bad, "english,chinese\n" + string.Concat(Enumerable.Repeat("a,一\n", 10001)));
            Refuse(() => WordbookStudio.ReadFile(bad), "行数上限");
            using (var large = new FileStream(bad, FileMode.Create)) large.SetLength(8 * 1024 * 1024 + 1);
            Refuse(() => WordbookStudio.ReadFile(bad), "大小上限");
            Refuse(() => WordbookStudio.ReadFile(state), "拒绝非词表文件");
            Refuse(() => WordbookStudio.ReadFile(@"\\server\share\remote.csv"), "拒绝网络路径");
            Refuse(() => WordbookStudio.ReadFile(source + ":other.csv"), "拒绝备用数据流");
            WorkbookChecks(lab);
            Check(File.ReadAllText(state) == "{\"sentinel\":42}" && File.ReadAllText(old) == oldContent &&
                File.ReadAllText(source) == fixture && !Directory.EnumerateDirectories(data, "_wordbook-*").Any(),
                "全过程保留原始 CSV、学习记录和旧词书");
        }

        private static int Compete(Action operation)
        {
            Func<bool> attempt = delegate
            {
                try { operation(); return true; }
                catch (IOException) { return false; }
            };
            var tasks = new[] { Task.Run(attempt), Task.Run(attempt) };
            Task.WaitAll(tasks);
            return tasks.Count(t => t.Result);
        }

        private static void Part(ZipArchive zip, string path, string content)
        {
            using (var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false)))
                writer.Write(content);
        }

        private static void Workbook(string path, string target, string prefix, string extra)
        {
            using (var stream = new FileStream(path, FileMode.Create))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                string ns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                Part(zip, "xl/workbook.xml", "<workbook xmlns:r='" + ns + "'><sheets>" +
                    "<sheet name='隐藏' state='hidden' r:id='r1'/><sheet name='词汇' r:id='r2'/></sheets></workbook>");
                Part(zip, "xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='r2' Type='" +
                    ns + "/worksheet' Target='" + target + "'/></Relationships>");
                Part(zip, "xl/sharedStrings.xml", "<sst><si><t>english</t></si><si><t>chinese</t></si>" +
                    "<si><r><t>ap</t></r><r><t>ple</t></r><rPh><t>ignored</t></rPh></si></sst>");
                Part(zip, "xl/worksheets/sheet2.xml", prefix + "<worksheet><sheetData>" +
                    "<row r='2'><c r='A2' t='s'><v>0</v></c><c r='B2' t='s'><v>1</v></c>" +
                    "<c r='D2' t='inlineStr'><is><t>例句</t></is></c></row>" +
                    "<row r='5'><c r='A5' t='s'><v>2</v></c><c r='B5' t='inlineStr'><is><t>苹果</t></is></c>" +
                    "<c r='D5' t='inlineStr'><is><t>An [[apple]].</t></is></c></row>" +
                    "<row r='6'><c t='str'><f>NOW()</f><v>bad</v></c><c t='str'><v>公式</v></c></row>" +
                    "<row r='7'><c t='str'><v>pear</v></c><c t='e'><v>#VALUE!</v></c></row>" +
                    "</sheetData></worksheet>");
                if (extra != null) Part(zip, extra, "x");
            }
        }

        private static void WorkbookChecks(string lab)
        {
            string book = Path.Combine(lab, "demo.xlsx");
            Workbook(book, "/xl/worksheets/sheet2.xml", "", null);
            var result = WordbookStudio.ReadFile(book);
            Check(result.Source.Contains("词汇") && result.Words.Single().english == "apple" &&
                result.Words[0].chinese == "苹果" && result.Words[0].examples == "An [[apple]]." &&
                result.Lines[0] == 5 && result.Skipped == 2 && result.Issues[0].Message.Contains("公式"),
                "XLSX 首张可见表、稀疏列、共享富文本、内联文本、跳过公式及错误值");
            Workbook(book, "worksheets/sheet2.xml", "<!DOCTYPE worksheet [<!ENTITY x 'bad'>]>", null);
            Refuse(() => WordbookStudio.ReadFile(book), "拒绝 XLSX DTD");
            Workbook(book, "../other.xml", "", null);
            Refuse(() => WordbookStudio.ReadFile(book), "拒绝 XLSX 越界关联");
            Workbook(book, "https://invalid.example/sheet2.xml", "", null);
            Refuse(() => WordbookStudio.ReadFile(book), "拒绝 XLSX 外部引用");
            Workbook(book, "worksheets/sheet2.xml", "", "../bad");
            Refuse(() => WordbookStudio.ReadFile(book), "拒绝 ZIP 路径穿越");
            Workbook(book, "worksheets/sheet2.xml", "", "xl/workbook.xml");
            Refuse(() => WordbookStudio.ReadFile(book), "拒绝重复 ZIP 项");
            using (var stream = new FileStream(book, FileMode.Create))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var target = archive.CreateEntry("large.xml").Open())
                {
                    byte[] buffer = new byte[64 * 1024];
                    for (int i = 0; i < 257; i++) target.Write(buffer, 0, buffer.Length);
                }
            }
            Refuse(() => WordbookStudio.ReadFile(book), "拒绝解压后过大文件");
        }
    }
}
