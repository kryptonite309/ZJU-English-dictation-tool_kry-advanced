package io.github.kryptonite309.kry

import org.json.JSONArray
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AnswersTest {
    private fun cases(file: String): JSONArray =
        javaClass.getResourceAsStream("/$file")!!.bufferedReader().use { JSONArray(it.readText()) }

    @Test fun desktopGradingParity() {
        val tests = cases("desktop-answers.json")
        assertEquals(6554, tests.length())
        val testedShortAnswer = mutableSetOf<String>()
        for (i in 0 until tests.length()) {
            val row = tests.getJSONArray(i)
            val head = row.getString(0)
            val input = row.getString(1)
            val expected = if (row.isNull(2)) null else row.getString(2)
            // Reference.cs constructs a default desktop store: fuzzyAnswers is off.
            val actual = Answers.correct(head, input, expected, fuzzy = false)
            assertEquals("Desktop case $i $row", row.getBoolean(3), actual)
            if (input == "a" && expected == null) {
                testedShortAnswer.add(key(head))
                assertFalse("One letter must not pass $head", Answers.correct(head, input))
            }
        }
        assertEquals(1544, testedShortAnswer.size)
        assertEquals(275, testedShortAnswer.count(Answers::isPhrase))
        assertTrue(Answers.correct("a", "a"))
        assertFalse(Answers.correct("The apple", "a"))
    }

    @Test fun desktopClozeParity() {
        val examples = cases("desktop-clozes.json")
        assertEquals(1551, examples.length())
        var count = 0
        for (i in 0 until examples.length()) {
            val row = examples.getJSONArray(i)
            val expected = row.getJSONArray(2)
            val questions = List(expected.length()) { index ->
                val pair = expected.getJSONArray(index)
                Cloze(pair.getString(0), pair.getString(1))
            }
            val actual = Clozes.questions(row.getString(0), row.getString(1))
            assertEquals("Desktop example $i $row", questions, actual)
            count += actual.size
        }
        assertEquals(1487, count)
    }

    @Test fun controlsAreIndependent() {
        assertFalse(Answers.correct("colour / color", "color", fuzzy = false))
        assertTrue(Answers.correct("colour / color", "color", strict = true))
        assertFalse(Answers.correct("word(s)", "words"))
        assertFalse(Answers.correct("e-commerce", "e commerce"))
        assertFalse(Answers.correct("apple", "apple."))
        assertFalse(Answers.correct("apple", "ａｐｐｌｅ"))
        assertTrue(Answers.correct("go away", "ＧＯ－ａｗａｙ！", fuzzy = false))
        assertFalse(Answers.correct("go away", "go-away", strict = true))
        assertTrue(Answers.correct("go away", " GO   AWAY  ", strict = true))
        assertFalse(Answers.correct("take sth. out on sb.", "take it out on him", strict = true))
        assertFalse(Answers.correct("dive into / in", "in / into"))
        assertFalse(Answers.correct("dive into / in", "dive (in)"))
        assertFalse(Answers.correct("e.g.", " \uFEFF \u200B "))
        assertEquals("i'm ready", key("\uFEFF  I'\u200Bm\t\u00A0 READY\n"))
    }

    @Test fun clozeKeepsTheHiddenForm() {
        val head = "dive into / in"
        assertTrue(Answers.correct(head, "DIVED  IN!", "dived in"))
        assertFalse(Answers.correct(head, "DIVED  IN!", "dived in", strict = true))
        assertFalse(Answers.correct(head, "dive in", "dived in"))
        assertFalse(Answers.correct(head, "dived into", "dived in"))
        assertFalse(Answers.correct(head, "dived.", "dived"))
        assertFalse(Answers.correct(head, "my point", "your point"))
        assertFalse(Answers.correct(head, "it is true", "it's true"))
        assertFalse(Answers.correct(head, "takes out on", "takes it out on"))
        assertFalse(Answers.correct(head, "she has a point", "they have a point"))
        assertFalse(Answers.correct("overeat", "overeat", "overeats"))
        assertTrue(Answers.correct("overeat", "overeats", "overeats"))
        val aliases = listOf("jump right in")
        assertTrue(Answers.correct(head, "jump right in", strict = true, aliases = aliases))
        assertFalse(Answers.correct(head, "jump right in", fuzzy = false, aliases = aliases))
        assertFalse(Answers.correct(head, "jump right in", "dived in", aliases = aliases))
        assertTrue(Answers.correct(head, "jump right in", head, aliases = aliases))
    }

    @Test fun multiMarkSelectionAndDeduplication() {
        assertEquals(
            listOf(Cloze("She ________ it in the shop.", "wrote")),
            Clozes.questions("write", "She [[wrote]] it in the [[shop]].；she [[WROTE]] it in the shop.")
        )
        assertEquals(
            listOf(Cloze("She ________ him.", "took it out on")),
            Clozes.questions("take sth. out on sb.", "She [[took]] it [[out]] [[on]] him.")
        )
        assertEquals(
            listOf(Cloze("He went, then ________.", "went away")),
            Clozes.questions("go away", "He [[went]], then [[went away]].")
        )
        assertTrue(Clozes.questions("read", "I [[go]] to [[school]].；Another unmarked example.").isEmpty())
        assertEquals("A\nB; [[open", Clozes.plain("[[A\nB]]; [[open"))
        assertEquals("a+b", Clozes.plain("[[a]]+[[b]]"))
    }

    @Test fun malformedAndOversizedInputsStayBounded() {
        assertEquals(1, Answers.expand("go ((very) far) away").size)
        assertEquals(1, Answers.expand("go // away").size)
        assertEquals(1, Answers.expand("go " + "z".repeat(1024) + "/away").size)
        assertEquals(1, Answers.expand("go " + "(".repeat(100) + "far").size)
        assertFalse(Answers.correct("go away", "x".repeat(16384)))
        assertTrue(Answers.expand("a/b c/d e/f g/h i/j k/l m/n (x) (y)").size <= 96)
        assertTrue(Answers.expand("a/b/c ".repeat(40)).size <= 96)
        val incomplete = "[[".repeat(50000)
        assertTrue(Clozes.questions("test", incomplete).isEmpty())
        assertEquals(incomplete, Clozes.plain(incomplete))
    }
}
