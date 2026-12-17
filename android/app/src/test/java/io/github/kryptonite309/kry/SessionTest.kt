package io.github.kryptonite309.kry

import org.junit.Assert.*
import org.junit.Test
import java.time.LocalDate
import java.time.ZoneId
import java.time.ZonedDateTime
import java.io.ByteArrayInputStream
import kotlin.random.Random

class SessionTest {
    private val words = listOf("one", "two", "three", "four").map { Word(it, "数", "num.") }
    private val deck = Deck.make(words, listOf(Mode.SPELL), false)
    private val defaults = Options()
    private fun Position.answer(text: String, retry: Retry = Retry.TAIL) =
        writing(text).apply(deck, Move.ANSWER, defaults.copy(retry = retry))
    private fun Position.ack() = apply(deck, Move.ACK, defaults).after

    @Test fun stickyQueueAndFirstTryIdentity() {
        var p = deck.begin()
        val a = p.answer("a")
        assertTrue(a.first)
        assertFalse(a.verdict!!.correct)
        assertEquals("one", a.after.card(deck).answer)
        assertArrayEquals(intArrayOf(1,2,3,0), a.after.pending)
        p = a.after.ack().answer("oops").after.ack()
        assertArrayEquals(intArrayOf(2,3,0,1), p.pending)
        p = p.answer("three").after.answer("four").after
        val retry = p.answer("x")
        assertFalse(retry.first)
        assertArrayEquals(intArrayOf(1,0), retry.after.pending)
        val second = retry.after.ack().answer("two")
        assertFalse(second.first)
        p = second.after.answer("one").after
        assertTrue(p.done)
        assertEquals(4, p.attempted.cardinality())
    }

    @Test fun immediateAndOnceAreDistinctEvenOnLastWord() {
        val immediate = deck.begin().answer("x", Retry.NOW).after.ack()
        assertEquals("one", immediate.card(deck).answer)
        assertFalse(immediate.answer("one").first)
        var p = deck.begin()
        repeat(4) {
            val failed = p.answer("z", Retry.ONCE)
            assertFalse(failed.after.done)
            assertTrue(failed.after.feedback)
            p = failed.after.ack()
        }
        assertTrue(p.done)
        assertTrue(runCatching { p.ack() }.isFailure)
    }

    @Test fun frozenTasksResumeHintsInputAndSwitch() {
        val overeat = Word.custom("overeat","暴食","v.","She [[overeats]] under stress.；He [[overate]].")
        val original = Deck.make(listOf(overeat), listOf(Mode.CLOZE, Mode.LISTEN, Mode.SPELL), true)
        val round = Deck.thaw(ByteArrayInputStream(original.freeze()))
        assertEquals(original, round)
        val p = round.begin().apply(round, Move.NEXT, defaults).after.reveal(true, Mode.CLOZE).writing("over")
        val recovered = Position.parse(p.bytes(), round.tasks.size)
        assertEquals("over", recovered.draft)
        assertEquals(1, recovered.hint)
        assertEquals(2, recovered.reveal(true, Mode.CLOZE).hint)
        val failed = recovered.writing("overeat").apply(round, Move.ANSWER, defaults)
        assertEquals("例句词形", failed.verdict?.difference?.kind)
        assertEquals("overeats", failed.after.card(round).answer)
        val next = failed.after.apply(round, Move.ACK, defaults).after
        val switched = next.apply(round, Move.SWITCH, defaults).after
        assertEquals(Mode.SPELL, Position.parse(switched.bytes(), round.tasks.size).card(round).mode)
        assertEquals(Mode.LISTEN, next.card(round).mode)
        val end = switched.apply(round, Move.MASTER, defaults)
        assertTrue(end.after.done)
    }

    @Test fun crossBookRangeKeepsBothDefinitions() {
        val a = Chapter("book2","unit8-1",words.take(2))
        val b = Chapter("book2","unit8-2",listOf(Word.custom("dive into / in","投入","","I [[dive into]] it.")))
        val c = Chapter("book3","unit1-1",listOf(Word("One","一个"), Word("five","五")))
        val d = Chapter("book3","unit1-2",words.drop(2))
        val catalog = Catalog(listOf(a,b,c,d))
        val selected = catalog.range(d.id, a.id)
        assertEquals(4, selected.size)
        val rows = catalog.selected(selected,Order.SOURCE, Scope.ALL)
        assertEquals(6, rows.size)
        assertEquals("数\n一个",rows.first().meaning)
        assertEquals(5,catalog.selected(selected,Order.UNIT,Scope.WORD, Random(3)).size)
        assertEquals(1,catalog.selected(selected,Order.MIX,Scope.PHRASE,Random(3)).size)
        val round = Deck.make(rows,listOf(Mode.CLOZE),false)
        assertEquals(6, round.total)
        assertEquals(1, round.tasks.count { it.mode == Mode.CLOZE })
        assertEquals(5, round.tasks.count { it.mode == Mode.SPELL })
        assertEquals(defaults, Options.parse(defaults.json()))
    }

    @Test fun localDayAndSchedule() {
        val zone = ZoneId.of("Asia/Shanghai")
        val at = ZonedDateTime.of(2026,12,17,4,1,0,0,zone).toInstant().toEpochMilli()
        assertEquals(LocalDate.of(2026,12,16),dayAt(at-1,zone))
        assertEquals(LocalDate.of(2026,12,17),dayAt(at,zone))
        val a = Attempt(session="1",task=0,word="word",mode="SPELL",day=1L,time=0L,firstTry=true,correct=true,
            typed="word",expected="word",prompt="",category="")
        var s = advance(null,a)
        assertEquals(2L,s.due)
        s = advance(s,a.copy(day=2))
        assertEquals(5L,s.due)
        s = advance(s,a.copy(day=2, firstTry=false))
        assertEquals(5L,s.due)
        assertEquals(2,s.successes)
        s = advance(s,a.copy(day=3))
        assertEquals(5L,s.due)
        s = advance(s,a.copy(day=5))
        assertEquals(12L,s.due)
        s = advance(s,a.copy(day=12))
        assertEquals(26L,s.due)
        s = advance(s,a.copy(day=13,correct=false,prompt="first"))
        s = advance(s,a.copy(day=13,correct=false,prompt="second"))
        assertEquals(13L,s.due)
        assertEquals(2,s.pendingCount())
        s = advance(s,a.copy(day=14,prompt="second"))
        assertEquals(1,s.pendingCount())
        s = advance(s,a.copy(day=15,prompt="first"))
        assertEquals(16L,s.due)
        assertTrue(s.repaired)
        assertEquals(0,s.successes)
    }

    @Test fun manualMasteryOnlyAndNoEmptyPercentage() {
        var m = Mark("term")
        repeat(15) { m = m.recorded(true, true, 12L, defaults) }
        assertTrue(m.learned)
        assertEquals(Box.NONE,m.group)
        repeat(3) { m = m.recorded(false, false, 14L, defaults) }
        assertEquals(Box.OFTEN, m.group)
        m = m.copy(box = Box.MASTER.name).recorded(false, false, 30, defaults)
        assertEquals(Box.MASTER,m.group)
        assertEquals("—",RunMetrics.from(emptyList()).accuracy)
        val report = RunMetrics.from(listOf(QuestionResult(0,false,true,"a"),
            QuestionResult(0,true,false,"a"), QuestionResult(1,true,true,"b")))
        assertEquals("50%",report.accuracy)
        assertEquals(1,report.corrections)
        assertEquals(2,report.bestStreak)
    }

    @Test fun thousandAnswersNeverDropOrRepeat() {
        val d = Deck.make(List(1000) { Word("w$it","第 $it 个") },listOf(Mode.SPELL),false)
        var p = d.begin()
        val first = mutableSetOf<Int>()
        var count = 0
        while (!p.done) {
            require(++count < 1500)
            val card = p.card(d)
            val typed = if (card.id % 5 == 0 && !p.attempted[card.id]) "a" else card.answer
            val move = p.writing(typed).apply(d, Move.ANSWER, defaults)
            assertEquals(first.add(card.id),move.first)
            p = move.after
            if (p.feedback) p = p.apply(d,Move.ACK,defaults).after
            if (count % 13 == 0) p = Position.parse(p.bytes(),d.tasks.size)
        }
        assertEquals(1200,count)
        assertEquals(1000,first.size)
    }
}
