package io.github.kryptonite309.kry

import android.database.Cursor
import android.database.sqlite.SQLiteDatabase
import android.graphics.BitmapFactory
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.InputStream
import java.io.SequenceInputStream
import java.time.LocalDate
import java.util.BitSet
import java.util.Enumeration

/** Check references and use the same decoders as normal learning before a restore. */
internal fun verifyStudyRows(sql: SQLiteDatabase) {
    sql.each("SELECT COALESCE(SUM(length(CAST(data AS BLOB))+640),0) FROM imports") {
        verifyArchive(it.getLong(0) <= catalogBudget(), "备份中自建词库较大，超出本机可用容量")
    }
    sql.empty("SELECT 1 FROM fronts f LEFT JOIN runs r ON f.id=r.id WHERE r.id IS NULL OR r.ended>0")
    sql.empty("SELECT 1 FROM runs r LEFT JOIN fronts f ON f.id=r.id WHERE r.ended=0 AND f.id IS NULL")
    sql.empty("SELECT 1 FROM attempts a LEFT JOIN runs r ON r.id=a.session WHERE r.id IS NULL")
    sql.empty("SELECT 1 FROM durations d LEFT JOIN runs r ON r.id=d.session WHERE r.id IS NULL")
    sql.empty("SELECT 1 FROM clips c LEFT JOIN folders f ON c.folder=f.id WHERE f.id IS NULL")
    sql.empty("SELECT 1 FROM undos u LEFT JOIN fronts f ON u.session=f.id WHERE u.session<>'' AND f.id IS NULL")
    sql.empty("SELECT 1 FROM undos GROUP BY session HAVING count(*)>5")
    sql.empty("SELECT 1 FROM chunks WHERE length(bytes) NOT BETWEEN 1 AND 262144")
    sql.empty("""SELECT 1 FROM chunks c LEFT JOIN runs r ON r.id=c.owner
        WHERE r.id IS NULL AND c.owner NOT IN ('wall/home','wall/quiz')""")
    sql.each("SELECT owner,count(*),min(part),max(part),sum(length(bytes)) FROM chunks GROUP BY owner") { c ->
        verifyArchive(c.getInt(2) == 0 && c.getInt(3) == c.getInt(1) - 1, "词表或背景图分块不连续")
        val owner = c.getString(0)
        if (owner.startsWith("wall/")) {
            verifyArchive(c.getLong(4) <= 4L * 1024 * 1024, "背景图文件过大")
            sql.binary(owner) { input ->
                val options = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                BitmapFactory.decodeStream(input, null, options)
                verifyArchive(options.outMimeType == "image/jpeg" && options.outWidth in 1..2560 &&
                    options.outHeight in 1..2560, "备份中的背景图格式或尺寸无效")
            }
        }
    }

    sql.each("SELECT id,slot,title,words,questions,ended FROM runs") { c ->
        val id = c.getString(0)
        verifyArchive(id.isNotBlank() && !id.startsWith("wall/") && c.getString(2).isNotBlank())
        Slot.valueOf(c.getString(1))
        val deck = sql.binary(id) { Deck.thaw(it) }
        verifyArchive(deck.words.size == c.getInt(3) && deck.total == c.getInt(4) &&
            deck.ids.toSet().size == deck.words.size, "历史词表与题目数量不匹配")
        deck.words.forEach { validateWord(it) }
        val answered = BitSet(deck.tasks.size)
        sql.each("""SELECT task,word,mode,firstTry,typed,expected,prompt FROM attempts
            WHERE session=? ORDER BY id""", id) { answer ->
            val task = answer.getInt(0)
            verifyArchive(task in deck.previews until deck.tasks.size)
            val card = deck.card(task)
            val mode = Mode.valueOf(answer.getString(2))
            verifyArchive(mode == card.mode || (mode == Mode.SPELL && card.mode == Mode.LISTEN))
            verifyArchive(answer.getString(1) == card.word.id && answer.getString(6) == card.prompt,
                "作答记录与原题不匹配")
            verifyArchive((answer.getInt(3) == 1) == !answered.get(task), "同一题目的首次作答记录不一致")
            verifyArchive(answer.getString(4).length in 1..512 && answer.getString(5).isNotBlank())
            answered.set(task)
        }
        if (c.getLong(5) == 0L) {
            sql.each("SELECT position,leftCount FROM fronts WHERE id=?", id) { front ->
                val pos = position(front.getBlob(0), deck)
                verifyArchive(pos.pending.size == front.getInt(1) && pos.attempted == answered,
                    "未完成练习的进度与作答记录不一致")
            }
            sql.verifyUndo(id, deck)
        }
    }
    sql.verifyUndo("", null)

    sql.each("SELECT word,box,rightCount,streak FROM marks") { c ->
        validateKey(c.getString(0))
        Box.valueOf(c.getString(1))
        verifyArchive(c.getInt(3) <= c.getInt(2), "学习记录中的连续答对次数无效")
    }
    sql.each("SELECT word,mode,successes,pending FROM schedules") { c ->
        validateKey(c.getString(0))
        validateSchedule(c.getString(1), c.getInt(2), c.getString(3))
    }
    sql.each("SELECT id,title FROM folders") { c ->
        verifyArchive(c.getString(0).isNotBlank() && c.getString(1).length in 1..28)
    }
    sql.each("SELECT word FROM clips") { validateKey(it.getString(0)) }
    sql.each("SELECT word,names FROM aliases") { c ->
        validateKey(c.getString(0))
        val names = JSONArray(c.getString(1)).strings()
        verifyArchive(names.size <= 30 && names.all { it.length in 1..512 }, "自定义答案无效")
    }
    sql.each("SELECT book,unit,word,data FROM imports") { c ->
        for (i in 0..1) {
            val name = c.getString(i)
            verifyArchive(name.isNotBlank() && name.length <= 40 && name.none(Char::isISOControl))
        }
        verifyArchive(key(c.getString(0)) !in setOf("book2", "book3"), "备份中存在与内置词书重名的词库")
        val word = Word.parse(JSONArray(c.getString(3)))
        validateWord(word)
        verifyArchive(c.getString(2) == word.id, "导入词库的词条与索引不匹配")
    }
    sql.each("SELECT value FROM meta WHERE name='options'") { c ->
        val value = c.getString(0)
        val parsed = Options.parse(value)
        val json = JSONObject(value)
        // The regular settings decoder tolerates stale values. On restore,
        // reject values that would otherwise be silently clamped or replaced.
        val canonical = JSONObject(parsed.json())
        for (name in json.keys()) {
            if (!canonical.has(name)) continue
            val saved = json.get(name)
            val valid = when (val actual = canonical.get(name)) {
                is JSONArray -> saved is JSONArray && saved.length() == actual.length() &&
                    (0 until actual.length()).all { saved.get(it) == actual.get(it) }
                is JSONObject -> saved is JSONObject && saved.length() == actual.length() &&
                    actual.keys().asSequence().all { saved.get(it) == actual.get(it) }
                else -> saved == actual
            }
            verifyArchive(valid, "备份中的学习设置超出可用范围")
        }
        if (parsed.exam.isNotEmpty()) {
            verifyArchive(ArchiveField.DAY.valid(LocalDate.parse(parsed.exam).toEpochDay()), "考试日期超出可用范围")
        }
    }
}

private fun validateWord(word: Word) {
    verifyArchive(word.id.isNotBlank() && word.term.length <= 512)
    verifyArchive(word.examples.all { it.prompt.isNotBlank() && it.answer.isNotBlank() }, "例句填空缺少题目或答案")
}

private fun validateKey(word: String) {
    verifyArchive(word.isNotBlank() && word.length <= 512 && key(word) == word, "备份中有无效词条索引")
}

private fun validateSchedule(mode: String, successes: Int, pending: String) {
    verifyArchive(Mode.valueOf(mode) != Mode.SHOW && successes in 0..4, "智能复习进度无效")
    val open = JSONObject(pending)
    for (name in open.keys()) verifyArchive(ArchiveField.DAY.valid(open.getLong(name)))
}

private fun position(bytes: ByteArray, deck: Deck): Position {
    val pos = Position.parse(bytes, deck.tasks.size)
    verifyArchive(!pos.done, "未完成练习中没有待答题")
    if (pos.feedback) {
        verifyArchive(pos.attempted[pos.error] && pos.draft.isNotBlank() && pos.error >= deck.previews)
    }
    var switched = pos.asSpelling.nextSetBit(0)
    while (switched >= 0) {
        verifyArchive(deck.tasks[switched].mode == Mode.LISTEN)
        switched = pos.asSpelling.nextSetBit(switched + 1)
    }
    return pos
}

private fun SQLiteDatabase.verifyUndo(session: String, deck: Deck?) {
    each("""SELECT u.word,u.action,u.position,u.attemptId,u.oldMark,u.oldSchedule,u.oldFolders,
        a.session,a.word,a.task,a.mode FROM undos u LEFT JOIN attempts a ON u.attemptId=a.id
        WHERE u.session=?""", session) { c ->
        val word = c.getString(0)
        validateKey(word)
        val action = c.getString(1)
        val ref = c.getLong(3)
        val mark = c.getString(4)
        val schedule = c.getString(5)
        val folders = c.getString(6)
        if (deck == null) {
            verifyArchive((action == "BOOK" || action == "FOLDERS") && c.getBlob(2).isEmpty())
            verifyArchive((action == "FOLDERS") == folders.isNotEmpty() && (action != "FOLDERS" || mark.isEmpty()))
            if (folders.isNotEmpty()) JSONArray(folders).strings()
        } else {
            val move = Move.valueOf(action)
            verifyArchive(move == Move.ANSWER || move == Move.PASS || move == Move.MASTER)
            val prior = position(c.getBlob(2), deck)
            verifyArchive(!prior.feedback && prior.card(deck).word.id == word && folders.isEmpty())
            if (move == Move.ANSWER) {
                verifyArchive(ref > 0 && c.getString(7) == session && c.getString(8) == word &&
                    c.getInt(9) == prior.current && c.getString(10) == prior.card(deck).mode.name,
                    "撤销记录与原作答不匹配")
                if (schedule.startsWith("[")) {
                    val json = JSONArray(schedule)
                    verifyArchive(json.getString(0) == c.getString(10) && ArchiveField.DAY.valid(json.getLong(1)) &&
                        ArchiveField.DAY.valid(json.getLong(2)))
                    json.getBoolean(4)
                    validateSchedule(json.getString(0), json.getInt(3), json.getString(5))
                } else verifyArchive(schedule == c.getString(10))
            }
        }
        if (action != Move.ANSWER.name) verifyArchive(ref == 0L && schedule.isEmpty())
        if (mark.isNotEmpty()) {
            val json = JSONArray(mark)
            Box.valueOf(json.getString(0))
            for (i in 1..3) verifyArchive(ArchiveField.COUNT.valid(json.getLong(i)))
            verifyArchive(json.getInt(3) <= json.getInt(1) && ArchiveField.TIME.valid(json.getLong(5)))
            json.getBoolean(4)
        }
    }
}

private inline fun SQLiteDatabase.each(sql: String, vararg args: String, block: (Cursor) -> Unit) {
    rawQuery(sql, args).use { rows -> while (rows.moveToNext()) block(rows) }
}

private fun SQLiteDatabase.empty(sql: String) {
    rawQuery("$sql LIMIT 1", null).use { verifyArchive(!it.moveToFirst(), "备份中存在缺少关联数据的记录") }
}

/** Stream each owner independently to avoid loading all compressed decks into memory. */
private fun <T> SQLiteDatabase.binary(owner: String, read: (InputStream) -> T): T =
    rawQuery("SELECT bytes FROM chunks WHERE owner=? ORDER BY part", arrayOf(owner)).use { cursor ->
        verifyArchive(cursor.moveToFirst(), "找不到对应的历史词表")
        val parts = object : Enumeration<InputStream> {
            override fun hasMoreElements(): Boolean = !cursor.isAfterLast
            override fun nextElement(): InputStream =
                ByteArrayInputStream(cursor.getBlob(0)).also { cursor.moveToNext() }
        }
        SequenceInputStream(parts).use(read)
    }
