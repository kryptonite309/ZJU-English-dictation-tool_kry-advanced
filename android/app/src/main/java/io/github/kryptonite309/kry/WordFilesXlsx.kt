package io.github.kryptonite309.kry

import org.xmlpull.v1.XmlPullParser
import org.xmlpull.v1.XmlPullParserFactory
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.util.zip.ZipInputStream

/**
 * Read only local SpreadsheetML. Validate sizes against real inflated bytes before selecting
 * any sheet. Multiple passes over the bounded input avoid materialising the workbook on disk
 * or holding an uncompressed copy of all worksheets in memory.
 */
internal object WordFilesXlsx {
    private const val WORKBOOK = "xl/workbook.xml"
    private const val RELS = "xl/_rels/workbook.xml.rels"
    private const val STRINGS = "xl/sharedStrings.xml"
    private const val MIB = 1024 * 1024
    private val sheetPath = Regex("""worksheets/[A-Za-z0-9_.-]+\.xml""")
    private val address = Regex("""([A-Za-z]{1,3})([1-9][0-9]{0,6})""")

    fun read(data: ByteArray, output: WordFileRows) {
        try {
            val parts = inspect(data)
            val id = firstSheet(parts.getValue(WORKBOOK))
            val path = sheetTarget(parts.getValue(RELS), id)
            val strings = ArrayList<String>()
            if (parts.containsKey(STRINGS)) {
                readPart(data, STRINGS) { readStrings(it, strings) }
            }
            readPart(data, path) { readRows(it, strings, output) }
        } catch (error: IllegalArgumentException) {
            if (error.message.orEmpty().any { it in '\u3400'..'\u9fff' }) throw error
            throw IllegalArgumentException("XLSX 格式有误，请另存为标准工作簿或 CSV。", error)
        } catch (error: Exception) {
            throw IllegalArgumentException("无法读取 XLSX，请确认文件未加密且内容完整。", error)
        }
    }

    /** ZipInputStream alone also accepts an archive truncated after the last local entry. */
    private fun entryCount(data: ByteArray): Int {
        fun short(offset: Int) = (data[offset].toInt() and 255) or
            ((data[offset + 1].toInt() and 255) shl 8)
        val last = data.size - 22
        for (i in last downTo maxOf(0, last - 65535)) {
            if (short(i) == 0x4b50 && short(i + 2) == 0x0605 && short(i + 20) == last - i) {
                val count = short(i + 10)
                require(short(i + 4) == 0 && short(i + 6) == 0 && short(i + 8) == count) {
                    "不支持分卷 XLSX，请另存为标准工作簿。"
                }
                require(count <= 256) { "工作簿内文件太多，请仅保留词表。" }
                return count
            }
        }
        throw IllegalArgumentException("XLSX 文件不完整，请重新保存。")
    }

    private fun inspect(data: ByteArray): Map<String, ByteArray> {
        val count = entryCount(data)
        val result = HashMap<String, ByteArray>()
        val seen = HashSet<String>()
        val buffer = ByteArray(8192)
        var total = 0
        ZipInputStream(data.inputStream()).use { archive ->
            while (true) {
                val entry = archive.nextEntry ?: break
                val name = entry.name
                require(seen.size < 256) { "工作簿内文件太多，请仅保留词表。" }
                require(name.isNotEmpty() && name.length <= 256 && !name.startsWith('/') &&
                    name.none { it == '\\' || it == ':' || it.isISOControl() } &&
                    name.split('/').none { it == "." || it == ".." } && seen.add(name.lowercase())) {
                    "工作簿内含重复或无效的路径。"
                }
                val metadata = if (name == WORKBOOK || name == RELS) ByteArrayOutputStream() else null
                var size = 0
                while (true) {
                    val n = archive.read(buffer)
                    if (n < 0) break
                    size += n
                    total += n
                    require(size <= 16 * MIB && total <= 32 * MIB) { "XLSX 解压后超过上限，请拆分词表。" }
                    if (metadata != null) {
                        require(size <= MIB) { "工作簿结构过大，请仅保留词表。" }
                        metadata.write(buffer, 0, n)
                    }
                }
                if (metadata != null) result[name] = metadata.toByteArray()
                if (name == STRINGS) result[name] = ByteArray(0)
            }
        }
        require(seen.size == count) { "XLSX 文件不完整，请重新保存。" }
        require(result.containsKey(WORKBOOK) && result.containsKey(RELS)) { "找不到 XLSX 工作簿信息。" }
        return result
    }

    private fun readPart(data: ByteArray, path: String, reader: (InputStream) -> Unit) {
        ZipInputStream(data.inputStream()).use { archive ->
            while (true) {
                val entry = archive.nextEntry ?: break
                if (entry.name == path) {
                    reader(archive)
                    return
                }
            }
        }
        throw IllegalArgumentException("找不到工作表，请另存为标准 XLSX。")
    }

    private fun xml(input: InputStream, visit: XmlPullParser.(Int) -> Unit) {
        val parser = XmlPullParserFactory.newInstance().newPullParser()
        parser.setFeature(XmlPullParser.FEATURE_PROCESS_NAMESPACES, true)
        if (parser.getFeature(XmlPullParser.FEATURE_PROCESS_DOCDECL)) {
            parser.setFeature(XmlPullParser.FEATURE_PROCESS_DOCDECL, false)
        }
        parser.setInput(input, null)
        while (true) {
            val token = parser.nextToken()
            when (token) {
                XmlPullParser.END_DOCUMENT -> return
                XmlPullParser.DOCDECL -> throw IllegalArgumentException("不支持含文档类型声明的 XLSX。")
                XmlPullParser.ENTITY_REF -> require(parser.text != null) { "XLSX 含无法识别的实体引用。" }
                XmlPullParser.START_TAG -> require(parser.depth <= 48 && parser.attributeCount <= 128) {
                    "工作表结构过于复杂，请另存为纯文本。"
                }
            }
            parser.visit(token)
        }
    }

    private fun XmlPullParser.attr(key: String): String? = getAttributeValue("", key)

    private fun firstSheet(bytes: ByteArray): String {
        var id: String? = null
        xml(bytes.inputStream()) { token ->
            if (token == XmlPullParser.START_TAG && name == "sheet" && id == null &&
                (attr("state") ?: "visible") == "visible") {
                id = getAttributeValue("http://schemas.openxmlformats.org/officeDocument/2006/relationships", "id")
                    ?: getAttributeValue("http://purl.oclc.org/ooxml/officeDocument/relationships", "id")
                require(!id.isNullOrEmpty()) { "首个可见工作表缺少关联信息。" }
            }
        }
        return requireNotNull(id) { "找不到可见的工作表。" }
    }

    private fun sheetTarget(bytes: ByteArray, id: String): String {
        var path: String? = null
        xml(bytes.inputStream()) { token ->
            if (token == XmlPullParser.START_TAG && name == "Relationship" && attr("Id") == id) {
                val target = attr("Target").orEmpty().removePrefix("/xl/")
                require(path == null && (attr("TargetMode") ?: "Internal") == "Internal" &&
                    attr("Type").orEmpty().endsWith("/worksheet") && sheetPath.matches(target)) {
                    "仅支持工作簿内的本地工作表，请另存为标准 XLSX。"
                }
                path = "xl/$target"
            }
        }
        return requireNotNull(path) { "找不到首个可见工作表的关联信息。" }
    }

    private fun StringBuilder.addText(parser: XmlPullParser) {
        val value = parser.text.orEmpty()
        require(length + value.length <= IMPORT_FIELD) { "工作表有单元格超过 8192 字。" }
        append(value)
    }

    private fun readStrings(input: InputStream, strings: MutableList<String>) {
        var chars = 0
        var inString = false
        var text = false
        var guide = false
        val value = StringBuilder()
        xml(input) { token ->
            when (token) {
                XmlPullParser.START_TAG -> when (name) {
                    "si" -> {
                        require(!inString && strings.size < (IMPORT_ROWS + 1) * IMPORT_COLUMNS) {
                            "共享文本过多或格式异常，请拆分工作簿。"
                        }
                        value.setLength(0)
                        inString = true
                    }
                    "rPh" -> guide = true
                    "t" -> text = inString && !guide
                    "f" -> throw IllegalArgumentException("共享文本不能含公式。")
                }
                XmlPullParser.TEXT, XmlPullParser.CDSECT, XmlPullParser.ENTITY_REF ->
                    if (text) value.addText(this)
                XmlPullParser.END_TAG -> when (name) {
                    "t" -> text = false
                    "rPh" -> guide = false
                    "si" -> {
                        chars += value.length
                        require(chars <= IMPORT_BYTES) { "共享文本过大，请拆分工作簿。" }
                        strings += value.toString()
                        inString = false
                    }
                }
            }
        }
    }

    private fun column(reference: String?, fallback: Int, row: Int): Int {
        if (reference == null) return fallback
        val match = address.matchEntire(reference)
        require(match != null && match.groupValues[2].toInt() == row) { "工作表单元格位置无效。" }
        val number = match.groupValues[1].fold(0) { n, c -> n * 26 + (c.uppercaseChar() - 'A') + 1 }
        return number - 1
    }

    private fun readRows(input: InputStream, strings: List<String>, output: WordFileRows) {
        var number = 0
        var row: ArrayList<String>? = null
        var invalid = false
        var inSheet = false
        var inCell = false
        var type = ""
        var text = false
        var guide = false
        val value = StringBuilder()
        xml(input) { token ->
            when (token) {
                XmlPullParser.START_TAG -> when (name) {
                    "sheetData" -> inSheet = true
                    "row" -> if (inSheet) {
                        val index = attr("r")?.let { it.toIntOrNull() ?: -1 } ?: (number + 1)
                        require(row == null && index > number && index <= 1_048_576) { "工作表行号异常。" }
                        number = index
                        invalid = false
                        row = ArrayList()
                    }
                    "c" -> row?.let {
                        val position = column(attr("r"), it.size, number)
                        require(position < IMPORT_COLUMNS) { "工作表最多支持 32 列，请删除多余列。" }
                        require(!inCell && position >= it.size) { "工作表列顺序异常。" }
                        while (it.size < position) it.add("")
                        type = attr("t") ?: "n"
                        inCell = true
                        value.setLength(0)
                    }
                    "f" -> if (row != null) invalid = true
                    "rPh" -> guide = true
                    "t", "v" -> text = inCell && !guide
                }
                XmlPullParser.TEXT, XmlPullParser.CDSECT, XmlPullParser.ENTITY_REF ->
                    if (text) value.addText(this)
                XmlPullParser.END_TAG -> when (name) {
                    "sheetData" -> inSheet = false
                    "t", "v" -> text = false
                    "rPh" -> guide = false
                    "c" -> row?.let {
                        val raw = value.toString()
                        val cell = when {
                            invalid -> ""
                            type == "s" -> {
                                val index = raw.trim().toIntOrNull()
                                require(index != null && index in strings.indices) { "第 $number 行的共享文本索引无效。" }
                                strings[index]
                            }
                            type == "inlineStr" || type == "str" || type == "n" -> raw
                            else -> {
                                if (type == "e" || raw.isNotEmpty()) invalid = true
                                ""
                            }
                        }
                        it.add(cell)
                        inCell = false
                    }
                    "row" -> row?.let {
                        output.add(it, if (invalid) number else null)
                        row = null
                    }
                }
            }
        }
    }
}
