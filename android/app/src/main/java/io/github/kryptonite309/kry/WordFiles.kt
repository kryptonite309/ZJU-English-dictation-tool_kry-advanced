package io.github.kryptonite309.kry

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset

/** The preview keeps the header so the user can override detection without opening the file again.
 * Columns in [mapping] are zero-based in English, Chinese, part-of-speech, example order. -1 omits a field.
 */
data class Sheet(
    val rows: List<List<String>>,
    val columns: Int,
    val skipHeader: Boolean,
    val mapping: List<Int>,
    val warnings: List<String>,
    internal val skippedXlsxRows: Int = 0,
)

data class ImportRow(val term: String, val meaning: String, val pos: String, val examples: String)
data class ImportBatch(val rows: List<ImportRow>, val skipped: Int, val warnings: List<String>)

internal const val IMPORT_BYTES = 8 * 1024 * 1024
internal const val IMPORT_ROWS = 10_000
internal const val IMPORT_COLUMNS = 32
internal const val IMPORT_FIELD = 8192

/** Limits apply to actual rows and expanded text, including repeated shared strings in a workbook. */
internal class WordFileRows {
    private val rows = ArrayList<List<String>>()
    private var scanned = 0
    private var characters = 0
    private var rejected = 0
    private val rejectedAt = ArrayList<Int>()
    val warnings = ArrayList<String>()

    fun add(row: List<String>, rejectLine: Int? = null) {
        require(++scanned <= IMPORT_ROWS * 5) { "空行过多，请删除多余空行。" }
        require(row.size <= IMPORT_COLUMNS) { "词表最多支持 32 列，请删除多余列。" }
        for (value in row) {
            require(value.length <= IMPORT_FIELD) { "第 $scanned 行有单元格超过 8192 字。" }
            characters += value.length
        }
        require(characters <= IMPORT_BYTES) { "词表展开后的文字过多，请拆分后重试。" }
        if (rejectLine != null) {
            if (rejectedAt.size < 4) rejectedAt += rejectLine
            rejected++
        } else if (row.any { it.isNotBlank() }) {
            rows += row
        }
        require(rows.size + rejected <= IMPORT_ROWS + 1) { "最多导入 10,000 行词条，请拆分文件。" }
    }

    fun finish(): Sheet {
        require(rows.isNotEmpty()) {
            if (rejected > 0) "表格只有公式或错误值，请粘贴为纯文本后重试。" else "文件中没有词条。"
        }
        if (rejected > 0) {
            val lines = rejectedAt.joinToString("、") + if (rejected > rejectedAt.size) " 等" else ""
            warnings += "跳过 $rejected 行公式、错误值或非文本数据（第 $lines 行）。"
        }
        val columns = rows.maxOf { it.size }
        val header = MutableList(4) { -1 }
        var repeated = false
        for ((index, value) in rows.first().withIndex()) {
            val field = when (cleanField(value).lowercase().filterNot { it in " _-." }) {
                "english", "word", "term", "en", "英文", "英语", "单词", "词条", "英文单词", "英文词条" -> 0
                "chinese", "meaning", "definition", "translation", "zh", "cn", "中文", "中文释义",
                "中文意思", "释义", "翻译", "词义", "意思" -> 1
                "partofspeech", "pos", "词性" -> 2
                "example", "examples", "sentence", "sentences", "例句", "例子", "英文例句" -> 3
                else -> continue
            }
            if (header[field] >= 0) repeated = true else header[field] = index
        }
        val skip = header[0] >= 0 && header[1] >= 0
        if (skip && repeated) warnings += "表头重复，已选第一列，请核对列对应关系。"
        if (!skip) warnings += "未识别到完整表头，已按内容推测列，请核对。"
        val mapping = if (skip) header else guessMapping(rows.take(20), columns)
        if (columns < 2) warnings += "缺少释义列，英文和中文请用制表符分隔。"
        return Sheet(rows, columns, skip, mapping, warnings, rejected)
    }

    private fun guessMapping(sample: List<List<String>>, width: Int): List<Int> {
        fun count(index: Int, predicate: (String) -> Boolean) = sample.count {
            val text = it.getOrNull(index)?.trim()
            !text.isNullOrBlank() && predicate(text)
        }
        fun chinese(text: String) = text.any { it in '\u3400'..'\u9fff' }
        val reverse = count(0, ::chinese) > count(1, ::chinese) && count(1, ::hasEnglish) > 0
        val pos = Regex("""(?i)(?:(?:[a-z]{1,7}\.|adj|adv|prep|noun|verb|n|v|vi|vt|pron|conj|[名动形副介代数连量助感叹]+词)[/、,;； ]*)+""")
        val thirdIsPos = count(2) { it.length <= 80 && pos.matches(it) } >
            count(3) { it.length <= 80 && pos.matches(it) } || count(3) { "[[" in it } > 0
        return listOf(if (reverse) 1 else 0, if (reverse) 0 else 1, if (thirdIsPos) 2 else 3,
            if (thirdIsPos) 3 else 2).map { if (it < width) it else -1 }
    }
}

private fun hasEnglish(text: String) = text.any { it in 'a'..'z' || it in 'A'..'Z' }
private fun Char.hidden() = this == '\uFEFF' || this == '\u200B' || this == '\u2060' ||
    this in '\u200C'..'\u200F'
private fun cleanField(text: String): String {
    val visible = if (text.any { it.hidden() }) text.filterNot { it.hidden() } else text
    return visible.replace('\u00a0', ' ').trim()
}
private fun Char.forbidden() = isISOControl() && this !in "\n\r\t" ||
    this in '\u202A'..'\u202E' || this in '\u2066'..'\u2069'
private fun formula(value: String): Boolean {
    val first = value.firstOrNull { !it.isWhitespace() && !it.hidden() } ?: return false
    return first in "=+-@＝＋－＠"
}

object WordFiles {
    /** Caller owns the stream. Run parsing off the UI thread. */
    fun read(input: InputStream, name: String): Sheet {
        val extension = name.substringAfterLast('.', "").lowercase().trim()
        require(extension in setOf("txt", "csv", "tsv", "xlsx", "")) {
            "请选择 TXT、CSV、TSV 或 XLSX 文件。旧版 XLS 请先另存为 XLSX。"
        }
        val data = boundedInput(input)
        val result = WordFileRows()
        val workbook = extension == "xlsx" || extension.isEmpty() && data.size >= 4 &&
            data[0] == 80.toByte() && data[1] == 75.toByte() && data[2] == 3.toByte() && data[3] == 4.toByte()
        if (workbook) WordFilesXlsx.read(data, result)
        else readText(data, extension, result)
        return result.finish()
    }

    private fun boundedInput(input: InputStream): ByteArray {
        val buffer = ByteArray(8192)
        val bytes = ByteArrayOutputStream()
        while (true) {
            val n = input.read(buffer)
            if (n < 0) break
            require(n > 0) { "文件读取中断，请重新选择。" }
            require(bytes.size() + n <= IMPORT_BYTES) { "单个文件不能超过 8 MB。" }
            bytes.write(buffer, 0, n)
        }
        require(bytes.size() > 0) { "文件为空，请选择含词条的文件。" }
        return bytes.toByteArray()
    }

    fun convert(
        sheet: Sheet,
        mapping: List<Int> = sheet.mapping,
        skipHeader: Boolean = sheet.skipHeader,
    ): ImportBatch {
        require(mapping.size == 4 && mapping[0] >= 0 && mapping[1] >= 0) { "请指定英文列和中文释义列。" }
        require(mapping.all { it in -1 until sheet.columns }) { "指定的列不存在，请重新选择。" }
        val mapped = mapping.filter { it >= 0 }
        require(mapped.distinct().size == mapped.size) { "各字段请使用不同的列。" }
        val start = if (skipHeader) 1 else 0
        require(sheet.rows.size - start + sheet.skippedXlsxRows <= IMPORT_ROWS) {
            "最多导入 10,000 行词条，请拆分文件。"
        }
        val entries = LinkedHashMap<String, ImportRow>()
        val duplicates = HashMap<String, JoinedWord>()
        val headerSize = if (skipHeader) sheet.rows.firstOrNull()?.size ?: 0 else 0
        val checkOverflow = skipHeader && mapping.all { it < headerSize }
        val issues = ArrayList<String>()
        var invalid = 0
        var merged = 0
        var repaired = 0
        val legacyLayout = skipHeader && mapping == listOf(0, 1, -1, 2) &&
            sheet.rows.firstOrNull() == listOf("english", "chinese", "examples")
        for (i in start until sheet.rows.size) {
            val source = sheet.rows[i]
            val row = if (legacyLayout) legacyRow(source) else source
            if (row !== source) repaired++
            fun get(field: Int) = cleanField(row.getOrNull(mapping[field]).orEmpty())
            val word = ImportRow(get(0), get(1), get(2), get(3))
            val error = if (checkOverflow && row.size > headerSize &&
                (headerSize until row.size).any { row[it].isNotBlank() }) {
                "列数超过表头，含分隔符的字段请用双引号包住。"
            } else validate(word)
            if (error != null) {
                invalid++
                if (issues.size < 5) issues += "预览第 ${i + 1} 行：$error"
                continue
            }
            val id = key(word.term)
            val previous = entries[id]
            if (previous == null) {
                entries[id] = word
            } else {
                merged++
                duplicates.getOrPut(id) { JoinedWord(previous) }.add(word)
            }
        }
        for ((id, joined) in duplicates) entries[id] = joined.finish()
        val messages = sheet.warnings.toMutableList()
        if (invalid > 0) messages += "跳过 $invalid 行无效词条。"
        if (merged > 0) messages += "合并 $merged 行重复英文，保留不同的释义、词性和例句。"
        if (repaired > 0) messages += "修正 $repaired 行旧版词表中错位的释义和例句。"
        messages += issues
        if (entries.isEmpty()) messages += "没有可以导入的词条，请核对表头和列。"
        return ImportBatch(entries.values.toList(), invalid + sheet.skippedXlsxRows, messages)
    }

    // The original books contain three misplaced fields. Only repair the known layouts,
    // preserving the same identifiers as the built-in catalog and audio index.
    private fun legacyRow(row: List<String>): List<String> = when {
        row.size == 4 && (row[0] == "rise to prominence / fame / power" || row[0] == "cheat death / fate") &&
            row[1].trim() == "etc." && row[2].any { it in '\u3400'..'\u9fff' } &&
            row[3].startsWith("e.g.") && "[[" in row[3] -> listOf(row[0], row[2], row[3])
        row.size == 3 && row[0] == "Maine" && row[1] == "/meɪn/" &&
            row[2] == "缅因州（位于美国东北部）" -> listOf(row[0], row[2], "")
        else -> row
    }

    /** Accumulate only repeated entries, so a heavily duplicated import stays linear. */
    private class JoinedWord(private val first: ImportRow) {
        private val meanings = linkedSetOf<String>()
        private val tags = linkedSetOf<String>()
        private val examples = linkedSetOf<String>()
        private var meaningLength = 0
        private var exampleLength = 0
        private var tagLength = 0

        init { add(first) }

        fun add(item: ImportRow) {
            fun include(value: String, delimiter: Char, set: MutableSet<String>): Int {
                var length = 0
                for (part in value.splitToSequence(delimiter)) {
                    val text = part.trim()
                    if (text.isNotEmpty() && set.add(text)) length += text.length + if (set.size > 1) 1 else 0
                }
                return length
            }
            meaningLength += include(item.meaning, '\n', meanings)
            exampleLength += include(item.examples, '；', examples)
            tagLength += include(item.pos, '/', tags)
            require(meaningLength <= IMPORT_FIELD && tagLength <= 80 &&
                exampleLength <= IMPORT_FIELD && examples.size <= 65) {
                "“${first.term}”合并后内容过长，请精简重复词条。"
            }
        }

        fun finish() = ImportRow(first.term, meanings.joinToString("\n"), tags.joinToString("/"),
            examples.joinToString("；"))
    }

    private fun validate(item: ImportRow): String? {
        val (term, meaning, pos, examples) = item
        if (term.isEmpty()) return "缺少英文。"
        if (meaning.isEmpty()) return "缺少中文释义。"
        if (listOf(term, meaning, pos, examples).any { formula(it) || it.any { c -> c.forbidden() } })
            return "疑似公式或含控制字符，请粘贴为纯文本。"
        if (term.length > 160 || pos.length > 80) return "英文限 160 字，词性限 80 字。"
        if (!hasEnglish(term) || term.any { it.isISOControl() }) return "英文列须包含英文字母且不能换行。"
        if (examples.count { it == '；' } > 64) return "例句过多，请拆分。"
        if (!validMarkers(examples)) return "请检查例句的 [[答案]] 标记。"
        if (examples.length > 512 && Clozes.questions(term, examples).any { it.answer.length > 512 })
            return "例句填空答案超过 512 字，请缩短 [[答案]] 或标记间的内容。"
        return null
    }

    private fun validMarkers(text: String): Boolean {
        var start = -1
        var i = 0
        while (i < text.length) {
            when {
                text[i] == '；' && start >= 0 -> return false
                text.startsWith("[[", i) -> {
                    if (start >= 0) return false
                    i += 2
                    start = i
                }
                text.startsWith("]]", i) -> {
                    if (start < 0 || text.substring(start, i).isBlank()) return false
                    i += 2
                    start = -1
                }
                else -> i++
            }
        }
        return start == -1
    }

    /** UTF-8 with BOM and CRLF for desktop spreadsheet readers. Prevent formula execution on open. */
    fun csv(rows: Sequence<List<String>>, out: OutputStream) {
        val writer = out.bufferedWriter(Charsets.UTF_8)
        writer.write("\uFEFF")
        for (row in rows) {
            for ((column, value) in row.withIndex()) {
                if (column > 0) writer.write(",")
                writer.write("\"")
                val safe = if (value.any { it.forbidden() }) value.filterNot { it.forbidden() } else value
                if (formula(safe) || safe.isNotEmpty() && safe.first() in "\t\r\n") writer.write("'")
                writer.write(safe.replace("\"", "\"\""))
                writer.write("\"")
            }
            writer.write("\r\n")
        }
        writer.flush()
    }

    private fun decode(data: ByteArray, output: WordFileRows): String {
        fun starts(vararg prefix: Int) = data.size >= prefix.size &&
            prefix.indices.all { data[it] == prefix[it].toByte() }
        fun decodeAs(charset: Charset) = charset.newDecoder().decode(ByteBuffer.wrap(data)).toString()
        try {
            if (starts(0xff, 0xfe) || starts(0xfe, 0xff)) return decodeAs(Charsets.UTF_16)
            try {
                return decodeAs(Charsets.UTF_8).trimStart('\uFEFF')
            } catch (error: CharacterCodingException) {
                if (starts(0xef, 0xbb, 0xbf)) throw error
                output.warnings += "已按 GB18030 读取，请核对中文显示。"
                return decodeAs(Charset.forName("GB18030"))
            }
        } catch (error: CharacterCodingException) {
            throw IllegalArgumentException("文本编码无法识别，请另存为 UTF-8。", error)
        }
    }

    private fun readText(data: ByteArray, extension: String, output: WordFileRows) {
        val text = decode(data, output)
        require('\u0000' !in text) { "文件含二进制内容，请另存为 UTF-8 文本。" }
        val plain = extension == "txt" || extension.isEmpty()
        val first = requireNotNull(text.lineSequence().firstOrNull { it.isNotBlank() }) { "文件中没有词条。" }
        val divider = Regex("""[:：]|\s+[-–—]\s+|\s{2,}|\s+(?=[\u3400-\u9fff])""")
        // Ignore delimiters embedded in quoted CSV cells, including those in the header.
        var quoted = false
        var punctuation = -1
        var separator: Char? = null
        for ((index, char) in first.withIndex()) {
            if (char == '"') quoted = !quoted
            if (quoted) continue
            if (char == '\t') {
                separator = '\t'
                break
            }
            if (plain && char == '|') separator = '|'
            if (separator == null && char in ",;") {
                separator = char
                punctuation = index
            }
        }
        if (extension == "tsv") separator = '\t'
        if (plain && punctuation > 0 && (separator == ',' || separator == ';') &&
            first[0] != '"') {
            val part = first.take(minOf(punctuation, IMPORT_FIELD))
            if (part.any { it in '\u3400'..'\u9fff' } && divider.containsMatchIn(part)) separator = null
        }
        if (!plain || separator != null) return readDelimited(text, separator ?: ',', output)
        val fallback = Regex("""\s+""")
        for (line in text.lineSequence()) {
            val value = line.trim()
            require(value.length <= IMPORT_FIELD * 2) { "文本行过长，请拆分文件。" }
            val match = divider.find(value) ?: fallback.find(value)
            if (match == null) output.add(listOf(value))
            else output.add(listOf(value.substring(0, match.range.first).trim(),
                value.substring(match.range.last + 1).trim()))
        }
    }

    private fun readDelimited(text: String, delimiter: Char, output: WordFileRows) {
        var line = 1
        var row = ArrayList<String>()
        val value = StringBuilder()
        var quoted = false
        var closed = false
        var index = 0
        while (index <= text.length) {
            val end = index == text.length
            if (end && !quoted && !closed && value.isEmpty() && row.isEmpty()) break
            val c = if (end) '\n' else text[index]
            val newline = c == '\r' || c == '\n'
            val crlf = c == '\r' && text.getOrNull(index + 1) == '\n'
            when {
                quoted -> {
                    require(!end) { "第 $line 行引号未闭合。" }
                    if (c == '"') {
                        if (text.getOrNull(index + 1) == '"') {
                            value.append('"')
                            index++
                        } else {
                            quoted = false
                            closed = true
                        }
                    } else {
                        value.append(c)
                        if (crlf) {
                            value.append('\n')
                            index++
                        }
                        if (newline) line++
                    }
                }
                c == delimiter || newline -> {
                    require(row.size < IMPORT_COLUMNS) { "第 $line 行超过 32 列，请删除多余列。" }
                    row += value.toString()
                    value.setLength(0)
                    closed = false
                    if (newline) {
                        output.add(row)
                        row = ArrayList()
                        line++
                        if (crlf) index++
                    }
                }
                closed -> require(c.isWhitespace()) { "第 $line 行引号后有多余内容。" }
                c == '"' && value.isEmpty() -> quoted = true
                c == '"' && delimiter == ',' -> throw IllegalArgumentException("第 $line 行双引号格式有误。")
                else -> value.append(c)
            }
            require(value.length <= IMPORT_FIELD) { "第 $line 行有单元格超过 8192 字。" }
            index++
        }
    }
}
