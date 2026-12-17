package io.github.kryptonite309.kry

import android.os.SystemClock
import android.util.Base64
import android.util.Log
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.After
import org.junit.Assert.*
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.time.LocalDate
import java.time.ZoneId
import java.util.UUID
import kotlin.random.Random

/** Exercise the real generated Room DAO without opening the production database. */
@RunWith(AndroidJUnit4::class)
class ProgressAndroidTest {
    private val context = InstrumentationRegistry.getInstrumentation().targetContext
    private val day = dayAt().toEpochDay()
    private val noon = at(day, 12, 0)
    private val overeat = Word.custom("overeat", "吃得过多", "v.",
        "He [[overeats]].；He [[overate]].")
    private val rain = Word.custom("rain", "下雨", "v.", "It [[rains]].")
    private val words = listOf(overeat, rain, Word("cat", "猫"), Word("dog", "狗"),
        Word("red", "红"), Word("sun", "太阳"), Word("tea", "茶"), Word("sea", "海"))
    private val chapter = Chapter("book2", "unit1-1", words)
    private val options = Options(goal = 2, modes = listOf(Mode.SPELL), retry = Retry.TAIL)
    private lateinit var progress: Progress
    private val dao get() = progress.dao
    private var testDatabase: String? = null

    @Before fun open() {
        attach(Room.inMemoryDatabaseBuilder(context, StudyDb::class.java).build())
    }

    @After fun close() {
        if (::progress.isInitialized) progress.db.close()
        testDatabase?.let { name ->
            check(name.startsWith("qa-kry-progress-"))
            context.deleteDatabase(name)
        }
    }

    private fun attach(db: StudyDb) {
        progress = Progress(db, listOf(chapter))
        progress.initDefaults()
    }

    private fun reopenDisk() {
        progress.db.close()
        val name = testDatabase ?: "qa-kry-progress-${UUID.randomUUID()}.db".also { testDatabase = it }
        attach(Room.databaseBuilder(context, StudyDb::class.java, name)
            .setJournalMode(RoomDatabase.JournalMode.WRITE_AHEAD_LOGGING).build())
    }

    private fun at(date: Long, hour: Int = 12, minute: Int = 0) = LocalDate.ofEpochDay(date)
        .atTime(hour, minute).atZone(ZoneId.systemDefault()).toInstant().toEpochMilli()

    private fun start(
        source: List<Word> = words, slot: Slot = Slot.FREE, modes: List<Mode> = listOf(Mode.SPELL),
        o: Options = options, sample: Int = 0,
    ): Round {
        val deck = Deck.make(source, modes, slot == Slot.NEW, sample)
        return Round(progress.launch(slot, slot.label, deck, o), o)
    }

    private inner class Round(initial: PlayData, val prefs: Options) {
        val id = initial.run.id
        var run = initial.run
        var deck = initial.deck
        var pos = initial.position
        val card get() = pos.card(deck)

        fun move(
            action: Move, text: String? = null, now: Long = noon, ms: Long = 1,
            aliases: List<String> = emptyList(),
        ): Change {
            val before = if (text == null) pos else pos.writing(text)
            val change = before.apply(deck, action, prefs, aliases)
            run = run.copy(elapsed = run.elapsed + ms, ended = if (change.after.done) now else 0)
            progress.commit(Commit(change, run, prefs, now, ms))
            pos = change.after
            return change
        }

        fun correct(now: Long = noon) {
            assertTrue(move(Move.ANSWER, card.answer, now).verdict!!.correct)
        }

        fun save(position: Position = pos, ms: Long = 0, now: Long = noon, finish: Boolean = false) {
            pos = position
            run = run.copy(elapsed = run.elapsed + ms, ended = if (finish) now else 0, early = finish)
            progress.checkpoint(run, pos, now, ms)
        }

        fun resume(): PlayData = progress.resume(id).also {
            run = it.run
            deck = it.deck
            pos = it.position
        }
    }

    @Test fun newListDraftAndCorrectionSurviveDatabaseClose() {
        reopenDisk()
        val o = options.copy(modes = listOf(Mode.CLOZE, Mode.SPELL))
        val r = start(words.take(2), Slot.NEW, o.modes, o)
        assertEquals(2, r.deck.previews)
        assertEquals(4, r.run.questions)
        assertThrows(IllegalArgumentException::class.java) { start(slot = Slot.NEW) }
        assertEquals(1, dao.activeRuns().size)
        repeat(2) { r.move(Move.NEXT) }
        assertEquals(Mode.CLOZE, r.card.mode)
        r.save(r.pos.reveal(true, Mode.CLOZE).writing("over"), 400)
        reopenDisk()
        val saved = r.resume()
        assertEquals("over", saved.position.draft)
        assertEquals(1, saved.position.hint)
        assertEquals(0, saved.metrics.answers)
        assertEquals(402L, saved.run.elapsed)
        assertEquals(o, progress.overview(day).options)

        val wrong = r.move(Move.ANSWER, "overeat")
        assertEquals("例句词形", wrong.verdict!!.difference!!.kind)
        assertArrayEquals(intArrayOf(3, 4, 5, 2), wrong.after.pending)
        reopenDisk()
        val feedback = r.resume()
        assertTrue(feedback.position.feedback)
        assertEquals("overeat", feedback.position.draft)
        assertEquals(wrong.card, r.card)
        assertEquals("overeats", r.card.answer)
        assertEquals(Box.WRONG, dao.mark("overeat")!!.group)
        assertFalse(dao.mark("overeat")!!.learned)
        assertEquals(1, dao.scheduled("overeat", Mode.CLOZE.name)!!.pendingCount())
        val attempt = dao.attempts(r.id).single()
        assertEquals("overeat", attempt.typed)
        assertEquals("overeats", attempt.expected)
        assertEquals(wrong.card.prompt, attempt.prompt)

        r.move(Move.ACK)
        assertEquals("rain", r.card.word.id)
        repeat(3) { r.correct() }
        assertEquals(wrong.card, r.card)
        r.correct()
        assertTrue(r.pos.done)
        assertTrue(dao.mark("overeat")!!.learned)
        assertNull(dao.front(r.id))
        assertEquals(listOf(r.id), dao.newLists(10))
        assertEquals(0, dao.undoCount(r.id))
        assertEquals(DayTotals(day, 2, 2, 5, 4, 3, 1, 408), progress.overview(day).today)
        assertEquals(RunMetrics(5, 4, 3, 1, 4, 4, 2), RunMetrics.from(dao.results(r.id)))
        assertEquals(r.deck, progress.deck(r.id))
        assertFalse(dao.attempts(r.id).last().firstTry)
        assertThrows(IllegalArgumentException::class.java) { progress.resume(r.id) }
    }

    @Test fun fiveUndosRestoreQueueTimersAndPriorWordState() {
        val r = start(modes = listOf(Mode.SPELL, Mode.LISTEN))
        r.correct()
        val bad = r.move(Move.ANSWER, "a")
        assertFalse(bad.verdict!!.correct)
        assertEquals("a", dao.attempts(r.id).last().typed)
        r.move(Move.ACK)
        r.move(Move.PASS)
        val cut = r.move(Move.MASTER)
        assertEquals("dog", cut.card.word.id)
        assertEquals(Box.MASTER, dao.mark("dog")!!.group)
        assertFalse(r.pos.pending.any { r.deck.card(it).word.id == "dog" })
        r.correct()
        r.correct()
        assertEquals(5, dao.undoCount(r.id))
        assertEquals(4L, dao.countAttempts())
        repeat(5) { i ->
            progress.undo(r.id)
            assertEquals(4 - i, dao.undoCount(r.id))
        }
        val restored = r.resume()
        assertArrayEquals(bad.before.bytes(), restored.position.bytes())
        assertEquals(7L, restored.run.elapsed)
        assertEquals(7L, progress.overview(day).today.elapsed)
        assertEquals(1L, dao.countAttempts())
        assertEquals("overeat", dao.attempts(r.id).single().word)
        assertEquals(listOf("overeat"), dao.allMarks().map { it.word })
        assertEquals(listOf("overeat"), dao.schedules().map { it.word })
        assertEquals(r.pos.pending.size, dao.front(r.id)!!.leftCount)
        assertThrows(IllegalArgumentException::class.java) { progress.undo(r.id) }
        r.correct()
        assertTrue(dao.attempts(r.id).last().firstTry)
    }

    @Test fun crossModuleEditsCannotRewindPastAnAlreadyCommittedAnswer() {
        val r = start()
        repeat(3) { r.correct() }
        val other = start(listOf(rain), Slot.REVIEW)
        other.correct()
        // The third action is still safe. The first action would rewind the queue
        // past the externally edited second action, leaving its attempt in SQLite.
        assertEquals(1, dao.undoCount(r.id))
        progress.undo(r.id)
        val saved = r.resume()
        assertEquals(2, saved.position.current)
        assertEquals(2, saved.metrics.firstTries)
        assertTrue(saved.position.attempted[1])
        assertEquals(2, dao.mark("rain")!!.rightCount)
        assertThrows(IllegalArgumentException::class.java) { progress.undo(r.id) }
        r.correct()
        progress.setBox("cat", Box.MASTER)
        assertEquals(0, dao.undoCount(r.id))
        assertEquals(3, dao.results(r.id).size)
        assertEquals(3, progress.overview(day).today.distinctRight)
    }

    @Test fun correctionsCountForGoalsOnlyOnceAcrossModulesAndModes() {
        val r = start(words.take(2), o = options.copy(retry = Retry.NOW))
        val review = start(listOf(overeat), Slot.REVIEW, listOf(Mode.LISTEN))
        assertEquals(2, dao.activeRuns().size)
        r.move(Move.ANSWER, "a")
        r.move(Move.ACK)
        assertEquals(0, r.pos.current)
        r.correct()
        review.correct()
        val midway = progress.overview(day)
        assertEquals(1, midway.today.distinctRight)
        assertEquals(1, midway.today.corrections)
        assertEquals(0, midway.streakDays)
        r.correct()
        val completed = progress.overview(day)
        assertEquals(DayTotals(day, 2, 2, 4, 3, 2, 1, 5), completed.today)
        assertEquals("67%", completed.today.accuracy)
        assertEquals(1, completed.streakDays)
        assertEquals(2, dao.today(day).single { it.word == "overeat" }.n)
        assertFalse(dao.mark("overeat")!!.learned)
        assertEquals(2, dao.onDay(day).size)
        val next = start(words.take(2), Slot.ERRORS)
        next.correct(at(day + 1))
        assertEquals(1, progress.overview(day + 1).streakDays)
        next.correct(at(day + 1))
        assertEquals(2, progress.overview(day + 1).streakDays)
        assertEquals(0, progress.overview(day + 3).streakDays)
    }

    @Test fun earlyExitUsesAnsweredQuestionsAndSplitsTimeAt0401() {
        val r = start()
        val boundary = at(day, 4, 1)
        r.save(ms = 500, now = boundary + 120)
        assertEquals(380L, progress.overview(day - 1).today.elapsed)
        assertEquals(120L, progress.overview(day).today.elapsed)
        assertEquals(r.id, dao.onDay(day - 1).single().id)
        assertEquals("—", progress.overview(day - 1).today.accuracy)
        r.correct()
        val old = r.run
        r.save(ms = 300, finish = true)
        progress.checkpoint(old, r.pos, noon + 5000, 5000)
        val late = r.pos.writing(r.card.answer).apply(r.deck, Move.ANSWER, r.prefs)
        progress.commit(Commit(late, old, r.prefs, noon + 6000, 6000))
        assertEquals(1L, dao.countAttempts())
        assertTrue(dao.run(r.id)!!.early)
        assertEquals(801L, dao.run(r.id)!!.elapsed)
        assertNull(dao.active(Slot.FREE.name))
        assertNull(dao.front(r.id))
        assertEquals(421L, progress.overview(day).today.elapsed)
        assertEquals("100%", RunMetrics.from(dao.results(r.id)).accuracy)
        val empty = start()
        empty.save(ms = 50, finish = true)
        assertEquals("—", RunMetrics.from(dao.results(empty.id)).accuracy)
        assertEquals(1, progress.overview(day).today.firstTries)
    }

    @Test fun consecutiveMasteryCanBeUndoneAcrossTheReport() {
        reopenDisk()
        val round = start(words.take(2))
        val first = round.card.word.id
        round.move(Move.MASTER, "first draft")
        val second = round.card.word.id
        val change = round.pos.writing("last draft").apply(round.deck, Move.MASTER, options, emptyList())
        val closed = round.run.copy(ended = noon, elapsed = 2)
        val action = progress.commit(Commit(change, closed, options, noon, 1))!!
        assertEquals(0, dao.undoCount(round.id))
        val back = progress.undoFinalMaster(action)
        assertEquals("last draft", back.position.draft)
        assertNull(dao.mark(second))
        assertEquals(1, back.undoCount)
        reopenDisk()
        progress.undo(round.id)
        val again = round.resume()
        assertEquals("first draft", again.position.draft)
        assertEquals(first, round.card.word.id)
        assertNull(dao.mark(first))
        assertEquals(0L, dao.countAttempts())
    }

    @Test fun finalMasterUndoRestoresMembershipAndRefusesStaleReport() {
        reopenDisk()
        dao.save(Mark(overeat.id, box = Box.OFTEN.name, lastTime = noon - 5))
        val original = dao.mark(overeat.id)
        fun finish(): FinalMaster {
            val round = start(words.take(1))
            val change = round.pos.writing("ove").apply(round.deck, Move.MASTER, options, emptyList())
            assertTrue(change.after.done)
            val run = round.run.copy(ended = noon, elapsed = 530)
            return progress.commit(Commit(change,run,options,noon,530))!!
        }
        val action = finish()
        val reopened = progress.undoFinalMaster(action)
        assertEquals(original, dao.mark(overeat.id))
        assertEquals("ove", reopened.position.draft)
        assertThrows(IllegalArgumentException::class.java) { progress.undoFinalMaster(action) }
        reopenDisk()
        assertEquals(530L, progress.resume(reopened.run.id).run.elapsed)
        assertEquals(530L,progress.overview(day).today.elapsed)
        assertEquals(0L,dao.countAttempts())
        progress.checkpoint(reopened.run.copy(ended=noon, early=true),reopened.position,noon,0)
        val stale = finish()
        progress.setBox(overeat.id, Box.WRONG)
        assertThrows(IllegalArgumentException::class.java) { progress.undoFinalMaster(stale) }
        assertEquals(Box.WRONG, dao.mark(overeat.id)!!.group)
        val other = finish()
        val live = start(words.takeLast(2))
        assertThrows(IllegalArgumentException::class.java) { progress.undoFinalMaster(other) }
        assertEquals(live.id,dao.activeRuns().single().run.id)
    }

    @Test fun replacementRequiresTheSameFreeCheckpointAndRollsBackWithTheNewDeck() {
        val old = start()
        old.correct()
        old.save(old.pos.writing("ra"), ms = 110, now = noon + 110)
        val consent = dao.activeRuns().single()
        val next = Deck.make(words.takeLast(2), listOf(Mode.SPELL), false)
        val changed = options.copy(goal = 17)
        assertThrows(IllegalArgumentException::class.java) {
            progress.launch(Slot.FREE, "新题单", next, changed)
        }
        assertThrows(IllegalArgumentException::class.java) {
            progress.launch(Slot.FREE, "空范围", Deck(emptyList(), emptyList(), 0), changed, consent)
        }
        assertThrows(IllegalArgumentException::class.java) {
            progress.launch(Slot.DRILL, "专项", next, changed, consent)
        }
        old.save(old.pos.writing("rai"), now = noon + 111)
        assertThrows(IllegalArgumentException::class.java) {
            progress.launch(Slot.FREE, "过期确认", next, changed, consent)
        }
        val current = dao.activeRuns().single()
        assertThrows(IllegalStateException::class.java) {
            progress.atomic {
                progress.launch(Slot.FREE, "新题单", next, changed, current)
                error("simulated failure before commit")
            }
        }
        assertEquals(current, dao.activeRuns().single())
        assertEquals("rai", old.resume().position.draft)
        assertEquals(options, progress.overview().options)
        assertEquals(1, dao.undoCount(old.id))
        assertEquals(1, dao.runs(10,0).size)
        assertEquals(1L, dao.countAttempts())
    }

    @Test fun confirmedFreeReplacementIsDurableAndLeavesUnrelatedDrillsAlone() {
        reopenDisk()
        val drill = start(slot = Slot.DRILL)
        drill.save(drill.pos.writing("ov"))
        val old = start()
        old.correct()
        old.move(Move.ANSWER, "no")
        old.save(ms = 450)
        val consent = dao.activeRuns().single { it.run.kind == Slot.FREE }
        val next = Deck.make(words.takeLast(2), listOf(Mode.SPELL), false)
        val settings = options.copy(goal = 17)
        val fresh = progress.launch(Slot.FREE, "新题单", next, settings, consent)
        assertThrows(IllegalArgumentException::class.java) {
            progress.launch(Slot.FREE, "重复确认", next, settings, consent)
        }
        progress.checkpoint(old.run, old.pos, noon + 100, 100)
        reopenDisk()
        assertEquals(2, dao.activeRuns().size)
        assertEquals("ov", drill.resume().position.draft)
        val closed = dao.run(old.id)!!
        assertTrue(closed.early && closed.ended >= closed.started)
        assertEquals(452L, closed.elapsed)
        assertNull(dao.front(old.id))
        assertEquals(0, dao.undoCount(old.id))
        assertEquals(2L, dao.countAttempts())
        assertEquals("50%", RunMetrics.from(dao.results(old.id)).accuracy)
        assertEquals(fresh.run.id, dao.active(Slot.FREE.name)!!.id)
        assertEquals(settings, progress.overview().options)
        val saved = progress.resume(fresh.run.id)
        assertEquals(next.ids, saved.deck.ids)
        assertEquals(0, saved.position.current)
        assertEquals(0, saved.metrics.answers)
    }

    @Test fun listeningFallbackAndFailedTransactionPreserveTheOriginalQuestion() {
        val r = start(modes = listOf(Mode.LISTEN))
        r.move(Move.SWITCH)
        val saved = r.resume()
        assertEquals(Mode.SPELL, r.card.mode)
        val bad = r.pos.writing("a").apply(r.deck, Move.ANSWER, r.prefs)
        assertThrows(IllegalStateException::class.java) {
            progress.atomic {
                progress.commit(Commit(bad, r.run.copy(elapsed = 99), r.prefs, noon, 98))
                error("rollback")
            }
        }
        assertEquals(0L, dao.countAttempts())
        assertTrue(dao.schedules().isEmpty())
        assertTrue(dao.allMarks().isEmpty())
        assertEquals(0, dao.undoCount(r.id))
        assertArrayEquals(saved.position.bytes(), r.resume().position.bytes())
        assertEquals(1L, progress.overview(day).today.elapsed)
        r.correct()
        assertEquals("SPELL", dao.attempts(r.id).single().mode)
        assertNull(dao.scheduled("overeat", "LISTEN"))
        assertEquals(Mode.LISTEN, r.card.mode)
    }

    @Test fun retryEscalationAndUndoRestorePriorScheduleAndBox() {
        val o = options.copy(wrongThreshold = 2, retry = Retry.NOW)
        val r = start(o = o)
        r.move(Move.ANSWER, "a")
        r.move(Move.ACK)
        val old = dao.mark("overeat")!!
        val pending = dao.scheduled("overeat", "SPELL")!!
        assertEquals(Box.WRONG, old.group)
        r.move(Move.ANSWER, "b")
        assertEquals(Box.OFTEN, dao.mark("overeat")!!.group)
        progress.undo(r.id)
        r.resume()
        assertEquals(old, dao.mark("overeat"))
        assertEquals(pending, dao.scheduled("overeat", "SPELL"))
        r.correct()
        assertTrue(dao.scheduled("overeat", "SPELL")!!.repaired)
        progress.undo(r.id)
        r.resume()
        assertEquals(old, dao.mark("overeat"))
        assertEquals(pending, dao.scheduled("overeat", "SPELL"))
        assertEquals(0, progress.overview(day).today.corrections)
        assertEquals(0, progress.overview(day).today.distinctRight)
    }

    @Test fun schedulesRespectDistinctBlanksEarlyReviewAndMode() {
        fun schedule() = dao.scheduled("overeat", Mode.CLOZE.name)!!
        fun practice(sample: Int, date: Long, wrong: Boolean = false) {
            val r = start(listOf(overeat), Slot.DRILL, listOf(Mode.CLOZE),
                options.copy(retry = Retry.ONCE), sample)
            if (wrong) {
                r.move(Move.ANSWER, "overeat", at(date))
                assertTrue(r.pos.feedback)
                assertTrue(r.pos.pending.isEmpty())
                assertTrue(r.resume().position.feedback)
                r.move(Move.ACK, now = at(date))
            } else r.correct(at(date))
            assertTrue(r.pos.done)
        }
        // Same text with different target inflections must keep two separate pending blanks.
        assertEquals(overeat.examples[0].prompt, overeat.examples[1].prompt)
        assertNotEquals(overeat.examples[0].answer, overeat.examples[1].answer)
        practice(0, day, true)
        practice(1, day, true)
        assertEquals(2, schedule().pendingCount())
        assertEquals(1, progress.overview(day).dueWords)
        assertEquals(2, dao.errors(day, "CLOZE", "例句词形", "overeat", "WRONG", 10, 0).size)
        assertTrue(dao.errors(day, "SPELL", "", "", "", 10, 0).isEmpty())
        practice(0, day)
        assertEquals(1, schedule().pendingCount())
        start(listOf(overeat), Slot.REVIEW, listOf(Mode.LISTEN)).correct()
        assertEquals(1, schedule().pendingCount())
        assertEquals(1, dao.scheduled("overeat", "LISTEN")!!.successes)
        practice(1, day)
        assertEquals(0, schedule().pendingCount())
        assertTrue(schedule().repaired)
        assertEquals(day + 1, schedule().due)
        assertEquals(0, progress.overview(day).dueWords)
        var due = day + 1
        for ((index, interval) in listOf(1, 3, 7, 14, 14).withIndex()) {
            practice(0, due)
            assertEquals(minOf(index + 1, 4), schedule().successes)
            if (interval > 1) practice(0, due + 1)
            due += interval
            assertEquals(due, schedule().due)
        }
        assertNotEquals(Box.MASTER, dao.mark("overeat")!!.group)
        progress.setBox("overeat", Box.MASTER)
        assertEquals(0, progress.overview(due).dueWords)
        progress.undo("")
        assertEquals(1, progress.overview(due).dueWords)
    }

    @Test fun notebookMembershipAliasesAndFolderDeletionAreReversible() {
        progress.setFolder("期末")
        val folder = dao.folders().single { it.title == "期末" }.id
        progress.setFolder("期末复习", folder)
        assertThrows(IllegalArgumentException::class.java) { progress.setFolder(" 期末复习 ") }
        assertThrows(IllegalArgumentException::class.java) { progress.removeFolder("star") }
        progress.bookmark("cat", setOf("star", folder))
        progress.bookmark("cat", setOf(folder))
        progress.undo("")
        assertEquals(setOf("star", folder), dao.foldersFor("cat").toSet())
        progress.bookmark("cat", emptySet())
        progress.removeFolder(folder)
        progress.undo("")
        assertEquals(listOf("star"), dao.foldersFor("cat"))
        val catalog = progress.catalog()
        val stars = options.copy(freeSource = "stars")
        assertEquals(listOf("cat"), progress.overview(day).freeWords(catalog, stars).map { it.id })
        progress.setBox("cat", Box.MASTER)
        assertTrue(progress.overview(day).freeWords(catalog, stars).isEmpty())
        assertEquals("cat", progress.overview(day).freeWords(catalog, stars.copy(freeSource = "master")).single().id)
        progress.undo("")
        assertNull(dao.mark("cat"))
        progress.saveAliases("cat", listOf("Kitty", " kitty ", " "))
        val aliases = progress.overview(day).aliases.getValue("cat")
        assertEquals(listOf("kitty"), aliases)
        val r = start(listOf(words[2]), o = options.copy(fuzzy = true))
        assertTrue(r.move(Move.ANSWER, "kitty", aliases = aliases).verdict!!.correct)
        assertEquals("kitty", dao.attempts(r.id).single().typed)
    }

    @Test fun importedChaptersSupportPracticePlanningAndAtomicFailure() {
        val csv = "英文,中文,例句\nrain,降雨,It will rain today.\nlook up,查阅,I [[look up]] a word."
        val rows = WordFiles.convert(WordFiles.read(csv.byteInputStream(), "words.csv")).rows
        progress.importRows("Extra", "A", rows)
        progress.importRows("extra", "B", listOf(ImportRow("dot", "点", "n.", "")))
        assertThrows(IllegalArgumentException::class.java) { progress.importRows("EXTRA", "a", rows) }
        assertThrows(IllegalArgumentException::class.java) { progress.importRows("BOOK2", "other", rows) }
        val invalid = List(151) { ImportRow("word$it", "释义", "", "") } + ImportRow("", "无英文", "", "")
        assertThrows(IllegalArgumentException::class.java) { progress.importRows("Extra", "C", invalid) }
        assertEquals(2, dao.sections().size)
        val c = progress.catalog()
        assertEquals(3, c.chapters.size)
        assertEquals(10, c.words.size)
        assertEquals(2, c.words.getValue("rain").examples.size)
        val units = c.range(chapter.id, c.chapters.last().id)
        val o = options.copy(units = units, quotas = mapOf("Extra" to 3), examUnits = units,
            exam = LocalDate.ofEpochDay(day + 3).toString())
        val state = progress.overview(day)
        assertEquals(10, state.freeWords(c, o).size)
        assertEquals("look up", state.freeWords(c, o.copy(scope = Scope.PHRASE)).single().id)
        assertEquals(4, state.examPlan(c, o)!!.quota)
        val fresh = state.newWords(c, o)
        assertEquals(listOf("rain", "look up", "dot"), fresh.map { it.id })
        val r = start(fresh, Slot.NEW, listOf(Mode.CLOZE), o.copy(modes = listOf(Mode.CLOZE)))
        assertEquals(3, r.deck.previews)
        repeat(3) { r.move(Move.NEXT) }
        repeat(2) { r.correct() }
        assertEquals(listOf("dot"), progress.overview(day).newWords(c, o).map { it.id })
        assertEquals(Mode.SPELL, r.card.mode)
        r.save(r.pos.writing("do"))
        progress.saveOptions(o.copy(modes = listOf(Mode.LISTEN)))
        assertEquals("do", r.resume().position.draft)
        assertEquals(Mode.SPELL, r.card.mode)
        r.correct()
        assertTrue(r.pos.done)
        assertEquals(listOf("CLOZE", "CLOZE", "SPELL"), dao.attempts(r.id).map { it.mode })
        assertTrue(dao.mark("dot")!!.learned)
        assertNull(dao.scheduled("dot", "CLOZE"))
        assertNotNull(dao.scheduled("dot", "SPELL"))
        assertTrue(progress.overview(day).newWords(c, o).isEmpty())
    }

    @Test fun thousandDurableCommitsAndChunkedDeckSurviveReopen() {
        reopenDisk()
        val random = Random(913)
        val large = List(1000) { i ->
            Word("term$i", Base64.encodeToString(random.nextBytes(384), Base64.NO_WRAP))
        }
        val r = start(large)
        assertTrue(dao.chunks(r.id).size >= 2)
        val times = LongArray(large.size)
        for (i in large.indices) {
            assertEquals("term$i", r.card.word.id)
            val start = SystemClock.elapsedRealtimeNanos()
            r.correct()
            times[i] = SystemClock.elapsedRealtimeNanos() - start
            if (i == 499) {
                reopenDisk()
                val half = r.resume()
                assertEquals(500, half.metrics.answers)
                assertEquals(500, half.position.pending.size)
                assertEquals(5, half.undoCount)
                assertEquals(large, half.deck.words)
            }
        }
        assertTrue(r.pos.done)
        reopenDisk()
        assertEquals(1000L, dao.countAttempts())
        assertEquals(1000, dao.schedules().size)
        assertEquals(DayTotals(day, 1000, 1000, 1000, 1000, 1000, 0, 1000), progress.overview(day).today)
        assertEquals(RunMetrics(1000, 1000, 1000, 0, 1000, 1000, 1000), RunMetrics.from(dao.results(r.id)))
        assertEquals(large, progress.deck(r.id).words)
        assertNull(dao.front(r.id))
        times.sort()
        Log.i("KryProgressQA", "1000 grade + WAL commits, microseconds: p50=${times[499]/1000}, " +
            "p95=${times[949]/1000}, p99=${times[989]/1000}, max=${times.last()/1000}")
    }
}
