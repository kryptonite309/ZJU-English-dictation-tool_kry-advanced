package io.github.kryptonite309.kry

import org.json.JSONArray
import org.json.JSONObject
import java.time.LocalDate
import java.util.UUID
import java.util.concurrent.Callable

// Includes object and index overhead. Budget is checked in the transaction, before an
// imported or restored catalog can become the next cold start's working set.
internal fun catalogBudget(maxHeap: Long = Runtime.getRuntime().maxMemory()): Long =
    (maxHeap / 6L).coerceIn(6L * 1024 * 1024,48L * 1024 * 1024)

private val intervals = intArrayOf(1, 3, 7, 14)
fun blankKey(prompt: String, expected: String) = prompt + "\u001e" + key(expected)
fun Schedule.pendingCount() = if (pending == "{}") 0 else JSONObject(pending).length()
fun Schedule.reason(today: Long): String = when {
    pendingCount() > 0 -> "待订正 · ${pendingCount()} 题"
    repaired -> "已订正 · 隔天巩固"
    due > today -> "${due - today} 天后复习"
    due < today -> "已到期 ${today - due} 天"
    else -> "今天复习"
}

/** A correct retry repairs only the matching blank. Early practice cannot move an existing due date. */
fun advance(previous: Schedule?, row: Attempt): Schedule {
    val open = JSONObject(previous?.pending ?: "{}")
    val id = if (row.mode == Mode.CLOZE.name) blankKey(row.prompt, row.expected) else row.prompt.ifBlank { "_" }
    val corrected = row.correct && open.remove(id) != null
    if (!row.correct && !open.has(id)) open.put(id, row.day)
    val pending = open.length() > 0
    // A retry can belong to an old paused session. If another session already
    // repaired this blank, it must not reset an interval earned in the meantime.
    if (!pending && !corrected && !row.firstTry && previous != null)
        return previous.copy(lastDay = row.day)
    val repaired = !pending && (corrected || !row.firstTry)
    val stage: Int
    val due: Long
    when {
        pending -> {
            stage = 0
            due = open.keys().asSequence().minOf { open.getLong(it) }
        }
        repaired -> {
            stage = 0
            due = row.day + 1
        }
        previous == null || row.day >= previous.due -> {
            stage = minOf((previous?.successes ?: 0) + 1, intervals.size)
            due = row.day + intervals[stage - 1]
        }
        else -> return previous.copy(lastDay = row.day)
    }
    return Schedule(row.word, row.mode, due, row.day, stage, repaired, open.toString())
}

/** The count shown on screen and the start buttons must use the very same random draw. */
data class FreePlan(
    val available: Int, val words: List<Word>, val extraSpelling: Int,
    val missingCount: Int, val missingOnly: List<Word>
)

data class Dashboard(
    val options: Options, val active: List<ActiveInfo>, val marks: Map<String, Mark>,
    val schedules: List<Schedule>, val folders: List<Folder>, val clips: Map<String, Set<String>>,
    val aliases: Map<String, List<String>>, val days: Map<Long, DayTotals>,
    val notebookUndo: Int, val walls: Set<String>, val day: Long
) {
    val today get() = days[day] ?: DayTotals(day, 0, 0, 0, 0, 0, 0)
    val dueWords by lazy { schedules.asSequence().filter { it.due <= day }.map { it.word }.distinct().count() }
    val streakDays by lazy {
        var cursor = if (today.distinctRight >= options.goal) day else day - 1
        val latest = cursor
        while ((days[cursor]?.distinctRight ?: 0) >= options.goal) cursor--
        (latest - cursor).toInt()
    }
    fun inBox(group: Box) = marks.values.filter { it.group == group }.sortedByDescending { it.lastTime }.map { it.word }
    fun sources() = linkedMapOf("units" to "词书与单元", "wrong" to "错题本", "often" to "易错本",
        "master" to "已掌握", "stars" to "全部收藏").apply { folders.forEach { put(it.id, "收藏 · ${it.title}") } }

    fun freeWords(catalog: Catalog, o: Options): List<Word> {
        val source = o.freeSource
        val list = if (source == "units") catalog.selected(o.units, o.order, o.scope) else {
            val ids = when (source) {
                "wrong" -> inBox(Box.WRONG)
                "often" -> inBox(Box.OFTEN)
                "master" -> inBox(Box.MASTER)
                "stars" -> clips.filterValues { it.isNotEmpty() }.keys.toList()
                else -> clips.filterValues { source in it }.keys.toList()
            }
            val selected = ids.mapNotNull { catalog.words[it] }.filter {
                o.scope == Scope.ALL || it.phrase == (o.scope == Scope.PHRASE)
            }
            if (o.order == Order.SOURCE) selected else selected.shuffled()
        }
        return list.filter { !o.skipMastered || source == "master" || marks[it.id]?.group != Box.MASTER }
    }

    fun freePlan(catalog: Catalog, o: Options): FreePlan {
        val selected = freeWords(catalog, o)
        val limit = o.perRound.takeIf { it > 0 } ?: selected.size
        val words = selected.take(limit)
        val missing = selected.filterNot { it.hasCloze }
        val spelling = if (o.freeModes.clozeOnly()) words.count { !it.hasCloze } else 0
        // A catch-up round applies the same cap *after* filtering the entire selected range.
        return FreePlan(selected.size, words, spelling, missing.size, missing.take(limit))
    }

    fun newWords(catalog: Catalog, o: Options = options): List<Word> {
        val selected = LinkedHashSet<String>()
        for ((book, sections) in catalog.books) {
            val n = o.quotas[book] ?: 0
            if (n <= 0) continue
            catalog.selected(sections.map { it.id }.toSet(), o.newOrder, Scope.ALL).asSequence()
                .map { it.id }.filter { it !in selected && marks[it]?.learned != true && marks[it]?.group != Box.MASTER }
                .take(n).toList().forEach { selected.add(it) }
        }
        return selected.mapNotNull { catalog.words[it] }
    }

    fun examPlan(catalog: Catalog, o: Options = options): ExamPlan? {
        val date = runCatching { LocalDate.parse(o.exam) }.getOrNull() ?: return null
        val ids = o.examUnits.ifEmpty { catalog.byChapter.keys }
        val all = catalog.selected(ids, Order.SOURCE, Scope.ALL)
        val remain = all.filter { marks[it.id]?.group != Box.MASTER && (marks[it.id]?.rightCount ?: 0) == 0 }
        val available = (date.toEpochDay() - day).coerceAtLeast(1).toInt()
        return ExamPlan(date, all.size, remain, (remain.size + available - 1) / available)
    }
}

data class ExamPlan(val date: LocalDate, val total: Int, val remaining: List<Word>, val quota: Int)
data class PlayData(
    val run: Run, val deck: Deck, val position: Position, val metrics: RunMetrics, val undoCount: Int,
    val day: Long, val today: Set<String>
)
/** Exists only for the report that immediately follows a one-tap mastery. */
data class FinalMaster(
    val closed: Run, val before: Position, val word: Word, val original: Mark?, val applied: Mark,
    val history: List<Undo>, val priorMarks: Map<String, Mark?>,
)
data class Commit(val move: Change, val run: Run, val o: Options, val now: Long, val elapsed: Long)

private fun Mark.saved() = arrayOfJson(box, rightCount, wrongCount, streak, learned, lastTime).toString()
private fun Schedule.saved() = arrayOfJson(mode, due, lastDay, successes, repaired, pending).toString()

class Progress(val db: StudyDb, private val builtIn: List<Chapter>, private val folder: java.io.File? = null) {
    val archive by lazy { Archive(db, requireNotNull(folder)) }
    val dao = db.dao()
    fun <T> atomic(block: () -> T): T = db.runInTransaction(Callable { block() })

    fun catalog(): Catalog = Catalog(builtIn + dao.sections().map { (book, name) ->
        Chapter(book, name, dao.imported(book, name).map { Word.parse(JSONArray(it)) }, true)
    })

    fun initDefaults() {
        if (dao.value("options") == null) atomic {
            dao.save(Folder("star", "我的收藏", System.currentTimeMillis()))
            saveOptions(Options())
        }
    }
    fun saveOptions(o: Options) = dao.save(Meta("options", o.json()))
    fun overview(day: Long = dayAt().toEpochDay()): Dashboard {
        val options = dao.value("options")?.let(Options::parse) ?: Options()
        val marks = dao.allMarks().associateBy { it.word }
        val clips = dao.clips().groupBy { it.word }.mapValues { (_, clips) -> clips.map { it.folder }.toSet() }
        val days = dao.days().associateBy { it.day }.toMutableMap()
        for ((d, elapsed) in dao.times()) {
            val row = days[d] ?: DayTotals(d, 0, 0, 0, 0, 0, 0)
            days[d] = row.copy(elapsed = elapsed)
        }
        return Dashboard(options, dao.activeRuns(), marks,
            dao.schedules().filterNot { marks[it.word]?.group == Box.MASTER }, dao.folders(), clips,
            dao.aliases().associate { it.word to JSONArray(it.names).strings() },
            days, dao.undoCount(""), dao.walls().toSet(), day)
    }
    fun deck(id: String): Deck = dao.binary(id).use { Deck.thaw(it) }

    /** Validate and serialize before touching the old queue. A dismissal or a failed insert leaves it resumable. */
    fun launch(slot: Slot, title: String, deck: Deck, o: Options, confirmedFree: ActiveInfo? = null): PlayData {
        require(deck.words.isNotEmpty() && deck.total > 0) { "这个范围没有可练习的词" }
        val frozen = deck.freeze()
        val run = Run.new(slot, title, deck)
        val pos = deck.begin()
        return atomic {
            val current = dao.active(slot.name)
            if (confirmedFree == null) {
                require(current == null) { "这个模块有未完成的练习，请先继续或结算" }
            } else {
                // Consent is for this exact checkpoint of the free slot, never another round or drill.
                require(slot == Slot.FREE && current != null && current == confirmedFree.run &&
                    dao.front(current.id)?.updated == confirmedFree.updated) { "当前题单已变化，请返回首页重新选择" }
                closeRound(current.copy(ended = maxOf(current.started, run.started), early = true))
            }
            dao.create(run)
            dao.putBinary(run.id, frozen)
            dao.save(front(run.id, pos, run.started))
            saveOptions(o)
            playData(run, deck, pos)
        }
    }
    private fun front(id: String, pos: Position, now: Long) = Front(id, pos.bytes(), now, pos.pending.size)
    private fun playData(run: Run, deck: Deck, position: Position): PlayData {
        val day = dayAt().toEpochDay()
        return PlayData(run, deck, position, RunMetrics.from(dao.results(run.id)), dao.undoCount(run.id),
            day, dao.today(day).mapTo(hashSetOf()) { it.word })
    }
    fun resume(id: String): PlayData {
        val run = requireNotNull(dao.run(id)) { "列表不存在" }
        val deck = deck(id)
        val current = requireNotNull(dao.front(id)) { "这组练习已经结算" }
        return playData(run, deck, Position.parse(current.position, deck.tasks.size))
    }

    private fun track(id: String, now: Long, elapsed: Long) {
        if (elapsed <= 0) return
        val day = dayAt(now).toEpochDay()
        val startOfDay = LocalDate.ofEpochDay(day).atTime(4, 1).atZone(java.time.ZoneId.systemDefault())
            .toInstant().toEpochMilli()
        fun add(d: Long, delta: Long) {
            if (delta > 0) dao.save(DurationRow(d, id, (dao.duration(id, d)?.elapsed ?: 0) + delta))
        }
        val today = (now - startOfDay).coerceIn(0L, elapsed)
        add(day, today)
        add(day - 1, elapsed - today)
    }

    /** Queue, grade, daily counters, duration and undo information are one SQLite commit. */
    fun commit(event: Commit): FinalMaster? = atomic {
        val (change, run, o, now, elapsed) = event
        if (!dao.isOpen(run.id)) return@atomic null
        var finalMaster: FinalMaster? = null
        val (before, after, card, move, verdict) = change
        val word = card.word.id
        if (change.undoable) {
            val old = dao.mark(word)
            val oldSchedule = if (verdict == null) null else dao.scheduled(word, card.mode.name)
            val mark = old ?: Mark(word)
            val answerId = if (verdict != null) {
                val attempt = Attempt(session = run.id, task = card.id, word = word, mode = card.mode.name,
                    day = dayAt(now).toEpochDay(), time = now, firstTry = change.first,
                    correct = verdict.correct, typed = before.draft, expected = verdict.expected,
                    prompt = card.prompt, category = verdict.difference?.kind.orEmpty())
                dao.save(advance(oldSchedule, attempt))
                dao.save(mark.recorded(verdict.correct, run.kind == Slot.NEW, now, o))
                dao.insert(attempt)
            } else {
                if (move == Move.MASTER) {
                    val applied = mark.copy(box = Box.MASTER.name, lastTime = now)
                    if (after.done) {
                        // Closing a round discards its undo stack. Keep its five entries only on the live report.
                        val history = dao.recentUndo(run.id)
                        val priorMarks = history.map { it.word }.distinct().associateWith { dao.mark(it) }
                        finalMaster = FinalMaster(run, before, card.word, old, applied, history, priorMarks)
                    }
                    dao.save(applied)
                }
                0L
            }
            if (move != Move.PASS) dao.invalidate(run.id, word)
            dao.insert(Undo(session = run.id, word = word, action = move.name, position = before.bytes(),
                attemptId = answerId, oldMark = old?.saved().orEmpty(),
                oldSchedule = if (verdict == null) "" else oldSchedule?.saved() ?: card.mode.name, oldFolders = ""))
            dao.trim(run.id)
        }
        sync(run, after, now, elapsed)
        finalMaster
    }

    fun undoFinalMaster(action: FinalMaster): PlayData = atomic {
        val closed = action.closed
        // Never overwrite a newer queue or a later notebook edit. The original elapsed time is already booked.
        require(closed.ended != 0L && !closed.early && dao.run(closed.id) == closed &&
            dao.active(closed.slot) == null && !dao.isOpen(closed.id) &&
            dao.mark(action.word.id) == action.applied) { "题单或单词归属已改变，请在单词本中调整" }
        val run = closed.copy(ended = 0L)
        val deck = deck(run.id)
        require(action.before.card(deck).word.id == action.word.id)
        if (action.original == null) dao.deleteMark(action.word.id) else dao.save(action.original)
        // Restore only the uninterrupted suffix that has not changed since the report opened.
        action.history.takeWhile { dao.mark(it.word) == action.priorMarks[it.word] }
            .asReversed().forEach { dao.insert(it.copy(seq = 0)) }
        dao.update(run)
        dao.save(front(run.id, action.before, System.currentTimeMillis()))
        playData(run, deck, action.before)
    }

    fun checkpoint(run: Run, pos: Position, now: Long, delta: Long) = atomic {
        // Never resurrect a closed round from a late lifecycle callback.
        if (dao.isOpen(run.id)) sync(run, pos, now, delta)
    }
    private fun sync(run: Run, pos: Position, now: Long, delta: Long) {
        track(run.id, now, delta)
        if (run.ended > 0) closeRound(run) else {
            dao.update(run)
            dao.save(front(run.id, pos, now))
        }
    }
    private fun closeRound(run: Run) {
        dao.update(run)
        dao.deleteFront(run.id)
        dao.forget(run.id)
    }

    fun undo(id: String) = atomic {
        val u = requireNotNull(dao.lastUndo(id)) { "没有可撤销的操作" }
        val word = u.word
        if (u.attemptId > 0) dao.deleteAttempt(u.attemptId)
        if (u.action != Move.PASS.name && u.action != "FOLDERS") {
            if (u.oldMark.isEmpty()) dao.deleteMark(word)
            else with(JSONArray(u.oldMark)) {
                dao.save(Mark(word, getString(0), getInt(1), getInt(2), getInt(3), getBoolean(4), getLong(5)))
            }
        }
        if (u.oldSchedule.startsWith("[")) with(JSONArray(u.oldSchedule)) {
            dao.save(Schedule(word, getString(0), getLong(1), getLong(2), getInt(3), getBoolean(4), getString(5)))
        } else if (u.oldSchedule.isNotEmpty()) dao.deleteSchedule(word, u.oldSchedule)
        if (u.oldFolders.isNotEmpty()) {
            dao.unclip(word)
            val valid = dao.folders().map { it.id }
            for (f in JSONArray(u.oldFolders).strings()) if (f in valid) dao.add(Clip(f, word))
        }
        if (id.isNotEmpty()) {
            val prev = requireNotNull(dao.front(id))
            val count = java.nio.ByteBuffer.wrap(u.position).getInt(4)
            dao.save(prev.copy(position = u.position, updated = System.currentTimeMillis(), leftCount = count))
        }
        dao.discard(u.seq)
    }

    fun setBox(word: String, box: Box) = atomic {
        val old = dao.mark(word)
        if ((old?.group ?: Box.NONE) != box) {
            dao.invalidate("", word)
            dao.insert(Undo(session = "", word = word, action = "BOOK", position = byteArrayOf(),
                attemptId = 0, oldMark = old?.saved().orEmpty(), oldSchedule = "", oldFolders = ""))
            dao.save((old ?: Mark(word)).copy(box = box.name, lastTime = System.currentTimeMillis(), streak = 0))
            dao.trim("")
        }
    }

    fun bookmark(word: String, folders: Set<String>) = atomic {
        val valid = dao.folders().map { it.id }
        require(valid.containsAll(folders))
        val old = dao.foldersFor(word)
        if (old.toSet() != folders) {
            dao.insert(Undo(session = "", word = word, action = "FOLDERS", position = byteArrayOf(),
                attemptId = 0, oldMark = "", oldSchedule = "", oldFolders = JSONArray(old).toString()))
            dao.unclip(word)
            folders.forEach { dao.add(Clip(it, word)) }
            dao.trim("")
        }
    }
    fun setFolder(title: String, id: String? = null) {
        val name = title.trim()
        val folders = dao.folders()
        require(name.length in 1..28 && folders.none { it.id != id && key(it.title) == key(name) }) { "请输入未使用的名称，最多 28 字" }
        dao.save(Folder(id ?: UUID.randomUUID().toString(), name,
            folders.firstOrNull { it.id == id }?.created ?: System.currentTimeMillis()))
    }
    fun removeFolder(id: String) = atomic {
        require(id != "star")
        dao.clearFolder(id); dao.deleteFolder(id)
    }
    fun saveAliases(word: String, values: List<String>) {
        val list = values.map(::key).filter { it.isNotBlank() }.distinct()
        require(list.size <= 30 && list.all { it.length <= 512 }) { "最多 30 个答案，每个不超过 512 个字符" }
        dao.save(Aliases(word, JSONArray(list).toString()))
    }
    fun importRows(book: String, unit: String, rows: List<ImportRow>) {
        fun valid(s: String) = s.isNotBlank() && s.length <= 40 && s.none { it.isISOControl() }
        require(valid(book) && valid(unit)) { "词书名和单元名请填写 1 至 40 个字符" }
        require(rows.isNotEmpty()) { "没有可导入的词条" }
        require(builtIn.none { key(it.book) == key(book) }) { "内置词书只读，请选择新的书名" }
        val sections = dao.sections()
        require(sections.none { key(it.book) == key(book) && key(it.unit) == key(unit) }) { "单元已存在，请换一个单元名" }
        val title = sections.firstOrNull { key(it.book) == key(book) }?.book ?: book
        atomic {
            var cost = dao.importCost()
            val budget = catalogBudget()
            // Keep the import atomic without holding another full book of JSON in memory.
            for (chunk in rows.chunked(150)) dao.add(chunk.map { row ->
                val word = Word.custom(row.term, row.meaning, row.pos, row.examples)
                require(word.id.isNotEmpty())
                val data = word.json().toString()
                cost += data.toByteArray().size + 640
                require(cost <= budget) { "自建词库超过本机可用的安全容量，请缩减例句或词条。原有词书未改动。" }
                Imported(book = title, unit = unit, word = word.id, data = data)
            })
        }
    }
}
