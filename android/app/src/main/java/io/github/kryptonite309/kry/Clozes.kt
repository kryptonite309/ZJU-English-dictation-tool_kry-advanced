package io.github.kryptonite309.kry

data class Cloze(val prompt: String, val answer: String)

/** Matches the desktop ExampleCloze selection rules for built-in and imported books. */
object Clozes {
    private val token = Regex("""[A-Za-z]+(?:'[A-Za-z]+)?""")
    private val irregular = mapOf(
        "be" to listOf("am", "is", "are", "was", "were", "been", "being"),
        "do" to listOf("does", "did", "done", "doing"),
        "go" to listOf("goes", "went", "gone", "going"),
        "come" to listOf("comes", "came", "coming"),
        "get" to listOf("gets", "got", "gotten", "getting"),
        "have" to listOf("has", "had", "having"),
        "make" to listOf("makes", "made", "making"),
        "run" to listOf("runs", "ran", "running"),
        "speak" to listOf("speaks", "spoke", "spoken", "speaking"),
        "take" to listOf("takes", "took", "taken", "taking"),
        "teach" to listOf("teaches", "taught", "teaching"),
        "write" to listOf("writes", "wrote", "written", "writing")
    )

    fun questions(head: String, raw: String): List<Cloze> {
        if ("[[" !in raw) return emptyList()
        val headTokens = tokens(clean(head.substringBefore(',')))
        val family by lazy(LazyThreadSafetyMode.NONE) { forms(headTokens) }
        val seen = HashSet<String>()
        return buildList {
            for (part in raw.splitToSequence('；')) {
                val sentence = part.trim()
                val marks = markers(sentence)
                if (marks.isEmpty()) continue
                val selected = if (marks.size == 1) marks else {
                    val related = marks.filter { span ->
                        tokens(sentence.substring(span)).any { it in family }
                    }
                    if (related.isEmpty()) continue
                    if (headTokens.size <= 1) listOf(related.first())
                    else {
                        // A complete phrase takes priority over separate marked
                        // words. Otherwise include all unmarked text in between.
                        val whole = related.firstOrNull { tokens(sentence.substring(it)).size > 1 }
                        if (whole == null) related else listOf(whole)
                    }
                }
                val start = selected.first().first
                val end = selected.last().last + 1
                val answer = plain(sentence.substring(start, end)).trim()
                if (answer.isEmpty()) continue
                val prompt = plain(sentence.substring(0, start)) + "________" + plain(sentence.substring(end))
                val identity = clean(prompt).lowercase() + '\u001f' + clean(answer).lowercase()
                if (seen.add(identity)) add(Cloze(prompt, answer))
            }
        }
    }

    /** Scan linearly, including when a malformed import contains many unmatched "[[". */
    private fun markers(raw: String): List<IntRange> = buildList {
        var cursor = 0
        while (cursor < raw.length) {
            val start = raw.indexOf("[[", cursor)
            if (start < 0) break
            val end = raw.indexOf("]]", start + 2)
            if (end < 0) break
            cursor = end + 2
            add(start until cursor)
        }
    }

    fun plain(raw: String): String {
        if ("[[" !in raw) return raw
        return buildString(raw.length) {
            var cursor = 0
            for (mark in markers(raw)) {
                append(raw, cursor, mark.first)
                append(raw, mark.first + 2, mark.last - 1)
                cursor = mark.last + 1
            }
            append(raw, cursor, raw.length)
        }
    }

    private fun tokens(raw: String) = token.findAll(raw).map { it.value.lowercase() }.toList()

    // This morphology is used only to choose the blank. It never widens the
    // set of acceptable responses to a cloze.
    private fun forms(lemmas: List<String>): Set<String> = buildSet {
        for (lemma in lemmas) {
            add(lemma)
            irregular[lemma]?.let { addAll(it) }
            add(lemma + "s")
            add(lemma + "es")
            add(lemma + "ed")
            add(lemma + "ing")
            if (lemma.length > 1) when (lemma.last()) {
                'e' -> {
                    add(lemma + "d")
                    add(lemma.dropLast(1) + "ing")
                }
                'y' -> {
                    add(lemma.dropLast(1) + "ies")
                    add(lemma.dropLast(1) + "ied")
                }
            }
            if (lemma.length >= 3 && lemma.last() !in "aeiou" && lemma[lemma.lastIndex - 1] in "aeiou") {
                add(lemma + lemma.last() + "ing")
                add(lemma + lemma.last() + "ed")
            }
        }
    }
}
