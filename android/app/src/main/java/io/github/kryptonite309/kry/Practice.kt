package io.github.kryptonite309.kry

import android.app.DatePickerDialog
import android.view.Gravity
import java.time.LocalDate

private fun Stack.modeSelector(current: List<Mode>, update: (List<Mode>) -> Unit) {
    card(0) {
        val shown = current + Mode.entries.filter { it != Mode.SHOW && it !in current }
        shown.forEachIndexed { i, mode ->
            if (i > 0) line(46)
            val selected = mode in current
            val editable = {
                if (selected && current.size == 1) a.tip("至少保留一种题型")
                else {
                    update(if (selected) current - mode else current + mode)
                    a.render(true)
                }
            }
            row {
                pad(7,4,8,4)
                row(1f) {
                    icon(if (selected) I.CHECK else I.PLUS, if (selected) p.ink else p.subtle, 19, 44)
                    label(mode.label,16,if (selected) p.ink else p.dim,weight = 1f)
                    press(p.ink,10,editable)
                }
                if (selected) {
                    if (i > 0) icon(I.UP,p.dim,19,44,"${mode.label}提前") {
                        update(current.toMutableList().apply { add(i - 1, removeAt(i)) })
                        a.render(true)
                    }
                    if (i < current.lastIndex) icon(I.DOWN,p.dim,19,44,"${mode.label}推后") {
                        update(current.toMutableList().apply { add(i + 1, removeAt(i)) })
                        a.render(true)
                    }
                }
            }
        }
    }
    gap(7)
    note(if (current.clozeOnly()) "仅选例句填空时，缺少有效例句的词会在原位置改练拼写。"
        else "按勾选顺序出题。已选听写或拼写时，缺少有效例句的词不再额外补题。")
}

fun KryActivity.daily(c: Stack) = with(c) {
    val opt = vm.draft
    card(0) {
        item("每日目标","同一学习日内，答对同一个词只计一次。每天 04:01 刷新。",value = "${opt.goal} 词") {
            number("每日目标",opt.goal,1..5000) { vm.draft = opt.copy(goal = it); render(true) }
        }
    }
    heading("新词分配","共 ${opt.quotas.values.sum()} 词")
    card(0) {
        books.books.keys.forEachIndexed { i, book ->
            if (i > 0) line(15)
            val n = opt.quotas[book] ?: 0
            val available = books.books.getValue(book).asSequence().flatMap { it.words }.map { it.id }.distinct()
                .count { data.marks[it]?.let { m -> m.learned || m.group == Box.MASTER } != true }
            item(book,"可抽取 $available 词", value = if (n == 0) "不抽取" else "$n 词") {
                number("$book 每轮新词数",n,0..500) {
                    vm.draft = opt.copy(quotas = opt.quotas + (book to it))
                    render(true)
                }
            }
        }
        line(15)
        item("抽取顺序", value = opt.newOrder.label) {
            choose("抽取顺序", listOf("词书顺序","单元内随机","词书内随机")) {
                vm.draft = opt.copy(newOrder = Order.entries[it])
                render(true)
            }
        }
    }
    heading("日常题型与顺序")
    modeSelector(opt.modes) { vm.draft = opt.copy(modes = it) }
    gap(18)
    button("保存学习计划") { saveDaily() }
}

fun KryActivity.saveDaily() {
    vm.options(vm.draft)
    back()
    tip("已保存，下轮按新计划出题")
}
fun KryActivity.number(title: String, initial: Int, range: IntRange, accept: (Int) -> Unit) {
    ask(title,initial.toString(),"${range.first} 至 ${range.last}",true,6) {
        val value = it.toIntOrNull()
        if (value == null || value !in range) tip("请输入 ${range.first} 至 ${range.last} 的整数") else accept(value)
    }
}

private fun KryActivity.selectionText(selected: Set<String>): String {
    val list = selected.mapNotNull { books.byChapter[it] }
    return "${list.distinctBy { it.book }.size} 本 · ${list.size} 单元"
}
/** Keep the visible draw and the settings draft intact until the user explicitly agrees. */
private fun KryActivity.saveAndStartFree(opt: Options, plan: FreePlan, paused: ActiveInfo?) {
    if (vm.busy != null || freeConfirmation != null || route.page != Page.FREE || vm.draft != opt) return
    if (paused == null) {
        launchGame(Slot.FREE, "自由练习", plan.words, opt.freeModes, settings = opt)
        return
    }
    vm.work("正在核对题单", {
        val next = Deck.make(plan.words, opt.freeModes, false, System.currentTimeMillis().toInt())
        next to RunMetrics.from(dao.results(paused.run.id))
    }) { (deck, stats) ->
        if (isFinishing || isDestroyed || route.page != Page.FREE || vm.draft != opt) return@work
        val accuracy = if (stats.firstTries == 0) "不计正确率" else "首答正确率 ${stats.accuracy}"
        val info = "${paused.run.title}  ·  已答 ${stats.firstTries} / ${paused.run.questions} 题\n" +
            "$accuracy\n\n未答题不算错。结算后，当前题单只能回看。\n新题单共 ${deck.words.size} 词、${deck.total} 题。"
        val prompt = dialog().setTitle("结算当前题单并开始新一轮？")
            .setMessage(info)
            .setNegativeButton("返回设置", null)
            .setPositiveButton("结算并开始") { _, _ ->
                if (!isFinishing && !isDestroyed && route.page == Page.FREE && vm.draft == opt) {
                    vm.work("正在更换题单", {
                        launch(Slot.FREE, "自由练习", deck, opt, confirmedFree = paused)
                    }) { task ->
                        vm.dashboard = data.copy(options = opt, active = data.active.filterNot { it.run.kind == Slot.FREE })
                        startGame(task)
                        vm.automaticCopy(afterRound = true)
                    }
                }
            }.create()
        freeConfirmation = prompt
        prompt.setOnDismissListener { if (freeConfirmation === prompt) freeConfirmation = null }
        prompt.show()
        prompt.getButton(android.content.DialogInterface.BUTTON_NEGATIVE).requestFocus()
    }
}

fun KryActivity.free(c: Stack) = with(c) {
    val opt = vm.draft
    val choices = data.sources()
    val plan = data.freePlan(books,opt)
    val count = plan.words.size
    val paused = data.active.firstOrNull { it.run.kind == Slot.FREE }
    if (paused != null) {
        card(0) {
            item("继续上轮 · 剩余 ${paused.leftCount} 项","按原题单继续。开新题单前会询问是否结算。",I.PLAY) {
                resumeGame(paused.run.id)
            }
        }
        gap(12)
    }
    fun Stack.source() {
        card(0) {
            item("练习来源",glyph = I.BOOK, value = choices[opt.freeSource] ?: "请选择") {
                choose("练习来源", choices.values.toList()) {
                    vm.draft = opt.copy(freeSource = choices.keys.elementAt(it))
                    render(true)
                }
            }
            if (opt.freeSource == "units") {
                line(15)
                val units = books.chapters.filter { it.id in opt.units }
                val preview = if (units.size > 2) "${units.first().label} … ${units.last().label}"
                    else units.joinToString("、") { it.label }
                item("跨书选择范围",preview.ifBlank { "可跨书连续选择，也可单独勾选" },value = selectionText(opt.units)) {
                    openRange(false)
                }
            }
            line(15)
            item("每轮词数","按范围去重后可练 ${plan.available} 词",value = if (opt.perRound == 0) "不限" else "${opt.perRound} 词") {
                number("每轮抽取多少词（0 表示不限）",opt.perRound,0..10000) {
                    vm.draft = opt.copy(perRound = it); render(true)
                }
            }
            if (opt.freeSource != "master") {
                line(15)
                toggle("排除已掌握", checked = opt.skipMastered) {
                    vm.draft = opt.copy(skipMastered = it); render(true)
                }
            }
        }
        heading("练习内容")
        pills(Scope.entries.map { it.label },opt.scope.ordinal) { vm.draft = opt.copy(scope = Scope.entries[it]); render(true) }
        heading("出题顺序")
        val orders = if (opt.freeSource == "units") Order.entries.toList() else listOf(Order.SOURCE, Order.MIX)
        pills(orders.map { it.label },orders.indexOf(opt.order).coerceAtLeast(0)) {
            vm.draft = opt.copy(order = orders[it]); render(true)
        }
    }
    fun Stack.rules() {
        heading("题型与顺序")
        modeSelector(opt.freeModes) { vm.draft = opt.copy(freeModes = it) }
        if (Mode.CLOZE in opt.freeModes) {
            gap(10)
            card(14) {
                val round = if (paused == null) "本轮" else "下轮"
                label("${round}覆盖 $count 词",17,bold = true)
                gap(5)
                val blanks = plan.words.count { it.hasCloze }
                note("例句填空 $blanks 词 · 补拼写 ${plan.extraSpelling} 词")
            }
        }
        heading("答错后")
        card(0) {
            Retry.entries.forEachIndexed { i, retry ->
                if (i > 0) line(15)
                row {
                    pad(16,12)
                    box(1f) {
                        label(retry.label,15, bold = opt.retry == retry)
                        gap(3)
                        note(when (retry) {
                            Retry.TAIL -> "先做后面的题，错题按顺序排回队尾。"
                            Retry.NOW -> "确认订正后，重新作答刚才这道题。"
                            Retry.ONCE -> "保留错题记录，本轮不再出这道题。"
                        })
                    }
                    gap(9)
                    if (opt.retry == retry) icon(I.CHECK)
                    isSelected = opt.retry == retry
                    press(p.ink,16) { vm.draft = opt.copy(retry = retry); render(true) }
                }
            }
        }
    }
    if (wide) row {
        gravity = Gravity.TOP
        box(1f) { source() }; gap(19); box(1f) { rules() }
    } else { source(); rules() }
    gap(18)
    if (count > 0) {
        button("保存并开始 · $count 词", glyph = I.PLAY) { saveAndStartFree(opt, plan, paused) }
    } else note("当前范围没有可练习的词，请调整来源或筛选条件。")
    link("仅保存") {
        vm.options(opt)
        back()
        tip(if (paused == null) "练习设置已保存" else "设置已保存，原题单可继续")
    }
    if (plan.missingOnly.isNotEmpty()) {
        gap(10)
        button("只补缺例句的词 · ${plan.missingOnly.size} 词", false) {
            // Never replace an unfinished round or change the user's normal question types.
            val slot = if (paused == null) Slot.FREE else Slot.DRILL
            launchGame(slot,"例句补漏 · 拼写",plan.missingOnly,listOf(Mode.SPELL),settings = opt)
        }
        gap(6)
        val where = if (paused == null) "单独练拼写" else "另开专项拼写，保留上轮进度"
        note("范围内有 ${plan.missingCount} 词没有可填空例句。$where，不改原题型。")
    }
}

fun KryActivity.openRange(exam: Boolean) {
    val selected = if (exam) vm.draft.examUnits.ifEmpty { books.byChapter.keys } else vm.draft.units
    vm.range = selected.intersect(books.byChapter.keys)
    vm.rangeBook = books.byChapter[vm.range.firstOrNull()]?.book ?: books.books.keys.first()
    vm.rangeAnchor = null
    go(Page.RANGE, if (exam) "exam" else "free")
}

fun KryActivity.range(c: Stack) = with(c) {
    val book = vm.rangeBook
    val sections = books.books.getValue(book)
    val selected = vm.range
    val anchor = vm.rangeAnchor
    val active = anchor != null
    card(16) {
        label("已选 ${selectionText(selected)}",18,bold = true)
        gap(7)
        note(if (!active) "点单元可单选。连续选择可跨书，先选起点再选终点。"
            else if (anchor == "") "请选择${if (vm.rangeSelect) "勾选" else "取消"}范围的起点。"
            else "起点为 ${books.byChapter[anchor]?.label}，可切到另一册再点终点。")
        gap(12)
        row {
            if (active) button("取消连选",false,weight = 1f,height = 44) { vm.rangeAnchor = null; render(true) }
            else {
                button("连续选择",false,weight = 1f,height = 44) { vm.rangeSelect = true; vm.rangeAnchor = ""; render(true) }
                gap(8)
                button("连续取消",false,weight = 1f,height = 44) { vm.rangeSelect = false; vm.rangeAnchor = ""; render(true) }
            }
        }
    }
    gap(13)
    rail {
        books.books.forEach { (name,list) ->
            pill("$name  ${list.count { it.id in selected }}/${list.size}", name == book) {
                vm.rangeBook = name
                render(true)
            }
            gap(8)
        }
    }
    row {
        link("全选本书",weight = 1f) { vm.range = selected + sections.map { it.id }; vm.rangeAnchor = null; render(true) }
        link("取消本书",weight = 1f) { vm.range = selected - sections.map { it.id }.toSet(); vm.rangeAnchor = null; render(true) }
        link("清空全部",weight = 1f) { vm.range = emptySet(); vm.rangeAnchor = null; render(true) }
    }
    val n = if (wide) 4 else 2
    sections.chunked(n).forEach { group ->
        row {
            repeat(n) { j ->
                if (j > 0) gap(9)
                val chapter = group.getOrNull(j)
                if (chapter == null) spring() else {
                    val id = chapter.id
                    val checked = id in selected
                    val from = id == anchor
                    val tint = if (checked) p.onInk else p.ink
                    card(12,if (checked) p.ink else p.panel,15,1f) {
                        row {
                            label(chapter.name,15,tint,true,1f)
                            if (checked) icon(I.CHECK,tint,17)
                        }
                        gap(4)
                        label(if (from) "连选起点" else "${chapter.words.size} 词",12,if (checked) p.softOnInk else p.dim)
                        if (from) background = shape(if (checked) p.ink else p.panel,a.dp(15),p.good,a.dp(2))
                        isSelected = checked
                        press(tint,15) {
                            when (anchor) {
                                null -> vm.range = if (checked) selected - id else selected + id
                                "" -> vm.rangeAnchor = id
                                else -> {
                                    val span = books.range(anchor,id)
                                    vm.range = if (vm.rangeSelect) selected + span else selected - span
                                    vm.rangeAnchor = null
                                }
                            }
                            render(true)
                        }
                    }
                }
            }
        }
        gap(9)
    }
    button("确定范围 · ${selectionText(selected)}") { saveRange() }
}
fun KryActivity.saveRange() {
    if (vm.range.isEmpty()) { tip("请至少选一个单元"); return }
    if (vm.rangeAnchor != null) { tip("请点选连选终点或取消连选"); return }
    vm.draft = if (route.arg == "exam") vm.draft.copy(examUnits = vm.range) else vm.draft.copy(units = vm.range)
    back()
}

fun KryActivity.exam(c: Stack) = with(c) {
    val opt = vm.draft
    val plan = data.examPlan(books,opt)
    val today = LocalDate.ofEpochDay(data.day)
    card(0) {
        item("考试日期","按考前剩余天数分配尚未答对的词。",I.CALENDAR,opt.exam.ifBlank { "选择日期" }) {
            val initial = plan?.date ?: today.plusDays(14)
            DatePickerDialog(a, { _, y, m, d ->
                vm.draft = opt.copy(exam = LocalDate.of(y,m+1,d).toString())
                render()
            },initial.year,initial.monthValue-1,initial.dayOfMonth).show()
        }
        line(48)
        item("词书范围",glyph = I.BOOK,value = if (opt.examUnits.isEmpty()) "全部单元" else selectionText(opt.examUnits)) { openRange(true) }
    }
    if (plan != null) {
        gap(16)
        card {
            label(when {
                plan.remaining.isEmpty() -> "已覆盖全部考试词汇"
                plan.date.isBefore(today) -> "考试日期已过，请更新日期"
                plan.date == today -> "今天考试，优先巩固薄弱词"
                else -> "每天建议练 ${plan.quota} 词"
            },19,bold = true)
            gap(10)
            track(p.good, (plan.total - plan.remaining.size).toFloat() / plan.total.coerceAtLeast(1))
            gap(10)
            note("范围内 ${plan.total} 词，尚有 ${plan.remaining.size} 词未答对。手动已掌握的词不再分配。")
        }
        gap(16)
        if (plan.remaining.isNotEmpty() && !plan.date.isBefore(today)) {
            button("按建议开始", glyph = I.PLAY) {
                launchGame(Slot.DRILL,"考前练习",plan.remaining.take(plan.quota),listOf(Mode.SPELL),settings=opt)
            }
            gap(9)
        }
        button("保存计划",false) { vm.options(opt); back() }
        link("移除考前计划") { vm.options(o.copy(exam = "",examUnits = emptySet())); back() }
    }
}
