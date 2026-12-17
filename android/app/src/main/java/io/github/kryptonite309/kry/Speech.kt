package io.github.kryptonite309.kry

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.AudioTrack
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import androidx.core.content.ContextCompat
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong
import org.json.JSONObject
import io.github.kryptonite309.kry.key as normalize

/**
 * One instance per UI owner. Entry points run on the main thread. A single worker owns all
 * player, audio-focus and TTS state. A new command invalidates even callbacks already queued
 * by the platform, so an old pronunciation cannot leak into the next question.
 */
class Speech(context: Context, val onProblem: (String) -> Unit) {
    private val app = context.applicationContext
    private val main = Handler(Looper.getMainLooper())
    private val thread = HandlerThread("KrySpeech").apply { start() }
    private val worker = Handler(thread.looper)
    private val decoder = Executors.newSingleThreadExecutor { Thread(it, "KryDecode") }
    private val generation = AtomicLong()
    private val warmGeneration = AtomicLong()
    @Volatile private var closed = false

    private val audio by lazy { app.getSystemService(AudioManager::class.java) }
    private val attrs = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_MEDIA)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH)
        .build()
    private val index by lazy {
        runCatching {
            app.assets.open("voice-index.json").bufferedReader().use { JSONObject(it.readText()) }
        }.getOrNull()
    }
    private val tts = SpeechTts(app, worker, attrs)
    private var focus: AudioFocusRequest? = null
    private val unplugged = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == AudioManager.ACTION_AUDIO_BECOMING_NOISY) cancel()
        }
    }

    private data class Key(val text: String, val british: Boolean)
    private class Clip(val key: Key, val offset: Long, val size: Long) {
        var removed = false
        var pcm: SpeechPcm? = null
    }
    private class Job(
        val id: Long, val key: Key, val original: String,
        val speed: Float, var remaining: Int, val gap: Int
    ) {
        var clip: Clip? = null
        var track: AudioTrack? = null
        var system = false
    }

    private val cache = LinkedHashMap<Key, Clip>(4, .75f, true)
    private val waiting = ArrayDeque<Clip>()
    private var decoding = false
    private var current: Job? = null
    private var alarm: Runnable? = null
    private val releaseIdle = Runnable {
        if (current == null) {
            cache.values.toList().forEach(::discard)
            tts.close()
        }
    }

    // Device tests only. The playback-position probe is never polled in normal use.
    internal enum class Signal { READY, START, ADVANCING, FINISH, SYSTEM }
    @Volatile internal var probe: ((String, Boolean, Signal) -> Unit)? = null

    /** Warm this question and two following pronunciations, retaining one recent clip. */
    fun prepare(keys: List<String>, british: Boolean) {
        if (closed) return
        val version = warmGeneration.incrementAndGet()
        val first = keys.take(12)
        worker.post {
            if (closed || version != warmGeneration.get()) return@post
            worker.removeCallbacks(releaseIdle)
            val desired = first.map { Key(normalize(it), british) }.distinct().take(3)
            waiting.filter { it !== current?.clip && it.key !in desired }.forEach(::discard)
            // Promote already-prepared entries before loading missing clips into the LRU.
            desired.forEach { cache[it] }
            desired.forEach { key ->
                if (closed || version != warmGeneration.get()) return@post
                clipFor(key)
            }
        }
    }

    /** Accept original spelling: preserve acronym case for TTS; normalize only the bundle lookup. */
    fun play(
        key: String, british: Boolean = false, speed: Float = 1f,
        times: Int = 1, gapMs: Int = 550
    ) {
        if (closed) return
        val id = generation.incrementAndGet()
        worker.post {
            if (!valid(id)) return@post
            worker.removeCallbacks(releaseIdle)
            val job = Job(
                id, Key(normalize(key), british), clean(key),
                if (speed.isFinite()) speed.coerceIn(.5f, 2f) else 1f,
                times.coerceIn(1, 3), gapMs.coerceIn(0, 5000)
            )
            val prepared = cache[job.key]
            cancel(switching = prepared?.pcm != null)
            current = job
            if (job.key.text.isEmpty()) problem(job, "没有可朗读的英文内容") else begin(job)
        }
    }

    /** Cancel speech and gaps immediately. Briefly retain preloads for the next question. */
    fun stop() {
        if (closed) return
        generation.incrementAndGet()
        warmGeneration.incrementAndGet()
        worker.post {
            cancel()
            worker.removeCallbacks(releaseIdle)
            worker.postDelayed(releaseIdle, 12_000)
        }
    }

    fun close() {
        if (closed) return
        closed = true
        generation.incrementAndGet()
        worker.post {
            cancel()
            releaseIdle.run()
            decoder.shutdownNow()
            thread.quitSafely()
        }
    }

    private fun valid(id: Long) = !closed && generation.get() == id
    private fun live(job: Job) = current === job && valid(job.id)

    private fun clipFor(key: Key): Clip? {
        cache[key]?.let { return it }
        val row = index?.optJSONArray(key.text) ?: return null
        val column = if (key.british) 2 else 0
        val offset = row.optLong(column, -1L)
        val size = row.optLong(column + 1, -1L)
        if (offset < 0 || size <= 0) return null
        if (cache.size >= 4) discard(cache.values.first { it !== current?.clip })

        val clip = Clip(key, offset, size)
        cache[key] = clip
        waiting.addLast(clip)
        decodeNext()
        return clip
    }

    // Keep the pending work bounded by the cache. A requested word moves ahead of speculative
    // decodes; superseded decks never leave hundreds of stale jobs on the executor.
    private fun decodeNext() {
        if (closed || decoding) return
        val clip = waiting.removeFirstOrNull() ?: return
        decoding = true
        decoder.execute {
            val pcm = runCatching { SpeechPcm.decode(app.assets, clip.offset, clip.size) }.getOrNull()
            if (closed) return@execute
            worker.post {
                if (closed) return@post
                decoding = false
                if (!clip.removed) onDecoded(clip, pcm)
                decodeNext()
            }
        }
    }

    private fun onDecoded(clip: Clip, pcm: SpeechPcm?) {
        val job = current?.takeIf { it.clip === clip && live(it) }
        if (pcm == null) {
            discard(clip)
            job?.let(::fallback)
        } else {
            clip.pcm = pcm
            probe?.invoke(clip.key.text, clip.key.british, Signal.READY)
            if (job != null) start(job, pcm)
        }
    }

    private fun discard(clip: Clip) {
        waiting.remove(clip)
        cache.remove(clip.key, clip)
        clip.removed = true
    }

    private fun begin(job: Job) {
        if (!live(job)) return
        if (job.system) return fallback(job)
        val clip = clipFor(job.key) ?: return fallback(job)
        job.clip = clip
        val pcm = clip.pcm
        if (pcm != null) return start(job, pcm)
        if (waiting.remove(clip)) waiting.addFirst(clip)
        after(job, 3_000) {
            discard(clip)
            fallback(job)
        }
    }

    private fun start(job: Job, pcm: SpeechPcm) {
        if (!live(job) || !requestFocus(job) || !live(job)) return
        val track = runCatching { pcm.play(attrs, job.speed) }.getOrNull() ?: return fallback(job)
        job.track = track
        val duration = (pcm.frames * 1000.0 / SpeechPcm.RATE / job.speed).toLong()
        val timeout = SystemClock.elapsedRealtime() + duration + 1500
        after(job, duration) { checkEnd(job, track, pcm.frames, timeout) }
        if (probe != null) {
            probe?.invoke(job.key.text, job.key.british, Signal.START)
            probePosition(job, track)
        }
    }

    private fun checkEnd(job: Job, track: AudioTrack, frames: Int, timeout: Long) {
        val head = runCatching { track.playbackHeadPosition }.getOrElse {
            return problem(job, "音频输出已中断，请重试或改用拼写")
        }
        if (head >= frames - 1) {
            releaseTrack(job)
            finished(job)
        } else if (SystemClock.elapsedRealtime() >= timeout) {
            problem(job, "朗读超时，请重试或改用拼写")
        } else after(job, 10) { checkEnd(job, track, frames, timeout) }
    }

    private fun releaseTrack(job: Job) {
        val track = job.track ?: return
        job.track = null
        runCatching { track.stop() }
        runCatching { track.release() }
    }

    private fun probePosition(job: Job, track: AudioTrack) {
        if (!live(job) || job.track !== track || probe == null) return
        if (runCatching { track.playbackHeadPosition }.getOrDefault(0) > 0)
            probe?.invoke(job.key.text, job.key.british, Signal.ADVANCING)
        else worker.postDelayed({ probePosition(job, track) }, 4)
    }

    private fun fallback(job: Job) {
        if (!live(job)) return
        job.clip = null
        job.system = true
        after(job, 5000) {
            tts.close()
            problem(job, MISSING)
        }
        tts.speak(job.original, job.key.british, job.speed, "${job.id}-${job.remaining}",
            ready = {
                if (!live(job) || !requestFocus(job) || !live(job)) false
                else {
                    after(job, 30_000) {
                        tts.close()
                        problem(job, "系统朗读超时，请重试或改用拼写")
                    }
                    true
                }
            },
            complete = { success ->
                if (live(job)) {
                    if (success) {
                        probe?.invoke(job.key.text, job.key.british, Signal.SYSTEM)
                        finished(job)
                    } else problem(job, MISSING)
                }
            }
        )
    }

    private fun finished(job: Job) {
        probe?.invoke(job.key.text, job.key.british, Signal.FINISH)
        if (--job.remaining == 0) cancel()
        else after(job, job.gap.toLong()) { begin(job) }
    }

    private fun after(job: Job, delay: Long, action: () -> Unit) {
        alarm?.let(worker::removeCallbacks)
        alarm = Runnable { if (live(job)) action() }.also { worker.postDelayed(it, delay) }
    }

    private fun problem(job: Job, message: String) {
        cancel()
        main.post { if (valid(job.id)) onProblem(message) }
    }

    private fun requestFocus(job: Job): Boolean {
        if (focus != null) return true
        lateinit var request: AudioFocusRequest
        request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
            .setAudioAttributes(attrs)
            .setWillPauseWhenDucked(true)
            .setOnAudioFocusChangeListener({ change ->
                if (change < 0 && focus === request) cancel()
            }, worker)
            .build()
        val granted = runCatching {
            audio.requestAudioFocus(request) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
        }.getOrDefault(false)
        if (!granted) {
            problem(job, "暂时无法获得音频焦点，请稍后重试或改用拼写")
            return false
        }
        focus = request
        runCatching {
            ContextCompat.registerReceiver(
                app, unplugged, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY),
                null, worker, ContextCompat.RECEIVER_NOT_EXPORTED
            )
        }
        return true
    }

    private fun cancel(switching: Boolean = false) {
        alarm?.let(worker::removeCallbacks)
        alarm = null
        val job = current
        current = null
        job?.let(::releaseTrack)
        if (job?.system == true) tts.stop()
        if (switching) return
        focus?.let {
            runCatching { app.unregisterReceiver(unplugged) }
            runCatching { audio.abandonAudioFocusRequest(it) }
        }
        focus = null
    }

    private companion object {
        const val MISSING = "未找到可用的离线英语语音，请在系统设置中安装英语语音包，或改用拼写"
    }
}
