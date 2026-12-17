package io.github.kryptonite309.kry

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.File

class CatalogTest {
    private val assets = File("src/main/assets")
    private val catalog by lazy { Catalog(Catalog.builtIn(File(assets,"catalog.json").inputStream())) }

    @Test fun exactMobileContentsAndClozeAnswers() {
        assertEquals(listOf("book2","book3"),catalog.books.keys.toList())
        assertEquals(32,catalog.chapters.size)
        assertEquals(listOf(773,777),catalog.books.values.map { cs -> cs.flatMap { it.words }.distinctBy { it.id }.size })
        assertEquals(1551,catalog.chapters.sumOf { it.words.size })
        assertEquals(1544,catalog.words.size)
        assertEquals(275,catalog.words.values.count { it.phrase })
        assertEquals(1489,catalog.chapters.sumOf { ch -> ch.words.sumOf { it.examples.size } })
        for (chapter in catalog.chapters) for (w in chapter.words) {
            assertTrue(w.id,w.gloss.any { it in '\u3400'..'\u9fff' })
            assertEquals(w.id,w.examples,Clozes.questions(w.term,w.raw))
            for (eg in w.examples) {
                assertTrue(w.id,eg.prompt.contains("________"))
                assertTrue(w.id,eg.answer.length in 1..512)
                assertTrue(w.id,Answers.correct(w.term,eg.answer,eg.answer))
            }
        }
        assertEquals("缅因州（位于美国东北部）",catalog.words.getValue("maine").gloss)
        assertEquals("cheated",catalog.words.getValue("cheat death / fate").examples.single().answer)
        assertEquals("rose to fame",catalog.words.getValue("rise to prominence / fame / power").examples.single().answer)
    }

    @Test fun everySpokenVariantCanBeEnteredAsHeard() {
        val list = JSONArray(File("../tools/lexicon.json").readText())
        assertEquals(1544,list.length())
        repeat(list.length()) {
            val row = list.getJSONArray(it)
            val word = catalog.words.getValue(row.getString(0))
            val spoken = row.getString(1)
            assertTrue("${word.term} → $spoken",Answers.correct(word.term,spoken,strict=false,fuzzy=false))
        }
    }

    @Test fun bundledVoiceIndexIsContiguousAndComplete() {
        val index = JSONObject(File(assets,"voice-index.json").readText())
        val audio = File(assets,"voices.kry").readBytes()
        assertEquals(catalog.words.keys,index.keys().asSequence().toSet())
        val ranges = index.keys().asSequence().toSet().flatMap { term ->
            val row = index.getJSONArray(term)
            assertEquals(4,row.length())
            listOf(row.getInt(0) to row.getInt(1),row.getInt(2) to row.getInt(3))
        }.sortedBy { it.first }
        var next = 0
        for ((start,size) in ranges) {
            assertEquals(next,start)
            assertTrue(size > 100)
            assertEquals("OggS",String(audio,start,4,Charsets.US_ASCII))
            next += size
        }
        assertEquals(3088,ranges.size)
        assertEquals(audio.size,next)
        assertTrue(audio.size < 24_400_000)
    }

    @Test fun allUnitsRoundTripAndCrossBookReview() {
        val selected = catalog.range("book2\u001funit8-1","book3\u001funit1-2")
        assertEquals(4,selected.size)
        assertEquals(182,catalog.selected(selected,Order.SOURCE,Scope.ALL).size)
        val deck = Deck.make(catalog.words.values.toList(),Options().modes,true)
        val copy = Deck.thaw(ByteArrayInputStream(deck.freeze()))
        assertEquals(deck,copy)
        assertTrue(deck.total > 4000)
        assertEquals(1544,deck.previews)
        for (id in deck.tasks.indices) assertEquals(deck.card(id),copy.card(id))
    }
}
