package io.github.kryptonite309.kry

import org.junit.Assert.*
import org.junit.Test
import java.io.File

class ClozeCoverageTest {
    private val cloze = listOf(Mode.CLOZE)
    private val settings = Options(freeModes = cloze, modes = cloze)
    private val dashboard = Dashboard(settings, emptyList(), emptyMap(), emptyList(), emptyList(),
        emptyMap(), emptyMap(), emptyMap(), 0, emptySet(), 0)
    private val catalog by lazy { Catalog(Catalog.builtIn(File("src/main/assets/catalog.json").inputStream())) }
    private val rain = Word.custom("rain", "下雨", "", "It [[rains]].；It [[rained]].")
    private val sun = Word("sun", "太阳")

    @Test fun bookThreeCoversEveryWordIncludingUnitSixPartTwo() {
        val units = catalog.range("book3\u001funit5-1", "book3\u001funit7-2")
        assertEquals(6, units.size)
        val ranges = listOf(
            Triple(units, 272, 48),
            Triple(setOf("book3\u001funit6-2"), 48, 21),
            Triple(catalog.byChapter.keys, 1544, 307)
        )
        for ((ids, total, missing) in ranges) {
            val selection = dashboard.freePlan(catalog, settings.copy(units = ids))
            assertEquals(total, selection.available)
            assertEquals(total, selection.words.size)
            assertEquals(missing, selection.extraSpelling)
            assertEquals(missing, selection.missingCount)
            val deck = Deck.make(selection.words, cloze, false)
            assertEquals(total, deck.total)
            assertEquals(total, deck.ids.distinct().size)
            assertEquals(deck.words.indices.toList(), deck.tasks.map { it.word })
            assertEquals(total - missing, deck.tasks.count { it.mode == Mode.CLOZE })
            assertEquals(selection.missingOnly.map { it.id },
                deck.tasks.filter { it.mode == Mode.SPELL }.map { deck.words[it.word].id })
            assertTrue(selection.missingOnly.any { it.id == "insulin" })
            assertTrue(selection.missingOnly.any { it.id == "snapchat" })
            assertTrue(selection.missingOnly.none { it.hasCloze })
            var pos = deck.begin()
            repeat(total) {
                val card = pos.card(deck)
                val change = pos.writing(card.answer).apply(deck, Move.ANSWER, settings)
                assertTrue(card.word.id, change.verdict!!.correct)
                pos = change.after
            }
            assertTrue(pos.done)
        }
    }

    @Test fun entirelyMissingOrUnusableSamplesBecomeOrdinarySpellingInSourceOrder() {
        val source = listOf(sun, Word.custom("tea", "茶", "", "This is not marked."),
            Word("day", "日", examples = listOf(Cloze("It is a day.", "day"))),
            Word("cat", "猫", examples = listOf(Cloze("A ________.", " "))),
            Word("boat", "船", examples = listOf(Cloze("________.", "boat"))),
            Word("air", "空气", examples = listOf(Cloze("In the ________.", "a".repeat(513)))))
        val deck = Deck.make(source, listOf(Mode.SHOW, Mode.CLOZE, Mode.CLOZE), true)
        assertEquals(source.map { it.id }, deck.ids)
        assertEquals(source.size, deck.previews)
        assertEquals(source.size, deck.total)
        assertEquals(List(source.size) { Mode.SHOW } + List(source.size) { Mode.SPELL }, deck.tasks.map { it.mode })
        assertTrue(deck.tasks.all { it.sample == -1 })
        assertEquals(deck, Deck.thaw(deck.freeze().inputStream()))
        assertThrows(IllegalArgumentException::class.java) { Deck.make(emptyList(), cloze, false) }
        assertThrows(IllegalArgumentException::class.java) { Deck.make(source, listOf(Mode.SHOW), false) }
    }

    @Test fun duplicateWordsUseValidMergedExamplesAndDoNotShiftTheirNeighbours() {
        val damaged = Word("RAIN", "雨", examples = listOf(Cloze("Missing context", "")))
        val deck = Deck.make(listOf(sun, damaged, Word("Moon", "月"), rain), cloze, false, 0)
        assertEquals(listOf("sun", "rain", "moon"), deck.ids)
        assertEquals(listOf(Mode.SPELL, Mode.CLOZE, Mode.SPELL), deck.tasks.map { it.mode })
        assertEquals("rained", deck.card(1).answer)
        assertEquals("雨\n下雨", deck.card(1).word.meaning)
        assertEquals("Moon", deck.card(2).answer)
    }

    @Test fun listeningAndMixedQuestionOrdersDoNotGetExtraSpelling() {
        val source = listOf(sun, rain)
        val listen = listOf(Task(0, Mode.LISTEN), Task(1, Mode.LISTEN))
        val spell = listOf(Task(0, Mode.SPELL), Task(1, Mode.SPELL))
        val blank = listOf(Task(1, Mode.CLOZE, 1))
        for ((types, expected) in listOf(
            listOf(Mode.LISTEN) to listen,
            listOf(Mode.CLOZE, Mode.LISTEN) to blank + listen,
            listOf(Mode.LISTEN, Mode.CLOZE) to listen + blank,
            listOf(Mode.SPELL, Mode.CLOZE) to spell + blank,
            listOf(Mode.CLOZE, Mode.SPELL) to blank + spell,
            listOf(Mode.LISTEN, Mode.CLOZE, Mode.SPELL) to listen + blank + spell,
            listOf(Mode.CLOZE, Mode.CLOZE, Mode.LISTEN, Mode.LISTEN) to blank + listen
        )) {
            val deck = Deck.make(source, types, false)
            assertEquals(types.toString(), expected, deck.tasks)
            assertEquals(source, deck.words)
        }
    }

    @Test fun catchUpIsFilteredBeforeTheCapAndNeverChangesRegularSettings() {
        val chapter = Chapter("extra", "U", listOf(rain, sun, Word("lake", "湖"), Word("look up", "查找")))
        val c = Catalog(listOf(chapter))
        val o = settings.copy(units = setOf(chapter.id), perRound = 1)
        val first = dashboard.freePlan(c, o)
        assertEquals(listOf(rain), first.words)
        assertEquals(0, first.extraSpelling)
        assertEquals(3, first.missingCount)
        assertEquals(listOf(sun), first.missingOnly)
        val marked = dashboard.copy(marks = mapOf("sun" to Mark("sun", Box.MASTER.name)))
        val second = marked.freePlan(c, o.copy(scope = Scope.WORD))
        assertEquals(2, second.available)
        assertEquals("lake", second.missingOnly.single().id)
        val third = marked.freePlan(c, o.copy(scope = Scope.PHRASE))
        assertEquals(1, third.extraSpelling)
        assertEquals("look up", third.words.single().id)
        assertEquals(0, dashboard.freePlan(c, o.copy(perRound = 0,
            freeModes = listOf(Mode.CLOZE, Mode.LISTEN))).extraSpelling)
        assertEquals(o, Options.parse(o.json()))
    }

    @Test fun displayedCountsFollowTheActualLimitedRandomDraw() {
        val units = catalog.range("book3\u001funit5-1", "book3\u001funit7-2")
        for (order in Order.entries) {
            val selection = dashboard.freePlan(catalog, settings.copy(units = units, perRound = 31, order = order))
            val deck = Deck.make(selection.words, cloze, false)
            assertEquals(31, deck.total)
            assertEquals(selection.extraSpelling, deck.tasks.count { it.mode == Mode.SPELL })
            assertEquals(31, selection.missingOnly.size)
            assertEquals(48, selection.missingCount)
        }
    }

    @Test fun oldFrozenDeckAndNewFallbackRetryRestoreExactly() {
        // This is the pre-fix layout. Thawing must never regenerate its questions.
        val old = Deck(listOf(rain), listOf(Task(0, Mode.CLOZE, 1)), 0)
        val oldDraft = old.begin().writing("rai")
        val restored = Deck.thaw(old.freeze().inputStream())
        assertEquals(old, restored)
        assertEquals("rained", Position.parse(oldDraft.bytes(), restored.tasks.size).card(restored).answer)

        val deck = Deck.make(listOf(sun, rain), cloze, false)
        val wrong = deck.begin().writing("a").apply(deck, Move.ANSWER, settings)
        assertEquals(Mode.SPELL, wrong.card.mode)
        assertArrayEquals(intArrayOf(1, 0), wrong.after.pending)
        val copy = Deck.thaw(deck.freeze().inputStream())
        var pos = Position.parse(wrong.after.bytes(), copy.tasks.size)
        assertTrue(pos.feedback)
        assertEquals("a", pos.draft)
        pos = pos.apply(copy, Move.ACK, settings).after
        assertEquals(Mode.CLOZE, pos.card(copy).mode)
        pos = pos.writing(pos.card(copy).answer).apply(copy, Move.ANSWER, settings).after
        val repair = pos.writing("sun").apply(copy, Move.ANSWER, settings)
        assertFalse(repair.first)
        assertTrue(repair.after.done)
    }
}
