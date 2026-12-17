package io.github.kryptonite309.kry

import android.os.SystemClock
import android.util.Log
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import java.io.DataInputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.abs
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Pass -e allVoices true to also decode all entries with the device's native Opus codec. */
@RunWith(AndroidJUnit4::class)
class SpeechPackTest {
    private data class Part(val name: String, val offset: Long, val length: Int)

    @Test fun packedStreamsAreIndividuallyAddressable() {
        val assets = InstrumentationRegistry.getInstrumentation().targetContext.assets
        val all = InstrumentationRegistry.getArguments().getString("allVoices") == "true"
        val index = assets.open("voice-index.json").bufferedReader().use { JSONObject(it.readText()) }
        val catalog = assets.open("catalog.json").bufferedReader().use { JSONArray(it.readText()) }
        val words = mutableSetOf<String>()
        for (i in 0 until catalog.length()) {
            val rows = catalog.getJSONArray(i).getJSONArray(2)
            for (j in 0 until rows.length()) words += key(rows.getJSONArray(j).getString(0))
        }
        assertEquals(words, index.keys().asSequence().toSet())
        val entries = index.keys().asSequence().flatMap { word ->
            val row = index.getJSONArray(word)
            assertEquals(4, row.length())
            listOf(Part("$word US", row.getLong(0), row.getInt(1)),
                Part("$word GB", row.getLong(2), row.getInt(3)))
        }.sortedBy { it.offset }.toList()
        assertEquals(3088, entries.size)
        val started = SystemClock.elapsedRealtime()
        var total = 0L
        var decoded = 0
        val times = mutableListOf<Long>()
        DataInputStream(assets.open("voices.kry").buffered()).use { stream ->
            for ((i, clip) in entries.withIndex()) {
                assertEquals(clip.name, total, clip.offset)
                assertTrue(clip.name, clip.length in 100..65536)
                val data = ByteArray(clip.length)
                stream.readFully(data)
                val expected = frames(data)
                assertTrue(clip.name, expected in 8_640..336_000)
                if (all || i < 2 || i >= entries.size - 2 || i % 509 == 0 ||
                    clip.name.startsWith("tick ") || clip.name.startsWith("the world intellectual ")) {
                    val t0 = SystemClock.elapsedRealtime()
                    val pcm = SpeechPcm.decode(assets, clip.offset, clip.length.toLong())
                    times += SystemClock.elapsedRealtime() - t0
                    // Some devices return the padded final packet (20 ms). Reject lost words.
                    assertTrue("${clip.name} expected=$expected got=${pcm.frames}",
                        abs(pcm.frames - expected) <= 1920)
                    decoded++
                    if (decoded % 250 == 0) Log.i("KrySpeechTest", "Decoded $decoded of ${entries.size}")
                }
                total += clip.length
            }
            assertEquals("Unindexed bytes at the end of the bundle", -1, stream.read())
        }
        times.sort()
        Log.i("KrySpeechTest", "Checked ${entries.size}, decoded $decoded " +
            "in ${SystemClock.elapsedRealtime() - started} ms, " +
            "decode p50=${times[times.size / 2]} ms, p95=${times[times.size * 95 / 100]} ms")
    }

    private fun frames(data: ByteArray): Int {
        val b = ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN)
        var initialSkip = 0
        var granule = 0L
        var offset = 0
        while (offset < data.size) {
            check(String(data, offset, 4, Charsets.US_ASCII) == "OggS")
            granule = b.getLong(offset + 6)
            val segments = data[offset + 26].toInt() and 255
            val payload = offset + 27 + segments
            if (offset == 0) {
                check(String(data, payload, 8, Charsets.US_ASCII) == "OpusHead")
                initialSkip = b.getShort(payload + 10).toInt() and 65535
            }
            offset = payload + (offset + 27 until payload).sumOf { data[it].toInt() and 255 }
        }
        assertEquals(data.size, offset)
        return granule.toInt() - initialSkip
    }
}
