package io.github.kryptonite309.kry

import org.json.JSONArray
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.InputStream
import java.util.BitSet
import java.util.zip.GZIPInputStream
import java.util.zip.GZIPOutputStream

/** A preview does not count as an answer. Any other requested question already covers the word. */
internal fun List<Mode>.clozeOnly() = Mode.CLOZE in this && none { it == Mode.LISTEN || it == Mode.SPELL }

/** Stable IDs index a frozen deck. A retried blank always has the same sentence and first-attempt ID. */
data class Task(val word: Int, val mode: Mode, val sample: Int = -1)
data class Card(val id: Int, val word: Word, val mode: Mode, val sample: Cloze?) {
    val answer get() = sample?.answer ?: word.term
    val prompt get() = sample?.prompt.orEmpty()
}
data class Deck(val words: List<Word>, val tasks: List<Task>, val previews: Int) {
    val total get() = tasks.size - previews
    val ids = words.map { it.id }
    fun card(id: Int): Card {
        val task = tasks[id]
        val word = words[task.word]
        return Card(id, word, task.mode, word.examples.getOrNull(task.sample))
    }
    fun begin() = Position(IntArray(tasks.size) { it })

    fun freeze(): ByteArray = ByteArrayOutputStream().also { out ->
        DataOutputStream(GZIPOutputStream(out, 32 * 1024)).use { stream ->
            stream.writeInt(1)
            stream.writeInt(words.size)
            var totalBytes = 0
            for (word in words) {
                val bytes = word.json().toString().toByteArray()
                require(bytes.size <= 4_000_000 && totalBytes < 64_000_000 - bytes.size) {
                    "合并后的词条或例句过长，请缩小范围后再开始"
                }
                totalBytes += bytes.size
                stream.writeInt(bytes.size)
                stream.write(bytes)
            }
            stream.writeInt(tasks.size)
            stream.writeInt(previews)
            for (task in tasks) {
                stream.writeInt(task.word)
                stream.writeUTF(task.mode.name)
                stream.writeInt(task.sample)
            }
        }
    }.toByteArray()

    companion object {
        fun thaw(data: InputStream): Deck = DataInputStream(GZIPInputStream(data, 32 * 1024)).use { src ->
            require(src.readInt() == 1)
            var length = 0
            val words = List(src.readInt().also { require(it in 1..50000) }) {
                val n = src.readInt()
                require(n in 1..4_000_000 && length < 64_000_000 - n)
                length += n
                Word.parse(JSONArray(String(ByteArray(n).also(src::readFully), Charsets.UTF_8)))
            }
            val size = src.readInt()
            val previews = src.readInt()
            require(size in 1..200000 && previews in 0..words.size && previews < size)
            val tasks = List(size) { id ->
                val t = Task(src.readInt(), Mode.valueOf(src.readUTF()), src.readInt())
                require(t.word in words.indices && (t.mode == Mode.SHOW) == (id < previews))
                require(if (t.mode == Mode.CLOZE) t.sample in words[t.word].examples.indices else t.sample == -1)
                t
            }
            require(src.read() == -1)
            Deck(words, tasks, previews)
        }

        /** Build only new rounds here. Older frozen decks retain their original tasks and IDs. */
        fun make(source: List<Word>, modes: List<Mode>, preview: Boolean, seed: Int = 0): Deck {
            val types = modes.distinct().filterNot { it == Mode.SHOW }
            require(types.isNotEmpty()) { "至少保留一种题型" }
            val supplement = types.clozeOnly()
            val words = mergeWords(source.asSequence()).values.map { word ->
                if (word.examples.all { it.usable }) word else word.copy(examples = word.examples.filter { it.usable })
            }
            require(words.isNotEmpty()) { "这个范围没有可练习的词" }
            require(words.size <= 50000) { "本轮词数过多，请缩小练习范围" }
            val tasks = buildList {
                if (preview) for (i in words.indices) add(Task(i, Mode.SHOW))
                for (type in types) for ((i, word) in words.withIndex()) {
                    if (type != Mode.CLOZE) add(Task(i, type))
                    else if (word.examples.isNotEmpty()) add(Task(i, type, Math.floorMod(seed + i, word.examples.size)))
                    // Stay in the original word position, without adding a second pass.
                    else if (supplement) add(Task(i, Mode.SPELL))
                }
            }
            return Deck(words, tasks, if (preview) words.size else 0)
        }
    }
}

enum class Move { ANSWER, PASS, MASTER, NEXT, ACK, SWITCH }
data class Verdict(val correct: Boolean, val expected: String, val difference: Difference? = null)
data class Change(
    val before: Position, val after: Position, val card: Card, val move: Move, val verdict: Verdict? = null
) {
    val first get() = !before.attempted.get(card.id)
    val undoable get() = move == Move.ANSWER || move == Move.PASS || move == Move.MASTER
}

/** Immutable frontier. Bitsets and arrays are never mutated once passed to the next state. */
class Position(
    val pending: IntArray, val attempted: BitSet = BitSet(), val draft: String = "",
    val hint: Int = 0, val error: Int = -1, val asSpelling: BitSet = BitSet()
) {
    val done get() = pending.isEmpty() && error < 0
    val feedback get() = error >= 0
    val current get() = if (feedback) error else pending.first()
    fun card(deck: Deck): Card = deck.card(current).let {
        if (asSpelling.get(current)) it.copy(mode = Mode.SPELL, sample = null) else it
    }
    fun writing(value: String) = Position(pending, attempted, value, hint, error, asSpelling)
    fun reveal(initial: Boolean, mode: Mode): Position {
        val step = if (mode == Mode.CLOZE && initial && hint == 0) 1 else 2
        return Position(pending, attempted, draft, step, error, asSpelling)
    }
    fun apply(deck: Deck, move: Move, options: Options, aliases: List<String> = emptyList()): Change {
        require(!done)
        val card = card(deck)
        val id = card.id
        if (feedback) {
            require(move == Move.ACK)
            return Change(this, Position(pending, attempted, asSpelling = asSpelling), card, move)
        }
        val rest by lazy(LazyThreadSafetyMode.NONE) { pending.copyOfRange(1, pending.size) }
        fun next(ids: IntArray) = Position(ids, attempted, asSpelling = asSpelling)
        val after = when (move) {
            Move.ACK -> error("没有待确认的订正")
            Move.NEXT -> {
                require(card.mode == Mode.SHOW)
                next(rest)
            }
            Move.PASS -> next(rest)
            Move.MASTER -> {
                val target = deck.tasks[id].word
                val ids = IntArray(pending.size)
                var size = 0
                for (task in pending) if (deck.tasks[task].word != target) ids[size++] = task
                next(ids.copyOf(size))
            }
            Move.SWITCH -> {
                require(card.mode == Mode.LISTEN && !attempted[id]) { "已经作答的听写题请保留原题型" }
                Position(pending, attempted, draft, 0, -1, asSpelling.cloneBits(id))
            }
            Move.ANSWER -> {
                require(card.mode != Mode.SHOW && draft.isNotBlank())
                val ok = Answers.correct(card.word.term, draft, card.sample?.answer, options.strict, options.fuzzy, aliases)
                val target = if (ok || card.sample != null) card.answer else
                    Coach.nearest(card.word.term, draft, options, aliases)
                val verdict = Verdict(ok, target, if (ok) null else Coach.compare(draft, target, card))
                val queue = when {
                    ok || options.retry == Retry.ONCE -> rest
                    options.retry == Retry.NOW -> pending
                    else -> IntArray(pending.size).also { pending.copyInto(it, 0, 1); it[it.lastIndex] = id }
                }
                val pos = Position(queue, attempted.cloneBits(id), if (ok) "" else draft, 0, if (ok) -1 else id, asSpelling)
                return Change(this, pos, card, move, verdict)
            }
        }
        return Change(this, after, card, move)
    }

    fun bytes(): ByteArray = ByteArrayOutputStream().also { out ->
        DataOutputStream(out).use { s ->
            s.writeInt(1); s.writeInt(pending.size)
            for (i in pending) s.writeInt(i)
            for (bits in listOf(attempted, asSpelling)) {
                val data = bits.toByteArray()
                s.writeInt(data.size); s.write(data)
            }
            s.writeUTF(draft); s.writeInt(hint); s.writeInt(error)
        }
    }.toByteArray()

    private fun BitSet.cloneBits(id: Int) = (clone() as BitSet).apply { set(id) }
    companion object {
        fun parse(bytes: ByteArray, size: Int): Position = DataInputStream(ByteArrayInputStream(bytes)).use { s ->
            require(s.readInt() == 1)
            val seen = BitSet(size)
            val pending = IntArray(s.readInt().also { require(it in 0..size) }) {
                val id = s.readInt()
                require(id in 0 until size && !seen[id])
                seen.set(id)
                id
            }
            fun bits(): BitSet {
                val length = s.readInt()
                require(length in 0..((size + 7) / 8))
                return BitSet.valueOf(ByteArray(length).also(s::readFully)).also { require(it.length() <= size) }
            }
            val attempted = bits()
            val switched = bits()
            val draft = s.readUTF()
            val hint = s.readInt()
            val error = s.readInt()
            require(draft.length <= 512 && hint in 0..2 && error in -1 until size && s.read() == -1)
            Position(pending, attempted, draft, hint, error, switched)
        }
    }
}

data class Difference(val kind: String, val tip: String, val from: Int, val endInput: Int, val endExpected: Int)

object Coach {
    private fun distance(typed: String, target: String): Int {
        val d = IntArray(typed.length + 1) { it }
        for (i in target.indices) {
            var prev = d[0]
            d[0]++
            for (j in typed.indices) {
                val old = d[j + 1]
                d[j + 1] = minOf(d[j] + 1, old + 1, prev + if (typed[j] == target[i]) 0 else 1)
                prev = old
            }
        }
        return d.last()
    }
    fun nearest(head: String, input: String, o: Options, aliases: List<String>): String {
        val expand = if (Answers.isPhrase(head)) !o.strict else o.fuzzy
        if ((!expand && !o.fuzzy) || head.length > 512) return head
        val variants = if (expand) Answers.expand(head) else listOf(head)
        val actual = key(input)
        val match = (if (o.fuzzy) variants + aliases else variants)
            .filter { it.isNotBlank() && it.length <= 512 }
            .minByOrNull { distance(actual, key(it)) }
        return if (match == null || key(match) == key(head)) head else match
    }
    fun compare(input: String, expected: String, card: Card): Difference {
        val a = input.lowercase()
        val b = expected.lowercase()
        val limit = minOf(a.length, b.length)
        var p = 0
        var s = 0
        while (p < limit && a[p] == b[p]) p++
        while (s < limit - p && a[a.lastIndex - s] == b[b.lastIndex - s]) s++
        if (p > 0 && a[p - 1].isHighSurrogate()) p--
        if (s > 0 && a[a.length - s].isLowSurrogate()) s--
        val before = a.substring(p, a.length - s)
        val after = b.substring(p, b.length - s)
        fun quote(value: String) = "“" + value.replace(" ", "␣").take(32) + "”"
        val point = "第 ${p + 1} 位"
        val (kind, tip) = when {
            card.sample != null && key(input) == card.word.id ->
                "例句词形" to "写成了词条原形。这个空要填 ${quote(expected)}。"
            a.filter(Char::isLetterOrDigit) == b.filter(Char::isLetterOrDigit) ->
                "空格与标点" to "从$point 开始检查空格、连字符或标点。"
            before.length == 2 && after == before.reversed() -> "顺序颠倒" to "$point 起写反了，应为 ${quote(after)}。"
            ' ' in a && a.split(" ").sorted() == b.split(" ").sorted() -> "词序" to "词都写对了，再看一下排列顺序。"
            before.isEmpty() -> "漏写" to "$point 漏了 ${quote(after)}。"
            after.isEmpty() -> "多写" to "$point 多了 ${quote(before)}。"
            before.length == 1 && after.length == 1 -> "字母替换" to "$point 应写 ${quote(after)}。"
            else -> "拼写差异" to "从$point 开始，检查 ${quote(after)}。"
        }
        return Difference(kind, tip, p, a.length - s, b.length - s)
    }
}
