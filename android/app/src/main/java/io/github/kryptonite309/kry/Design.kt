package io.github.kryptonite309.kry

import android.content.Context
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.content.res.ColorStateList
import android.view.View
import androidx.core.graphics.PathParser
import androidx.core.graphics.toColorInt
import kotlin.math.roundToInt

fun Context.dp(px: Int) = (resources.displayMetrics.density * px).roundToInt()
fun Context.sp(px: Int) = android.util.TypedValue.applyDimension(android.util.TypedValue.COMPLEX_UNIT_SP,px.toFloat(),resources.displayMetrics)
fun color(hex: String) = "#$hex".toColorInt()
fun alpha(color: Int, opacity: Int): Int = (color and 0xffffff) or ((opacity * 255 / 100) shl 24)
fun shape(color: Int, radius: Int, border: Int? = null, size: Int = 1) = GradientDrawable().apply {
    setColor(color)
    cornerRadius = radius.toFloat()
    if (border != null) setStroke(size, border)
}
fun View.press(tint: Int, radius: Int = 0, click: () -> Unit) {
    foreground = RippleDrawable(ColorStateList.valueOf(alpha(tint, 13)), null, shape(Color.WHITE, context.dp(radius)))
    isFocusable = true
    isClickable = true
    setOnClickListener { click() }
}
class Palette(val dark: Boolean) {
    private fun swatch(day: String, night: String) = color(if (dark) night else day)
    val paper = swatch("F5F5F3", "101113")
    val panel = swatch("FFFFFF", "1C1D20")
    val ink = swatch("191A1E","F6F6F4")
    val dim = swatch("66696F", "B1B3BA")
    val subtle = swatch("73777D","999CA5")
    val stroke = swatch("E2E3E2","343539")
    val quiet = swatch("F0F1F0","292A2F")
    val good = swatch("08764C","77E1AD")
    val goodBg = swatch("E2F5EC","133A2C")
    val bad = swatch("B32532","FF9196")
    val badBg = swatch("FDECEF","421F26")
    val onInk = swatch("FFFFFF","18191C")
    val hero = swatch("1C1D21","242629")
    val heroText = color("FAFAF9")
    val softOnInk = color("C6C8CC")
    val mint = color("8FE6BD")
}

enum class I(val path: String) {
    HOME("M3,10 L12,3 L21,10 V20 Q21,21 20,21 H15 V14 H9 V21 H4 Q3,21 3,20Z"),
    BOOK("M12,6 Q8,3 2,4 V19 Q7,18 12,21 Q17,18 22,19 V4 Q16,3 12,6 V21"),
    CHART("M4,20 V12 H7 V20 Z M11,20 V4 H14 V20 Z M18,20 V8 H21 V20 Z"),
    GEAR("M10,2 H14 L15,5 L17,6 L20,5 L22,9 L20,11 V13 L22,15 L20,19 L17,18 L15,19 L14,22 H10 L9,19 L7,18 L4,19 L2,15 L4,13 V11 L2,9 L4,5 L7,6 L9,5 Z M15.3,12 A3.3,3.3 0,1,1 8.7,12 A3.3,3.3 0,1,1 15.3,12"),
    RIGHT("M9,5 L16,12 L9,19"),
    NEXT("M4,12 H20 M13,5 L20,12 L13,19"),
    BACK("M20,12 H4 M11,5 L4,12 L11,19"),
    PLUS("M5,12 H19 M12,5 V19"),
    ADD("M10,4 H5 Q3,4 3,6 V19 Q3,21 5,21 H17 Q19,21 19,19 V14 M17,2 V11 M12.5,6.5 H21.5 M7,12 H11 M7,16 H15"),
    HISTORY("M3,4 V10 H9 M3,10 A9,9 0,1,1 5,18 M12,7 V12 L16,14"),
    EDIT("M4,16 L17,3 L21,7 L8,20 L3,21 Z M14,6 L18,10 M13,21 H21"),
    RETRY("M20,4 V10 H14 M20,10 A8.5,8.5 0,1,0 19,17"),
    WRONG("M3,6 Q3,4 5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 Z M9,9 L15,15 M9,15 L15,9"),
    RANDOM("M3,6 H6 C10,6 14,18 18,18 H21 M3,18 H6 Q8,18 10,15 M14,9 Q16,6 18,6 H21 M18,3 L21,6 L18,9 M18,15 L21,18 L18,21"),
    CHECK("M4,12 L9,17 L20,6"),
    X("M6,6 L18,18 M6,18 L18,6"),
    DOTS("M5,12 h0.2 M12,12 h0.2 M19,12 h0.2"),
    AUDIO("M3,9 H7 L12,5 V19 L7,15 H3 Z M16,9 Q19,12 16,15 M19,6 Q25,12 19,18"),
    PAUSE("M8,5 V19 M16,5 V19"),
    PLAY("M7,4 L20,12 L7,20 Z"),
    SKIP("M4,5 L15,12 L4,19 Z M19,5 V19"),
    STAR("M12,2 L15,8.5 L22,9.5 L17,14.5 L18.2,21.5 L12,18 L5.8,21.5 L7,14.5 L2,9.5 L9,8.5Z"),
    HINT("M9,18 V16 C9,14 5,13 5,9 A7,7 0,1,1 19,9 C19,13 15,14 15,16 V18Z M10,21 H14 M12,17 V11"),
    UNDO("M9,5 L3,11 L9,17 M3,11 H14 Q21,11 21,19"),
    FOLDER("M3,5 Q3,4 4,4 H10 L13,7 H20 Q21,7 21,8 V19 Q21,20 20,20 H4 Q3,20 3,19Z"),
    IMPORT("M12,3 V15 M7,10 L12,15 L17,10 M4,15 V20 H20 V15"),
    EXPORT("M12,15 V3 M7,8 L12,3 L17,8 M4,15 V20 H20 V15"),
    SAVE("M4,4 H17 L21,8 V20 H3 V4Z M7,4 V10 H16 V4 M7,20 V14 H17 V20"),
    PALETTE("M3,5 H21 V19 H3 Z M4,17 L10,11 L14,15 L17,12 L21,16 M16,8 A1.3,1.3 0,1,1 13.4,8 A1.3,1.3 0,1,1 16,8"),
    TIME("M21,12 A9,9 0,1,1 3,12 A9,9 0,1,1 21,12 M12,6 V12 L16,15"),
    INFO("M21,12 A9,9 0,1,1 3,12 A9,9 0,1,1 21,12 M12,11 V16 M12,7 v0.3"),
    TARGET("M21,12 A9,9 0,1,1 3,12 A9,9 0,1,1 21,12 M16,12 A4,4 0,1,1 8,12 A4,4 0,1,1 16,12 M12,12 L21,3"),
    CALENDAR("M4,6 H20 V20 H4 Z M8,3 V8 M16,3 V8 M4,11 H20 M8,15 H10 M14,15 H16"),
    COPY("M8,8 H21 V21 H8Z M4,16 H3 V3 H16 V4"),
    UP("M5,11 L12,4 L19,11 M12,4 V20"),
    DOWN("M5,13 L12,20 L19,13 M12,20 V4"),
    LIST("M4,6 H5 M9,6 H20 M4,12 H5 M9,12 H20 M4,18 H5 M9,18 H20"),
    READ("M5,3 H15 L20,8 V21 H5 Z M15,3 V9 H20 M9,13 H16 M9,17 H14"),
    FIND("M16,10 A6,6 0,1,1 4,10 A6,6 0,1,1 16,10 M14.5,14.5 L21,21"),
    END("M5,4 V21 M5,5 C10,0 15,9 20,4 V14 C15,19 10,10 5,15"),
    KEY("M2,6 H22 V18 H2 Z M6,10 h0.1 M10,10 h0.1 M14,10 h0.1 M18,10 h0.1 M8,14 H16");
    val parsed: Path by lazy { PathParser.createPathFromPathData(path)!! }
}

class Icon(context: Context, var symbol: I, var tint: Int, val side: Int = 22, var filled: Boolean = false) : View(context) {
    private val pen = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val px = minOf(context.dp(side), width, height).toFloat()
        canvas.translate((width - px) / 2, (height - px) / 2)
        canvas.scale(px / 24, px / 24)
        pen.color = tint
        pen.style = if (filled) Paint.Style.FILL_AND_STROKE else Paint.Style.STROKE
        pen.strokeWidth = if (symbol == I.DOTS) 3.2f else 1.85f
        canvas.drawPath(symbol.parsed, pen)
    }
}

class Gauge(context: Context, private val progress: Float, private val tint: Int,
            private val bg: Int, private val finished: Boolean) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeWidth = context.dp(7).toFloat()
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
    }
    private val font = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        textSize = context.sp(18)
        typeface = Typeface.DEFAULT_BOLD
        color = tint
    }
    private val ring = RectF()
    override fun onDraw(canvas: Canvas) {
        val cx = width / 2f
        val cy = height / 2f
        val r = minOf(cx, cy) - paint.strokeWidth / 2 - 1
        paint.color = bg
        canvas.drawCircle(cx, cy, r, paint)
        paint.color = tint
        ring.set(cx - r, cy - r, cx + r, cy + r)
        if (progress > 0) canvas.drawArc(ring, -90f, 360f * progress.coerceAtMost(1f), false, paint)
        if (finished) {
            canvas.translate(cx - r / 2, cy - r / 2)
            canvas.scale(r / 24, r / 24)
            paint.strokeWidth = 2.5f
            canvas.drawPath(I.CHECK.parsed, paint)
        } else {
            val label = "${(progress * 100).toInt().coerceAtMost(99)}%"
            font.textSize = minOf(context.sp(18), r * 0.48f)
            canvas.drawText(label, cx, cy - (font.ascent() + font.descent()) / 2, font)
        }
    }
}

class Track(context: Context, val track: Int, val tint: Int) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    var amount = 0f
        set(value) { field = value.coerceIn(0f, 1f); invalidate() }
    override fun onDraw(canvas: Canvas) {
        val r = height / 2f
        paint.color = track
        canvas.drawRoundRect(0f, 0f, width.toFloat(), height.toFloat(), r, r, paint)
        if (amount > 0) {
            paint.color = tint
            canvas.drawRoundRect(0f, 0f, (width * amount).coerceAtLeast(r * 2), height.toFloat(), r, r, paint)
        }
    }
}
