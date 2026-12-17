package io.github.kryptonite309.kry

import android.graphics.Typeface
import android.os.SystemClock
import android.text.InputFilter
import android.text.InputType
import android.view.Gravity
import android.view.HapticFeedbackConstants
import android.view.KeyEvent
import android.view.View
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.core.widget.doAfterTextChanged
import androidx.lifecycle.Lifecycle
import java.util.Locale

class QuizView(val activity: KryActivity, private val root: Stack, val game: Game) {
    val body = Stack(activity)
    private val vm = activity.vm
    private val p = activity.pal
    private val g = game
    private val a = activity
    private lateinit var badge: TextView
    private lateinit var subtitle: TextView
    private lateinit var progress: Track
    private lateinit var message: TextView
    private lateinit var mastery: MasteryRibbon
    private var lastMasterAt = -1000L
    private lateinit var star: Icon
    private lateinit var undo: Icon
    private lateinit var field: EditText
    private lateinit var action: TextView
    private lateinit var answerRow: Stack
    private lateinit var previewRow: Stack
    private lateinit var actions: Stack
    private lateinit var hint: Icon
    private lateinit var viewport: ScrollView
    internal val questionArea: View get() = viewport
    private var closed = false
    val compactLayout = a.short || a.o.compact || a.resources.configuration.screenHeightDp < 680
    private var sentence: TextView? = null
    private var gapOffset = 0
    private var naturalSize = 0f
    private val fit = Runnable { fitCloze() }
    fun resetSentence() {
        sentence = null
        a.ui.removeCallbacks(fit)
    }
    fun watchSentence(view: TextView, blank: Int) {
        sentence = view
        gapOffset = blank.coerceAtLeast(0)
        naturalSize = view.textSize
        view.addOnLayoutChangeListener { _,l,t,r,b,l0,t0,r0,b0 ->
            if (l != l0 || t != t0 || r != r0 || b != b0) scheduleFit()
        }
        scheduleFit()
    }
    private fun scheduleFit() {
        if (sentence != null && !closed) {
            a.ui.removeCallbacks(fit)
            a.ui.post(fit)
        }
    }
    /** Fit the available space, including the actual IME insets. Never shrink below
     * the readable minimum. At large font scales scroll to the blank or its hint. */
    private fun fitCloze() {
        val view = sentence ?: return
        if (closed || viewport.height <= 0 || view.width <= 0 || view.layout == null) return
        val other = (0 until body.childCount).map { body.getChildAt(it) }
            .filter { it !== view && it.visibility != View.GONE }.sumOf { it.measuredHeight }
        val available = viewport.height - body.paddingTop - body.paddingBottom - other
        val pen = android.text.TextPaint(view.paint)
        val max = naturalSize.toInt()
        var lo = minOf(max, a.sp(if (compactLayout) 13 else 15).toInt())
        var hi = max
        while (lo < hi) {
            val trial = (lo + hi + 1) / 2
            pen.textSize = trial.toFloat()
            val layout = android.text.StaticLayout.Builder.obtain(view.text,0,view.length(),pen,view.width)
                .setIncludePad(false).setLineSpacing(0f,view.lineSpacingMultiplier)
                .setBreakStrategy(view.breakStrategy).build()
            if (layout.height <= available) lo = trial else hi = trial - 1
        }
        if (kotlin.math.abs(view.textSize - lo) >= 1f) {
            view.setTextSize(android.util.TypedValue.COMPLEX_UNIT_PX,lo.toFloat())
            return
        }
        val layout = view.layout ?: return
        val line = layout.getLineForOffset(gapOffset.coerceAtMost(view.length()))
        val y = view.top + layout.getLineTop(line)
        val bottom = view.top + layout.getLineBottom(line)
        val scroll = when {
            g.position.hint == 2 -> body.height - viewport.height
            bottom > viewport.height -> y - (viewport.height - (bottom-y))/2
            else -> 0
        }
        viewport.scrollTo(0,scroll.coerceAtLeast(0))
    }
    private var binding = false
    private var lastEnter = -1000L
    private var lastWrong = -1000L
    private var lastKeyDown = -1L
    private val saveText = Runnable { if (enabled()) vm.checkpoint(false) }
    private val heartbeat = object : Runnable {
        override fun run() {
            if (closed) return
            if (enabled() && g.since != 0L) vm.checkpoint(false)
            a.ui.postDelayed(this,12000)
        }
    }
    private fun enabled() = !closed && vm.game === g && !g.position.done && g.run.ended == 0L &&
        !a.gameDialog && vm.fault == null && vm.busy == null

    fun start() {
        if (g.position.done || g.run.ended > 0L) { a.finishReport(g.run.id); return }
        val compact = compactLayout
        val outer = if (a.wide) ((a.resources.configuration.screenWidthDp - 740) / 2).coerceAtLeast(18) else if (a.small) 12 else 17
        root.keyHandler = { if (!a.gameDialog) hardware(it) else false }
        root.isFocusableInTouchMode = true
        root.pad(outer,if (compact) 0 else 4,outer, if (compact) 5 else 10)
        with(root) {
            row {
                icon(I.PAUSE,p.ink,20,44,"暂停并保存") { if (enabled()) a.pauseGame() }
                badge = label("",15,bold=true,weight=1f)
                undo = icon(I.UNDO,p.dim,20,43,"撤销上一步") { undo() }
                star = icon(I.STAR,p.ink,21,43,"收藏") { bookmark() }
                icon(I.DOTS,p.ink,23,43,"练习选项") { menu() }
            }
            gap(if (compact) 0 else 4)
            progress = track(p.ink,0f,4)
            gap(if (compact) 4 else 10)
            val status = add(FrameLayout(a))
            val ribbonHeight = a.dp(if (compact) 25 else 29)
            val detail = Stack(a, true).apply {
                minimumHeight = ribbonHeight
                subtitle = label("",13,p.dim,weight = 1f)
                message = label("",13,p.dim,bold=true)
                message.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
                message.maxWidth = a.dp(if (a.small) 160 else 215)
                message.gravity = Gravity.END
            }
            status.addView(detail, FrameLayout.LayoutParams(FULL, FIT))
            // MATCH_PARENT here can expand the wrapping row to the full height of the quiz.
            mastery = MasteryRibbon(a, detail)
            status.addView(mastery, FrameLayout.LayoutParams(FULL, ribbonHeight, Gravity.CENTER_VERTICAL))
            viewport = add(ScrollView(a).apply {
                isFillViewport = true
                addOnLayoutChangeListener { _,l,t,r,b,l0,t0,r0,b0 ->
                    if (l!=l0 || t!=t0 || r!=r0 || b!=b0) scheduleFit()
                }
                overScrollMode = View.OVER_SCROLL_IF_CONTENT_SCROLLS
                isSaveEnabled = false
                addView(body,FrameLayout.LayoutParams(FULL,FIT))
            }, weight = 1f)
            gap(if (compact) 5 else 7)
            previewRow = row {
                button("斩",false,weight = .27f) { master() }
                gap(10)
                button("记住了，继续",true,I.NEXT,1f) { enter() }
            }
            answerRow = row {
                field = entry("输入英文",weight = 1f)
                gap(9)
                action = label("提交",16,p.onInk,true,center=true).apply {
                    pad(16,10)
                    minimumHeight = a.dp(50)
                    minimumWidth = a.dp(76)
                    background = shape(p.ink,a.dp(15))
                    press(p.onInk,15) { enter() }
                }
            }
            actions = row {
                gravity = Gravity.CENTER
                hint = icon(I.HINT,p.dim,19,44,"提示") { reveal() }
                link("提示",weight = 1f) { reveal() }
                link("重听",weight = 1f) { listen() }
                link("跳过",weight = 1f) { move(Move.PASS) }
                link("斩",weight = 1f) { master() }
            }
        }
        field.apply {
            imeOptions = EditorInfo.IME_ACTION_DONE or EditorInfo.IME_FLAG_NO_EXTRACT_UI or
                EditorInfo.IME_FLAG_NO_FULLSCREEN or EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD or
                InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            imeHintLocales = android.os.LocaleList(Locale.US)
            typeface = Typeface.create("sans-serif-medium",Typeface.NORMAL)
            textSize = 20f
            isSingleLine = true
            importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            filters = arrayOf(InputFilter.LengthFilter(512), InputFilter { _, _, _, old, from, to ->
                if (!binding && g.position.feedback) old.subSequence(from,to) else null
            })
            setOnKeyListener { _, _, event -> hardware(event) }
            setOnEditorActionListener { _, id, event ->
                if (event != null) hardware(event)
                else if (id == EditorInfo.IME_ACTION_DONE || id == EditorInfo.IME_ACTION_NEXT ||
                    id == EditorInfo.IME_ACTION_GO || id == EditorInfo.IME_NULL || id == EditorInfo.IME_ACTION_SEND) {
                    enter()
                    true
                } else false
            }
            doAfterTextChanged {
                if (!binding && !closed && !g.position.feedback && !g.position.done) {
                    dismissMastery()
                    g.position = g.position.writing(it.toString())
                    cancelDraft()
                    a.ui.postDelayed(saveText,180)
                }
            }
        }
        g.tick()
        bind(true)
        a.ui.postDelayed(heartbeat,12000)
    }

    fun hardware(event: KeyEvent): Boolean {
        if (event.keyCode != KeyEvent.KEYCODE_ENTER && event.keyCode != KeyEvent.KEYCODE_NUMPAD_ENTER) return false
        if (event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0 && !event.isCanceled &&
            (event.downTime == 0L || event.downTime != lastKeyDown)) {
            lastKeyDown = event.downTime
            enter()
        }
        return true
    }

    /** The only submission path. Neither a single letter nor an empty edit is a skip command. */
    private fun enter() {
        if (!enabled()) return
        val now = SystemClock.uptimeMillis()
        val pos = g.position
        val preview = pos.card(g.deck).mode == Mode.SHOW
        if ((pos.feedback || preview || pos.draft.isBlank()) && now - lastEnter < 115) return
        if (pos.feedback && now - lastWrong < 235) return
        lastEnter = now
        when {
            pos.feedback -> move(Move.ACK)
            preview -> move(Move.NEXT)
            clean(pos.draft).isBlank() -> reveal()
            else -> move(Move.ANSWER)
        }
    }
    private fun reveal() {
        if (!enabled() || g.position.feedback) return
        dismissMastery()
        val card = g.position.card(g.deck)
        val next = g.position.reveal(a.o.initial,card.mode)
        if (next.hint == g.position.hint) { a.tip("请输入答案，或点「跳过」"); return }
        g.position = next
        paintQuestion(card,next)
        vm.checkpoint(false)
    }
    private fun listen() {
        if (!enabled()) return
        dismissMastery()
        val card = g.position.card(g.deck)
        if (card.mode == Mode.CLOZE && !g.position.feedback) {
            a.tip("例句填空可先查看提示")
            return
        }
        a.play(card.word.term)
    }
    private fun bind(first: Boolean = false) {
        if (!enabled()) return
        val pos = g.position
        val deck = g.deck
        val card = pos.card(deck)
        val preview = card.mode == Mode.SHOW
        val needKeyboard = !preview && (first || !field.hasFocus())
        val total = if (preview) deck.previews else deck.total
        val complete = if (preview) card.id else deck.total - pos.pending.size
        val count = if (preview) card.id + 1 else card.id - deck.previews + 1
        val label = if (pos.feedback) "订正" else card.mode.label
        badge.text = a.getString(R.string.quiz_title, label, count, total)
        badge.tint(if (pos.feedback) p.bad else p.ink)
        subtitle.text = when {
            preview -> "浏览新词"
            !pos.feedback && pos.attempted[card.id] -> "重练 · 剩余 ${pos.pending.size} 题"
            else -> "今日 ${g.earned.size} / ${a.o.goal} 词"
        }
        updateStar(card)
        undo.alpha = if (g.undoCount > 0) 1f else 0.34f
        progress.amount = complete.toFloat() / total.coerceAtLeast(1)
        progress.invalidate()
        message.animate().cancel()
        message.alpha = 1f
        message.background = null
        message.scaleY = 1f
        message.scaleX = 1f
        message.pad(0)
        subtitle.tint(if (g.earned.size >= a.o.goal && !preview) p.good else p.dim)
        when {
            pos.feedback -> {
                message.text = "×  需要订正"
                message.tint(p.bad)
                if (!compactLayout) {
                    message.background = shape(p.badBg,a.dp(14))
                    message.pad(11,3)
                }
            }
            g.burst != null -> {
                message.text = g.burst
                message.tint(p.good)
                message.alpha = .62f
                message.scaleX = if (g.goalJustMet) .82f else .94f
                message.scaleY = message.scaleX
                if (!compactLayout) {
                    message.background = shape(p.goodBg,a.dp(14))
                    message.pad(11,3)
                }
                message.animate().alpha(1f).scaleX(1f).scaleY(1f).setDuration(if (g.goalJustMet) 260 else 115).start()
                g.goalJustMet = false
                g.burst = null
            }
            else -> {
                message.text = if (pos.attempted[card.id]) "重新练习" else g.run.title
                message.tint(p.dim)
            }
        }
        previewRow.show(preview)
        answerRow.show(!preview)
        actions.show(!preview && !pos.feedback && !a.short)
        if (!preview) {
            binding = true
            val value = if (pos.feedback) "" else pos.draft
            if (field.text.toString() != value) {
                if (value.isEmpty()) field.text.clear() else field.setText(value)
                field.setSelection(field.length())
            }
            binding = false
            field.isCursorVisible = !pos.feedback
            val isLast = pos.pending.isEmpty()
            field.hint = if (pos.feedback) {
                if (isLast) "按回车查看结算" else if (pos.current == pos.pending.first()) "按回车重新作答" else "按回车继续"
            } else "输入英文"
            field.background = shape(p.panel,a.dp(15),if (pos.feedback) p.bad else p.stroke, a.dp(1))
            action.text = if (pos.feedback) if (isLast) "结算" else "继续" else "提交"
        } else {
            root.requestFocus()
            a.hideKeyboard()
        }
        paintQuestion(card,pos)
        viewport.scrollTo(0,0)
        if (needKeyboard) focusInput()
        val opt = a.o
        val upcoming = buildList {
            add(card.word.term)
            for (i in 0 until minOf(pos.pending.size,10)) add(deck.words[deck.tasks[pos.pending[i]].word].term)
        }
        if (!pos.feedback) a.masteryLayer.prepare(card.word.term)
        a.speech.prepare(upcoming,opt.british)
        if (!pos.feedback && (card.mode == Mode.LISTEN || preview && opt.autoPreview)) a.play(card.word.term)
    }
    fun focusInput() {
        if (!enabled() || !::field.isInitialized || g.position.card(g.deck).mode == Mode.SHOW) return
        field.requestFocus()
        field.post {
            if (enabled() && field.hasFocus() && !a.isFinishing && field.isShown) {
                val imm = a.getSystemService(InputMethodManager::class.java)
                imm.showSoftInput(field,InputMethodManager.SHOW_IMPLICIT)
            }
        }
    }
    private fun haptic(good: Boolean) {
        if (!a.o.haptic) return
        val type = if (android.os.Build.VERSION.SDK_INT >= 30) {
            if (good) HapticFeedbackConstants.CONFIRM else HapticFeedbackConstants.REJECT
        } else if (good) HapticFeedbackConstants.KEYBOARD_TAP else HapticFeedbackConstants.LONG_PRESS
        root.performHapticFeedback(type)
    }
    private fun move(mode: Move) {
        if (!enabled()) return
        if (g.position.feedback && mode != Move.ACK) return
        val pos = g.position
        val card = pos.card(g.deck)
        val options = a.o
        val rules = if (g.run.kind == Slot.FREE) options else options.copy(retry = Retry.TAIL)
        val delta = pos.apply(g.deck,mode,rules,a.data.aliases[card.word.id].orEmpty())
        val after = delta.after
        val now = System.currentTimeMillis()
        val time = g.collect(after.done)
        cancelDraft()
        g.position = after
        if (after.done) g.run = g.run.copy(ended = now)
        val event = Commit(delta,g.run,rules,now,time)
        vm.persist {
            val last = commit(event)
            if (last != null) g.lastMaster = last
        }
        a.speech.stop()
        vm.audioProblem = null
        if (delta.undoable) g.undoCount = minOf(5,g.undoCount + 1)
        if (delta.verdict != null) {
            haptic(delta.verdict.correct)
            if (delta.verdict.correct) {
                val day = dayAt(now).toEpochDay()
                if (day != g.day) { g.day = day; g.earned.clear() }
                g.streak++
                g.best = maxOf(g.streak,g.best)
                val new = g.earned.add(card.word.id)
                val reached = new && g.earned.size == options.goal
                g.goalJustMet = reached
                if (reached) vm.lastGoal = true
                g.burst = when {
                    reached -> "✓  今日目标达成！"
                    !delta.first -> "✓  订正成功"
                    g.streak >= 3 -> "✓  ${g.streak} 连对"
                    else -> "✓  上题正确"
                }
                if (options.soundOnCorrect && !after.done && after.card(g.deck).mode != Mode.LISTEN) a.play(card.word.term,1)
            } else {
                lastWrong = SystemClock.uptimeMillis()
                g.streak = 0
            }
        }
        dismissMastery()
        if (mode == Move.MASTER) {
            a.masteryLayer.play(card.word.term)
            haptic(true)
        }
        if (after.done) a.finishReport(g.run.id) else {
            bind()
            if (mode == Move.MASTER) mastery.celebrate(card.word.term)
        }
    }

    private fun updateStar(card: Card) {
        star.filled = a.data.clips[card.word.id].orEmpty().isNotEmpty()
        star.contentDescription = if (star.filled) "管理收藏" else "收藏"
        star.invalidate()
    }
    private fun bookmark() {
        if (!enabled()) return
        val card = g.position.card(g.deck)
        val id = card.word.id
        if (a.data.clips[id].orEmpty().isEmpty()) {
            val selected = setOf("star")
            vm.dashboard = a.data.copy(clips = a.data.clips + (id to selected))
            vm.persist { bookmark(id,selected) }
            updateStar(card)
            a.tip("已加入我的收藏")
        } else a.pickFolders(id) { updateStar(card) }
    }
    private fun master() {
        if (!enabled() || g.position.feedback) return
        val now = SystemClock.uptimeMillis()
        // Guard just the mastery button against a double tap. The next answer is immediately live.
        if (now - lastMasterAt < 280L) return
        lastMasterAt = now
        move(Move.MASTER)
    }
    private fun undo() {
        if (!enabled()) return
        if (g.undoCount <= 0) { a.tip("还没有可撤销的操作"); return }
        cancelDraft()
        a.speech.stop()
        val id = g.run.id
        vm.checkpoint(true)
        vm.work("正在撤销", {
            atomic {
                val wasMaster = dao.lastUndo(id)?.action == Move.MASTER.name
                undo(id)
                val restored = resume(id)
                Triple(restored, overview(), wasMaster)
            }
        }) { (restored, dashboard, wasMaster) ->
            vm.dashboard = dashboard
            vm.game = Game(restored)
            vm.lastGoal = false
            render()
            if (wasMaster) quiz?.restoreMastery() else {
                masteryLayer.dismiss()
                tip("已恢复上一步及原答案")
            }
        }
    }

    internal fun restoreMastery() {
        val word = g.position.card(g.deck).word.term
        a.masteryLayer.play(word, undo = true)
        mastery.celebrate(word, restored = true)
    }

    private fun dismissMastery() {
        mastery.clear()
        a.masteryLayer.dismiss()
    }
    fun problem(note: String) {
        if (!enabled() || g.position.feedback || g.position.card(g.deck).mode != Mode.LISTEN || body.findViewWithTag<View>("audioProblem") != null) return
        with(body) {
            gap(12)
            label(note,14,p.bad,center=true).tag = "audioProblem"
            if (!g.position.attempted[g.position.current]) {
                gap(8)
                button("这题改为拼写",false,I.KEY) { move(Move.SWITCH) }
            }
        }
    }
    private fun menu() {
        if (!enabled()) return
        dismissMastery()
        val pos = g.position
        val card = pos.card(g.deck)
        val choices = linkedMapOf<String,()->Unit>()
        choices["暂停并返回首页"] = { a.pauseGame() }
        if (g.run.kind == Slot.FREE) choices["练习设置"] = { a.pauseGame(editFree = true) }
        if (!pos.feedback && card.mode != Mode.SHOW) {
            choices["查看提示"] = { reveal() }
            choices["跳过本题"] = { move(Move.PASS) }
            choices["斩 · 已掌握"] = { master() }
            if (card.mode == Mode.LISTEN && !pos.attempted[card.id])
                choices["这题改为拼写"] = { move(Move.SWITCH) }
        }
        choices["选择收藏夹"] = { a.pickFolders(card.word.id) { updateStar(card) } }
        if (g.run.kind == Slot.FREE) choices["答错后 · ${a.o.retry.label}"] = {
            a.choose("下次答错后",Retry.entries.map { it.label }) {
                vm.options(a.o.copy(retry = Retry.entries[it]))
            }
        }
        choices["提前结算"] = {
            a.confirm("结束这轮练习？","仅统计实际作答过的题目，未答部分不计错。结算后仍可回看。","结算") { a.endGame() }
        }
        a.speech.stop()
        vm.checkpoint(true)
        a.gameDialog = true
        var selected = -1
        a.dialog().setTitle(g.run.title).setItems(choices.keys.toTypedArray()) { _, i -> selected = i }
            .setNegativeButton("继续练习",null).setOnDismissListener {
                a.gameDialog = false
                if (!closed && a.lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED)) {
                    g.tick()
                    if (selected >= 0) choices.values.elementAt(selected)() else focusInput()
                }
            }.show()
    }
    fun cancelDraft() { a.ui.removeCallbacks(saveText) }
    fun close() {
        mastery.clear()
        resetSentence()
        root.keyHandler = null
        closed = true
        cancelDraft()
        a.ui.removeCallbacks(heartbeat)
    }
}
