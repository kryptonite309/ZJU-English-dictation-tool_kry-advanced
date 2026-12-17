package io.github.kryptonite309.kry

private val gaps = Regex("""[\s\p{Z}\u0085]+""")

/** Keep the original spelling and case for display. */
fun clean(value: String): String = value
    .replace("\uFEFF", "")
    .replace("\u200B", "")
    .replace('\u00A0', ' ')
    .trim { it.isWhitespace() || it == '\u0085' }

/** Shared by the vocabulary, learning history, voice index and grading. */
fun key(value: String): String {
    // The vast majority of entries are single ASCII words. Keep catalog loading
    // and the common keystroke path free of regex allocations for these.
    if (value.all { it in '!'..'~' }) return value.lowercase()
    return gaps.replace(clean(value), " ").lowercase()
}

/**
 * Port of PhraseAnswers.cs and StudyStore.IsCorrect. Only dictionary entries are
 * patterns. A learner's input cannot introduce alternatives or optional words.
 */
object Answers {
    private const val MAX_LENGTH = 512
    private const val MAX_CHOICES = 96
    private val parentheses = Regex("""\(([^()]*)\)""")
    private val joint = Regex("""\s*/\s*""")
    private val dashes = Regex("""(?<=\w)\s*[‐‑‒–—-]\s*(?=\w)""")
    private val ellipsis = Regex("""(?:[⋯…]+|\.{3,}|[·•]{3,})""")
    private val person = Regex("""\b(?:s\.?b|s\.o)\.?(?=\s*'\s*s\b|\s|$|/|\))""")
    private val thing = Regex("""\bs\.?t\.?h\.?(?=\s*'\s*s\b|\s|$|/|\))""")
    private val possessive = Regex("""\b(sb|sth|one|someone|somebody)\s*'\s*s\b""")
    private val inlineSlot = Regex("""(?<=\w)[(（](?:sb\.?|sth\.?|oneself)[)）](?=\w)""")
    private val initial = Regex("""(?<!\w)([a-z])\.(?=(?:[a-z]\.)|\s+[a-z])""")
    private val shortBe = Regex("""\b(?:(i)'m|(we|you|they)'re|(he|she|it)'s)\b""")
    private val people = setOf("sb", "somebody", "someone", "me", "you", "him", "her", "us", "them")
    private val things = setOf("sth", "something", "it", "this", "that", "them", "these", "those")
    private val owners = setOf(
        "one's", "ones", "sb's", "sbs", "somebody's", "someone's",
        "my", "your", "his", "her", "its", "our", "their"
    )
    private val selves = setOf(
        "oneself", "myself", "yourself", "yourselves", "himself",
        "herself", "itself", "ourselves", "themselves"
    )
    private val particles = (
        "about above across after against along among around as at away back before behind below beside between " +
            "beyond by down for from in into of off on onto out over round through throughout to towards under " +
            "up upon with without"
        ).split(' ').toSet()

    fun correct(
        head: String,
        input: String,
        cloze: String? = null,
        strict: Boolean = false,
        fuzzy: Boolean = true,
        aliases: List<String> = emptyList()
    ): Boolean {
        val typed = key(input)
        if (typed.isEmpty()) return false
        val expected = key(cloze ?: head)
        if (expected.isEmpty()) return false
        if (typed == expected) return true
        // A cloze may need an inflected or partial answer. An alias can replace
        // only the complete, unchanged headword.
        val extra = if (fuzzy && aliases.isNotEmpty() && (cloze == null || expected == key(head))) {
            aliases.map(::key).filter(String::isNotEmpty)
        } else emptyList()
        if (typed in extra) return true
        if (cloze != null) {
            if (strict) return false
            val rendered = typography(typed)
            return rendered.isNotEmpty() && (listOf(expected) + extra).any {
                isPhrase(it) && typography(it) == rendered
            }
        }

        val phrase = isPhrase(head)
        if ((phrase && strict) || (!phrase && !fuzzy)) return false
        if (!phrase && '/' !in head && '／' !in head) return false
        val choices = expand(head)
        if (typed in choices) return true
        if (!phrase || input.length > MAX_LENGTH) return false
        val actual = withSubject(notation(typography(typed)))
        if (actual.none(Char::isLetterOrDigit)) return false
        val entered = actual.split(' ')
        return (choices + extra).any { variant ->
            if (variant.length > MAX_LENGTH) return@any false
            val pattern = withSubject(notation(typography(variant)))
            actual == pattern || (pattern.none { it == '(' || it == ')' || it == '/' } &&
                matchTokens(entered, pattern.split(' ')))
        }
    }

    fun isPhrase(head: String): Boolean {
        if (head.isEmpty() || head.length > MAX_LENGTH) return false
        if (head.all { it in 'a'..'z' || it in 'A'..'Z' || it == '-' }) return false
        var text = key(head).replace('／', '/')
        // A slash between two spellings does not make them a phrase.
        if ('/' in text) text = joint.replace(text, "/")
        return ' ' in text || inlineSlot.containsMatchIn(text) ||
            (ellipsis.containsMatchIn(text) && ' ' in ellipsis.replace(text, " ").trim())
    }

    /** Typography only. This path must never expand slots or change a cloze's wording. */
    private fun typography(normalized: String): String {
        if (normalized.length > MAX_LENGTH ||
            normalized.all { it == ' ' || it.code < 128 && it.isLetterOrDigit() }) return normalized
        var text = buildString(normalized.length) {
            for (c in normalized) append(if (c in '！'..'～') (c - 0xfee0) else c)
        }.lowercase().replace('’', '\'').replace('‘', '\'').replace('ʼ', '\'')
            .replace('“', '"').replace('”', '"')
        text = trimEnd(ellipsis.replace(text, " … "))
        if (text.length >= 2 && (text[0] == '"' || text[0] == '\'') && text[0] == text.last()) {
            text = trimEnd(text.substring(1, text.lastIndex))
        }
        return gaps.replace(dashes.replace(text, " "), " ").trim()
    }

    private fun trimEnd(text: String) =
        text.trim().trimEnd('.', '?', '!', ',', '。', '，', ';', ':', '、').trim()

    private fun notation(value: String): String {
        var text = value
        if ('.' in text) {
            text = thing.replace(person.replace(text, "sb"), "sth")
            if ('.' in text) text = gaps.replace(initial.replace(text, "$1 "), " ").trim()
        }
        if ('\'' in text) text = possessive.replace(text, "$1's")
        return if ('/' in text) joint.replace(text, " / ").trim() else text
    }

    private fun withSubject(value: String): String {
        if ('\'' !in value) return value
        return shortBe.replace(value) {
            val groups = it.groupValues
            when {
                groups[1].isNotEmpty() -> "i am"
                groups[2].isNotEmpty() -> groups[2] + " are"
                else -> groups[3] + " is"
            }
        }
    }

    fun expand(head: String): List<String> {
        val literal = key(head)
        if (literal.isEmpty()) return emptyList()
        val values = linkedSetOf(literal)
        if (head.length > MAX_LENGTH) return values.toList()
        if (!isPhrase(literal)) {
            val spellings = joint.split(literal.replace('／', '/'))
            if (spellings.size in 2..12 && spellings.none(String::isEmpty)) values.addAll(spellings)
            return values.toList()
        }

        val pattern = notation(typography(literal))
        val groups = parentheses.findAll(pattern).toList()
        if (groups.size > 6 || groups.size != pattern.count { it == '(' } ||
            groups.size != pattern.count { it == ')' } || pattern.count { it == '/' } > 11) {
            return values.toList()
        }

        // Expand each parenthesis locally. Keep suffixes attached as in water(s),
        // but allow a word boundary on each side of a slot like put(sth.)on.
        var forms = listOf("")
        var start = 0
        for (group in groups) {
            val prefix = pattern.substring(start, group.range.first)
            val inner = group.groupValues[1].trim()
            val split = slot(inner) || inner == "oneself" || inner == "one's" || inner == "sb's" || ' ' in inner
            val pad = if (split) " " else ""
            val choices = choices(inner, scoped = true)
            if (choices.isEmpty()) return values.toList()
            val variants = listOf(pad) + choices.map { pad + it + pad }
            forms = combine(forms, variants) { form, value -> form + prefix + value }
            start = group.range.last + 1
        }
        val tail = pattern.substring(start)
        for (form in forms) {
            val compact = gaps.replace(form + tail, " ").trim()
            for (choice in choices(compact, scoped = false)) {
                if (choice.any(Char::isLetterOrDigit)) values.add(choice)
                if (values.size >= MAX_CHOICES) return values.toList()
            }
        }
        return values.toList()
    }

    /** Cap each product as it is generated, not just the final result. */
    private inline fun combine(
        left: List<String>,
        right: List<String>,
        join: (String, String) -> String
    ): List<String> {
        val result = ArrayList<String>(minOf(left.size * right.size, MAX_CHOICES))
        for (a in left) for (b in right) {
            result.add(join(a, b))
            if (result.size == MAX_CHOICES) return result
        }
        return result
    }

    private fun choices(form: String, scoped: Boolean): List<String> {
        if (form.isEmpty()) return emptyList()
        if ('/' !in form) return listOf(form)
        val parts = joint.split(form)
        if (parts.any(String::isEmpty) || parts.size > 12) return emptyList()
        val branches = parts.map { it.split(' ') }
        if (branches.size == 2) {
            // "prefer to do sth. / doing sth." has two alternative complements.
            val (left, right) = branches
            if (slot(left.last()) && left.last() == right.last()) {
                val lhs = complementSize(left)
                val rhs = complementSize(right)
                if (rhs == right.size && (lhs > 1 || rhs > 1) && left.size > lhs) {
                    return listOf(parts[0], left.dropLast(lhs).joinToString(" ") + " " + parts[1])
                }
            }
        }
        if (branches.all { it.size > 1 } && (scoped || completeAlternatives(branches))) {
            // Preserve the common "be" in "be afraid of / proud of".
            if (branches[0][0] == "be" && branches.all {
                    it.last() == branches[0].last() && it.last() in particles
                }) {
                return parts.mapIndexed { i, part -> if (branches[i][0] == "be") part else "be $part" }
            }
            return parts
        }

        // Otherwise, the alternatives share the words on both sides of the slash.
        var choices = listOf("")
        for (token in joint.replace(form, "/").split(' ')) {
            var variants = token.split('/')
            if (variants.size > 1 && variants.distinct().count { it in owners } >= 2) {
                variants = (variants + "one's").distinct()
            }
            choices = combine(choices, variants) { prefix, variant ->
                if (prefix.isEmpty()) variant else "$prefix $variant"
            }
        }
        return choices
    }

    private fun complementSize(words: List<String>) = when {
        words.size >= 3 && words[words.size - 3] == "to" && words[words.size - 2] == "do" -> 3
        words.size >= 2 && words[words.size - 2] == "doing" -> 2
        else -> 1
    }

    private fun completeAlternatives(branches: List<List<String>>): Boolean {
        val first = branches.first()
        if (branches.all { it[0] == first[0] }) return true
        val firstWords = first.toSet()
        if (branches.drop(1).all { branch ->
                branch.intersect(firstWords).count {
                    !slot(it) && it != "the" && it != "a" && it != "an" && it !in particles
                } >= 2
            }) return true
        return branches.all {
            val last = if (slot(it.last())) it.lastIndex - complementSize(it) else it.lastIndex
            last > 0 && it[last] in particles && it[0] !in particles
        }
    }

    /** positions[n] is true if the pattern consumed exactly n typed tokens.
     * Move backwards so one slot cannot consume more than one token. */
    private fun matchTokens(entered: List<String>, required: List<String>): Boolean {
        val fixed = required.count { !slot(it) }
        if (entered.size !in fixed..required.size) return false
        val positions = BooleanArray(entered.size + 1)
        positions[0] = true
        var i = 0
        while (i < required.size) {
            val token = required[i]
            val verb = required.getOrNull(i + 1)
            val subject = (token == "sb" || token == "sth") &&
                (verb == "is" || verb == "was" || verb == "does" || verb == "has")
            val skip = fixed >= 2 && slot(token) && !subject && (token == "…" || i != 0)
            var matched = false
            for (p in minOf(i, entered.size) downTo 0) {
                if (!positions[p]) continue
                positions[p] = skip
                if (subject) {
                    if (p + 1 >= entered.size || !subjectPair(token, verb, entered[p], entered[p + 1])) continue
                    positions[p + 2] = true
                } else {
                    if (p >= entered.size || !acceptToken(token, entered[p])) continue
                    positions[p + 1] = true
                }
                matched = true
            }
            if (!matched && !skip) return false
            i += if (subject) 2 else 1
        }
        return positions[entered.size]
    }

    private fun subjectPair(slot: String, verb: String?, subject: String, actual: String): Boolean {
        val person = slot == "sb"
        val singular = if (person) {
            subject == "sb" || subject == "someone" || subject == "somebody" || subject == "he" || subject == "she"
        } else {
            subject == "sth" || subject == "something" || subject == "it" || subject == "this" || subject == "that"
        }
        if (singular) return actual == verb
        val first = person && subject == "i"
        val plural = subject == "they" ||
            (if (person) subject == "we" || subject == "you" else subject == "these" || subject == "those")
        if (!first && !plural) return false
        return actual == when (verb) {
            "is" -> if (first) "am" else "are"
            "was" -> if (first) "was" else "were"
            "has" -> "have"
            else -> "do"
        }
    }

    private fun slot(token: String) = token == "sb" || token == "sth" || token == "…"

    private fun acceptToken(expected: String, typed: String): Boolean = expected == typed || when (expected) {
        "sb" -> typed == "…" || typed in people
        "sth" -> typed == "…" || typed in things
        "sb's", "one's" -> typed in owners
        "sth's" -> typed == "its" || typed == "their" || typed == "something's"
        "oneself" -> typed in selves
        "…" -> typed in things || typed in people
        else -> false
    }
}
