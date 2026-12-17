package io.github.kryptonite309.kry

import android.app.Activity
import android.os.Debug
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import io.github.kryptonite309.kry.Speech.Signal
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

/** Use a foreground activity, since apps targeting API 35+ need one to request audio focus. */
@RunWith(AndroidJUnit4::class)
class SpeechTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val context = instrumentation.targetContext
    private lateinit var scenario: ActivityScenario<Activity>
    private lateinit var speech: Speech
    private data class Event(
        val word: String,
        val british: Boolean,
        val signal: Signal?,
        val time: Long = SystemClock.elapsedRealtimeNanos()
    )
    private val events = LinkedBlockingQueue<Event>()

    @Before fun open() {
        val launch = checkNotNull(context.packageManager.getLaunchIntentForPackage(context.packageName))
        scenario = ActivityScenario.launch(launch)
        ui {
            speech = Speech(context) { message ->
                check(Looper.myLooper() == Looper.getMainLooper())
                events.offer(Event(message, false, null))
            }
            speech.probe = { key, british, signal -> events.offer(Event(key, british, signal)) }
        }
    }

    @After fun close() {
        if (::speech.isInitialized) ui { speech.close() }
        if (::scenario.isInitialized) scenario.close()
    }

    private fun ui(action: () -> Unit) = instrumentation.runOnMainSync(action)

    private fun next(vararg allowed: Signal?, ms: Long = 7000): Event {
        val until = SystemClock.elapsedRealtime() + ms
        while (true) {
            val event = events.poll(until - SystemClock.elapsedRealtime(), TimeUnit.MILLISECONDS)
                ?: error("Timed out waiting for ${allowed.toList()}")
            if (event.signal in allowed) return event
            check(event.signal == Signal.READY || event.signal == Signal.ADVANCING) {
                "Unexpected $event while waiting for ${allowed.toList()}"
            }
        }
    }

    private fun silentFor(ms: Long) {
        val until = SystemClock.elapsedRealtime() + ms
        while (true) {
            val event = events.poll(until - SystemClock.elapsedRealtime(), TimeUnit.MILLISECONDS) ?: return
            check(event.signal == Signal.READY || event.signal == Signal.ADVANCING) {
                "Stale speech event $event after cancellation"
            }
        }
    }

    @Test fun warmStartBothAccentsAndInterruptPreviousWord() {
        val words = listOf(
            "abandon", "abandonment", "abbreviation", "abiding", "aboard", "abolish", "absence",
            "absurdity", "abundance", "abusive", "accelerate", "accessible", "accession", "accessory",
            "accomplish", "accordingly", "accountant", "accuse", "a bump in the road", "acoustics"
        )
        val dispatch = mutableListOf<Long>()
        val advancing = mutableListOf<Long>()
        val baseline = Debug.getPss()
        words.forEachIndexed { i, word ->
            val british = i % 2 == 1
            ui { speech.prepare(listOf(word), british) }
            val ready = next(Signal.READY)
            assertEquals(word, ready.word)
            assertEquals(british, ready.british)
            var requested = 0L
            ui {
                requested = SystemClock.elapsedRealtimeNanos()
                speech.play(word, british)
            }
            val start = next(Signal.START)
            assertEquals(word, start.word)
            assertEquals(british, start.british)
            val head = next(Signal.ADVANCING)
            assertEquals(word, head.word)
            dispatch.add((start.time - requested) / 1_000_000)
            advancing.add((head.time - requested) / 1_000_000)
        }
        // This measures the player clock, not sound pressure at a physical speaker.
        val start95 = dispatch.sorted()[18]
        val position95 = advancing.sorted()[18]
        Log.i("KrySpeechTest", "20 switches: start P95=$start95 ms, position P95=$position95 ms")
        Log.i("KrySpeechTest", "start=$dispatch position=$advancing")
        Log.i("KrySpeechTest", "Process PSS (KiB): before $baseline, after ${Debug.getPss()}")
        assertTrue("Excessive worker delay $dispatch", start95 < 500)
        assertTrue("Playback stalled $advancing", position95 < 1000)
    }

    @Test fun speedReplayAndGap() {
        ui { speech.prepare(listOf("a bump in the road", "acid", "abandon"), true) }
        val ready = List(3) { next(Signal.READY).word }.toSet()
        assertEquals(setOf("a bump in the road", "acid", "abandon"), ready)
        ui { speech.play("  A    Bump in the Road  ", true, .65f) }
        val slow = next(Signal.START)
        val slowTime = next(Signal.FINISH).time - slow.time
        ui { speech.play(slow.word, true, 1.45f, 4, 180) }
        var lastEnd = 0L
        repeat(3) { n ->
            val start = next(Signal.START)
            assertEquals(slow.word, start.word)
            assertTrue(start.british)
            if (n > 0) assertTrue("Gap missing", start.time - lastEnd >= 150_000_000L)
            lastEnd = next(Signal.FINISH).time
            val fastTime = lastEnd - start.time
            assertTrue("Speed ignored, slow=$slowTime fast=$fastTime", fastTime * 1.25 < slowTime)
            assertTrue("Replay was empty", fastTime > 200_000_000L)
        }
        silentFor(350)
    }

    @Test fun extremeRatesAndReplayingTheCurrentWord() {
        ui { speech.prepare(List(4) { "tick" } + "acid" + "abandon", true) }
        assertEquals(setOf("tick", "acid", "abandon"), List(3) { next(Signal.READY).word }.toSet())
        ui { speech.play("tick", british = true, speed = .5f) }
        val slowStart = next(Signal.START)
        val slowTime = next(Signal.FINISH).time - slowStart.time
        ui { speech.play("tick", british = true, speed = 2f) }
        val fastStart = next(Signal.START)
        val fastTime = next(Signal.FINISH).time - fastStart.time
        assertTrue("Rate bounds ignored, slow=$slowTime fast=$fastTime", slowTime > fastTime * 2)
        ui { speech.play("tick", british = true, times = 3) }
        next(Signal.START)
        ui { speech.play("tick", british = true) }
        assertEquals("tick", next(Signal.START).word)
        assertEquals("tick", next(Signal.FINISH).word)
        silentFor(650)
    }

    @Test fun stopAndCloseCancelPlaybackAndDelayedRepeats() {
        ui { speech.play("acid", times = 3, gapMs = 400) }
        next(Signal.START)
        next(Signal.FINISH)
        ui { speech.stop() }
        silentFor(600)
        ui {
            repeat(20) {
                speech.prepare(listOf("abandon", "acid"), it % 2 == 0)
                speech.play("abandon", times = 3)
                speech.stop()
            }
            speech.play("acoustics")
        }
        assertEquals("acoustics", next(Signal.START).word)
        ui {
            speech.close()
            speech.close()
            speech.play("acid")
        }
        silentFor(1200)
    }

    @Test fun customEntryUsesOfflineSystemSpeechOrExplainsWhyItCannot() {
        ui { speech.play("sunlit mountain path", british = true) }
        val result = next(Signal.SYSTEM, null, ms = 37_000)
        if (result.signal == null) {
            assertTrue(result.word, result.word.contains("离线英语"))
            Log.i("KrySpeechTest", "No installed offline English voice: ${result.word}")
        } else {
            assertEquals("sunlit mountain path", result.word)
            next(Signal.FINISH)
        }
        ui { speech.play("abandon") }
        assertEquals("abandon", next(Signal.START).word)
        next(Signal.FINISH)
    }
}
