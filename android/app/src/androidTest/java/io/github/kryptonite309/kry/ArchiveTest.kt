package io.github.kryptonite309.kry

import android.graphics.Bitmap
import androidx.room.Room
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.UUID
import kotlin.random.Random

/** No production databases or backup folders are opened by these tests. */
@RunWith(AndroidJUnit4::class)
class ArchiveTest {
    private lateinit var db: StudyDb
    private lateinit var dir: File
    private lateinit var archive: Archive
    private lateinit var progress: Progress
    private val dao get() = db.dao()

    @Before fun open() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        dir = File(context.cacheDir, "archive-test-${UUID.randomUUID()}").also { check(it.mkdir()) }
        db = Room.inMemoryDatabaseBuilder(context, StudyDb::class.java).build()
        progress = Progress(db, emptyList())
        progress.initDefaults()
        archive = Archive(db, File(dir, "snapshots"))
    }

    @After fun close() {
        db.close()
        dir.deleteRecursively()
    }

    private fun export(): File = File.createTempFile("study-", ".krybak", dir).also { file ->
        file.outputStream().use(archive::write)
    }

    private fun rejected(block: () -> Unit) {
        try {
            block()
            throw AssertionError("An invalid restore was accepted")
        } catch (e: IllegalArgumentException) {
            assertTrue(e.message.orEmpty().isNotBlank())
        }
    }

    @Test fun archiveCoversEveryBusinessColumn() {
        val sql = db.openHelper.readableDatabase
        val names = mutableSetOf<String>()
        sql.query("""SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'
            AND name NOT LIKE 'room_%' AND name<>'android_metadata'""").use { rows ->
            while (rows.moveToNext()) names.add(rows.getString(0))
        }
        assertEquals(ArchiveTable.entries.map { it.table }.toSet(), names)
        for (table in ArchiveTable.entries) {
            val actual = mutableListOf<Pair<String, String>>()
            sql.query("PRAGMA table_info(`${table.table}`)").use { rows ->
                while (rows.moveToNext()) actual.add(rows.getString(1) to rows.getString(2))
            }
            assertEquals(table.names.zip(table.types.map { it.sql }), actual)
        }
    }

    @Test fun activeWrongAnswerDraftHistoryPhotosAndUndoSurviveRestore() {
        val options = Options(goal = 44, retry = Retry.TAIL, british = true)
        progress.importRows("考试", "一", listOf(
            ImportRow("test", "测验", "n.", "This is a [[test]]."),
            ImportRow("second", "第二", "adj.", "A [[second]] test.")
        ))
        val words = progress.catalog().words.values.toList()
        progress.setBox("second", Box.OFTEN)
        progress.bookmark("second", setOf("star"))
        progress.saveAliases("test", listOf("trial"))
        val active = progress.launch(Slot.FREE, "跨单元", Deck.make(words, listOf(Mode.SPELL, Mode.CLOZE), false), options)
        val wrong = active.position.writing("a").apply(active.deck, Move.ANSWER, options)
        progress.commit(Commit(wrong, active.run.copy(elapsed = 231), options, active.run.started + 231, 231))
        val draft = progress.launch(Slot.ERRORS, "错题", Deck.make(words, listOf(Mode.LISTEN), false), options)
        val switched = draft.position.apply(draft.deck, Move.SWITCH, options).after.writing("tes")
        progress.checkpoint(draft.run, switched, draft.run.started, 0)
        val done = progress.launch(Slot.REVIEW, "历史", Deck.make(listOf(Word("apple", "苹果")), listOf(Mode.SPELL), false), options)
        val correct = done.position.writing("apple").apply(done.deck, Move.ANSWER, options)
        progress.commit(Commit(correct, done.run.copy(ended = done.run.started + 200, elapsed = 200),
            options, done.run.started + 200, 200))

        val wall = jpeg()
        dao.putBinary("wall/home", wall)
        dao.putBinary("wall/quiz", wall)
        assertTrue(dao.chunks("wall/home").size > 1)
        val saved = export()
        val info = archive.inspect(saved)
        assertEquals(ArchiveInfo(info.created, 3, 2, 2, 2), info)
        assertTrue(archive.snapshots().isEmpty())
        progress.saveOptions(options.copy(goal = 7))
        progress.bookmark("second", emptySet())
        dao.deleteChunks("wall/home")
        dao.deleteChunks("wall/quiz")

        assertEquals(info, archive.restore(saved))
        assertEquals(44, progress.overview().options.goal)
        assertEquals(2, progress.catalog().words.size)
        assertEquals(listOf("trial"), progress.overview().aliases["test"])
        assertEquals(listOf("star"), dao.foldersFor("second"))
        assertEquals(Box.OFTEN, dao.mark("second")?.group)
        assertEquals(1, dao.scheduled("test", Mode.SPELL.name)?.pendingCount())
        assertEquals(2L, dao.countAttempts())
        assertEquals(431L, dao.times().sumOf { it.elapsed })
        assertTrue(dao.run(done.run.id)!!.ended > 0)
        assertNull(dao.front(done.run.id))
        assertArrayEquals(wall, dao.binary("wall/home").use { it.readBytes() })
        assertArrayEquals(wall, dao.binary("wall/quiz").use { it.readBytes() })

        val restored = progress.resume(active.run.id)
        assertTrue(restored.position.feedback)
        assertEquals("a", restored.position.draft)
        assertArrayEquals(wrong.after.pending, restored.position.pending)
        val restoredDraft = progress.resume(draft.run.id)
        assertEquals("tes", restoredDraft.position.draft)
        assertEquals(Mode.SPELL, restoredDraft.position.card(restoredDraft.deck).mode)
        progress.undo(active.run.id)
        assertEquals(1L, dao.countAttempts())
        assertFalse(progress.resume(active.run.id).position.feedback)
        assertNull(dao.scheduled("test", Mode.SPELL.name))
        progress.undo("")
        assertTrue(dao.foldersFor("second").isEmpty())

        val before = archive.snapshots().single()
        assertTrue(before.name.startsWith("kry-before-"))
        archive.restore(before)
        assertEquals(7, progress.overview().options.goal)
        assertEquals(2L, dao.countAttempts())
        assertTrue(dao.walls().isEmpty())
        assertTrue(dao.foldersFor("second").isEmpty())
    }

    @Test fun retryHistoryKeepsPriorMarksAndReviewIntervalsForUndo() {
        val options = Options(retry = Retry.NOW, goal = 63, exam = "2027-02-01")
        val words = listOf(Word("test", "测验"), Word("second", "第二"))
        val round = progress.launch(Slot.FREE, "订正", Deck.make(words, listOf(Mode.SPELL), false), options)
        val id = round.run.id
        var pos = round.position
        var time = round.run.started
        for (entry in listOf("a", "tes", "test")) {
            val answer = pos.writing(entry).apply(round.deck, Move.ANSWER, options)
            progress.commit(Commit(answer, round.run, options, ++time, 0))
            pos = answer.after
            if (pos.feedback) {
                val ack = pos.apply(round.deck, Move.ACK, options)
                progress.commit(Commit(ack, round.run, options, ++time, 0))
                pos = ack.after
            }
        }
        val file = export()
        progress.undo(id)
        archive.restore(file)
        assertEquals(3L, dao.countAttempts())
        assertEquals(3, dao.undoCount(id))
        assertTrue(dao.scheduled("test", "SPELL")!!.repaired)
        progress.undo(id)
        assertEquals(2, dao.mark("test")?.wrongCount)
        assertEquals(1, dao.scheduled("test", "SPELL")?.pendingCount())
        assertEquals("test", progress.resume(id).position.draft)
        progress.undo(id)
        assertEquals(1, dao.mark("test")?.wrongCount)
        progress.undo(id)
        assertNull(dao.scheduled("test", "SPELL"))
        assertNull(dao.mark("test"))
        assertEquals(0L, dao.countAttempts())
    }

    @Test fun invalidRecordsNeverReachTheTargetDatabase() {
        val bad = mutableListOf<File>()
        val round = progress.launch(Slot.FREE, "待恢复", Deck.make(listOf(Word("test", "测验")),
            listOf(Mode.SPELL), false), Options())
        val id = round.run.id
        val front = dao.front(id)!!
        dao.save(front.copy(position = front.position.copyOf(8)))
        bad.add(export())
        dao.save(front.copy(leftCount = 10))
        bad.add(export())
        dao.save(front)
        dao.save(Meta("options", "{\"modes\":[\"unknown\"]}"))
        bad.add(export())
        dao.save(Meta("options", Options(goal = -7).json()))
        bad.add(export())
        progress.saveOptions(Options())
        dao.save(Mark("test", "UNKNOWN"))
        bad.add(export())
        dao.deleteMark("test")
        dao.add(Clip("missing-folder", "test"))
        bad.add(export())
        dao.clearFolder("missing-folder")
        dao.putBinary("wall/home", byteArrayOf(1, 2, 3))
        bad.add(export())
        dao.deleteChunks("wall/home")
        dao.putBinary(id, byteArrayOf(1, 2, 3))
        bad.add(export())
        dao.putBinary(id, round.deck.freeze())
        val tampered = export()
        tampered.writeBytes(tampered.readBytes().also { it[it.lastIndex] = (it.last().toInt() xor 1).toByte() })
        bad.add(tampered)

        progress.saveOptions(Options(goal = 77))
        for (file in bad) {
            rejected { archive.inspect(file) }
            rejected { archive.restore(file) }
            assertEquals(77, progress.overview().options.goal)
            assertEquals("test", progress.resume(id).deck.words.single().term)
            assertTrue(archive.snapshots().isEmpty())
        }
    }

    @Test fun aLateDatabaseFailureRollsBackEveryTable() {
        val candidate = export()
        progress.setBox("apple", Box.MASTER)
        progress.bookmark("apple", setOf("star"))
        progress.saveOptions(Options(goal = 63))
        val active = progress.launch(Slot.NEW, "新学", Deck.make(listOf(Word("test", "测验")),
            listOf(Mode.SPELL), true), Options(goal = 63))
        val sql = db.openHelper.writableDatabase
        // Interrupt insertion of the last table after the old rows were deleted.
        sql.execSQL("""CREATE TRIGGER test_rollback BEFORE INSERT ON meta
            BEGIN SELECT RAISE(ABORT, 'test rollback'); END""")
        try {
            rejected { archive.restore(candidate) }
        } finally {
            sql.execSQL("DROP TRIGGER test_rollback")
        }
        assertEquals(63, progress.overview().options.goal)
        assertEquals(Box.MASTER, dao.mark("apple")?.group)
        assertEquals(listOf("star"), dao.foldersFor("apple"))
        assertNotNull(progress.resume(active.run.id).position)
        val before = archive.snapshots().single()
        assertEquals(1, archive.inspect(before).active)
        archive.restore(candidate)
        assertNull(dao.mark("apple"))
        assertEquals(20, progress.overview().options.goal)
        archive.restore(before)
        assertEquals(63, progress.overview().options.goal)
    }

    @Test fun safetyCopyIsMandatoryAndRetentionIsSeparate() {
        val candidate = export()
        dao.save(Mark("test", "INVALID"))
        rejected { archive.restore(candidate) }
        assertEquals("INVALID", dao.mark("test")?.box)
        assertTrue(archive.snapshots().isEmpty())
        dao.deleteMark("test")
        rejected { archive.checkpoint("../bad") }
        repeat(3) { archive.checkpoint("daily") }
        archive.restore(candidate)
        repeat(7) { archive.checkpoint("manual") }
        val snapshots = archive.snapshots()
        assertEquals(1, snapshots.count { it.name.startsWith("kry-daily-") })
        assertEquals(5, snapshots.count { it.name.startsWith("kry-manual-") })
        assertEquals(1, snapshots.count { it.name.startsWith("kry-before-") })
        assertTrue(snapshots.all { archive.inspect(it).runs == 0 })
        assertTrue(File(dir, "snapshots").listFiles()!!.all { it.extension == "krybak" })
    }

    private fun jpeg(): ByteArray {
        val rng = Random(2026)
        val pixels = IntArray(800 * 600) { rng.nextInt() or 0xff000000.toInt() }
        val image = Bitmap.createBitmap(pixels, 800, 600, Bitmap.Config.ARGB_8888)
        return try {
            ByteArrayOutputStream().also { assertTrue(image.compress(Bitmap.CompressFormat.JPEG, 98, it)) }.toByteArray()
        } finally {
            image.recycle()
        }
    }
}
