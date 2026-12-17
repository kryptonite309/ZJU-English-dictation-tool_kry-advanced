package io.github.kryptonite309.kry

import android.database.Cursor
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteFullException
import androidx.sqlite.db.SupportSQLiteDatabase
import java.io.File
import java.io.FileOutputStream
import java.io.OutputStream
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale
import java.util.UUID
import java.util.concurrent.Callable

/**
 * Execute on the same serial background dispatcher as Progress. The app owns
 * [folder]. The caller owns external streams and any SAF import scratch file.
 */
class Archive(private val db: StudyDb, private val folder: File) {
    companion object {
        const val MAX_BYTES = ArchiveFormat.MAX_BYTES
        private val date = DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss-SSS", Locale.ROOT)
        private val filename = Regex("""kry-(daily|manual|before)-(\d{8})-\d{6}-\d{3}-[0-9a-f]{8}\.krybak""")
    }

    fun write(out: OutputStream): Unit = safely("无法写入备份，请检查存储空间和文件权限") {
        db.runInTransaction(Callable {
            val sql = db.openHelper.readableDatabase
            ArchiveFormat.write(out, System.currentTimeMillis()) { table, send ->
                sql.query(table.select).use { cursor ->
                    while (cursor.moveToNext()) send(cursor.row(table))
                }
            }
        })
    }

    fun inspect(file: File): ArchiveInfo = safely("无法读取备份，文件可能不完整或已损坏") {
        staged(file) { _, info -> info }
    }

    fun restore(file: File): ArchiveInfo = safely("恢复失败，原有学习数据已保留") {
        // Re-validate the actual file even if the UI already showed an inspection.
        staged(file) { source, info ->
            // An independent, read-verified safety copy must exist before the first DELETE.
            saveSnapshot("before", file)
            db.runInTransaction(Callable { replace(db.openHelper.writableDatabase, source) })
            info
        }
    }

    fun checkpoint(tag: String): File = safely("无法保存本地备份，请检查设备剩余空间") {
        verifyArchive(tag == "daily" || tag == "manual", "不支持的备份类型")
        saveSnapshot(tag)
    }

    fun snapshots(): List<File> = folder.listFiles().orEmpty().filter {
        it.isFile && filename.matches(it.name)
    }.sortedWith(compareByDescending<File> { it.lastModified() }.thenByDescending { it.name })

    private fun ensureFolder() {
        verifyArchive(folder.isDirectory || folder.mkdirs(), "无法创建本机备份目录")
    }

    private fun saveSnapshot(tag: String, preserve: File? = null): File {
        ensureFolder()
        val unique = UUID.randomUUID().toString().take(8)
        val dest = File(folder, "kry-$tag-${date.format(LocalDateTime.now())}-$unique.krybak")
        val pending = File.createTempFile(".writing-", ".part", folder)
        try {
            FileOutputStream(pending).use {
                write(it)
                it.fd.sync()
            }
            if (tag == "before") inspect(pending) else ArchiveFormat.checkDigest(pending)
            verifyArchive(!dest.exists() && pending.renameTo(dest), "无法完成本机备份，请检查存储空间")
        } finally {
            if (pending.exists()) pending.delete()
        }
        // Retention never crosses categories. Group daily copies by the same
        // 04:01 boundary as study statistics, including sessions past midnight.
        val keep = when (tag) {
            "daily" -> 7
            "manual" -> 5
            else -> 3
        }
        val dates = mutableSetOf<Long>()
        val group = listOf(dest) + snapshots().filter { it != dest && it.name.startsWith("kry-$tag-") }
        var retained = 0
        for (candidate in group) {
            val day = dayAt(candidate.lastModified()).toEpochDay()
            if (retained < keep && (tag != "daily" || dates.add(day))) retained++
            else if (candidate != preserve) candidate.delete()
        }
        return dest
    }

    /**
     * Decode into a fresh local database with a fixed schema, never open the
     * supplied file as SQLite. Validation runs here before touching StudyDb.
     */
    private fun <T> staged(file: File, block: (SQLiteDatabase, ArchiveInfo) -> T): T {
        verifyArchive(file.isFile && file.length() <= MAX_BYTES, "备份文件不存在或超过 256 MiB")
        ArchiveFormat.checkDigest(file)
        ensureFolder()
        val temp = File.createTempFile(".checking-", ".db", folder)
        try {
            return SQLiteDatabase.openOrCreateDatabase(temp, null).use { staging ->
                staging.beginTransaction()
                val info = try {
                    for (table in ArchiveTable.entries) staging.execSQL(table.create)
                    val data = loadRows(file, staging)
                    staging.execSQL("CREATE UNIQUE INDEX section ON imports(book,unit,word)")
                    staging.execSQL("CREATE UNIQUE INDEX active ON runs(slot) WHERE ended=0")
                    staging.execSQL("CREATE INDEX round ON attempts(session,id)")
                    staging.execSQL("CREATE INDEX undoRound ON undos(session,seq)")
                    verifyStudyRows(staging)
                    staging.setTransactionSuccessful()
                    data
                } finally {
                    staging.endTransaction()
                }
                block(staging, info)
            }
        } finally {
            SQLiteDatabase.deleteDatabase(temp)
        }
    }

    private fun loadRows(file: File, staging: SQLiteDatabase): ArchiveInfo {
        val statements = ArchiveTable.entries.associateWith { staging.compileStatement(it.insert) }
        try {
            return ArchiveFormat.read(file) { table, row ->
                val stmt = statements.getValue(table)
                bind(row, stmt::bindLong, stmt::bindString, stmt::bindBlob)
                verifyArchive(stmt.executeInsert() != -1L)
                stmt.clearBindings()
            }
        } finally {
            statements.values.forEach { it.close() }
        }
    }

    private fun replace(dest: SupportSQLiteDatabase, source: SQLiteDatabase) {
        for (table in ArchiveTable.entries.reversed()) dest.execSQL("DELETE FROM `${table.table}`")
        for (table in ArchiveTable.entries) {
            dest.compileStatement(table.insert).use { stmt ->
                source.rawQuery(table.select, null).use { cursor ->
                    while (cursor.moveToNext()) {
                        bind(cursor.row(table), stmt::bindLong, stmt::bindString, stmt::bindBlob)
                        verifyArchive(stmt.executeInsert() != -1L, "无法写入学习记录，已恢复原有数据")
                        stmt.clearBindings()
                    }
                }
            }
        }
    }

    private fun Cursor.row(table: ArchiveTable): ArchiveRow = Array(table.types.size) { i ->
        verifyArchive(!isNull(i))
        when (table.types[i]) {
            ArchiveField.BLOB -> getBlob(i)
            ArchiveField.TEXT -> getString(i)
            else -> getLong(i)
        }
    }

    private inline fun bind(
        row: ArchiveRow,
        number: (Int, Long) -> Unit,
        text: (Int, String) -> Unit,
        blob: (Int, ByteArray) -> Unit
    ) {
        for ((index, value) in row.withIndex()) when (value) {
            is Long -> number(index + 1, value)
            is String -> text(index + 1, value)
            is ByteArray -> blob(index + 1, value)
            else -> throw ArchiveProblem("备份数据类型不正确")
        }
    }

    private inline fun <T> safely(message: String, action: () -> T): T {
        try {
            return action()
        } catch (cause: ArchiveProblem) {
            throw cause
        } catch (cause: SQLiteFullException) {
            throw ArchiveProblem("存储空间不足，原有学习数据已保留", cause)
        } catch (cause: StackOverflowError) {
            throw ArchiveProblem("备份结构过于复杂，无法读取", cause)
        } catch (cause: Exception) {
            throw ArchiveProblem(message, cause)
        }
    }
}
