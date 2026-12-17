package io.github.kryptonite309.kry

import android.content.Context
import androidx.room.*
import java.io.ByteArrayInputStream
import java.io.SequenceInputStream
import java.util.Collections
import java.util.UUID

@Entity(tableName = "runs", indices = [Index("started"), Index("slot", "ended")])
data class Run(
    @PrimaryKey val id: String, val slot: String, val title: String,
    val started: Long, val words: Int, val questions: Int,
    val ended: Long = 0, val elapsed: Long = 0, val early: Boolean = false
) {
    val kind get() = Slot.valueOf(slot)
    companion object {
        fun new(slot: Slot, title: String, deck: Deck) = Run(
            UUID.randomUUID().toString(), slot.name, title, System.currentTimeMillis(), deck.words.size, deck.total
        )
    }
}

/** Small enough for CursorWindow even on Android 8. Includes frozen tasks and the two optional backgrounds. */
@Entity(tableName = "chunks", primaryKeys = ["owner", "part"])
data class Chunk(val owner: String, val part: Int, val bytes: ByteArray)

@Entity(tableName = "fronts")
data class Front(@PrimaryKey val id: String, val position: ByteArray, val updated: Long, val leftCount: Int)

@Entity(tableName = "attempts", indices = [Index("session"), Index("day", "word"), Index("word", "mode"), Index("correct", "id")])
data class Attempt(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val session: String, val task: Int, val word: String, val mode: String,
    val day: Long, val time: Long, val firstTry: Boolean, val correct: Boolean,
    val typed: String, val expected: String, val prompt: String, val category: String
)

enum class Box(val label: String) {
    NONE("未归档"), WRONG("错题本"), OFTEN("易错本"), MASTER("已掌握")
}
@Entity(tableName = "marks")
data class Mark(
    @PrimaryKey val word: String, val box: String = Box.NONE.name,
    val rightCount: Int = 0, val wrongCount: Int = 0, val streak: Int = 0,
    val learned: Boolean = false, val lastTime: Long = 0
) {
    val group get() = Box.valueOf(box)
    fun recorded(correct: Boolean, daily: Boolean, now: Long, o: Options): Mark {
        val consecutive = if (correct) streak + 1 else 0
        val group = when {
            this.group == Box.MASTER || !o.saveErrors -> this.group
            !correct && (this.group == Box.OFTEN || wrongCount + 1 >= o.wrongThreshold) -> Box.OFTEN
            !correct -> Box.WRONG
            o.removeAfter > 0 && consecutive >= o.removeAfter -> Box.NONE
            else -> this.group
        }
        return copy(box = group.name, rightCount = rightCount + if (correct) 1 else 0,
            wrongCount = wrongCount + if (correct) 0 else 1, streak = consecutive,
            learned = learned || (correct && daily), lastTime = now)
    }
}

@Entity(tableName = "undos", indices = [Index("session", "seq"), Index("word")])
data class Undo(
    @PrimaryKey(autoGenerate = true) val seq: Long = 0,
    val session: String, val word: String, val action: String, val position: ByteArray,
    val attemptId: Long, val oldMark: String, val oldSchedule: String, val oldFolders: String
)

@Entity(tableName = "schedules", primaryKeys = ["word", "mode"])
data class Schedule(
    val word: String, val mode: String, val due: Long, val lastDay: Long,
    val successes: Int, val repaired: Boolean, val pending: String
)

@Entity(tableName = "durations", primaryKeys = ["day", "session"], indices = [Index("session")])
data class DurationRow(val day: Long, val session: String, val elapsed: Long)
@Entity(tableName = "folders")
data class Folder(@PrimaryKey val id: String, val title: String, val created: Long)
@Entity(tableName = "clips", primaryKeys = ["folder", "word"], indices = [Index("word")])
data class Clip(val folder: String, val word: String)
@Entity(tableName = "aliases")
data class Aliases(@PrimaryKey val word: String, val names: String)
@Entity(tableName = "imports", indices = [Index("book", "unit", "word", unique = true)])
data class Imported(
    @PrimaryKey(autoGenerate = true) val id: Long = 0, val book: String, val unit: String,
    val word: String, val data: String
)
@Entity(tableName = "meta")
data class Meta(@PrimaryKey val name: String, val value: String)

data class DayTotals(
    val day: Long, val distinctRight: Int, val distinctSeen: Int, val answers: Int,
    val firstTries: Int, val firstRight: Int, val corrections: Int, val elapsed: Long = 0
) {
    val accuracy: String get() = percent(firstRight, firstTries)
}
fun percent(n: Int, d: Int) = if (d == 0) "—" else "${(100.0 * n / d + 0.5).toInt()}%"
data class DayTime(val day: Long, val elapsed: Long)
data class ActiveInfo(@Embedded val run: Run, val updated: Long, val leftCount: Int)
data class QuestionResult(val task: Int, val correct: Boolean, val firstTry: Boolean, val word: String)
data class Count(val word: String, val n: Int)
data class Section(val book: String, val unit: String)
data class RunMetrics(
    val answers: Int, val firstTries: Int, val firstRight: Int, val corrections: Int,
    val currentStreak: Int, val bestStreak: Int, val seen: Int
) {
    val accuracy: String get() = percent(firstRight, firstTries)
    companion object {
        fun from(rows: List<QuestionResult>): RunMetrics {
            var first = 0; var right = 0; var fixes = 0; var streak = 0; var best = 0
            val seen = HashSet<String>()
            for (row in rows) {
                seen.add(row.word)
                if (row.firstTry) first++
                if (row.correct) {
                    if (row.firstTry) right++ else fixes++
                    streak++
                    best = maxOf(streak, best)
                } else streak = 0
            }
            return RunMetrics(rows.size, first, right, fixes, streak, best, seen.size)
        }
    }
}

@Dao
interface StudyDao {
    @Query("SELECT value FROM meta WHERE name=:name") fun value(name: String): String?
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: Meta)
    @Query("SELECT * FROM runs WHERE id=:id") fun run(id: String): Run?
    @Query("SELECT * FROM runs WHERE slot=:slot AND ended=0 LIMIT 1") fun active(slot: String): Run?
    @Query("SELECT runs.*, updated, leftCount FROM runs INNER JOIN fronts ON runs.id=fronts.id ORDER BY updated DESC")
    fun activeRuns(): List<ActiveInfo>
    @Query("SELECT * FROM runs ORDER BY started DESC LIMIT :limit OFFSET :offset")
    fun runs(limit: Int, offset: Int): List<Run>
    @Query("SELECT * FROM runs WHERE id IN (SELECT session FROM attempts WHERE day=:day UNION SELECT session FROM durations WHERE day=:day) ORDER BY started DESC")
    fun onDay(day: Long): List<Run>
    @Query("SELECT id FROM runs WHERE slot='NEW' AND ended>0 ORDER BY started DESC LIMIT :limit")
    fun newLists(limit: Int): List<String>
    @Insert fun create(row: Run)
    @Update fun update(row: Run)
    @Query("SELECT * FROM fronts WHERE id=:id") fun front(id: String): Front?
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: Front)
    @Query("DELETE FROM fronts WHERE id=:id") fun deleteFront(id: String)

    @Insert fun insert(row: Chunk)
    @Query("SELECT * FROM chunks WHERE owner=:owner ORDER BY part") fun chunks(owner: String): List<Chunk>
    @Query("DELETE FROM chunks WHERE owner=:owner") fun deleteChunks(owner: String)
    @Query("SELECT DISTINCT owner FROM chunks WHERE owner LIKE 'wall/%'") fun walls(): List<String>

    @Insert fun insert(row: Attempt): Long
    @Query("DELETE FROM attempts WHERE id=:id") fun deleteAttempt(id: Long)
    @Query("SELECT * FROM attempts WHERE session=:id ORDER BY id") fun attempts(id: String): List<Attempt>
    @Query("SELECT task, correct, firstTry, word FROM attempts WHERE session=:id ORDER BY id")
    fun results(id: String): List<QuestionResult>
    @Query("SELECT * FROM attempts WHERE word=:word ORDER BY id DESC LIMIT :limit") fun forWord(word: String, limit: Int): List<Attempt>
    @Query("SELECT word,count(*) AS n FROM attempts WHERE day=:day AND correct=1 GROUP BY word") fun today(day: Long): List<Count>
    @Query("SELECT COUNT(*) FROM attempts") fun countAttempts(): Long
    @Query("""SELECT * FROM attempts WHERE correct=0 AND day>=:fromDay
        AND (:mode='' OR mode=:mode) AND (:category='' OR category=:category)
        AND (:search='' OR instr(word,:search)>0 OR instr(lower(typed),:search)>0 OR instr(lower(expected),:search)>0)
        AND (:box='' OR word IN (SELECT word FROM marks WHERE box=:box))
        ORDER BY id DESC LIMIT :limit OFFSET :offset""")
    fun errors(fromDay: Long, mode: String, category: String, search: String, box: String, limit: Int, offset: Int): List<Attempt>
    @Query("SELECT DISTINCT category FROM attempts WHERE correct=0 ORDER BY category") fun categories(): List<String>
    @Query("""SELECT day,COUNT(DISTINCT CASE WHEN correct=1 THEN word END) AS distinctRight,
        COUNT(DISTINCT word) AS distinctSeen, COUNT(*) AS answers, SUM(firstTry) AS firstTries,
        SUM(firstTry*correct) AS firstRight,SUM((1-firstTry)*correct) AS corrections, 0 AS elapsed
        FROM attempts GROUP BY day ORDER BY day DESC""")
    fun days(): List<DayTotals>
    @Query("SELECT day,SUM(elapsed) AS elapsed FROM durations GROUP BY day") fun times(): List<DayTime>
    @Query("SELECT * FROM durations WHERE session=:session AND day=:day") fun duration(session: String, day: Long): DurationRow?
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: DurationRow)
    @Query("SELECT * FROM marks") fun allMarks(): List<Mark>
    @Query("SELECT * FROM marks WHERE word=:word") fun mark(word: String): Mark?
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: Mark)
    @Query("DELETE FROM marks WHERE word=:word") fun deleteMark(word: String)
    @Query("SELECT * FROM schedules") fun schedules(): List<Schedule>
    @Query("SELECT * FROM schedules WHERE word=:word AND mode=:mode") fun scheduled(word: String, mode: String): Schedule?
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: Schedule)
    @Query("DELETE FROM schedules WHERE word=:word AND mode=:mode") fun deleteSchedule(word: String, mode: String)

    @Insert fun insert(row: Undo)
    @Query("SELECT * FROM undos WHERE session=:id ORDER BY seq DESC LIMIT 1") fun lastUndo(id: String): Undo?
    @Query("SELECT * FROM undos WHERE session=:id ORDER BY seq DESC LIMIT 5") fun recentUndo(id: String): List<Undo>
    @Query("SELECT count(*) FROM undos WHERE session=:id") fun undoCount(id: String): Int
    @Query("DELETE FROM undos WHERE seq=:seq") fun discard(seq: Long)
    @Query("DELETE FROM undos WHERE session=:id") fun forget(id: String)
    @Query("DELETE FROM undos WHERE session=:id AND seq NOT IN (SELECT seq FROM undos WHERE session=:id ORDER BY seq DESC LIMIT 5)")
    fun trim(id: String)
    // A quiz undo restores a whole queue. Only a contiguous suffix after the conflict is safe.
    @Query("""DELETE FROM undos WHERE session<>:id AND
        ((session='' AND word=:word AND action<>'FOLDERS') OR
        (session<>'' AND seq<=(SELECT MAX(x.seq) FROM undos x WHERE x.session=undos.session
          AND x.word=:word AND x.action<>'PASS')))""")
    fun invalidate(id: String, word: String)
    @Query("SELECT EXISTS(SELECT 1 FROM fronts WHERE id=:id)") fun isOpen(id: String): Boolean
    @Query("SELECT * FROM folders ORDER BY created") fun folders(): List<Folder>
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: Folder)
    @Query("DELETE FROM folders WHERE id=:id") fun deleteFolder(id: String)
    @Query("SELECT * FROM clips") fun clips(): List<Clip>
    @Query("SELECT folder FROM clips WHERE word=:word") fun foldersFor(word: String): List<String>
    @Query("DELETE FROM clips WHERE folder=:id") fun clearFolder(id: String)
    @Query("DELETE FROM clips WHERE word=:word") fun unclip(word: String)
    @Insert(onConflict = OnConflictStrategy.IGNORE) fun add(row: Clip)
    @Query("SELECT * FROM aliases") fun aliases(): List<Aliases>
    @Insert(onConflict = OnConflictStrategy.REPLACE) fun save(row: Aliases)

    @Query("SELECT COALESCE(SUM(length(CAST(data AS BLOB))+640),0) FROM imports")
    fun importCost(): Long
    @Query("SELECT DISTINCT book, unit FROM imports ORDER BY id") fun sections(): List<Section>
    @Query("SELECT data FROM imports WHERE book=:book AND unit=:unit ORDER BY id") fun imported(book: String, unit: String): List<String>
    @Insert fun add(rows: List<Imported>)
}

@Database(
    entities = [Run::class, Chunk::class, Front::class, Attempt::class, Mark::class, Undo::class, Schedule::class,
        DurationRow::class, Folder::class, Clip::class, Aliases::class, Imported::class, Meta::class],
    version = 1, exportSchema = true
)
abstract class StudyDb : RoomDatabase() {
    abstract fun dao(): StudyDao
    companion object {
        fun open(context: Context) = Room.databaseBuilder(context.applicationContext, StudyDb::class.java, "kry.db")
            .setJournalMode(JournalMode.WRITE_AHEAD_LOGGING)
            .build()
    }
}

fun StudyDao.binary(owner: String) = SequenceInputStream(
    Collections.enumeration(chunks(owner).map { ByteArrayInputStream(it.bytes) })
)
fun StudyDao.putBinary(owner: String, data: ByteArray) {
    deleteChunks(owner)
    val size = 256 * 1024
    for (start in data.indices step size)
        insert(Chunk(owner, start / size, data.copyOfRange(start, minOf(data.size, start + size))))
}
