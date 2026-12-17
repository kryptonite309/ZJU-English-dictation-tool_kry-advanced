package io.github.kryptonite309.kry

import android.view.inputmethod.EditorInfo
import java.time.LocalDate
import java.time.ZoneId
import java.time.Instant
import java.time.format.DateTimeFormatter
import org.json.JSONObject

private val stamps = DateTimeFormatter.ofPattern("MM-dd HH:mm")
fun stamp(ms: Long): String = stamps.format(Instant.ofEpochMilli(ms).atZone(ZoneId.systemDefault()))

fun KryActivity.openReviews() {
    vm.work("正在查找历史列表",{ dao.runs(1000,0).filter { it.ended > 0 } }) {
        vm.log = it
        go(Page.REVIEW)
    }
}

fun KryActivity.reviews(c: Stack) = with(c) {
    note("选择以前练过的列表。重练使用新的作答记录，原列表仍可回看。")
    val all = vm.log
    val new = all.filter { it.kind == Slot.NEW }
    gap(13)
    if (new.isNotEmpty()) button("复习上次新学 · ${new.first().words} 词",glyph = I.PLAY) { replay(new.first()) }
    else if (all.isEmpty()) {
        card {
            label("还没有结算过的列表",18,bold = true)
            gap(8)
            note("做完第一轮新词学习或自由练习后，在这里复习。")
        }
        return@with
    }
    heading("历史列表")
    fun fill(target: Stack, limit: Int) {
        target.removeAllViews()
        with(target) {
            card(0) {
                all.take(limit).forEachIndexed { i,run ->
                    if (i > 0) line(15)
                    item(run.title,"${stamp(run.started)} · ${run.words} 词 · ${durationText(run.elapsed)}",value = "复习") { replay(run) }
                }
            }
            if (all.size > limit) link("显示更多") { fill(target,limit + 25) }
        }
    }
    fill(box(),25)
}
private fun KryActivity.replay(run: Run) {
    val marks = data.marks
    vm.work("正在准备历史词表",{ deck(run.id).words.filter { marks[it.id]?.group != Box.MASTER } }) {
        launchGame(Slot.REVIEW,"历史复习 · ${run.title.substringAfterLast(" · ")}",it,o.modes)
    }
}

fun KryActivity.openSmart() {
    val due = data.schedules.filter { it.due <= data.day }.groupingBy { it.mode }.eachCount()
    vm.scheduleMode = Mode.valueOf(due.maxByOrNull { it.value }?.key ?: Mode.SPELL.name)
    vm.scheduleFilter = 0
    go(Page.SMART)
}
fun KryActivity.smart(c: Stack) = with(c) {
    val mode = vm.scheduleMode
    val filter = vm.scheduleFilter
    val current = data.day
    val types = listOf(Mode.SPELL,Mode.LISTEN,Mode.CLOZE)
    val rows = data.schedules.filter { it.mode == mode.name }.filter {
        when (filter) {
            0 -> it.due <= current
            1 -> it.pendingCount() > 0
            2 -> it.repaired
            3 -> it.due > current
            else -> true
        }
    }.sortedWith(compareByDescending<Schedule> { it.pendingCount() > 0 }.thenBy { it.due }.thenBy { it.word })
    card {
        label("今天到期 ${data.dueWords} 词",22,bold=true)
        gap(7)
        note("拼写、听写和例句分开计算。按时首答正确，间隔依次为 1、3、7、14 天。提前练习保留原日期，订正后隔天再练。")
    }
    gap(15)
    pills(types.map { m ->
        val count = data.schedules.count { it.mode == m.name && it.due <= current }
        "${m.label} $count"
    },types.indexOf(mode)) { vm.scheduleMode = types[it]; render(true) }
    gap(10)
    rail {
        listOf("已到期","待订正","已订正","未到期","全部").forEachIndexed { i,text ->
            pill(text,filter == i) { vm.scheduleFilter = i; render(true) }
            gap(7)
        }
    }
    gap(15)
    if (rows.isEmpty()) {
        card {
            label("${mode.label}暂无匹配词条",17,bold=true)
            gap(6)
            note("完成练习后，复习安排会根据实际作答自动更新。")
        }
    } else {
        button("开始${mode.label} · ${rows.size} 词",glyph=I.PLAY) {
            val words = rows.mapNotNull { s ->
                val word = books.words[s.word] ?: return@mapNotNull null
                if (mode != Mode.CLOZE || s.pendingCount() == 0) word else {
                    val pending = JSONObject(s.pending)
                    val sample = word.examples.filter { pending.has(blankKey(it.prompt,it.answer)) }
                    if (sample.isNotEmpty()) word.copy(examples = sample.take(1)) else word
                }
            }
            launchGame(Slot.DRILL,"智能复习 · ${mode.label}",words,listOf(mode))
        }
        gap(13)
        val block = box()
        fun load(n: Int) {
            block.removeAllViews()
            block.card(0) {
                rows.take(n).forEachIndexed { i,s ->
                    if (i > 0) line(15)
                    item(books.words[s.word]?.term ?: s.word, s.reason(current),
                        value = LocalDate.ofEpochDay(s.due).toString()) { openWord(s.word) }
                }
            }
            if (n < rows.size) block.link("加载更多") { load(n + 25) }
        }
        load(25)
    }
}

fun KryActivity.openCoach() {
    vm.filter = FilterState()
    vm.mistakeSelection.clear()
    loadCoach(true)
}
private fun KryActivity.loadCoach(open: Boolean = false, more: Boolean = false) {
    val f = vm.filter
    val today = data.day
    val offset = if (more) vm.mistakes.size else 0
    vm.work("正在查找错答",{
        dao.categories() to dao.errors(if (f.days == 0) -1_000_000 else today - f.days + 1,
            f.mode,f.reason,key(f.query),f.box,30,offset)
    }) {
        vm.categories = it.first
        vm.mistakes = if (more) vm.mistakes + it.second else it.second
        if (!more) vm.mistakeSelection.clear()
        if (open) go(Page.COACH) else render(more)
    }
}
fun KryActivity.coach(c: Stack) = with(c) {
    val f = vm.filter
    val list = vm.mistakes
    val chosen = vm.mistakeSelection
    val search = row {
        val entry = entry("搜原答案、单词或正确拼法",f.query,100,weight=1f)
        fun reload() { vm.filter = f.copy(query = entry.text.toString()); loadCoach() }
        entry.imeOptions = EditorInfo.IME_ACTION_SEARCH or EditorInfo.IME_FLAG_NO_EXTRACT_UI
        entry.setOnEditorActionListener { _,_,_ -> reload(); true }
        icon(I.FIND,area=46,title="搜索错答") { reload() }
    }
    gap(12)
    val modes = listOf(Mode.SPELL,Mode.LISTEN,Mode.CLOZE)
    rail {
        pill(if (f.days == 0) "全部日期" else "近 ${f.days} 天", f.days > 0) {
            choose("日期范围",listOf("不限","今天","近 7 天","近 30 天")) {
                vm.filter = f.copy(days = listOf(0,1,7,30)[it]); loadCoach()
            }
        }
        gap(7)
        pill(f.reason.ifBlank { "错因" },f.reason.isNotBlank()) {
            choose("拼写错因",listOf("全部") + vm.categories) {
                vm.filter = f.copy(reason = vm.categories.getOrNull(it-1).orEmpty()); loadCoach()
            }
        }
        gap(7)
        pill(modes.find { it.name == f.mode }?.label ?: "题型", f.mode.isNotBlank()) {
            choose("题型",listOf("全部") + modes.map { it.label }) {
                vm.filter = f.copy(mode = modes.getOrNull(it-1)?.name.orEmpty()); loadCoach()
            }
        }
        gap(7)
        pill(Box.entries.find { it.name == f.box }?.label ?: "归属",f.box.isNotBlank()) {
            choose("单词归属",listOf("全部") + Box.entries.map { it.label }) {
                vm.filter = f.copy(box = Box.entries.getOrNull(it-1)?.name.orEmpty()); loadCoach()
            }
        }
    }
    if (list.isEmpty()) {
        gap(20)
        card {
            label(if (vm.categories.isEmpty()) "还没有错答" else "没有找到匹配记录",17,bold=true)
            gap(7)
            note("错答会保留输入原文、正确形式与错因。可选中多个词，集中回练。")
        }
        return@with
    }
    heading("已选 ${chosen.size} 词",if (chosen.isEmpty()) "选中已加载词条" else "清空选择") {
        if (chosen.isEmpty()) chosen.addAll(list.map { it.word }) else chosen.clear()
        render(true)
    }
    if (chosen.isNotEmpty()) {
        row {
            fun drill(mode: Mode) {
                val selected = chosen.mapNotNull { id ->
                    val w = books.words[id] ?: return@mapNotNull null
                    val latest = list.firstOrNull { it.word == id && it.prompt.isNotBlank() }
                    if (mode == Mode.CLOZE && latest != null)
                        w.copy(examples = listOf(Cloze(latest.prompt,latest.expected))) else w
                }
                launchGame(Slot.DRILL,"拼写复盘",selected,listOf(mode))
            }
            button("看义拼写",true,weight=1f) { drill(Mode.SPELL) }
            gap(8)
            button("例句填空",false,weight=1f) { drill(Mode.CLOZE) }
        }
        gap(13)
    } else { note("点选词条可回练，长按进入详情。"); gap(12) }
    for (item in list) {
        val w = books.words[item.word] ?: continue
        val selected = item.word in chosen
        val card = Card(item.task,w,Mode.valueOf(item.mode),if (item.prompt.isNotBlank()) Cloze(item.prompt,item.expected) else null)
        card(14) {
            if (selected) background = shape(p.panel,a.dp(18),p.ink,a.dp(2))
            row {
                label("${stamp(item.time)} · ${card.mode.label}",12,p.dim,weight=1f)
                if (selected) icon(I.CHECK,p.ink,17)
            }
            gap(10)
            label("×  ${item.typed}",16,p.bad,true)
            gap(4)
            label("✓  ${item.expected}",16,p.good,true)
            gap(8)
            note("${item.category} · ${Coach.compare(item.typed,item.expected,card).tip}")
            press(p.ink,17) { if (selected) chosen.remove(item.word) else chosen.add(item.word); render(true) }
            setOnLongClickListener { openWord(item.word); true }
        }
        gap(10)
    }
    if (list.size % 30 == 0) link("加载更早的错答") { loadCoach(more=true) }
}
