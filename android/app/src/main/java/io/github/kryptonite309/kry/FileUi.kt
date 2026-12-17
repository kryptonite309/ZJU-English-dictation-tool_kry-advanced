package io.github.kryptonite309.kry

import android.content.ContentResolver
import android.content.Intent
import android.net.Uri
import android.provider.OpenableColumns
import java.io.File
import java.io.InputStream
import java.io.OutputStream

private fun ContentResolver.name(uri: Uri) = runCatching {
    query(uri,arrayOf(OpenableColumns.DISPLAY_NAME),null,null,null)?.use {
        if (it.moveToFirst()) it.getString(0).take(180) else null
    }
}.getOrNull() ?: uri.lastPathSegment?.substringAfterLast('/').orEmpty()

fun ContentResolver.openUserInput(uri: Uri): InputStream =
    requireNotNull(openInputStream(uri)) { "无法读取所选文件" }
private fun ContentResolver.openUserOutput(uri: Uri): OutputStream =
    requireNotNull(openOutputStream(uri,"wt")) { "无法写入选定位置" }

fun InputStream.limitToFile(out: File, limit: Long) {
    val buffer = ByteArray(32 * 1024)
    out.outputStream().use { dest ->
        var total = 0L
        while (true) {
            val n = read(buffer)
            if (n < 0) break
            total += n
            require(total <= limit) { "文件超过 ${limit / (1024 * 1024)} MiB 上限" }
            dest.write(buffer,0,n)
        }
        require(total > 0) { "文件为空" }
    }
}

fun KryActivity.chooseImport() {
    dialog().setTitle("从本机导入词库")
        .setMessage("支持 TXT、CSV、TSV 和 XLSX。每行一个词，至少包含英文和中文两列，可附词性、例句。用 [[答案]] 标记填空。\n\n最多 8 MiB、10,000 行和 32 列。表格公式会跳过。")
        .setPositiveButton("选择文件") { _,_ -> importDoc.launch(arrayOf("*/*")) }
        .setNegativeButton("取消",null).show()
}
private fun preview(sheet: Sheet, mapping: List<Int>, header: Boolean): ImportBatch =
    try { WordFiles.convert(sheet,mapping,header) }
    catch (e: IllegalArgumentException) { ImportBatch(emptyList(),0,listOf(e.message ?: "请检查选中的列")) }

fun KryActivity.loadWords(uri: Uri) {
    val resolver = applicationContext.contentResolver
    vm.work("正在读取词库",{
        val name = resolver.name(uri)
        val sheet = resolver.openUserInput(uri).use { WordFiles.read(it,name) }
        val book = name.substringBeforeLast('.').filterNot { it.isISOControl() }.take(40).ifBlank { "自建词书" }
        ImportState(sheet,name,book,"单元 1",sheet.mapping,sheet.skipHeader,
            preview(sheet,sheet.mapping,sheet.skipHeader))
    }) {
        vm.importData = it
        go(Page.IMPORT)
    }
}
fun KryActivity.importPage(c: Stack) = with(c) {
    val state = vm.importData ?: return@with
    val batch = state.batch
    val sheet = state.sheet
    fun changeMap(mapping: List<Int>, header: Boolean) {
        val current = vm.importData ?: return
        vm.work("正在预览", { preview(sheet,mapping,header) }) {
            vm.importData = current.copy(batch = it,mapping = mapping,header = header)
            render(true)
        }
    }
    label(state.name,17,bold = true)
    gap(7)
    note("有效 ${batch.rows.size} 词 · 跳过 ${batch.skipped} 行。确认导入前不会改动词库。")
    gap(13)
    card(0) {
        toggle("首行是表头",checked = state.header) { changeMap(state.mapping,it) }
        val sample = sheet.rows.firstOrNull().orEmpty()
        val options = (0 until sheet.columns).map { "第 ${it + 1} 列 · ${sample.getOrNull(it).orEmpty().short(25)}" }
        listOf("英文","中文","词性","例句").forEachIndexed { i,title ->
            line(15)
            val col = state.mapping[i]
            item(title,value = if (col < 0) "忽略" else "第 ${col + 1} 列") {
                choose(title,options + listOf("忽略")) { idx ->
                    changeMap(state.mapping.toMutableList().also { it[i] = if (idx >= options.size) -1 else idx },state.header)
                }
            }
        }
    }
    for (warning in batch.warnings.distinct().take(6)) { gap(6); note(warning,13,p.bad) }
    if (batch.rows.isEmpty()) return@with
    heading("预览","前 ${minOf(4,batch.rows.size)} 词")
    card(0) {
        batch.rows.take(4).forEachIndexed { i, w ->
            if (i > 0) line(15)
            item(w.term.short(80),w.meaning.short(90),value = w.pos.short(15))
        }
    }
    heading("导入位置")
    val custom = books.chapters.filter { it.custom }.map { it.book }.distinct()
    if (custom.isNotEmpty()) {
        card(0) {
            item("追加到已有自建词书",glyph = I.FOLDER) {
                choose("选择自建词书", custom) { i ->
                    val existing = custom[i]
                    val n = books.books.getValue(existing).size
                    vm.importData = vm.importData!!.copy(book = existing,unit = "单元 ${n+1}")
                    render(true)
                }
            }
        }
        gap(8)
    }
    note("输入新书名可新建词书，同名词书会增加一个新单元。")
    gap(8)
    entry("词书名",state.book,40) { value -> vm.importData = vm.importData?.copy(book = value) }
    gap(8)
    entry("单元名",state.unit,40) { value -> vm.importData = vm.importData?.copy(unit = value) }
    gap(16)
    button("确认导入 ${batch.rows.size} 词",glyph = I.IMPORT) {
        val current = vm.importData ?: return@button
        val b = current.book.trim()
        val u = current.unit.trim()
        vm.work("正在写入词库", {
            importRows(b,u,current.batch.rows)
            catalog()
        }) { catalog ->
            vm.catalog = catalog
            vm.importData = null
            vm.librarySource = catalog.chapters.firstOrNull { key(it.book)==key(b) && it.name == u }?.id ?: "all"
            vm.libraryOffset = 0; vm.libraryQuery = ""
            tab(Page.LIBRARY)
            tip("已导入 $b · $u")
        }
    }
}
private val csvName = Regex("word-export-[0-9a-f-]{36}\\.csv")
fun KryActivity.clearExport() {
    val name = vm.csvToken
    vm.csvToken = ""
    if (csvName.matches(name)) File(cacheDir,name).delete()
}
fun KryActivity.chooseExport(items: List<Word>) {
    val dir = cacheDir
    val token = "word-export-${java.util.UUID.randomUUID()}.csv"
    vm.work("正在准备导出",{
        val file = File(dir,token)
        try {
            file.outputStream().buffered().use { out ->
                val header = sequenceOf(listOf("英文","中文","词性","例句"))
                WordFiles.csv(header + items.asSequence().map { listOf(it.term,it.meaning,it.pos,it.raw) },out)
            }
        } catch (e: Exception) { file.delete(); throw e }
    }) {
        clearExport()
        vm.csvToken = token
        csvOut.launch("KRY-词表-${dayAt()}.csv")
    }
}
fun KryActivity.exportWords(uri: Uri) {
    val token = vm.csvToken
    val file = File(cacheDir,token)
    if (!csvName.matches(token) || !file.isFile) { problem("系统已清理临时词表，请重新导出"); return }
    val resolver = applicationContext.contentResolver
    vm.work("正在导出词表",{
        resolver.openUserOutput(uri).use { out -> file.inputStream().use { it.copyTo(out) } }
    }) { clearExport(); tip("已导出词表") }
}

fun KryActivity.openBackup() {
    val archive = vm.archive
    vm.work("正在检查备份",{ archive.snapshots() }) {
        vm.snapshots = it
        go(Page.BACKUP)
    }
}
fun KryActivity.backupPage(c: Stack) = with(c) {
    card {
        label("保存到自己的设备",19,bold=true)
        gap(8)
        note("本机数据库独立于电脑版。备份包含学习记录、草稿、自建词库、收藏、设置和背景图。文件有完整性校验，未加密，请妥善保管。")
        gap(14)
        button("导出完整备份",glyph=I.EXPORT) { backupOut.launch("KRY-Android-${dayAt()}.krybak") }
        gap(9)
        button("从文件恢复",false,I.IMPORT) { backupDoc.launch(arrayOf("*/*")) }
    }
    heading("本机快照","立即备份") {
        val archive = vm.archive
        vm.work("正在创建快照",{ archive.checkpoint("manual"); archive.snapshots() }) {
            vm.snapshots = it; render(true); tip("本机快照已创建")
        }
    }
    note("保留最近 7 个学习日、5 份手动快照和 3 份恢复前快照。卸载会清除本机快照，请提前导出完整备份。")
    gap(12)
    if (vm.snapshots.isEmpty()) card { note("暂无快照，结算后会自动创建。") }
    else card(0) {
        vm.snapshots.forEachIndexed { i,file ->
            if (i > 0) line(15)
            val type = when {
                file.name.startsWith("kry-before-") -> "恢复前"
                file.name.startsWith("kry-manual-") -> "手动"
                else -> "自动"
            }
            item("$type · ${stamp(file.lastModified())}","${(file.length()/1024).coerceAtLeast(1)} KiB",I.HISTORY,"检查") {
                val archive = vm.archive
                vm.work("正在校验快照", { archive.inspect(file) }) { confirmRestore(file,it,false) }
            }
        }
    }
}

fun KryActivity.exportBackup(uri: Uri) {
    val resolver = applicationContext.contentResolver
    val archive = vm.archive
    vm.work("正在导出备份",{
        resolver.openUserOutput(uri).use { archive.write(it) }
    }) { tip("完整备份已导出") }
}
fun KryActivity.loadBackup(uri: Uri) {
    val resolver = applicationContext.contentResolver
    val dir = cacheDir
    val archive = vm.archive
    vm.work("正在校验备份", {
        val file = File.createTempFile("preview-",".krybak",dir)
        try {
            resolver.openUserInput(uri).use { it.limitToFile(file,Archive.MAX_BYTES.toLong()) }
            file to archive.inspect(file)
        } catch (e: Exception) {
            file.delete()
            throw e
        }
    }) { confirmRestore(it.first,it.second,true) }
}
private fun KryActivity.confirmRestore(file: File, preview: ArchiveInfo, temporary: Boolean) {
    val archive = vm.archive
    val summary = "创建时间 ${stamp(preview.created)}\n${preview.runs} 个列表 · ${preview.attempts} 次作答 · ${preview.active} 组进行中\n自建词条 ${preview.imports} 个"
    var restoring = false
    dialog().setTitle("备份校验通过").setMessage("$summary\n\n恢复会替换安卓端当前数据。系统会先在本机保存恢复前快照，失败时保留原数据。")
        .setPositiveButton("确认恢复") { _,_ ->
            restoring = true
            vm.work("正在保存原数据并恢复",{
                try {
                    archive.restore(file)
                    Triple(overview(),catalog(),archive.snapshots())
                } finally { if (temporary) file.delete() }
            }) { result ->
                vm.dashboard = result.first; vm.catalog = result.second; vm.snapshots = result.third
                vm.game = null; vm.history = null; vm.wordInfo = null; vm.log = emptyList()
                vm.mistakes = emptyList(); vm.librarySource = "all"; vm.libraryQuery = ""; vm.libraryOffset = 0
                vm.welcome = false
                refreshWall(true)
                tab(Page.HOME); tip("恢复成功，原数据已留在恢复前快照中")
            }
        }
        .setNegativeButton("取消",null)
        .setOnDismissListener { if (temporary && !restoring) file.delete() }
        .show()
}
