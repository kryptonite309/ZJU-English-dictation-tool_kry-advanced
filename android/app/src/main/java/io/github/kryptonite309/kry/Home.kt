package io.github.kryptonite309.kry

import android.view.Gravity
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.Locale

private val chineseDate = DateTimeFormatter.ofPattern("M 月 d 日  EEEE", Locale.CHINA)

fun KryActivity.home(c: Stack) = with(c) {
    val shortPhone = !wide && resources.configuration.screenHeightDp < 750
    val progress = data.today
    val remaining = (o.goal - progress.distinctRight).coerceAtLeast(0)
    val active = data.active.firstOrNull()
    row {
        box(1f) {
            label("大英默写器", 25, bold = true)
            gap(5)
            note(LocalDate.ofEpochDay(data.day).format(chineseDate), 13)
        }
        if (shortPhone && (vm.welcome || o.tutorial in 1..4)) {
            label(if (o.tutorial == 0) "试做两题" else "继续教程",13,p.ink,true).apply {
                minimumHeight = a.dp(43)
                gravity = Gravity.CENTER
                pad(13,6)
                background = shape(p.panel, a.dp(15))
                press(p.ink,15) { startGuide() }
            }
        } else if (data.streakDays > 0) {
            label("连续 ${data.streakDays} 天", 13, p.good, true).apply {
                pad(12,7)
                background = shape(p.goodBg, a.dp(14))
            }
        } else {
            val brand = label("K R Y", 13, p.ink, true)
            brand.apply { pad(11,7); background = shape(p.panel, a.dp(11)); press(p.ink,11) { go(Page.ABOUT) } }
        }
    }
    gap(if (shortPhone) 13 else 19)
    fun Stack.hero() = card(if (wide) 24 else if (shortPhone) 16 else 20,p.hero,24) {
        row {
            box(1f) {
                label(if (remaining == 0) "今日目标已达成" else "今日目标", 15, p.softOnInk, true)
                gap(5)
                row {
                    gravity = Gravity.BOTTOM
                    val total = progress.distinctRight.toString()
                    label(total, when { total.length > 3 -> 29; small || shortPhone -> 37; else -> 47 }, p.heroText, true)
                    gap(8)
                    label("/ ${o.goal} 词", 18, p.softOnInk).pad(0,0,0,6)
                }
                gap(5)
                label(when {
                    remaining == 0 -> "完成今天的约定，做得好"
                    progress.distinctRight == 0 -> "同一个词只计一次"
                    else -> "再答对 $remaining 个不同的词就达标"
                }, 13, p.softOnInk)
            }
            gap(9)
            val size = if (small || shortPhone) 76 else 96
            add(Gauge(a, progress.distinctRight.toFloat() / o.goal, p.mint, alpha(p.heroText,17), remaining == 0),size,size)
                .apply { contentDescription = "今日目标 ${progress.distinctRight} / ${o.goal}" }
        }
        gap(if (shortPhone) 12 else 18)
        val action = when {
            active != null -> "继续 · ${active.run.title.short(17)}"
            remaining == 0 && data.dueWords > 0 -> "复习到期词 · ${data.dueWords}"
            remaining == 0 -> "再练一组"
            else -> "开始新词学习"
        }
        button(action, glyph = I.PLAY, ink = p.hero, bg = p.heroText, height = 50) {
            when {
                active != null -> resumeGame(active.run.id)
                remaining == 0 && data.dueWords > 0 -> openSmart()
                remaining == 0 -> openFree()
                else -> doNew()
            }
        }
    }
    fun Stack.dailyNumbers() {
        gap(if (shortPhone) 9 else 12)
        card(if (shortPhone) 10 else 14) {
            metrics(progress.accuracy to "首答正确率", durationText(progress.elapsed) to "有效学习", progress.corrections.toString() to "订正题数")
        }.press(p.ink,20) { tab(Page.STATS) }
    }
    fun Stack.basics() {
        hero()
        dailyNumbers()
        if (!shortPhone && (vm.welcome || o.tutorial in 1..4)) {
            gap(12)
            card(0) {
                row {
                    item(if (o.tutorial == 0) "试做两题" else "继续新手练习", "不计入学习记录", I.HINT) { startGuide() }
                        .layoutParams = android.widget.LinearLayout.LayoutParams(0,FIT,1f)
                    icon(I.X,p.dim,18,45,"关闭新手提示") { vm.welcome = false; vm.options(o.copy(tutorial = 9)); render() }
                }
            }
        }
    }
    val wrong = data.inBox(Box.WRONG).size + data.inBox(Box.OFTEN).size
    fun Stack.mode(slot: Slot, glyph: I, subtitle: String, action: () -> Unit) = card(0, weight = 1f) {
        val existing = data.active.firstOrNull { it.run.kind == slot }
        val inset = if (shortPhone) 12 else 15
        minimumHeight = a.dp(if (shortPhone) 94 else 111)
        // Reserve the same 48 dp row on both cards so the edit target never pushes a title down.
        pad(inset, inset - 12, 0, inset)
        row {
            pad(0, 0, inset - 12, 0)
            icon(glyph, if (existing == null) p.ink else p.good,22,24)
            spring()
            if (slot == Slot.FREE && existing != null) {
                icon(I.EDIT, p.ink, 19, 48, "练习设置") { openFree() }
            } else icon(if (existing != null) I.PLAY else I.RIGHT, p.subtle, 15, 48)
        }
        label(slot.label,17,bold=true).pad(0, 0, inset, 0)
        gap(4)
        note(if (existing == null) subtitle else "继续 · 剩余 ${existing.leftCount} 项", 13).pad(0, 0, inset, 0)
        press(p.ink, 20) { if (existing == null) action() else resumeGame(existing.run.id) }
    }
    fun Stack.modes() {
        row {
            mode(Slot.NEW,I.ADD,"按计划学习") { doNew() }
            gap(11)
            mode(Slot.REVIEW,I.HISTORY,"找回以前的列表") { openReviews() }
        }
        gap(11)
        row {
            mode(Slot.ERRORS,I.WRONG, if (wrong > 0) "$wrong 个待巩固" else "错词集中练") { doWrong() }
            gap(11)
            mode(Slot.FREE,I.RANDOM,"跨书选单元") { openFree() }
        }
    }
    if (wide) {
        row {
            gravity = Gravity.TOP
            box(1.13f) { basics() }
            gap(20)
            box(1f) {
                modes()
                gap(12)
                card(0) { item("学习计划","调整每日目标和新词分配",I.EDIT) { openDaily() } }
            }
        }
    } else {
        basics()
        heading("练习","调整计划") { openDaily() }
        modes()
    }
    heading("学习工具","查看记录") { openLog() }
    card(0) {
        val drill = data.active.find { it.run.kind == Slot.DRILL }
        if (drill != null) {
            item("继续专项练习",drill.run.title,I.PLAY) { resumeGame(drill.run.id) }
            line(50)
        }
        item("智能复习",glyph = I.TIME, value = if (data.dueWords == 0) "暂无到期" else "${data.dueWords} 词到期") { openSmart() }
        line(50)
        item("拼写复盘",glyph = I.EDIT, value = "按错因回练") { openCoach() }
        line(50)
        item("考前计划",glyph = I.CALENDAR, value = o.exam.ifBlank { "按日期分配" }) { vm.draft = o; go(Page.EXAM) }
    }
}

fun KryActivity.openDaily() { vm.draft = o; go(Page.DAILY) }
fun KryActivity.openFree() { vm.draft = o; go(Page.FREE) }

fun KryActivity.doNew() {
    val rows = data.newWords(books)
    if (rows.isEmpty()) {
        confirm("暂时没有可抽取的新词", "可调整新词数量，或为新导入的词书分配名额。", "调整计划") { openDaily() }
    } else launchGame(Slot.NEW,"新词学习",rows,o.modes,true)
}
fun KryActivity.doWrong() {
    val marked = data.inBox(Box.WRONG) + data.inBox(Box.OFTEN)
    if (marked.isEmpty()) { tip("错题本和易错本都是空的"); return }
    launchGame(Slot.ERRORS,"错题复习",marked.mapNotNull { books.words[it] },o.modes)
}

fun KryActivity.launchGame(slot: Slot, title: String, words: List<Word>, modes: List<Mode>,
                           pre: Boolean = false, settings: Options = o, seed: Int = System.currentTimeMillis().toInt()) {
    val current = data.active.find { it.run.kind == slot }
    if (current != null) {
        confirm("已有未完成的${slot.label}", "上次的「${current.run.title}」仍有 ${current.leftCount} 项。可先继续或在练习菜单提前结算。", "继续上次") {
            resumeGame(current.run.id)
        }
        return
    }
    vm.work("正在准备练习", { launch(slot,title,Deck.make(words,modes,pre,seed),settings) }) { task ->
        vm.dashboard = data.copy(options = settings)
        startGame(task)
    }
}
fun KryActivity.resumeGame(id: String) {
    vm.work("正在恢复进度", { resume(id) }) { task -> startGame(task) }
}
internal fun KryActivity.startGame(task: PlayData) {
    vm.game = Game(task)
    vm.lastGoal = false
    vm.audioProblem = null
    vm.root(Page.HOME)
    go(Page.GAME,task.run.id)
}
fun KryActivity.pauseGame(editFree: Boolean = false) {
    if (vm.busy != null) return
    quiz?.cancelDraft()
    speech.stop()
    hideKeyboard()
    vm.checkpoint(true)
    refresh {
        vm.game = null
        if (editFree) {
            vm.root(Page.HOME)
            openFree()
        } else tab(Page.HOME)
    }
}
fun KryActivity.endGame() {
    val g = vm.game ?: return
    quiz?.cancelDraft()
    vm.checkpoint(true, early = true)
    finishReport(g.run.id)
}
fun KryActivity.finishReport(id: String) {
    quiz?.cancelDraft()
    hideKeyboard()
    speech.stop()
    vm.work("正在结算", {
        val run = requireNotNull(dao.run(id))
        val deck = vm.game?.deck ?: deck(id)
        Pair(overview(), HistoryData(run,deck,dao.attempts(id),vm.game?.lastMaster?.takeIf { it.closed == run }))
    }) { result ->
        vm.dashboard = result.first
        vm.history = result.second
        vm.game = null
        vm.root(Page.HOME)
        go(Page.REPORT,id)
        vm.automaticCopy(afterRound = true)
    }
}
