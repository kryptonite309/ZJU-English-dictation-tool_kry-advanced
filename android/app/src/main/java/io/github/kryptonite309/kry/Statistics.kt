package io.github.kryptonite309.kry

import android.graphics.Canvas
import android.graphics.Paint
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter

private val dayNames = listOf("一","二","三","四","五","六","日")
private val md = DateTimeFormatter.ofPattern("M/d")
private class CalendarGrid(val a: KryActivity) : View(a) {
    private val day = a.data.day
    private val first = day - LocalDate.ofEpochDay(day).dayOfWeek.value + 1 - 7 * 11
    private val text = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = a.pal.dim
        textSize = a.sp(10).coerceAtMost(a.dp(14).toFloat())
    }
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG)
    private val palette = listOf(a.pal.quiet,alpha(a.pal.good,23),alpha(a.pal.good,46),alpha(a.pal.good,68),a.pal.good)
    private val label = a.dp(24).toFloat()
    private val padding = a.dp(3).toFloat()
    private val w get() = (width - label) / 12f
    private val h get() = (height - label) / 7f
    private var selected = a.vm.date
    private var pressed = -1L
    private var origin = 0f
    init {
        contentDescription = "近十二周学习日历，点击日期查看记录"
        isClickable = true
    }
    override fun onDraw(canvas: Canvas) {
        for (i in 0..6) {
            val baseline = label + h * (i + .5f) - (text.ascent()+text.descent())/2
            canvas.drawText(dayNames[i],2f,baseline,text)
        }
        for (x in 0 until 12) {
            if (x % 3 == 0) canvas.drawText(md.format(LocalDate.ofEpochDay(first + x * 7)),
                label + x*w, label - a.dp(7), text)
            for (y in 0..6) {
                val d = first + x*7 + y
                if (d > day) continue
                val n = a.data.days[d]?.distinctRight ?: 0
                val level = when {
                    n >= a.o.goal -> 4
                    n * 3 >= a.o.goal * 2 -> 3
                    n * 3 >= a.o.goal -> 2
                    n > 0 -> 1
                    else -> 0
                }
                val r = a.dp(4).toFloat()
                val l = label + x*w + padding
                val top = label + y*h + padding
                val right = label + (x+1)*w - padding
                val bottom = label + (y+1)*h - padding
                brush.color = palette[level]
                brush.style = Paint.Style.FILL
                canvas.drawRoundRect(l,top,right,bottom,r,r,brush)
                if (selected == d) {
                    brush.style = Paint.Style.STROKE
                    brush.strokeWidth = a.dp(2).toFloat()
                    brush.color = a.pal.ink
                    canvas.drawRoundRect(l,top,right,bottom,r,r,brush)
                }
            }
        }
    }
    override fun onTouchEvent(e: MotionEvent): Boolean {
        val x = ((e.x-label)/w).toInt()
        val y = ((e.y-label)/h).toInt()
        val date = first + x*7 + y
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                if (e.x < label || e.y < label || x !in 0..11 || y !in 0..6 || date > day) return false
                pressed = date
                origin = e.y
            }
            MotionEvent.ACTION_UP -> if (date == pressed && kotlin.math.abs(e.y-origin) < a.dp(12)) performClick()
            MotionEvent.ACTION_CANCEL -> pressed = -1
        }
        return true
    }
    override fun performClick(): Boolean {
        super.performClick()
        if (pressed in first..day) {
            selected = pressed
            a.vm.date = pressed
            a.render(true)
        }
        return true
    }
}
fun KryActivity.stats(c: Stack) = with(c) {
    val periods = listOf(1,7,30,0)
    val window = vm.period
    val rows = data.days.values.filter { window == 0 || it.day in (data.day-window+1)..data.day }
    pills(listOf("今日","近 7 天","近 30 天","累计"),periods.indexOf(window)) {
        vm.period = periods[it]; render(true)
    }
    gap(15)
    card(19,p.hero) {
        label(if (window == 1) "今日答对的不同词" else "每日答对词数合计",15,p.softOnInk)
        gap(7)
        label("${rows.sumOf { it.distinctRight }} 词",34,p.heroText,true)
        gap(15)
        row {
            listOf("首答正确率" to percent(rows.sumOf { it.firstRight },rows.sumOf { it.firstTries }),
                "订正成功" to "${rows.sumOf { it.corrections }} 题",
                "有效学习" to durationText(rows.sumOf { it.elapsed })).forEach { (k,v) ->
                box(1f) { label(v,17,p.heroText,true); gap(4); label(k,12,p.softOnInk) }
            }
        }
    }
    heading("学习日历","近 12 周")
    if (vm.date !in data.day-83..data.day) vm.date = data.day
    val d = data.days[vm.date]
    card(15) {
        add(CalendarGrid(a),FULL,if (wide) 260 else 193)
        gap(9)
        row {
            note("点日期查看当天记录",12)
            spring()
            note("少",12)
            gap(5)
            for (k in listOf(0,23,46,68,100)) {
                add(View(a).apply { background = shape(if (k == 0) p.quiet else alpha(p.good,k),a.dp(3)) },12,12)
                gap(3)
            }
            note("达标",12)
        }
        gap(14)
        line()
        gap(10)
        row {
            label(LocalDate.ofEpochDay(vm.date).toString(),16,bold = true,weight=1f)
            link("练习列表",p.ink) { openLog(vm.date) }
        }
        metrics("${d?.distinctRight ?: 0} 词" to "答对",d?.accuracy.orEmpty().ifBlank { "—" } to "首答正确率",
            durationText(d?.elapsed ?: 0) to "有效学习")
    }
    heading("更多统计")
    card(0) {
        item("连续达标", "按当前每日目标回算",I.TARGET,"${data.streakDays} 天")
        line(50)
        item("拼写复盘",glyph=I.EDIT,value="${rows.sumOf { it.firstTries - it.firstRight }} 题首答有误") { openCoach() }
        line(50)
        item("手动已掌握",glyph=I.CHECK,value="${data.inBox(Box.MASTER).size} 词") {
            vm.librarySource = "master"; vm.libraryQuery=""; tab(Page.LIBRARY)
        }
    }
}

fun KryActivity.openLog(day: Long? = null) {
    vm.work("正在读取记录",{ if (day == null) dao.runs(50,0) else dao.onDay(day) }) {
        vm.log = it
        go(Page.LOG, day?.toString().orEmpty())
    }
}
fun KryActivity.logPage(c: Stack) = with(c) {
    val day = route.arg.toLongOrNull()
    if (day != null) { label(LocalDate.ofEpochDay(day).toString(),17,bold=true); gap(12) }
    if (vm.log.isEmpty()) {
        card { label("还没有练习记录",16,bold=true); gap(9); note("开始练习后，可以在这里回看每一轮。") }
        return@with
    }
    card(0) {
        vm.log.forEachIndexed { index, run ->
            if (index > 0) line(15)
            val text = when { run.ended == 0L -> "未完成"; run.early -> "提前结算"; else -> "已完成" }
            item(run.title,"${stamp(run.started)} · ${run.words} 词 · ${durationText(run.elapsed)}",value = text) {
                openHistory(run)
            }
        }
    }
    if (day == null && vm.log.size % 50 == 0) link("更早的记录") {
        val start = vm.log.size
        vm.work("正在读取记录",{ dao.runs(50,start) }) {
            if (it.isEmpty()) tip("已显示全部记录") else { vm.log += it; render(true) }
        }
    }
}
fun KryActivity.openHistory(run: Run) {
    vm.work("正在打开回看",{ HistoryData(run,deck(run.id),dao.attempts(run.id)) }) {
        vm.history = it
        go(Page.DETAIL,run.id)
    }
}

private fun HistoryData.metrics() = RunMetrics.from(attempts.map { QuestionResult(it.task,it.correct,it.firstTry,it.word) })

fun KryActivity.report(c: Stack) = with(c) {
    val round = vm.history ?: return@with
    val result = round.metrics()
    val earned = data.today.distinctRight
    val reached = earned >= o.goal
    val perfect = result.firstTries > 0 && result.firstRight == result.firstTries && !round.run.early
    gap(5)
    card(22,p.hero,24) {
        val heading = when {
            vm.lastGoal && reached -> "今日目标达成！"
            perfect -> "首答全对！"
            round.run.early -> "本轮已结算"
            else -> "这一轮完成了"
        }
        label(heading,26,p.heroText,true)
        gap(8)
        label(round.run.title + "  ·  " + stamp(round.run.started),14,p.softOnInk)
        gap(23)
        row {
            val size = if (a.small) 84 else 100
            val dial = add(Gauge(a,earned.toFloat()/o.goal,p.mint,alpha(p.heroText,19),reached),size,size)
            dial.scaleX = .9f; dial.scaleY = .9f
            dial.animate().scaleX(1f).scaleY(1f).setDuration(240).start()
            gap(20)
            box(1f) {
                label("今日 $earned / ${o.goal} 词",20,p.heroText,true)
                gap(6)
                label(when {
                    reached -> "已连续达标 ${data.streakDays} 天"
                    else -> "再答对 ${o.goal-earned} 个不同的词"
                },14,p.softOnInk)
            }
        }
    }
    gap(13)
    card {
        metrics("${result.seen} 词" to "已作答",result.accuracy to "首答正确率",clockText(round.run.elapsed) to "有效用时")
        gap(18)
        line()
        gap(18)
        metrics(result.bestStreak.toString() to "最高连对",result.corrections.toString() to "成功订正",
            "${result.firstRight}/${result.firstTries}" to "首答正确")
        if (result.answers == 0) { gap(13); note("未进行有效作答") }
    }
    gap(15)
    round.lastMaster?.let { action ->
        card(12) {
            add(MasteryRibbon(a).apply { celebrate(action.word.term, persistent = true) }, h = 38)
            gap(5)
            link("撤销这次斩", p.ink) {
                vm.work("正在恢复原题", {
                    val game = undoFinalMaster(action)
                    game to overview()
                }) { (game, dashboard) ->
                    vm.dashboard = dashboard
                    vm.history = null
                    startGame(game)
                    quiz?.restoreMastery()
                }
            }
        }
        gap(12)
    }
    val errors = round.attempts.filterNot { it.correct }.map { it.word }.toSet()
    if (errors.isNotEmpty()) {
        button("回练本轮错词 · ${errors.size} 词",glyph=I.RETRY) {
            launchGame(Slot.DRILL,"本轮错词",round.deck.words.filter { it.id in errors },listOf(Mode.SPELL))
        }
        gap(10)
    }
    button("回看本轮",false,I.READ) { go(Page.DETAIL,"report") }
    gap(10)
    button("返回学习",errors.isEmpty(),I.HOME) { tab(Page.HOME) }
}

fun KryActivity.details(c: Stack) = with(c) {
    val info = vm.history ?: return@with
    val result = info.metrics()
    val run = info.run
    card {
        label(run.title,19,bold=true)
        gap(6)
        note("${stamp(run.started)} · 只读回看，不改变进度")
        gap(15)
        metrics(result.accuracy to "首答正确率", "${result.seen} 词" to "已作答",clockText(run.elapsed) to "有效用时")
    }
    gap(13)
    if (run.ended == 0L) button("继续这轮练习") { resumeGame(run.id) }
    else row {
        button("重练",true,I.RETRY,1f) { launchGame(Slot.REVIEW,"历史复习",info.deck.words,o.modes) }
        gap(10)
        button("导出词表",false,I.EXPORT,1f) { chooseExport(info.deck.words) }
    }
    heading("原始题组","${run.words} 词 · ${run.questions} 题")
    val list = box()
    val answers = info.attempts.groupBy { it.task }
    fun load(n: Int) {
        list.removeAllViews()
        with(list) {
            val from = info.deck.previews
            for (i in from until minOf(from+n,info.deck.tasks.size)) {
                val card = info.deck.card(i)
                val rows = answers[i].orEmpty()
                card(14) {
                    row {
                        label("${i-from+1}  ·  ${if (rows.isEmpty()) card.mode.label else Mode.valueOf(rows.first().mode).label}",13,p.dim,weight=1f)
                        label(when { rows.isEmpty() -> "未作答"; rows.first().correct -> "首答正确"; rows.last().correct -> "已订正"; else -> "待订正" },
                            13,when { rows.isEmpty() -> p.dim; rows.last().correct -> p.good; else -> p.bad })
                    }
                    gap(6)
                    row {
                        label(card.word.term,19,bold=true,weight=1f)
                        icon(I.AUDIO,p.dim,20,42,"重听 ${card.word.term}") { a.play(card.word.term) }
                    }
                    label(card.word.gloss,14,p.dim)
                    if (card.prompt.isNotBlank()) { gap(8); label(card.prompt.replace("________",card.answer),15) }
                    for (answer in rows) {
                        gap(7)
                        label((if (answer.correct) "✓  " else "×  ") + answer.typed +
                            if (answer.correct) "" else "   →   ${answer.expected}",15,if (answer.correct) p.good else p.bad,true)
                    }
                    press(p.ink,16) { openWord(card.word.id) }
                }
                gap(10)
            }
            if (n < run.questions) link("查看更多题目") { load(n + 20) }
        }
    }
    load(20)
}
