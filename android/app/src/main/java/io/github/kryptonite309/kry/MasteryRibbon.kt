package io.github.kryptonite309.kry

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.text.TextPaint
import android.text.TextUtils
import android.view.View
import kotlin.math.min

/** A compact, accessible status also works when system animations are disabled. */
class MasteryRibbon(private val a: Context, private val underlay: View? = null) : View(a) {
    private val pen = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Typeface.DEFAULT_BOLD }
    private val finish = Runnable { clear() }
    private var label = ""
    private var line = ""
    private var restored = false

    init {
        isClickable = false
        isFocusable = false
        isSaveEnabled = false
        accessibilityLiveRegion = ACCESSIBILITY_LIVE_REGION_POLITE
        visibility = INVISIBLE
    }

    fun celebrate(word: String, persistent: Boolean = false, restored: Boolean = false) {
        removeCallbacks(finish)
        this.restored = restored
        val state = if (restored) "已还原" else "已掌握"
        contentDescription = "$state $word"
        label = "$state   ·   $word"
        underlay?.visibility = INVISIBLE
        visibility = VISIBLE
        measureTerm()
        if (!persistent) postDelayed(finish, 1100)
        invalidate()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        measureTerm()
    }

    private fun measureTerm() {
        if (width <= 0 || height <= 0) return
        pen.textSize = min(height * .50f, a.dp(15).toFloat())
        line = TextUtils.ellipsize(label,pen,(width-height*1.3f).coerceAtLeast(0f),TextUtils.TruncateAt.END).toString()
    }

    fun clear() {
        removeCallbacks(finish)
        if (visibility == INVISIBLE) return
        underlay?.visibility = VISIBLE
        visibility = INVISIBLE
    }

    override fun onDetachedFromWindow() {
        clear()
        super.onDetachedFromWindow()
    }

    override fun onDraw(c: Canvas) {
        val h = height.toFloat()
        pen.color = Color.rgb(13,19,28)
        c.drawRoundRect(0f,0f,width.toFloat(),h,h*.36f,h*.36f,pen)
        pen.color = Color.rgb(155,220,255)
        if (restored) c.drawCircle(h*.41f,h*.5f,h*.085f,pen)
        else {
            pen.strokeWidth = h*.079f
            c.drawLine(h*.29f,h*.70f,h*.54f,h*.30f,pen)
        }
        pen.color = Color.WHITE
        c.drawText(line,h*.78f,(h-pen.ascent()-pen.descent())/2f,pen)
    }
}
