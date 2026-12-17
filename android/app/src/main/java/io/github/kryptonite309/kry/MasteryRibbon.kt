package io.github.kryptonite309.kry

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Typeface
import android.text.TextPaint
import android.text.TextUtils
import android.view.View
import androidx.core.graphics.withRotation
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.sin

/** Inline status only. A slash never takes focus, reflows the question or waits for the next word. */
class MasteryRibbon(private val a: Context, private val underlay: View? = null) : View(a) {
    private val gold = Color.rgb(255, 213, 113)
    private val ink = Color.rgb(32, 29, 24)
    private val panel = Color.rgb(39, 35, 29)
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG).apply { strokeCap = Paint.Cap.ROUND }
    private val type = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Typeface.DEFAULT_BOLD }
    private val blade = Path()
    private val finish = Runnable { clear() }
    private var motion: ValueAnimator? = null
    private var progress = 1f
    private var term = ""
    private var visibleTerm = ""
    private var persist = false
    private var pending = false

    init {
        isClickable = false
        isFocusable = false
        isSaveEnabled = false
        accessibilityLiveRegion = ACCESSIBILITY_LIVE_REGION_POLITE
        visibility = INVISIBLE
    }

    fun celebrate(word: String, persistent: Boolean = false) {
        clear()
        term = word
        persist = persistent
        contentDescription = "已掌握 $word"
        underlay?.visibility = INVISIBLE
        visibility = VISIBLE
        alpha = 1f
        pending = true
        if (isAttachedToWindow && width > 0 && height > 0) start()
    }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        super.onLayout(changed,l,t,r,b)
        if (pending && width > 0 && height > 0) start() else if (changed) measureTerm()
    }

    private fun measureTerm() {
        type.textSize = min(height * .52f, a.dp(15).toFloat())
        visibleTerm = TextUtils.ellipsize(term, type, (width - height * 6.5f).coerceAtLeast(0f),
            TextUtils.TruncateAt.END).toString()
    }

    private fun start() {
        pending = false
        measureTerm()
        if (ValueAnimator.areAnimatorsEnabled()) {
            progress = 0f
            motion = ValueAnimator.ofFloat(0f,1f).apply {
                duration = 640L
                interpolator = null
                addUpdateListener { progress = it.animatedFraction; invalidate() }
                start()
            }
        } else progress = 1f
        if (!persist) postDelayed(finish, 1250L)
        invalidate()
    }

    fun clear() {
        removeCallbacks(finish)
        motion?.cancel()
        motion = null
        pending = false
        underlay?.visibility = VISIBLE
        visibility = INVISIBLE
    }

    override fun onDetachedFromWindow() {
        clear()
        super.onDetachedFromWindow()
    }

    override fun onDraw(c: Canvas) {
        val h = height.toFloat()
        val w = width.toFloat()
        if (h <= 0 || w <= 0) return
        val t = progress
        val strike = (t / .34f).coerceAtMost(1f)
        val burst = ((t - .09f) / .91f).coerceIn(0f,1f)
        val pop = sin(min(t * 2.4f,1f) * Math.PI).toFloat()
        val cx = h * .72f
        val cy = h / 2f
        val r = h * (.365f + .055f * pop)
        brush.color = panel
        c.drawRoundRect(0f,0f,w,h,cy,cy,brush)
        type.color = gold
        val line = cy - (type.ascent() + type.descent()) / 2
        c.drawText("已掌握",h * 1.46f,line,type)
        val sep = h * 1.46f + type.measureText("已掌握") + h * .46f
        brush.color = alpha(gold,42)
        brush.strokeWidth = a.dp(1).toFloat()
        c.drawLine(sep,h * .29f,sep,h * .71f,brush)
        type.color = Color.WHITE
        c.drawText(visibleTerm,sep + h * .46f,line,type)

        c.withRotation(-14f + pop * 12f,cx,cy) {
            brush.color = gold
            drawRoundRect(cx-r,cy-r,cx+r,cy+r,r*.48f,r*.48f,brush)
            type.color = ink
            drawText("斩",cx - type.measureText("斩") * .5f,line,type)
        }
        if (strike < 1f) {
            val x = -h + (w + 2 * h) * (1f - (1f - strike) * (1f - strike))
            blade.rewind()
            blade.moveTo(x - h * 1.5f,h)
            blade.lineTo(x,0f)
            blade.lineTo(x + h * .56f,0f)
            blade.lineTo(x - h * 1.16f,h)
            blade.close()
            brush.color = alpha(gold,56)
            c.drawPath(blade,brush)
            brush.color = Color.WHITE
            brush.strokeWidth = h * .055f
            c.drawLine(x - h * 1.16f,h,x + .56f*h,0f,brush)
        }
        val end = w - h * 1.02f
        if (burst > 0f && burst < 1f) {
            val radius = h * (.21f + .48f * (1f - (1f-burst)*(1f-burst)))
            for (i in 0 until 10) {
                val angle = i * Math.PI / 5
                val x = cos(angle).toFloat()
                val y = sin(angle).toFloat()
                val span = h * (.17f + .12f * (i%2)) * (1f - burst)
                brush.color = alpha(if (i%3==0) Color.WHITE else gold,((1f-burst)*100).toInt())
                brush.strokeWidth = h * .064f
                c.drawLine(end+x*radius*1.7f,cy+y*radius*.78f,
                    end+x*(radius+span)*1.7f,cy+y*(radius+span)*.78f,brush)
            }
        }
        val size = h * (.22f + pop * .06f)
        brush.color = gold
        brush.strokeWidth = h * .078f
        c.drawLine(end-size,cy,end-size*.35f,cy+size*.58f,brush)
        c.drawLine(end-size*.35f,cy+size*.58f,end+size,cy-size*.65f,brush)
    }
}
