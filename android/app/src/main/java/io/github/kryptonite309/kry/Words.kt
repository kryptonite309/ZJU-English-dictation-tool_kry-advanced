package io.github.kryptonite309.kry

import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream
import java.time.Instant
import java.time.LocalDate
import java.time.LocalTime
import java.time.ZoneId
import kotlin.random.Random

/** A study day follows wall time, including timezone and daylight-saving changes. */
fun dayAt(ms: Long = System.currentTimeMillis(), zone: ZoneId = ZoneId.systemDefault()): LocalDate {
    val local = Instant.ofEpochMilli(ms).atZone(zone)
    return local.toLocalDate().minusDays(if (local.toLocalTime() < LocalTime.of(4, 1)) 1 else 0)
}

enum class Mode(val label: String) {
    SHOW("新词预览"), SPELL("拼写"), LISTEN("听写"), CLOZE("例句填空")
}
enum class Slot(val label: String) {
    NEW("新词学习"), REVIEW("历史复习"), ERRORS("错题复习"), FREE("自由练习"), DRILL("专项练习")
}
enum class Retry(val label: String) { TAIL("列表末尾重练"), NOW("立即重练"), ONCE("本轮不重练") }
enum class Order(val label: String) { SOURCE("顺序"), UNIT("单元内随机"), MIX("范围内随机") }
enum class Scope(val label: String) { ALL("全部"), WORD("仅单词"), PHRASE("仅词组") }
enum class Tone(val label: String) { AUTO("跟随系统"), LIGHT("浅色"), DARK("深色") }

inline fun <reified T : Enum<T>> named(name: String, fallback: T): T =
    enumValues<T>().firstOrNull { it.name == name } ?: fallback

fun JSONArray.strings(): List<String> = List(length()) { getString(it) }
inline fun <T> JSONArray.mapRows(f: (JSONArray) -> T) = List(length()) { f(getJSONArray(it)) }
fun arrayOfJson(vararg values: Any): JSONArray = JSONArray().apply { values.forEach { put(it) } }
fun <T> rowsOf(values: Iterable<T>, f: (T) -> JSONArray): JSONArray =
    JSONArray().apply { values.forEach { put(f(it)) } }

private val chinese = Regex("[\\u3400-\\u9fff]")
private val headExample = Regex("^e\\.g\\.\\s*", RegexOption.IGNORE_CASE)

// Unmarked text, a bare blank and an answer longer than the input limit are not usable questions.
internal val Cloze.usable: Boolean
    get() = answer.length in 1..512 && answer.isNotBlank() &&
        "________" in prompt && prompt.any { it.isLetterOrDigit() }

data class Word(
    val term: String, val meaning: String, val pos: String = "",
    val examples: List<Cloze> = emptyList(), val raw: String = ""
) {
    val id = key(term)
    val hasCloze get() = examples.any { it.usable }
    val phrase by lazy(LazyThreadSafetyMode.PUBLICATION) { Answers.isPhrase(term) }
    // Textbook definitions often include an English gloss that gives away the answer.
    val gloss: String by lazy(LazyThreadSafetyMode.PUBLICATION) {
        meaning.lines().map { line ->
            chinese.find(line)?.let { line.substring(it.range.first) } ?: line
        }.filter(String::isNotBlank).distinct().joinToString("；")
    }
    fun exampleText() = raw.split('；').joinToString("\n") { Clozes.plain(it.trim()).replaceFirst(headExample, "") }
    fun combined(other: Word): Word {
        require(other.id == id)
        fun union(a: String, b: String, separator: String) =
            (a.split(separator) + b.split(separator)).filter(String::isNotBlank).distinct().joinToString(separator)
        return Word(term, union(meaning, other.meaning, "\n"), union(pos, other.pos, " / "),
            (examples + other.examples).distinct(), union(raw, other.raw, "；"))
    }
    fun json(): JSONArray = arrayOfJson(term, meaning, pos,
        rowsOf(examples) { arrayOfJson(it.prompt, it.answer) }, raw)
    companion object {
        fun parse(row: JSONArray) = Word(row.getString(0), row.getString(1), row.getString(2),
            row.getJSONArray(3).mapRows { Cloze(it.getString(0), it.getString(1)) }, row.optString(4))
        fun custom(term: String, meaning: String, pos: String, raw: String): Word {
            val sample = if ("[[" in raw || raw.isBlank() || term.isBlank()) raw else {
                val pattern = Regex("(?<![a-z])" + Regex.escape(term) + "(?![a-z])", RegexOption.IGNORE_CASE)
                raw.split('；').joinToString("；") { line ->
                    pattern.find(line)?.let { line.replaceRange(it.range, "[[${it.value}]]") } ?: line
                }
            }
            return Word(term, meaning, pos, Clozes.questions(term, sample), sample)
        }
    }
}

data class Chapter(val book: String, val name: String, val words: List<Word>, val custom: Boolean = false) {
    val id = "$book\u001f$name"
    val label = "$book · $name"
}

fun mergeWords(words: Sequence<Word>): LinkedHashMap<String, Word> {
    val out = LinkedHashMap<String, Word>()
    for (word in words) if (word.id.isNotBlank()) out[word.id] = out[word.id]?.combined(word) ?: word
    return out
}

class Catalog(val chapters: List<Chapter>) {
    val books = chapters.groupBy { it.book }
    val byChapter = chapters.associateBy { it.id }
    val words = mergeWords(chapters.asSequence().flatMap { it.words })
    val origins = buildMap<String, MutableList<Chapter>> {
        for (c in chapters) for (w in c.words) getOrPut(w.id) { mutableListOf() }.add(c)
    }
    fun range(from: String, to: String): Set<String> {
        val start = chapters.indexOfFirst { it.id == from }
        val end = chapters.indexOfFirst { it.id == to }
        if (start < 0 || end < 0) return emptySet()
        return (minOf(start, end)..maxOf(start, end)).mapTo(linkedSetOf()) { chapters[it].id }
    }
    fun selected(ids: Set<String>, order: Order, scope: Scope, random: Random = Random.Default): List<Word> {
        val rows = chapters.asSequence().filter { it.id in ids }.flatMap {
            if (order == Order.UNIT) it.words.shuffled(random) else it.words
        }
        val selected = mergeWords(rows).values.filter { scope == Scope.ALL || it.phrase == (scope == Scope.PHRASE) }
        return if (order == Order.MIX) selected.shuffled(random) else selected
    }
    companion object {
        fun builtIn(input: InputStream): List<Chapter> = input.bufferedReader().use { reader ->
            JSONArray(reader.readText()).mapRows { row ->
                Chapter(row.getString(0), row.getString(1), row.getJSONArray(2).mapRows { Word.parse(it) })
            }
        }
    }
}

data class Options(
    val goal: Int = 20, val quotas: Map<String, Int> = linkedMapOf("book2" to 10, "book3" to 10),
    val modes: List<Mode> = listOf(Mode.CLOZE, Mode.LISTEN, Mode.SPELL),
    val newOrder: Order = Order.SOURCE, val order: Order = Order.SOURCE, val scope: Scope = Scope.ALL,
    val units: Set<String> = setOf("book2\u001funit1-1"), val retry: Retry = Retry.TAIL,
    val freeModes: List<Mode> = listOf(Mode.SPELL), val freeSource: String = "units",
    val strict: Boolean = false, val fuzzy: Boolean = false, val initial: Boolean = true,
    val soundOnCorrect: Boolean = false, val autoPreview: Boolean = true, val haptic: Boolean = true,
    val british: Boolean = false, val speed: Int = 100, val repeats: Int = 1, val gap: Int = 550,
    val tone: Tone = Tone.AUTO, val tutorial: Int = 0, val exam: String = "",
    val examUnits: Set<String> = emptySet(), val skipMastered: Boolean = true,
    val perRound: Int = 0, val textScale: Int = 100, val compact: Boolean = false,
    val homeShade: Int = 65, val quizShade: Int = 83, val saveErrors: Boolean = true,
    val wrongThreshold: Int = 3, val removeAfter: Int = 3
) {
    fun json() = JSONObject().apply {
        put("goal", goal); put("quotas", JSONObject(quotas))
        put("modes", JSONArray(modes.map { it.name })); put("freeModes", JSONArray(freeModes.map { it.name }))
        put("order", order.name); put("newOrder", newOrder.name); put("scope", scope.name)
        put("units", JSONArray(units)); put("retry", retry.name); put("freeSource", freeSource)
        put("strict", strict); put("fuzzy", fuzzy); put("initial", initial)
        put("soundOnCorrect", soundOnCorrect); put("autoPreview", autoPreview); put("haptic", haptic)
        put("british", british); put("speed", speed); put("repeats", repeats); put("gap", gap)
        put("tone", tone.name); put("tutorial", tutorial); put("exam", exam); put("examUnits", JSONArray(examUnits))
        put("skipMastered", skipMastered); put("perRound", perRound); put("textScale", textScale)
        put("compact", compact); put("homeShade", homeShade); put("quizShade", quizShade)
        put("saveErrors", saveErrors); put("wrongThreshold", wrongThreshold); put("removeAfter", removeAfter)
    }.toString()

    companion object {
        fun parse(value: String): Options {
            val data = JSONObject(value)
            val defaults = Options()
            fun range(k: String, min: Int, max: Int, def: Int) = data.optInt(k, def).coerceIn(min, max)
            fun modes(k: String, def: List<Mode>) = data.optJSONArray(k)?.strings()
                ?.map { named(it, Mode.SHOW) }?.distinct()?.filter { it != Mode.SHOW }?.ifEmpty { def } ?: def
            val quotas = data.optJSONObject("quotas")?.let { q ->
                q.keys().asSequence().associateWith { q.getInt(it).coerceIn(0, 500) }
            } ?: defaults.quotas
            return Options(
                goal = range("goal", 1, 5000, 20), quotas = quotas,
                modes = modes("modes", defaults.modes), freeModes = modes("freeModes", defaults.freeModes),
                order = named(data.optString("order"), Order.SOURCE), newOrder = named(data.optString("newOrder"), Order.SOURCE),
                scope = named(data.optString("scope"), Scope.ALL), retry = named(data.optString("retry"), Retry.TAIL),
                units = data.optJSONArray("units")?.strings()?.toSet() ?: defaults.units,
                freeSource = data.optString("freeSource", "units"),
                strict = data.optBoolean("strict"), fuzzy = data.optBoolean("fuzzy"), initial = data.optBoolean("initial", true),
                soundOnCorrect = data.optBoolean("soundOnCorrect"), autoPreview = data.optBoolean("autoPreview", true),
                haptic = data.optBoolean("haptic", true), british = data.optBoolean("british"),
                speed = range("speed", 55, 150, 100), repeats = range("repeats", 1, 3, 1), gap = range("gap", 200, 2000, 550),
                tone = named(data.optString("tone"), Tone.AUTO), tutorial = range("tutorial", 0, 100, 0),
                exam = data.optString("exam").takeIf { runCatching { LocalDate.parse(it) }.isSuccess }.orEmpty(),
                examUnits = data.optJSONArray("examUnits")?.strings()?.toSet().orEmpty(),
                skipMastered = data.optBoolean("skipMastered", true), perRound = range("perRound", 0, 10000, 0),
                textScale = range("textScale", 85, 145, 100), compact = data.optBoolean("compact"),
                homeShade = range("homeShade", 35, 95, 65), quizShade = range("quizShade", 50, 95, 83),
                saveErrors = data.optBoolean("saveErrors", true),
                wrongThreshold = range("wrongThreshold", 1, 10, 3), removeAfter = range("removeAfter", 0, 20, 3)
            )
        }
    }
}
