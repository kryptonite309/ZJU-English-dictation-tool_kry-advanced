package io.github.kryptonite309.kry

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeNotNull
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.nio.charset.Charset
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class WordFilesTest {
    private fun read(text: String, ext: String = "csv") =
        WordFiles.read(text.byteInputStream(), "词库.$ext")

    private fun batch(text: String, ext: String = "csv") = WordFiles.convert(read(text, ext))

    private fun invalid(message: String, block: () -> Unit) {
        val error = assertThrows(IllegalArgumentException::class.java, block)
        assertTrue(error.toString(), error.message.orEmpty().contains(message))
    }

    @Test fun detectsHeadersAndPreservesQuotedContent() {
        val sheet = read("\uFEFF例句,单词,备注,part_of_speech,中文释义\r\n" +
            "\"He said \"\"[[ready]]\"\"\r\nagain.\",ready,x,adj.,\"准备, 就绪\"\r\n")
        assertEquals(5, sheet.columns)
        assertEquals(listOf(1, 4, 3, 0), sheet.mapping)
        assertTrue(sheet.skipHeader)
        assertEquals(listOf(ImportRow("ready", "准备, 就绪", "adj.", "He said \"[[ready]]\"\r\nagain.")),
            WordFiles.convert(sheet).rows)
        assertEquals("x", WordFiles.convert(sheet, listOf(1, 2, -1, -1)).rows.single().meaning)
        invalid("不同") { WordFiles.convert(sheet, listOf(2, 2, -1, -1)) }
        invalid("指定") { WordFiles.convert(sheet, listOf(1, -1, 2, 0)) }
        invalid("不存在") { WordFiles.convert(sheet, listOf(1, 4, 2, 6)) }
    }

    @Test fun plainTextPreservesPhrasesAndSupportsCommonBoundaries() {
        val rows = batch("\n take off 起飞\ncat：猫\n dog - 狗\nlook into  调查\n", "TXT").rows
        assertEquals(listOf("take off", "cat", "dog", "look into"), rows.map { it.term })
        assertEquals(listOf("起飞", "猫", "狗", "调查"), rows.map { it.meaning })
        assertEquals("cat", batch("猫|cat", "txt").rows.single().term)
        assertEquals("cat", batch("meaning;word\n猫;cat").rows.single().term)
        assertEquals("He said \"hi\"", batch("word\tmeaning\nhi\tHe said \"hi\"", "tsv").rows.single().meaning)
        assertEquals("v.", batch("write,写,v.,We [[write]].").rows.single().pos)
        assertEquals("v.", batch("write,写,We [[write]].,v.").rows.single().pos)
        assertEquals("take off", batch("take off\t起飞", "txt").rows.single().term)
        assertEquals("起飞,脱下", batch("take off 起飞,脱下", "txt").rows.single().meaning)
        assertEquals("cat", batch("\"term\";\"meaning\";\"A,B\"\ncat;猫;example").rows.single().term)
        assertEquals("cat", batch("word,meaning\ncat,猫\nbear,熊,忍受").rows.single().term)
        assertEquals(1, batch("word,meaning\ncat,猫\nbear,熊,忍受").skipped)
        assertEquals(1, batch("english,chinese,examples\nlook / see, etc.,看,e.g. [[look]]").skipped)
    }

    @Test fun supportsLegacyAndBomEncodings() {
        val text = "word,meaning\nlight,光线"
        for (encoding in listOf("UTF-16", "GB18030", "UTF-8")) {
            val sheet = WordFiles.read(text.byteInputStream(Charset.forName(encoding)), "foo.csv")
            assertEquals("光线", WordFiles.convert(sheet).rows.single().meaning)
            assertEquals(encoding == "GB18030", sheet.warnings.any { it.contains("GB18030") })
        }
        val invalidUtf8 = byteArrayOf(-17, -69, -65, -1)
        invalid("编码") { WordFiles.read(invalidUtf8.inputStream(), "x.csv") }
        invalid("二进制") { read("word,meaning\nlight,\u0000") }
        invalid("XLS") { read("bad", "xls") }
    }

    @Test fun manuallyMapsUnknownHeaderAndHandlesIncompleteRows() {
        val sheet = read("序号,台词,词组\n1,起飞,take off\n2,举起,hold up\n3,遗漏\n")
        assertFalse(sheet.skipHeader)
        val result = WordFiles.convert(sheet, listOf(2, 1, -1, -1), true)
        assertEquals(listOf("take off", "hold up"), result.rows.map { it.term })
        assertEquals(1, result.skipped)
        assertTrue(result.warnings.any { "缺少英文" in it })
        val duplicateHeader = read("英文,中文,meaning\nbear,熊,承担")
        assertTrue(duplicateHeader.warnings.any { "重复" in it })
        assertEquals("承担", WordFiles.convert(duplicateHeader, listOf(0, 2, -1, -1)).rows.single().meaning)
    }

    @Test fun rejectsFormulaLikeValuesAndBrokenMarkersAndMergesDuplicates() {
        val result = batch("word,meaning,pos,example\n" +
            "Overeat,吃多了,v.,He [[overeats]].\n" +
            "overeat,吃得过多,v.,You [[overeat]].\n" +
            "overeat,吃多了,v.,He [[overeats]].\n" +
            "cat,猫,,[[missing\n" +
            "cat,猫,,[[[[nested]]]]\n" +
            "cat,猫,,[[ ]]\n" +
            "cat,猫,,[[left；right]]\n" +
            "a,\u200B=foo,,\n" +
            "b,\uFEFF＠danger,,\n" +
            "c,危险,,-1+2\n" +
            "d,d\u202E,,\n" +
            "x,,,\n" +
            "123,数字,,\n")
        assertEquals(10, result.skipped)
        assertEquals(ImportRow("Overeat", "吃多了\n吃得过多", "v.", "He [[overeats]].；You [[overeat]]."),
            result.rows.single())
        assertTrue(result.warnings.any { "合并 2 行" in it })
        assertTrue(result.warnings.size <= 8)
    }

    @Test fun doesNotImportBlanksThatCannotFitTheAnswerField() {
        val longText = "a".repeat(513)
        val result = batch("英文,中文,例句\n" +
            "verb,动词,[[$longText]].\n" +
            "look up,查找,[[look]] $longText [[up]].\n" +
            "safe,可用,$longText [[safe]].\n")
        assertEquals(2, result.skipped)
        assertEquals("safe", result.rows.single().term)
        assertTrue(result.warnings.any { "512" in it })
    }

    @Test fun roundTripsCsvAndEscapesSpreadsheetInstructions() {
        val fields = listOf("中文", "a,b", "he said \"ok\"", "one\ntwo", "[[test]]", "")
        val dangerous = listOf("=1+1", " @hello", "\uFEFF＋20", "-3", "\tcmd", "\ncmd", "\r\ncmd")
        val out = ByteArrayOutputStream()
        WordFiles.csv(sequenceOf(fields, dangerous), out)
        val text = out.toString("UTF-8")
        assertTrue(text.startsWith("\uFEFF\"中文\",\"a,b\""))
        assertTrue(text.endsWith("\r\n"))
        val rows = read(text).rows
        assertEquals(fields, rows.first())
        assertEquals(dangerous.map { "'$it" }, rows.last())
    }

    @Test fun handlesMalformedTextAndBounds() {
        invalid("为空") { read("") }
        invalid("没有词条") { read("\n  \t  \n") }
        invalid("闭合") { read("term,\"unfinished") }
        invalid("引号后") { read("term,\"text\"extra") }
        invalid("双引号") { read("abc\"de,中文") }
        invalid("8192") { read("term," + "字".repeat(8193)) }
        invalid("32") { read((1..33).joinToString(",")) }
        val single = read("word\nabc")
        invalid("指定") { WordFiles.convert(single) }
        assertTrue(batch("word,meaning\n").rows.isEmpty())
        assertEquals(32, read((1..32).joinToString(",")).columns)
        invalid("10,000") { batch("word,meaning\n" + "word,义\n".repeat(10_001)) }
        invalid("10,000") { batch("word,义\n".repeat(10_001)) }
        val full = batch("word,meaning\n" + (1..10_000).joinToString("\n") { "word$it,释义$it" })
        assertEquals(10_000, full.rows.size)
        assertTrue(full.warnings.isEmpty())
    }

    @Test fun duplicateKeysUseStudyNormalizationAndPreserveAllDistinctDefinitions() {
        val rows = (1..10_000).joinToString("\n") {
            val term = if (it % 2 == 0) "Take\u2003 Off" else "take off"
            "$term,义${it % 1000}"
        }
        val result = batch("英文,释义\n$rows")
        assertEquals("take off", result.rows.single().term)
        assertEquals(1000, result.rows.single().meaning.lines().size)
        assertEquals(0, result.skipped)
        invalid("合并后") { batch("apple," + "a".repeat(5000) + "\napple," + "b".repeat(5000)) }
    }

    @Test fun acceptsAFileAtTheExactEightMebibyteLimit() {
        val input = ByteArray(8 * 1024 * 1024)
        val definition = "词" + "x".repeat(1011)
        repeat(8192) { index ->
            val row = "word${index.toString().padStart(4, '0')},$definition\n".toByteArray()
            check(row.size == 1024)
            row.copyInto(input, index * 1024)
        }
        val sheet = WordFiles.read(input.inputStream(), "large.csv")
        val result = WordFiles.convert(sheet)
        assertEquals(8192, result.rows.size)
        assertEquals("word8191", result.rows.last().term)
        assertEquals(definition, result.rows.last().meaning)
    }

    @Test fun rejectsOversizedStreamBeforeConsumingRemainder() {
        val input = object : InputStream() {
            var total = 0
            override fun read(): Int = error("unexpected unbuffered read")
            override fun read(b: ByteArray, off: Int, len: Int): Int {
                total += len
                check(total < 9 * 1024 * 1024)
                return len
            }
        }
        invalid("8 MB") { WordFiles.read(input, "test.csv") }
        assertTrue(input.total <= 8 * 1024 * 1024 + 8192)
    }

    @Test fun desktopBooksAreCompatibleWhenAvailable() {
        val data = listOf(File("../data"), File("../../data")).firstOrNull { it.resolve("book2").isDirectory }
        assumeNotNull(data)
        val units = listOf("book2", "book3").flatMap { book ->
            data!!.resolve(book).listFiles().orEmpty().filter { it.extension == "csv" }
        }
        assertEquals(32, units.size)
        val rows = units.flatMap { file ->
            val sheet = file.inputStream().use { WordFiles.read(it, file.name) }
            val result = WordFiles.convert(sheet)
            assertTrue("${file.name} ${result.warnings}", result.skipped == 0)
            result.rows
        }
        assertEquals(1551, rows.size)
        assertTrue(rows.all { row -> row.meaning.any { it in '\u3400'..'\u9fff' } })
        assertEquals(ImportRow("Maine", "缅因州（位于美国东北部）", "", ""),
            rows.single { it.term == "Maine" })
        assertTrue(rows.single { it.term == "cheat death / fate" }.examples.contains("[[cheated]]"))
        assertTrue(rows.single { it.term == "rise to prominence / fame / power" }.meaning.contains("变得杰出"))
        assertEquals(1544, rows.map { it.term.lowercase() }.distinct().size)
    }

    private val relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    private val namespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"

    private fun workbook(
        rows: String, shared: String = "", target: String = "/xl/worksheets/sheet2.xml",
        mode: String = "Internal", extra: Pair<String, String>? = null, prefix: String = "",
    ): ByteArray {
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { zip ->
            fun file(name: String, content: String) {
                zip.putNextEntry(ZipEntry(name))
                zip.write(content.toByteArray())
                zip.closeEntry()
            }
            file("xl/worksheets/sheet1.xml", "<worksheet><sheetData><row><c><v>hidden</v></c></row></sheetData></worksheet>")
            file("xl/worksheets/sheet2.xml",
                """$prefix<worksheet xmlns="$namespace"><sheetData>$rows</sheetData></worksheet>""")
            file("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="$relationship/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="$relationship/worksheet" TargetMode="$mode" Target="$target"/>
                </Relationships>
            """.trimIndent())
            if (shared.isNotEmpty()) file("xl/sharedStrings.xml", """<sst xmlns="$namespace">$shared</sst>""")
            file("xl/workbook.xml", """
                <workbook xmlns="$namespace" xmlns:r="$relationship">
                  <sheets>
                    <sheet name="隐藏" state="hidden" r:id="rId1"/>
                    <sheet name="词书" r:id="rId2"/>
                  </sheets>
                </workbook>
            """.trimIndent())
            if (extra != null) file(extra.first, extra.second)
        }
        return out.toByteArray()
    }

    private fun xlsx(data: ByteArray) = WordFiles.read(ByteArrayInputStream(data), "demo.xlsx")

    @Test fun selectsVisibleSheetReadsSharedAndInlineRichStringsAndSkipsEntireFormulaRows() {
        val file = workbook("""
            <row r="2">
              <c r="B2" t="s"><v>0</v></c><c r="D2" t="s"><v>1</v></c>
              <c r="F2" t="inlineStr"><is><t>例句</t></is></c>
            </row>
            <row r="3">
              <c r="B3" t="s"><v>2</v></c><c r="D3" t="inlineStr"><is><t>起飞 &amp; 脱下</t></is></c>
              <c r="F3" t="str"><v>Planes [[take off]].</v></c>
            </row>
            <row r="12">
              <c r="B12" t="str"><v>safe</v></c><c r="D12" t="str"><v>安全</v></c>
              <c r="AA12"><f>1+1</f><v>2</v></c>
            </row>
            <row r="13"><c r="A13" t="e"><v>#N/A</v></c></row>
        """.trimIndent(), """
            <si><t>english</t></si><si><t>中文</t></si>
            <si><r><t xml:space="preserve">take </t></r><r><t>off</t></r><rPh><t>phonetics</t></rPh></si>
        """.trimIndent())
        val sheet = xlsx(file)
        assertEquals(6, sheet.columns)
        assertEquals(listOf(1, 3, -1, 5), sheet.mapping)
        val result = WordFiles.convert(sheet)
        assertEquals(2, result.skipped)
        assertTrue(result.warnings.any { it.contains("公式") })
        assertEquals(ImportRow("take off", "起飞 & 脱下", "", "Planes [[take off]]."), result.rows.single())
    }

    @Test fun fullTenThousandRowWorksheetKeepsOrderAndSparseColumns() {
        val sheet = buildString {
            for (r in 1..10_000) {
                append("""<row r="$r"><c r="A$r" t="str"><v>word$r</v></c>""")
                append("""<c r="AF$r" t="s"><v>0</v></c></row>""")
            }
        }
        val parsed = xlsx(workbook(sheet, "<si><t>词义</t></si>"))
        assertEquals(32, parsed.columns)
        val result = WordFiles.convert(parsed, listOf(0, 31, -1, -1), false)
        assertEquals(10_000, result.rows.size)
        assertEquals(ImportRow("word10000", "词义", "", ""), result.rows.last())
    }

    @Test fun supportsLocalRelativeWorksheetAndNoSharedStringTable() {
        val file = workbook("""
            <row><c t="inlineStr"><is><t>apple</t></is></c><c t="str"><v>苹果</v></c></row>
        """.trimIndent(), target = "worksheets/sheet2.xml")
        assertEquals(ImportRow("apple", "苹果", "", ""), WordFiles.convert(xlsx(file)).rows.single())
        assertEquals(xlsx(file), WordFiles.read(file.inputStream(), "文件"))
    }

    @Test fun enforcesXlsxPathsReferencesAndXmlLimits() {
        invalid("本地") { xlsx(workbook("", target = "../worksheets/file.xml")) }
        invalid("本地") { xlsx(workbook("", mode = "External")) }
        invalid("本地") { xlsx(workbook("", target = "https://example.invalid/sheet.xml")) }
        invalid("路径") { xlsx(workbook("", extra = "../bad.xml" to "<bad/>")) }
        invalid("路径") { xlsx(workbook("", extra = "XL/workbook.xml" to "<bad/>")) }
        invalid("32") { xlsx(workbook("""<row><c r="AG1"/></row>""")) }
        invalid("位置") { xlsx(workbook("""<row><c r="A2"/></row>""")) }
        invalid("列顺序") { xlsx(workbook("""<row><c r="B1"/><c r="A1"/></row>""")) }
        invalid("行号") { xlsx(workbook("""<row r="4"/><row r="3"/>""")) }
        invalid("索引") { xlsx(workbook("""<row><c t="s"><v>3</v></c></row>""")) }
        invalid("公式") { xlsx(workbook("<row><c><f>1+1</f></c></row>")) }
        invalid("结构") { xlsx(workbook("<a>".repeat(50) + "</a>".repeat(50))) }
        invalid("声明") { xlsx(workbook("", prefix = """<!DOCTYPE worksheet [<!ENTITY demo "text">]>""")) }
        invalid("XLSX") { xlsx("not a zip".toByteArray()) }
        val whole = workbook("<row><c t=\"str\"><v>text</v></c></row>")
        invalid("不完整") { xlsx(whole.copyOf(whole.size - 10)) }
    }

    @Test fun rejectsExpansionEvenWhenZipHeadersDoNotGiveSizes() {
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { zip ->
            zip.putNextEntry(ZipEntry("xl/tiny.xml"))
            val block = ByteArray(8192)
            repeat(2049) { zip.write(block) }
            zip.closeEntry()
        }
        assertTrue(out.size() < 30_000)
        invalid("解压") { xlsx(out.toByteArray()) }
        val many = workbook(
            (1..1050).joinToString("") { """<row><c t="s"><v>0</v></c></row>""" },
            "<si><t>" + "a".repeat(8192) + "</t></si>"
        )
        invalid("展开") { xlsx(many) }
    }
}
