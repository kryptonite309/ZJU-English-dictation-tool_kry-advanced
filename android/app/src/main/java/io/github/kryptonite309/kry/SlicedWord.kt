package io.github.kryptonite309.kry

import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Typeface
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.sin
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive

/** Coordinates and blade times match the desktop timeline. Paths keep glyph counters intact. */
internal class SlicedWord(term: String) {
    class Cut(val at: Int, val x: Float, val y: Float, degrees: Int) {
        val u = cos(Math.toRadians(degrees.toDouble())).toFloat()
        val v = sin(Math.toRadians(degrees.toDouble())).toFloat()
        fun distance(x0: Float, y0: Float) = (y0 - y) * u - (x0 - x) * v
        fun halfPlane() = Path().apply {
            val a = u * 1600f
            val b = v * 1600f
            moveTo(x - a, y - b)
            lineTo(x + a, y + b)
            lineTo(x + a - b, y + b + a)
            lineTo(x - a - b, y - b + a)
            close()
        }
    }

    class Piece(val path: Path, val mask: Int) {
        val bounds = RectF().also { path.computeBounds(it, true) }
    }

    val full: Piece
    val width: Float
    val height: Float
    val cuts: Array<Cut>

    init {
        var word = term.trim().replace('\n', ' ').replace('\r', ' ')
        if (word.length > 108) word = word.take(if (word[106].isHighSurrogate()) 106 else 107) + "…"
        val middle = word.length / 2
        val split = if (word.length < 20) null else word.indices
            .filter { word[it] == ' ' && abs(it - middle) <= word.length / 4 }.minByOrNull { abs(it - middle) }
        val pen = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            typeface = Typeface.DEFAULT_BOLD
            textSize = 152f
            textAlign = Paint.Align.CENTER
        }
        val ink = Path()
        fun addLine(s: String, y: Float) {
            if (s.isEmpty()) return
            val path = Path()
            pen.getTextPath(s, 0, s.length, 0f, y, path)
            ink.addPath(path)
        }
        if (split == null) addLine(word, 0f)
        else {
            addLine(word.substring(0, split), 0f)
            addLine(word.substring(split + 1), 166f)
        }
        val box = RectF()
        ink.computeBounds(box, true)
        if (box.isEmpty) {
            addLine("✓", 0f)
            ink.computeBounds(box, true)
        }
        val scale = min(710f / box.width().coerceAtLeast(1f),
            (if (split == null) 108f else 142f) / box.height().coerceAtLeast(1f)).coerceAtMost(1.25f)
        ink.transform(Matrix().apply {
            setTranslate(-box.centerX(), -box.centerY())
            postScale(scale, scale)
        })
        full = Piece(ink, 0)
        width = full.bounds.width().coerceAtLeast(1f)
        height = full.bounds.height().coerceAtLeast(1f)
        cuts = arrayOf(
            Cut(62, -.12f * width, .01f * height, -21),
            Cut(130, .21f * width, -.06f * height, 56),
            Cut(181, -.28f * width, .05f * height, -62),
            Cut(223, .04f * width, .11f * height, 192),
            Cut(267, .34f * width, .04f * height, 124),
            Cut(304, -.38f * width, -.02f * height, 53),
            Cut(338, .05f * width, -.03f * height, -73),
            Cut(362, -.13f * width, -.05f * height, 65),
            Cut(384, .445f * width, -.05f * height, 39),
            Cut(403, -.447f * width, .02f * height, 142),
            Cut(459, .02f * width, -.04f * height, -4)
        )
    }

    /** Worker owns its copy of the outline. Publish only complete, immutable stages. */
    suspend fun slice(seed: Path): List<List<Piece>> {
        val stages = ArrayList<List<Piece>>(cuts.size + 1)
        stages.add(listOf(Piece(seed, 0)))
        for ((index, cut) in cuts.withIndex()) {
            currentCoroutineContext().ensureActive()
            val plane = cut.halfPlane()
            val next = ArrayList<Piece>()
            val bit = 1 shl index
            for (piece in stages.last()) {
                val box = piece.bounds
                val d = cut.distance(box.centerX(), box.centerY())
                val r = (abs(cut.v) * box.width() + abs(cut.u) * box.height()) * .5f
                when {
                    d <= -r -> next.add(piece)
                    d >= r -> next.add(Piece(piece.path, piece.mask or bit))
                    else -> {
                        val low = Path()
                        val high = Path()
                        if (!low.op(piece.path, plane, Path.Op.DIFFERENCE) ||
                            !high.op(piece.path, plane, Path.Op.INTERSECT) || low.isEmpty && high.isEmpty) {
                            // A malformed imported glyph must never disappear on a failed boolean operation.
                            next.add(if (d < 0) piece else Piece(piece.path, piece.mask or bit))
                        } else {
                            if (!low.isEmpty) next.add(Piece(low, piece.mask))
                            if (!high.isEmpty) next.add(Piece(high, piece.mask or bit))
                        }
                    }
                }
            }
            stages.add(next)
        }
        return stages
    }
}
