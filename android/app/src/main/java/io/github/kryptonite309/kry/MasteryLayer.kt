package io.github.kryptonite309.kry

import android.animation.Animator
import android.animation.AnimatorListenerAdapter
import android.animation.ValueAnimator
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Shader
import android.view.View
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/**
 * One non-interactive sibling of the whole activity surface. It survives the
 * transition to the report and the rebuild of the input row after undo.
 * Positions come from the question viewport, including keyboard insets.
 */
internal class MasteryLayer(private val owner: KryActivity) : View(owner) {
    companion object {
        const val END = 970
        private const val LAUNCH = 492
        private val frost = Color.rgb(245,250,255)
        private val edge = Color.rgb(147,217,255)
        private val shade = Color.rgb(3,6,12)
    }

    private class Scene(val term: String, val word: SlicedWord) {
        var task: Job? = null
        var stages: List<List<SlicedWord.Piece>>? = null
    }

    private val cache = ArrayList<Scene>(2)
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG)
    private val streak = Path()
    private val glint = LinearGradient(-55f,0f,55f,24f,
        intArrayOf(0x0093d9ff,edge,0x0093d9ff),null,Shader.TileMode.CLAMP)
    private val shift = Matrix()
    private val anchor = IntArray(2)
    private val local = IntArray(2)
    private val offsetsX = FloatArray(11)
    private val offsetsY = FloatArray(11)
    private var scene: Scene? = null
    private var animator: ValueAnimator? = null
    private var elapsed = 0f
    private var durationMs = 0
    private var origin = -1f
    internal var displayed = 0f
        private set
    internal val restoring get() = scene != null && origin >= 0f

    init {
        visibility = INVISIBLE
        importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO
        isClickable = false
        isFocusable = false
        isSaveEnabled = false
    }

    // Keep only the playing/previous word and the next question. Cancel work
    // for skipped questions instead of building a queue behind a fast typist.
    private fun geometry(term: String): Scene {
        val hit = cache.indexOfFirst { it.term == term }
        if (hit >= 0) return cache.removeAt(hit).also { cache.add(it) }
        if (cache.size == 2) cache.removeAt(if (cache[0] === scene) 1 else 0).task?.cancel()
        val item = Scene(term, SlicedWord(term))
        cache.add(item)
        val seed = Path(item.word.full.path)
        item.task = owner.lifecycleScope.launch {
            try {
                item.stages = withContext(Dispatchers.Default) { item.word.slice(seed) }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: RuntimeException) {
                // If a font cannot be split the intact outline remains available.
            }
        }
        return item
    }

    fun prepare(term: String) {
        if (ValueAnimator.areAnimatorsEnabled()) geometry(term)
    }

    fun play(term: String, undo: Boolean = false) {
        val from = if (!undo) -1f else if (!restoring && scene?.term == term) displayed else END.toFloat()
        dismiss()
        if (!ValueAnimator.areAnimatorsEnabled()) return
        scene = geometry(term)
        origin = from
        elapsed = 0f
        displayed = max(0f, from)
        durationMs = if (undo) (from * 2f / 3f).toInt() + 245 else END
        visibility = VISIBLE
        val motion = ValueAnimator.ofFloat(0f,1f)
        animator = motion
        motion.duration = durationMs.toLong()
        motion.interpolator = null
        motion.addUpdateListener {
            elapsed = it.animatedFraction * durationMs
            invalidate()
        }
        motion.addListener(object : AnimatorListenerAdapter() {
            override fun onAnimationEnd(animation: Animator) {
                if (animation === animator) dismiss()
            }
        })
        motion.start()
        invalidate()
    }

    fun dismiss() {
        val old = animator
        animator = null
        old?.removeAllUpdateListeners()
        old?.removeAllListeners()
        old?.cancel()
        scene = null
        visibility = INVISIBLE
    }

    fun reset() {
        dismiss()
        cache.forEach { it.task?.cancel() }
        cache.clear()
    }

    override fun onDetachedFromWindow() {
        reset()
        super.onDetachedFromWindow()
    }

    override fun onDraw(canvas: Canvas) {
        val item = scene ?: return
        val target = owner.quiz?.questionArea ?: owner.scroller ?: return
        if (!target.isShown || target.width < 1 || target.height < 1) return
        target.getLocationInWindow(anchor)
        getLocationInWindow(local)
        val left = (anchor[0] - local[0]).toFloat()
        val top = (anchor[1] - local[1]).toFloat()
        val w = target.width.toFloat()
        val h = target.height.toFloat()
        val saved = canvas.save()
        canvas.clipRect(left,top,left+w,top+h)
        canvas.translate(left + w*.5f, top + h*.5f)
        val time = if (restoring) max(0f, origin - 1.5f * elapsed) else elapsed
        displayed = time
        val opacity = if (restoring) unit((durationMs - elapsed) / 115f) else 1f
        val veil = max(if (origin == END.toFloat()) .10f else 0f, 1f - unit((time - LAUNCH)/395f))
        paint(shade, veil * opacity)
        val corner = owner.dp(14).toFloat()
        canvas.drawRoundRect(-w/2,-h/2,w/2,h/2,corner,corner,brush)
        val focus = if (restoring) 1f else 1f - .075f * (1f - ease(time/64f))
        val scale = min(w/895f,h/251f) * focus
        canvas.scale(scale,scale)
        drawPieces(canvas,item,time,opacity)
        val cuts = item.word.cuts
        for (i in cuts.indices) blade(canvas,cuts[i],time,i == cuts.lastIndex,w/scale)
        if (time >= LAUNCH) filings(canvas,time)
        if (restoring && time == 0f) {
            val ms = elapsed - origin * 2f / 3f
            if (ms < 168f) {
                shift.setTranslate((ms / 168f - .5f) * (item.word.width + 140f),0f)
                glint.setLocalMatrix(shift)
                brush.shader = glint
                brush.alpha = (215f * opacity).toInt()
                canvas.drawPath(item.word.full.path,brush)
                brush.shader = null
            }
        }
        canvas.restoreToCount(saved)
    }

    private fun drawPieces(canvas: Canvas, item: Scene, time: Float, opacity: Float) {
        val word = item.word
        val stages = item.stages
        val flight = unit((time - LAUNCH) / (END - LAUNCH))
        var count = 0
        while (count < word.cuts.size && time >= word.cuts[count].at) {
            val cut = word.cuts[count]
            val amount = ease((time - cut.at) / 63f)
            val gap = if (count == word.cuts.lastIndex) 5f else 1.9f
            offsetsX[count] = amount * (cut.u * 2.8f - cut.v * gap)
            offsetsY[count] = amount * (cut.v * 2.8f + cut.u * gap)
            count++
        }
        if (stages == null || count == 0) {
            paint(frost, opacity * (1f - flight))
            canvas.drawPath(word.full.path, brush)
            return
        }
        val pieces = stages[count]
        for (i in pieces.indices) {
            val piece = pieces[i]
            var dx = 0f
            var dy = 0f
            for (j in 0 until count) {
                val sign = if ((piece.mask and (1 shl j)) == 0) -1f else 1f
                dx += sign * offsetsX[j]
                dy += sign * offsetsY[j]
            }
            var angle = 0f
            var strength = opacity
            val x = piece.bounds.centerX()
            val y = piece.bounds.centerY()
            if (flight > 0f) {
                val seed = i + piece.mask * 31 + 1
                dx += (324f*x/word.width + 147f*noise(seed)) * flight
                dy += (226f*y/word.height + 120f*noise(seed+7) - 72f + 152f*flight) * flight
                angle = 214f * noise(seed+53) * flight
                val fade = unit((1f-flight)/(.63f+.20f*noise(seed+13)))
                strength *= max(if (origin == END.toFloat()) .32f else 0f, fade*fade)
            }
            if (strength * 255f < 1f) continue
            val saved = canvas.save()
            canvas.translate(dx,dy)
            if (angle != 0f) canvas.rotate(angle,x,y)
            paint(frost,strength)
            canvas.drawPath(piece.path,brush)
            canvas.restoreToCount(saved)
        }
    }

    private fun blade(c: Canvas, cut: SlicedWord.Cut, time: Float, last: Boolean, width: Float) {
        val dt = time - cut.at
        val life = if (last) 162f else 116f
        if (dt < -22f || dt > life) return
        val power = unit(1f - max(0f,dt)/life)
        val reach = min(width * .83f, 285f + 332f * abs(cut.u))
        val radius = min(238f,reach) * unit((dt + 22f) / 69f)
        val start = if (restoring) -radius else -reach + .38f * reach * ease((dt-28f)/life)
        val end = if (restoring) radius else reach * (2f * unit((dt+22f)/44f)-1f)
        if (end - start < 1f) return
        val weight = (if (restoring) 1.25f else if (last) 4.5f else 2.5f) * power
        val half = (end-start)*.5f
        val mid = (start+end)*.5f
        for (i in 3 downTo 0) {
            val thickness = weight * (1f + i*i*.84f)
            paint(if (i==0) Color.WHITE else edge, if (i==0) power else power*.57f/(i*i))
            val x = cut.x + cut.u*mid
            val y = cut.y + cut.v*mid
            streak.rewind()
            streak.moveTo(x-half*cut.u,y-half*cut.v)
            streak.lineTo(x-thickness*cut.v,y+thickness*cut.u)
            streak.lineTo(x+half*cut.u,y+half*cut.v)
            streak.lineTo(x+thickness*cut.v,y-thickness*cut.u)
            streak.close()
            c.drawPath(streak,brush)
        }
    }

    private fun filings(canvas: Canvas, time: Float) {
        val t = unit((time-LAUNCH)/428f)
        if (t >= 1f) return
        paint(edge,(1f-t)*.92f)
        brush.strokeWidth = 1.6f
        val word = scene?.word ?: return
        for (i in 0 until 40) {
            val ox = word.width*.47f*noise(i+19)
            val oy = word.height*.39f*noise(i+2)
            val dx = 120f*noise(i+9) + ox*.73f
            val dy = 160f*noise(i+82) + oy - 31f
            val x = ox + dx*t
            val y = oy + (dy+78f*t)*t
            val length = .03f*(1f-t)
            canvas.drawLine(x,y,x+dx*length,y+dy*length,brush)
        }
    }

    private fun paint(color: Int, opacity: Float) {
        brush.color = color
        brush.alpha = (unit(opacity)*255f).toInt()
    }
    private fun unit(t: Float) = t.coerceIn(0f,1f)
    private fun ease(t: Float): Float {
        val x = 1f - unit(t)
        return 1f - x*x*x
    }
    private fun noise(seed: Int): Float {
        var x = seed * -1640531535
        x = x xor (x ushr 16)
        x *= -2048144789
        return (x ushr 16)/32767.5f - 1f
    }
}
