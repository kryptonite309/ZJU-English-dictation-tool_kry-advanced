package io.github.kryptonite309.kry

import android.view.Gravity
import android.view.inputmethod.EditorInfo
import android.widget.TextView
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.*

fun KryActivity.library(c: Stack) = with(c) {
    val sources = linkedMapOf("all" to "全部", "wrong" to "错题", "often" to "易错", "master" to "已掌握", "stars" to "收藏")
    for (f in data.folders) sources[f.id] = f.title
    books.chapters.forEach { sources[it.id] = it.label }
    if (vm.librarySource !in sources) vm.librarySource = "all"
    val id = vm.librarySource
    fun select(source: String) {
        vm.libraryOffset = 0
        vm.librarySource = source
        render()
    }
    val base = when (id) {
        "wrong" -> data.inBox(Box.WRONG).mapNotNull { books.words[it] }
        "often" -> data.inBox(Box.OFTEN).mapNotNull { books.words[it] }
        "master" -> data.inBox(Box.MASTER).mapNotNull { books.words[it] }
        "all" -> books.words.values.toList()
        "stars" -> data.clips.keys.mapNotNull { books.words[it] }
        else -> books.byChapter[id]?.words ?: data.clips.filterValues { id in it }.keys.mapNotNull { books.words[it] }
    }
    rail {
        sources.entries.take(5).forEach { (key, title) ->
            pill(title,key == id) { select(key) }
            gap(7)
        }
    }
    gap(10)
    row {
        link(if (id in books.byChapter) sources.getValue(id) else "按单元",p.ink,1f) {
            choose("选择词书",books.books.keys.toList()) { i ->
                val chapters = books.books.values.elementAt(i)
                choose("选择单元",chapters.map { it.name }) { j -> select(chapters[j].id) }
            }
        }
        link(data.folders.find { it.id == id }?.title ?: "收藏夹",p.ink,1f) {
            choose("收藏夹",data.folders.map { it.title } + listOf("＋ 新建收藏夹","管理收藏夹")) { i ->
                when (i) {
                    data.folders.size -> newFolder()
                    data.folders.size + 1 -> manageFolders()
                    else -> select(data.folders[i].id)
                }
            }
        }
        if (data.notebookUndo > 0) link("撤销 · ${data.notebookUndo}",p.dim) {
            change("已撤销上一次归档或收藏操作") { undo("") }
        }
    }
    var request: Job? = null
    val query = entry("搜索英文或中文释义",vm.libraryQuery,90)
    query.imeOptions = EditorInfo.IME_ACTION_SEARCH or EditorInfo.IME_FLAG_NO_EXTRACT_UI
    query.setOnEditorActionListener { _,_,_ -> hideKeyboard(); true }
    gap(9)
    val output = box()
    val tag = routeTag
    fun paint(list: List<Word>) {
        if (tag != routeTag) return
        val limit = 24
        vm.libraryOffset = vm.libraryOffset.coerceIn(0, (list.size - 1).coerceAtLeast(0) / limit * limit)
        val start = vm.libraryOffset
        output.removeAllViews()
        with(output) {
            row {
                label("${sources[id]} · ${list.size} 词",14,p.dim,weight = 1f)
                if (list.isNotEmpty()) {
                    link("导出") { chooseExport(list) }
                    link("练习",p.ink) { launchGame(Slot.DRILL,sources[id] ?: "词表练习",list,listOf(Mode.SPELL)) }
                }
            }
            if (list.isEmpty()) {
                card {
                    label(when {
                        vm.libraryQuery.isNotBlank() -> "未找到匹配词条"
                        id == "master" -> "在答题页点「斩」或手动归档，词条才会进入已掌握。"
                        id == "stars" || id in data.folders.map { it.id } -> "点单词旁的星标，将它加入收藏。"
                        else -> "这里还没有词条。开始练习后，答错的词会自动归档。"
                    },15,p.dim)
                }
            } else {
                card(0) {
                    list.subList(start,minOf(start + limit,list.size)).forEachIndexed { j,w ->
                        if (j > 0) line(16)
                        row {
                            pad(13,8,6,8)
                            minimumHeight = a.dp(65)
                            box(1f) {
                                label(w.term,17,bold=true)
                                gap(4)
                                label(w.gloss,14,p.dim).apply {
                                    maxLines = 2
                                    ellipsize = android.text.TextUtils.TruncateAt.END
                                }
                            }
                            gap(6)
                            icon(I.AUDIO,p.dim,19,42,"朗读 ${w.term}") { a.play(w.term,1) }
                            val fav = data.clips[w.id].orEmpty().isNotEmpty()
                            icon(I.STAR,if (fav) p.ink else p.subtle,19,42,"收藏 ${w.term}") {
                                quickStar(w.id)
                            }.filled = fav
                            press(p.ink,14) { openWord(w.id) }
                        }
                    }
                }
                if (list.size > limit) {
                    gap(12)
                    row {
                        if (start > 0) link("上一页",p.ink,1f) {
                            vm.libraryOffset -= limit; paint(list); scroller?.scrollTo(0,0)
                        } else spring()
                        label("${1 + start / limit} / ${(list.size + limit - 1) / limit}",14,p.dim)
                        if (start + limit < list.size) link("下一页",p.ink,1f) {
                            vm.libraryOffset += limit; paint(list); scroller?.scrollTo(0,0)
                        } else spring()
                    }
                }
            }
        }
    }
    fun search(raw: String, wait: Boolean) {
        request?.cancel()
        val normalized = key(raw)
        if (normalized.isBlank()) paint(base)
        else request = lifecycleScope.launch {
            if (wait) delay(100)
            val result = withContext(Dispatchers.Default) { base.filter { normalized in it.id || it.meaning.contains(normalized,true) } }
            paint(result)
        }
    }
    query.addTextChangedListener(object : android.text.TextWatcher {
        override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) = Unit
        override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) = Unit
        override fun afterTextChanged(s: android.text.Editable?) {
            vm.libraryQuery = s.toString()
            vm.libraryOffset = 0
            search(s.toString(),true)
        }
    })
    search(vm.libraryQuery,false)
}

fun KryActivity.openWord(id: String) {
    val w = books.words[id] ?: return
    vm.work("正在打开词条",{ dao.forWord(id,12) }) {
        vm.wordInfo = WordInfo(w,it)
        go(Page.WORD,id)
    }
}
fun KryActivity.wordPage(c: Stack) = with(c) {
    val info = vm.wordInfo ?: return@with
    val word = info.word
    val id = word.id
    val mark = data.marks[id] ?: Mark(id)
    val favs = data.clips[id].orEmpty()
    card {
        row {
            label(word.term,26,bold = true,weight = 1f).fitTerm().setTextIsSelectable(true)
            icon(I.AUDIO,area = 46,title = "朗读词条") { play(word.term) }
        }
        gap(8)
        wordDefinition(word,true)
        gap(16)
        button("只练这个词", false, I.PLAY) {
            val modes = Mode.entries.filter { it != Mode.SHOW && (it != Mode.CLOZE || word.examples.isNotEmpty()) }
            choose("选择练习题型",modes.map { it.label }) { launchGame(Slot.DRILL,word.term.short(26),listOf(word),listOf(modes[it])) }
        }
    }
    gap(12)
    card(0) {
        item("单词归属",glyph=I.BOOK,value = mark.group.label) {
            choose("手动归档",Box.entries.map { it.label }) { idx ->
                val box = Box.entries[idx]
                change("已更新归属") { setBox(id,box) }
            }
        }
        line(49)
        item("收藏夹",glyph=I.STAR,value = if (favs.isEmpty()) "未收藏" else "已加入 ${favs.size} 个") { pickFolders(id) { render(true) } }
        line(49)
        val aliases = data.aliases[id].orEmpty()
        item("可接受答案", if (aliases.isEmpty()) "每行一种拼法，不覆盖例句的实际词形。" else aliases.joinToString(" / "),
            I.EDIT, if (o.fuzzy) "已启用" else "未启用") {
            ask("可接受答案",aliases.joinToString("\n"),"一行一个，留空可清除",limit = 4000, lines = 4) { raw ->
                val enable = o.copy(fuzzy = o.fuzzy || raw.isNotBlank())
                change("答案已保存") { saveAliases(id,raw.lines()); saveOptions(enable) }
            }
        }
    }
    gap(14)
    note("来自 " + books.origins[id].orEmpty().joinToString("、") { it.label })
    heading("作答记录","答对 ${mark.rightCount} · 答错 ${mark.wrongCount}")
    if (info.history.isEmpty()) note("尚未作答") else card(0) {
        info.history.forEachIndexed { idx,row ->
            if (idx > 0) line(14)
            box {
                pad(15,11)
                label("${stamp(row.time)} · ${Mode.valueOf(row.mode).label}",12,p.dim)
                gap(5)
                label((if (row.correct) "✓  " else "×  ") + row.typed,16,if (row.correct) p.good else p.bad,true)
                if (!row.correct) { gap(4); note("${row.category} · 应为 ${row.expected}") }
            }
        }
    }
}

private fun KryActivity.quickStar(id: String) {
    if (data.clips[id].orEmpty().isNotEmpty()) pickFolders(id) { render(true) }
    else change("已加入我的收藏") { bookmark(id,setOf("star")) }
}
fun KryActivity.pickFolders(id: String, then: () -> Unit) {
    val folders = data.folders
    val picked = data.clips[id].orEmpty().toMutableSet()
    dialog().setTitle("加入收藏夹")
        .setMultiChoiceItems(folders.map { it.title }.toTypedArray(), BooleanArray(folders.size) { folders[it].id in picked }) { _,i,on ->
            if (on) picked.add(folders[i].id) else picked.remove(folders[i].id)
        }
        .setPositiveButton("完成") { _,_ ->
            val changed = picked != data.clips[id].orEmpty()
            vm.dashboard = data.copy(clips = if (picked.isEmpty()) data.clips - id else data.clips + (id to picked.toSet()),
                notebookUndo = (data.notebookUndo + if (changed) 1 else 0).coerceAtMost(5))
            vm.persist { bookmark(id,picked) }
            then()
            tip(if (picked.isEmpty()) "已取消收藏" else "已保存收藏")
        }
        .setNeutralButton("新建") { _,_ -> newFolder { pickFolders(id,then) } }
        .setNegativeButton("取消",null).show()
}

private fun KryActivity.newFolder(done: (() -> Unit)? = null) {
    ask("新建收藏夹","","如 期末复习",limit = 28) { title ->
        vm.work("正在创建",{ setFolder(title); dao.folders() }) {
            vm.dashboard = data.copy(folders=it)
            if (done != null) done() else { vm.librarySource = it.last().id; render() }
        }
    }
}
private fun KryActivity.manageFolders() {
    choose("管理收藏夹",data.folders.map { it.title }) { i ->
        val folder = data.folders[i]
        val actions = if (folder.id == "star") listOf("重命名") else listOf("重命名","删除")
        choose(folder.title,actions) { index ->
            if (index == 0) ask("修改收藏夹名称",folder.title,"收藏夹名称",limit = 28) { title ->
                change { setFolder(title,folder.id) }
            } else confirm("删除收藏夹？","只移除这个收藏夹，不影响词条和学习记录。","删除") {
                vm.librarySource = "all"
                change { removeFolder(folder.id) }
            }
        }
    }
}

fun KryActivity.bookPage(c: Stack) = with(c) {
    card {
        label("${books.words.size} 个不同词条",23,bold=true)
        gap(6)
        note("${books.books.size} 本词书 · ${books.chapters.size} 个单元，重复词自动合并。")
        gap(15)
        row {
            button("导入",true,I.IMPORT,1f) { chooseImport() }
            gap(10)
            button("导出 CSV",false,I.EXPORT,1f) { chooseExport(books.words.values.toList()) }
        }
    }
    for ((book,parts) in books.books) {
        val n = parts.asSequence().flatMap { it.words }.map { it.id }.distinct().count()
        heading(book,"${parts.size} 单元 · $n 词")
        card(0) {
            parts.forEachIndexed { i,ch ->
                if (i > 0) line(15)
                item(ch.name,value = "${ch.words.size} 词") {
                    vm.librarySource = ch.id
                    vm.libraryQuery = ""
                    vm.libraryOffset = 0
                    tab(Page.LIBRARY)
                }
            }
        }
    }
}
