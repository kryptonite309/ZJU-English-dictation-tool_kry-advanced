package io.github.kryptonite309.kry

import android.graphics.Color
import android.graphics.Typeface
import android.text.InputFilter
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.*
import androidx.core.widget.doAfterTextChanged
import java.util.Locale

const val FULL = ViewGroup.LayoutParams.MATCH_PARENT
const val FIT = ViewGroup.LayoutParams.WRAP_CONTENT
fun View.pad(x: Int, y: Int = x) = setPadding(context.dp(x), context.dp(y), context.dp(x), context.dp(y))
fun View.pad(l: Int, t: Int, r: Int, b: Int) = setPadding(context.dp(l), context.dp(t), context.dp(r), context.dp(b))
fun View.show(yes: Boolean) { visibility = if (yes) View.VISIBLE else View.GONE }
fun TextView.strong() { typeface = Typeface.DEFAULT_BOLD }
fun TextView.medium() { typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL) }
fun TextView.tint(value: Int) { setTextColor(value) }
fun View.decoration() { importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO }
fun String.short(n: Int) = if (length > n) take(n - 1).trimEnd() + "…" else this

/** dp dimensions, weighted side-by-side columns, and content-height rows by default. */
class Stack(val a: KryActivity, val horizontal: Boolean = false) : LinearLayout(a) {
    val p get() = a.pal
    var keyHandler: ((android.view.KeyEvent) -> Boolean)? = null
    override fun dispatchKeyEvent(event: android.view.KeyEvent): Boolean =
        keyHandler?.invoke(event) == true || super.dispatchKeyEvent(event)
    init {
        orientation = if (horizontal) HORIZONTAL else VERTICAL
        if (horizontal) { gravity = Gravity.CENTER_VERTICAL; isBaselineAligned = false }
        clipChildren = true
    }
    private fun dim(n: Int) = if (n <= 0) n else a.dp(n)
    fun <T : View> add(view: T, w: Int = if (horizontal) FIT else FULL, h: Int = FIT, weight: Float = 0f): T {
        val width = if (weight > 0 && horizontal) 0 else dim(w)
        val height = if (weight > 0 && !horizontal) 0 else dim(h)
        addView(view, LayoutParams(width, height, weight))
        return view
    }
    fun gap(size: Int) = add(Space(a), if (horizontal) size else 1, if (horizontal) 1 else size)
    fun spring() = add(Space(a), 1, 1, 1f)
    fun box(weight: Float = 0f, init: Stack.() -> Unit = {}): Stack =
        add(Stack(a).apply(init), weight = weight)
    fun row(weight: Float = 0f, init: Stack.() -> Unit = {}): Stack =
        add(Stack(a, true).apply(init), weight = weight)
    fun label(value: CharSequence, size: Int = 15, ink: Int = p.ink, bold: Boolean = false,
              weight: Float = 0f, center: Boolean = false): TextView =
        add(TextView(a).apply {
            text = value
            textSize = size.toFloat()
            setTextColor(ink)
            includeFontPadding = false
            if (bold) strong()
            if (center) gravity = Gravity.CENTER
            setLineSpacing(0f, if (size >= 24) 1.06f else 1.14f)
        }, weight = weight)
    fun note(value: CharSequence, size: Int = 13, ink: Int = p.dim) = label(value, size, ink)
    fun heading(title: String, tail: String = "", click: (() -> Unit)? = null) {
        gap(20)
        row {
            minimumHeight = a.dp(34)
            label(title, 17, bold = true, weight = 1f)
            if (tail.isNotBlank()) {
                val right = label(tail, 13, p.dim)
                if (click != null) {
                    icon(I.RIGHT, p.dim, 16)
                    press(p.ink, 8, click)
                    minimumHeight = a.dp(44)
                    right.medium()
                }
            }
        }
        gap(7)
    }
    fun icon(type: I, ink: Int = p.ink, size: Int = 21, area: Int = size,
             title: String? = null, click: (() -> Unit)? = null) =
        add(Icon(a, type, ink, size).apply {
            if (title != null) contentDescription = title else decoration()
            if (click != null) press(ink, area / 2, click)
        }, area, area)
    fun card(padding: Int = 17, bg: Int = p.panel, radius: Int = 20, weight: Float = 0f, init: Stack.() -> Unit): Stack =
        box(weight) {
            background = shape(bg, a.dp(radius))
            pad(padding)
            init()
        }
    fun line(inset: Int = 0) {
        val rule = add(View(a).apply { setBackgroundColor(p.stroke) }, FULL, 1)
        (rule.layoutParams as LayoutParams).apply { height = 1; marginStart = a.dp(inset) }
    }
    fun item(title: CharSequence, desc: String = "", glyph: I? = null, value: String = "",
             ink: Int = p.ink, click: (() -> Unit)? = null): Stack = row {
        pad(16, 11, 13, 11)
        minimumHeight = a.dp(if (desc.isBlank()) 54 else 68)
        if (glyph != null) {
            icon(glyph, ink)
            gap(13)
        }
        box(1f) {
            label(title, 16, ink).medium()
            if (desc.isNotBlank()) { gap(4); note(desc) }
        }
        if (value.isNotBlank()) { gap(8); label(value, 14, p.dim).maxWidth = a.dp(136) }
        if (click != null) {
            gap(5)
            icon(I.RIGHT, p.subtle, 15)
            press(p.ink, 16, click)
        }
    }
    fun toggle(title: String, desc: String = "", checked: Boolean, change: (Boolean) -> Unit) = row {
        pad(16, 12)
        minimumHeight = a.dp(56)
        box(1f) {
            label(title, 16).medium()
            if (desc.isNotBlank()) { gap(4); note(desc) }
        }
        gap(10)
        val switch = add(Switch(a).apply {
            isChecked = checked
            contentDescription = title
            isClickable = false
            isFocusable = false
            val states = arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf())
            thumbTintList = android.content.res.ColorStateList(states, intArrayOf(p.ink,p.subtle))
            trackTintList = android.content.res.ColorStateList(states, intArrayOf(alpha(p.ink, 40),p.stroke))
        })
        press(p.ink, 12) { switch.toggle(); change(switch.isChecked) }
    }
    fun button(text: String, primary: Boolean = true, glyph: I? = null, weight: Float = 0f,
               ink: Int = if (primary) p.onInk else p.ink, bg: Int = if (primary) p.ink else p.quiet,
               height: Int = 50, onTap: () -> Unit): Stack = row(weight) {
        minimumHeight = a.dp(height)
        gravity = Gravity.CENTER
        background = shape(bg, a.dp(15))
        pad(12, 9)
        if (glyph != null) { icon(glyph, ink, 19); gap(7) }
        label(text, 15, ink, true, center = true)
        press(ink, 15, onTap)
    }
    fun link(text: String, ink: Int = p.dim, weight: Float = 0f, onTap: () -> Unit) =
        label(text, 14, ink, weight = weight, center = true).apply {
            minimumHeight = a.dp(44)
            pad(8, 6)
            medium()
            press(p.ink, 10, onTap)
        }
    fun pill(text: String, active: Boolean, weight: Float = 0f, onTap: () -> Unit) =
        label(text, 14, if (active) p.onInk else p.ink, bold = active, weight = weight, center = true).apply {
            background = shape(if (active) p.ink else p.panel, a.dp(13), if (active) null else p.stroke)
            minimumHeight = a.dp(43)
            pad(13, 8)
            isSelected = active
            press(if (active) p.onInk else p.ink, 13, onTap)
        }
    fun pills(labels: List<String>, selected: Int, onChoice: (Int) -> Unit) = row {
        labels.forEachIndexed { i, title ->
            if (i > 0) gap(7)
            pill(title, i == selected, 1f) { onChoice(i) }.pad(5, 8)
        }
    }
    fun rail(init: Stack.() -> Unit): HorizontalScrollView {
        val content = Stack(a, true).apply(init)
        return add(HorizontalScrollView(a).apply {
            isHorizontalScrollBarEnabled = false
            overScrollMode = OVER_SCROLL_NEVER
            addView(content, FrameLayout.LayoutParams(FIT, FIT))
            post {
                val selected = (0 until content.childCount).map { content.getChildAt(it) }.firstOrNull { it.isSelected }
                if (selected != null) scrollTo((selected.left - width / 4).coerceAtLeast(0),0)
            }
        })
    }
    fun entry(hintText: String, value: String = "", max: Int = 512, number: Boolean = false,
              lines: Int = 1, weight: Float = 0f, changed: ((String) -> Unit)? = null) =
        add(EditText(a).apply {
            setTextColor(p.ink)
            setHintTextColor(p.subtle)
            hint = hintText
            contentDescription = hintText
            textSize = 16f
            background = shape(p.panel, a.dp(14), p.stroke)
            pad(14, 10)
            minimumHeight = a.dp(50)
            if (lines == 1) {
                isSingleLine = true
                imeOptions = EditorInfo.IME_ACTION_DONE or EditorInfo.IME_FLAG_NO_EXTRACT_UI
            } else {
                setLines(lines)
                gravity = Gravity.START or Gravity.TOP
            }
            if (number) inputType = InputType.TYPE_CLASS_NUMBER
            filters = arrayOf(InputFilter.LengthFilter(max))
            setText(value)
            setSelection(text.length)
            isSaveEnabled = false
            if (changed != null) doAfterTextChanged { changed(it.toString()) }
        }, weight = weight)
    fun track(tint: Int, amount: Float, height: Int = 5) =
        add(Track(a, p.stroke, tint).also { it.amount = amount }, FULL, height)
    fun metrics(vararg items: Pair<String, String>) = row {
        items.forEach { (value, title) ->
            box(1f) {
                label(value, 21, bold = true, center = true)
                gap(5)
                label(title, 12, p.dim, center = true)
            }
        }
    }
}
fun clockText(ms: Long): String {
    val sec = ms / 1000
    return if (sec >= 3600L) "%d:%02d:%02d".format(Locale.ROOT,sec / 3600,sec / 60 % 60,sec % 60)
    else "%02d:%02d".format(Locale.ROOT,sec / 60,sec % 60)
}
fun durationText(ms: Long): String = when {
    ms < 60_000 -> "${ms / 1000} 秒"
    ms < 3600_000 -> "${ms / 60_000} 分"
    else -> "${ms / 3600_000} 时 ${ms / 60_000 % 60} 分"
}
