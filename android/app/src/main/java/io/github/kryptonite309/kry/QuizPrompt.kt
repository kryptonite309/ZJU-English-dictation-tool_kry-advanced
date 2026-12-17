package io.github.kryptonite309.kry

import android.graphics.Typeface
import android.text.Spannable
import android.text.SpannableString
import android.text.style.ForegroundColorSpan
import android.text.style.StyleSpan
import android.view.Gravity
import android.widget.TextView

fun emphasis(text: String, begin: Int, stop: Int, tint: Int) = SpannableString(text).apply {
    val from = begin.coerceIn(0,length)
    val to = stop.coerceIn(from,length)
    if (from < to) {
        setSpan(ForegroundColorSpan(tint),from,to, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        setSpan(StyleSpan(Typeface.BOLD),from,to,Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
    }
}

/** Shrink only if a single long token would otherwise break across lines. */
fun TextView.fitTerm(): TextView = apply {
    val longest = text.toString().split(' ').maxOfOrNull { paint.measureText(it) } ?: 0f
    if (longest > 0f) {
        val requested = textSize
        addOnLayoutChangeListener { _,l,_,r,_,_,_,_,_ ->
            val available = r - l - compoundPaddingLeft - compoundPaddingRight
            if (available > 0) {
                val desired = minOf(requested, maxOf(context.sp(15),requested * (available-2) / longest))
                if (kotlin.math.abs(desired - textSize) > .5f) {
                    post { setTextSize(android.util.TypedValue.COMPLEX_UNIT_PX,desired) }
                }
            }
        }
    }
}

fun markedSentence(raw: String, tint: Int) = SpannableString(Clozes.plain(raw)).apply {
    val text = toString()
    var cursor = 0
    for (mark in Regex("\\[\\[(.*?)]]").findAll(raw)) {
        val word = mark.groupValues[1]
        val start = text.indexOf(word, cursor)
        if (start >= 0) {
            setSpan(StyleSpan(Typeface.BOLD), start, start + word.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
            setSpan(ForegroundColorSpan(tint),start,start + word.length,Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
            cursor = start + word.length
        }
    }
}

fun Stack.wordDefinition(word: Word, full: Boolean = false) {
    if (word.pos.isNotBlank()) { label(word.pos,15,p.dim); gap(6) }
    label(word.gloss,20, bold = true)
    if (full && word.meaning != word.gloss) {
        val gloss = word.meaning.lines().map { it.takeWhile { c -> c !in '\u3400'..'\u9fff' }.trim() }
            .filter { it.isNotBlank() }.distinct().joinToString("\n")
        if (gloss.isNotBlank()) { gap(7); label(gloss,15,p.dim) }
    }
    if (word.raw.isNotBlank()) {
        gap(15)
        line()
        word.raw.split('；').filter { it.isNotBlank() }.forEach { example ->
            gap(11)
            label(markedSentence(example.trim().removePrefix("e.g. "),p.ink),16,p.dim).setLineSpacing(0f,1.24f)
        }
    }
}

fun Stack.correction(card: Card, input: String, target: String, difference: Difference, compact: Boolean = false,
                     detail: Boolean = true) {
    val d = difference
    label("正确答案",13,p.good,true)
    gap(3)
    label(emphasis(target,d.from,d.endExpected,p.good), if (compact) 21 else 26, bold = true)
    gap(10)
    label("你的答案",13,p.bad,true)
    gap(3)
    label(emphasis(input,d.from,d.endInput,p.bad),19)
    if (!detail) return
    gap(11)
    label("${d.kind} · ${d.tip}",14,p.dim)
    if (card.mode == Mode.CLOZE && card.prompt.contains("________")) {
        gap(12)
        val sentence = card.prompt.removePrefix("e.g. ")
        val start = sentence.indexOf("________")
        label(emphasis(sentence.replaceFirst("________",target),start,start + target.length,p.good),16)
    }
}

/** Only replace the prompt. The system input connection, bottom row and progress bar stay mounted. */
fun QuizView.paintQuestion(card: Card, position: Position) = with(body) {
    val compact = compactLayout
    resetSentence()
    val wide = a.wide && !a.landscape
    val word = card.word
    val size = (a.o.textScale * (if (compact) 21 else if (wide) 29 else 25)) / 100
    removeAllViews()
    gravity = Gravity.CENTER_VERTICAL
    pad(if (compact) 0 else 2, if (compact) 3 else 14)
    if (position.feedback) {
        val aliases = a.data.aliases[word.id].orEmpty()
        val target = card.sample?.answer ?: Coach.nearest(word.term,position.draft,a.o,aliases)
        val diff = Coach.compare(position.draft,target,card)
        fun Stack.reference() {
            row {
                label(word.term,19,bold = true, weight = 1f).fitTerm()
                icon(I.AUDIO,area=44,title="朗读正确词条") { a.play(word.term,1) }
            }
            label(word.gloss,15,p.dim)
            if (card.sample == null && word.raw.isNotBlank()) {
                gap(9)
                label(markedSentence(word.raw.substringBefore('；').removePrefix("e.g. "),p.ink),15,p.dim)
            }
        }
        if (a.wide && a.landscape) {
            row {
                gravity = Gravity.TOP
                card(12,weight=1f) { correction(card,position.draft,target,diff,true,detail = false) }
                gap(10)
                card(12,weight=1f) {
                    label("${diff.kind} · ${diff.tip}",14,p.dim)
                    gap(9)
                    if (card.mode == Mode.CLOZE) {
                        label(card.prompt.removePrefix("e.g. ").replace("________",target),15)
                        gap(5)
                    }
                    reference()
                }
            }
        } else card(if (compact) 13 else 17, p.panel) {
            correction(card,position.draft,target,diff,compact)
            gap(14)
            line()
            gap(11)
            reference()
        }
    } else when (card.mode) {
        Mode.SHOW -> card(if (compact) 14 else 20) {
            row {
                label(word.term, size + 5, bold=true,weight=1f).fitTerm()
                gap(9)
                icon(I.AUDIO,area=48,title="朗读单词") { a.play(word.term,1) }
            }
            gap(9)
            wordDefinition(word,true)
        }
        Mode.SPELL -> {
            if (word.pos.isNotBlank()) {
                label(word.pos,15,p.dim,center = true)
                gap(9)
            }
            label(word.gloss, if (word.gloss.length > 30) (size * .83f).toInt() else size, bold=true,center=true)
                .setLineSpacing(0f,1.2f)
            gap(13)
            if (position.hint > 0) {
                val letters = word.term.firstOrNull { it.isLetter() }
                label("首字母  ${letters ?: word.term.take(1)}",17,p.dim,true,center=true)
            } else label(if (word.phrase) "写出对应的英文词组" else "写出对应的英文单词",14,p.dim,center=true)
        }
        Mode.CLOZE -> {
            val sentence = card.prompt.removePrefix("e.g. ")
            val offset = sentence.indexOf("________")
            val step = position.hint
            val clue = if (step == 1 || step == 2 && a.o.initial) card.answer.take(1) + "______" else "________"
            val sentenceView = label(emphasis(sentence.replaceFirst("________",clue),offset,offset + clue.length,p.ink),
                when { sentence.length > 165 -> size * 72 / 100; sentence.length > 95 -> size * 80 / 100; else -> size },
                p.ink).apply {
                setLineSpacing(0f,if (compact) 1.1f else 1.22f)
                medium()
                hyphenationFrequency = android.text.Layout.HYPHENATION_FREQUENCY_NONE
            }
            if (step == 2) {
                gap(if (compact) 6 else 12)
                label(word.gloss,if (compact) 14 else 16,p.dim)
            } else if (!compact) {
                gap(12)
                note(if (step == 0 && a.o.initial) "空按回车 · 提示首字母" else "空按回车 · 查看中文")
            }
            watchSentence(sentenceView,offset)
        }
        Mode.LISTEN -> {
            val button = icon(I.AUDIO,p.onInk,if (compact) 30 else 37,if (compact) 61 else 84,"重新播放") {
                a.play(word.term)
            }
            button.background = shape(p.ink,a.dp(48))
            (button.layoutParams as android.widget.LinearLayout.LayoutParams).gravity = Gravity.CENTER_HORIZONTAL
            gap(13)
            if (position.hint == 0) label("轻点重听 · 写下听到的英文",15,p.dim,center=true)
            else label(word.gloss,17,p.ink,true,center=true)
            if (a.vm.audioProblem != null) problem(a.vm.audioProblem!!)
        }
    }
}
