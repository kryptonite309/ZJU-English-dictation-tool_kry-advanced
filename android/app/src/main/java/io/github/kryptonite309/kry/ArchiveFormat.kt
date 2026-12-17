package io.github.kryptonite309.kry

import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.security.DigestInputStream
import java.security.DigestOutputStream
import java.security.MessageDigest
import java.util.zip.Deflater
import java.util.zip.DeflaterOutputStream
import java.util.zip.Inflater
import java.util.zip.InflaterInputStream

data class ArchiveInfo(val created: Long, val runs: Int, val attempts: Int, val imports: Int, val active: Int)

internal class ArchiveProblem(message: String, cause: Throwable? = null) :
    IllegalArgumentException(message, cause)

internal fun verifyArchive(condition: Boolean, message: String = "备份内容不完整或已损坏") {
    if (!condition) throw ArchiveProblem(message)
}

/**
 * Version 1 allowlist, independent of Room internals, paths and SQL in external files.
 * The order of tables and columns is part of the file format. No column is nullable.
 */
internal enum class ArchiveField(val sql: String) {
    TEXT("TEXT"), BLOB("BLOB"), ID("INTEGER"), REF("INTEGER"), FLAG("INTEGER"), COUNT("INTEGER"),
    DAY("INTEGER"), TIME("INTEGER");

    fun valid(number: Long): Boolean = when (this) {
        ID -> number in 1..(Long.MAX_VALUE / 2)
        REF -> number in 0..(Long.MAX_VALUE / 2)
        FLAG -> number in 0..1
        COUNT -> number in 0 until Int.MAX_VALUE.toLong()
        DAY -> number in -719162L..2932896L // Years 1 to 9999.
        TIME -> number in 0..253402300799999L
        else -> false
    }
}

internal enum class ArchiveTable(val table: String, primary: String, spec: String) {
    RUNS("runs", "id", "id slot title started:TIME words:COUNT questions:COUNT ended:TIME elapsed:TIME early:FLAG"),
    CHUNKS("chunks", "owner,part", "owner part:COUNT bytes:BLOB"),
    FRONTS("fronts", "id", "id position:BLOB updated:TIME leftCount:COUNT"),
    ATTEMPTS("attempts", "id",
        "id:ID session task:COUNT word mode day:DAY time:TIME firstTry:FLAG correct:FLAG typed expected prompt category"),
    MARKS("marks", "word", "word box rightCount:COUNT wrongCount:COUNT streak:COUNT learned:FLAG lastTime:TIME"),
    UNDOS("undos", "seq", "seq:ID session word action position:BLOB attemptId:REF oldMark oldSchedule oldFolders"),
    SCHEDULES("schedules", "word,mode", "word mode due:DAY lastDay:DAY successes:COUNT repaired:FLAG pending"),
    DURATIONS("durations", "day,session", "day:DAY session elapsed:TIME"),
    FOLDERS("folders", "id", "id title created:TIME"),
    CLIPS("clips", "folder,word", "folder word"),
    ALIASES("aliases", "word", "word names"),
    IMPORTS("imports", "id", "id:ID book unit word data"),
    META("meta", "name", "name value");

    val names = spec.split(' ').map { it.substringBefore(':') }
    val types = spec.split(' ').map { ArchiveField.valueOf(it.substringAfter(':', "TEXT")) }
    private val columns = names.joinToString(",") { "`$it`" }
    private val definitions = names.indices.joinToString(",") { "`${names[it]}` ${types[it].sql} NOT NULL" }
    val create = "CREATE TABLE `$table` ($definitions, PRIMARY KEY ($primary))"
    val select = "SELECT $columns FROM `$table` ORDER BY rowid"
    val insert = "INSERT INTO `$table` ($columns) VALUES (${names.joinToString(",") { "?" }})"
}

internal typealias ArchiveRow = Array<Any>

/**
 * Binary format: fixed magic, version and epoch ms, one zlib stream of typed rows,
 * then the SHA-256 of all preceding bytes. A checksum detects corruption; it is
 * not authentication. Treat even a valid archive as untrusted data.
 */
internal object ArchiveFormat {
    const val MAX_BYTES = 256L * 1024 * 1024
    private const val MAX_PLAIN = 512L * 1024 * 1024
    private const val MAX_ROW = 1024 * 1024
    private const val MAX_ROWS = 2_000_000
    private const val BUFFER = 32 * 1024
    private const val SHA_SIZE = 32
    private const val VERSION = 1
    private val magic = "KRYABAK\n".toByteArray(Charsets.US_ASCII)

    fun write(out: OutputStream, created: Long, rows: (ArchiveTable, (ArchiveRow) -> Unit) -> Unit) {
        val digest = MessageDigest.getInstance("SHA-256")
        val sink = BoundedOutput(out, MAX_BYTES)
        val signed = DigestOutputStream(sink, digest)
        val header = DataOutputStream(signed)
        header.write(magic)
        header.writeInt(VERSION)
        header.writeLong(created)
        val deflater = Deflater(Deflater.BEST_SPEED)
        try {
            val compressed = DeflaterOutputStream(signed, deflater, BUFFER)
            val body = DataOutputStream(BufferedOutputStream(BoundedOutput(compressed, MAX_PLAIN), BUFFER))
            var left = MAX_ROWS
            for (table in ArchiveTable.entries) {
                body.writeUTF(table.table)
                rows(table) { row ->
                    verifyArchive(--left >= 0 && row.size == table.types.size, "备份数据过多或字段不匹配")
                    body.writeByte(1)
                    var budget = MAX_ROW
                    for ((index, value) in row.withIndex()) {
                        val field = table.types[index]
                        when (field) {
                            ArchiveField.BLOB, ArchiveField.TEXT -> {
                                val bytes = if (field == ArchiveField.TEXT) (value as String).toByteArray() else value as ByteArray
                                budget -= bytes.size
                                verifyArchive(budget >= 0, "单条学习数据超过 1 MiB")
                                body.writeInt(bytes.size)
                                body.write(bytes)
                            }
                            else -> {
                                verifyArchive(value is Long && field.valid(value), "学习记录存在超出范围的数字")
                                body.writeLong(value as Long)
                            }
                        }
                    }
                }
                body.writeByte(0)
            }
            body.flush()
            compressed.finish()
            sink.write(digest.digest())
            sink.flush()
        } finally {
            deflater.end()
        }
    }

    fun read(file: File, consume: (ArchiveTable, ArchiveRow) -> Unit): ArchiveInfo = signed(file) { input ->
        val header = DataInputStream(input)
        val actual = ByteArray(magic.size).also(header::readFully)
        verifyArchive(actual.contentEquals(magic), "请选择安卓端导出的 .krybak 备份")
        verifyArchive(header.readInt() == VERSION, "当前版本不支持这份备份的格式，请先检查应用版本")
        val created = header.readLong()
        verifyArchive(ArchiveField.TIME.valid(created))
        val inflater = Inflater()
        val counts = IntArray(ArchiveTable.entries.size)
        try {
            val stream = InflaterInputStream(input, inflater, BUFFER)
            // Reserve one byte for the EOF probe when the body exactly fits the limit.
            val limited = BoundedInput(stream, MAX_PLAIN + 1)
            val body = DataInputStream(BufferedInputStream(limited, BUFFER))
            val decoder = Charsets.UTF_8.newDecoder()
            var left = MAX_ROWS
            for (table in ArchiveTable.entries) {
                verifyArchive(body.readUTF() == table.table, "备份中的数据表与当前版本不匹配")
                while (true) {
                    val marker = body.readUnsignedByte()
                    if (marker == 0) break
                    verifyArchive(marker == 1 && --left >= 0)
                    counts[table.ordinal]++
                    var budget = MAX_ROW
                    val row = Array<Any>(table.types.size) { i ->
                        when (val field = table.types[i]) {
                            ArchiveField.BLOB, ArchiveField.TEXT -> {
                                val n = body.readInt()
                                verifyArchive(n in 0..budget, "单条备份数据过大或长度无效")
                                budget -= n
                                val bytes = ByteArray(n).also(body::readFully)
                                if (field == ArchiveField.TEXT) decoder.decode(ByteBuffer.wrap(bytes)).toString() else bytes
                            }
                            else -> body.readLong().also { verifyArchive(field.valid(it)) }
                        }
                    }
                    consume(table, row)
                }
            }
            verifyArchive(body.read() == -1 && limited.remaining > 0 && inflater.finished() && inflater.remaining == 0)
        } finally {
            inflater.end()
        }
        ArchiveInfo(created, counts[ArchiveTable.RUNS.ordinal], counts[ArchiveTable.ATTEMPTS.ordinal],
            counts[ArchiveTable.IMPORTS.ordinal], counts[ArchiveTable.FRONTS.ordinal])
    }

    /** Re-read a private checkpoint after fsync and before publishing its filename. */
    fun checkDigest(file: File) = signed(file) { input ->
        val buffer = ByteArray(BUFFER)
        while (input.read(buffer) != -1) { /* digest the complete file in bounded chunks */ }
    }

    private fun <T> signed(file: File, read: (InputStream) -> T): T {
        val length = file.length()
        verifyArchive(length in 64..MAX_BYTES, "备份不完整或超过 256 MiB")
        return file.inputStream().buffered(BUFFER).use { source ->
            val digest = MessageDigest.getInstance("SHA-256")
            val payload = BoundedInput(source, length - SHA_SIZE)
            val result = read(DigestInputStream(payload, digest))
            verifyArchive(payload.remaining == 0L, "备份中存在多余数据")
            val supplied = ByteArray(SHA_SIZE).also { DataInputStream(source).readFully(it) }
            verifyArchive(source.read() == -1 && MessageDigest.isEqual(digest.digest(), supplied),
                "备份 SHA-256 校验失败，请选择完整的文件")
            result
        }
    }

    private class BoundedOutput(private val sink: OutputStream, private var remaining: Long) : OutputStream() {
        private fun reserve(length: Int) {
            remaining -= length
            verifyArchive(remaining >= 0, "备份过大，压缩后最多 256 MiB，原始数据最多 512 MiB")
        }
        override fun write(b: Int) {
            reserve(1)
            sink.write(b)
        }
        override fun write(b: ByteArray, off: Int, len: Int) {
            reserve(len)
            sink.write(b, off, len)
        }
        override fun flush() = sink.flush()
    }

    private class BoundedInput(private val source: InputStream, var remaining: Long) : InputStream() {
        override fun read(): Int {
            if (remaining == 0L) return -1
            return source.read().also { if (it != -1) remaining-- }
        }
        override fun read(b: ByteArray, off: Int, len: Int): Int {
            if (len == 0) return 0
            if (remaining == 0L) return -1
            val read = source.read(b, off, minOf(remaining, len.toLong()).toInt())
            if (read > 0) remaining -= read
            return read
        }
    }
}
