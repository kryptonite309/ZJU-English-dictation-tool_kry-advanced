package io.github.kryptonite309.kry

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.util.zip.DeflaterOutputStream
import java.util.zip.InflaterInputStream
import kotlin.random.Random

class ArchiveFormatTest {
    @get:Rule val temp = TemporaryFolder()

    private fun sample(file: File = temp.newFile(), text: String = "Café · 本地学习"): File {
        file.outputStream().use { out ->
            ArchiveFormat.write(out, 1700000000000L) { table, send ->
                if (table == ArchiveTable.META) send(arrayOf("options", text))
            }
        }
        return file
    }

    @Test fun typedRowsRoundTripAndLeaveTheStreamOpen() {
        val bytes = object : ByteArrayOutputStream() {
            var closed = false
            override fun close() {
                closed = true
                super.close()
            }
        }
        val random = Random(2026)
        val rows = ArchiveTable.entries.associateWith { table ->
            Array<Any>(table.types.size) { i ->
                when (table.types[i]) {
                    ArchiveField.BLOB -> random.nextBytes(256 * 1024)
                    ArchiveField.TEXT -> "示例、'， 🗂️  ${table.names[i]}".repeat(8)
                    ArchiveField.DAY -> -5L
                    ArchiveField.FLAG -> 1L
                    ArchiveField.COUNT -> 1024L
                    else -> 1700000000000L
                }
            }
        }
        ArchiveFormat.write(bytes, 1700000000000L) { table, send -> send(rows.getValue(table)) }
        assertFalse(bytes.closed)
        val file = temp.newFile().apply { writeBytes(bytes.toByteArray()) }
        ArchiveFormat.checkDigest(file)
        var count = 0
        val info = ArchiveFormat.read(file) { table, values ->
            count++
            assertTrue(values.contentDeepEquals(rows.getValue(table)))
        }
        assertEquals(13, count)
        assertEquals(ArchiveInfo(1700000000000L, 1, 1, 1, 1), info)
        val body = file.readBytes()
        assertArrayEquals(MessageDigest.getInstance("SHA-256").digest(body.copyOf(body.size - 32)),
            body.copyOfRange(body.size - 32, body.size))
    }

    @Test fun emptyStoreAndCompressibleHistory() {
        val file = temp.newFile()
        file.outputStream().use { out -> ArchiveFormat.write(out, 0) { _, _ -> } }
        val empty = ArchiveFormat.read(file) { _, _ -> error("Unexpected row") }
        assertEquals(ArchiveInfo(0, 0, 0, 0, 0), empty)
        file.outputStream().use { out ->
            ArchiveFormat.write(out, 22) { table, send ->
                if (table == ArchiveTable.ATTEMPTS) for (i in 1L..20000L) {
                    send(arrayOf(i, "session", 0L, "test", "SPELL", 20890L, 1700000000000L + i,
                        0L, 0L, "a", "test", "", "拼写差异"))
                }
            }
        }
        assertTrue(file.length() < 300000L)
        var last = 0L
        val restored = ArchiveFormat.read(file) { _, row ->
            assertEquals(last + 1, row[0])
            last = row[0] as Long
        }
        assertEquals(20000L, last)
        assertEquals(20000, restored.attempts)
    }

    @Test fun damageTruncationAndTrailingDataFailClosed() {
        val file = sample()
        val data = file.readBytes()
        for (n in listOf(0, 4, 24, data.size / 2, data.size - 1)) {
            file.writeBytes(data.copyOf(n))
            assertThrows(Exception::class.java) { ArchiveFormat.read(file) { _, _ -> } }
        }
        for (i in listOf(0, 10, 18, 24, data.size / 2, data.lastIndex)) {
            file.writeBytes(data.clone().also { it[i] = (it[i].toInt() xor 1).toByte() })
            assertThrows(Exception::class.java) { ArchiveFormat.read(file) { _, _ -> } }
            assertThrows(Exception::class.java) { ArchiveFormat.checkDigest(file) }
        }
        file.writeBytes(data + "trailing".toByteArray())
        assertThrows(Exception::class.java) { ArchiveFormat.read(file) { _, _ -> } }
    }

    @Test fun validChecksumAloneDoesNotPermitUnknownFormatsOrExcessBytes() {
        val file = sample()
        val signed = file.readBytes().dropLast(32).toByteArray()
        fun reject(content: ByteArray) {
            file.writeBytes(content + MessageDigest.getInstance("SHA-256").digest(content))
            ArchiveFormat.checkDigest(file)
            assertThrows(Exception::class.java) { ArchiveFormat.read(file) { _, _ -> } }
        }
        reject(signed.clone().apply { this[0] = 0 })
        reject(signed.clone().apply { ByteBuffer.wrap(this).putInt(8, 2) })
        reject(signed + byteArrayOf(0))
        reject(signed + ByteArray(65536))
        val header = signed.copyOf(20)
        val plain = InflaterInputStream(signed.inputStream(20, signed.size - 20)).use { it.readBytes() }
        fun rejectBody(content: ByteArray) {
            val compressed = ByteArrayOutputStream()
            DeflaterOutputStream(compressed).use { it.write(content) }
            reject(header + compressed.toByteArray())
        }
        rejectBody(plain + byteArrayOf(0))
        rejectBody(plain.clone().apply { this[2] = 'x'.code.toByte() })
        rejectBody(plain.clone().apply { this[6] = 2 })
        rejectBody(plain.clone().apply { this[lastIndex - 1] = 0xff.toByte() })
        rejectBody(plain.copyOf(6) + byteArrayOf(1, 127, -1, -1, -1))
    }

    @Test fun oversizedFieldsAndInvalidCountersAreRejectedAtWrite() {
        assertThrows(ArchiveProblem::class.java) { sample(text = "x".repeat(1 shl 20)) }
        assertThrows(ArchiveProblem::class.java) {
            ArchiveFormat.write(ByteArrayOutputStream(), 10) { table, send ->
                if (table == ArchiveTable.CHUNKS) send(arrayOf("owner", -1L, byteArrayOf()))
            }
        }
    }
}
