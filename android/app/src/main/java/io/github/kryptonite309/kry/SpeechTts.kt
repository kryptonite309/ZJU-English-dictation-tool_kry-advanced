package io.github.kryptonite309.kry

import android.content.Context
import android.media.AudioAttributes
import android.os.Handler
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import android.speech.tts.Voice

/** System speech is lazy. Only a voice already installed for offline English is eligible. */
internal class SpeechTts(
    private val app: Context,
    private val worker: Handler,
    private val attributes: AudioAttributes
) {
    private class Request(
        val text: String, val british: Boolean, val speed: Float, val id: String,
        val ready: () -> Boolean, val complete: (Boolean) -> Unit
    )

    private var engine: TextToSpeech? = null
    private var starting = false
    private var revision = 0
    private var pending: Request? = null

    fun speak(
        text: String, british: Boolean, speed: Float, id: String,
        ready: () -> Boolean, complete: (Boolean) -> Unit
    ) {
        pending = Request(text, british, speed, id, ready, complete)
        if (starting) return
        if (engine != null) return start()
        starting = true
        val token = ++revision
        try {
            engine = TextToSpeech(app) { status ->
                // Some engines can invoke the init callback before the constructor returns.
                worker.post {
                    if (revision != token) return@post
                    starting = false
                    if (status != TextToSpeech.SUCCESS) fail() else start()
                }
            }
        } catch (_: RuntimeException) {
            fail()
        }
    }

    private val listener = object : UtteranceProgressListener() {
        override fun onStart(utteranceId: String?) = Unit
        override fun onDone(utteranceId: String?) = result(utteranceId, true)
        @Suppress("OVERRIDE_DEPRECATION")
        override fun onError(utteranceId: String?) = result(utteranceId, false)
        override fun onError(utteranceId: String?, errorCode: Int) = result(utteranceId, false)
        override fun onStop(utteranceId: String?, interrupted: Boolean) = result(utteranceId, false)
    }

    private fun result(id: String?, success: Boolean) {
        worker.post {
            val request = pending?.takeIf { it.id == id } ?: return@post
            pending = null
            request.complete(success)
        }
    }

    private fun eligible(voice: Voice) =
        voice.locale.language.equals("en", ignoreCase = true) &&
            !voice.isNetworkConnectionRequired &&
            TextToSpeech.Engine.KEY_FEATURE_NOT_INSTALLED !in voice.features.orEmpty()

    private fun start() {
        val request = pending ?: return
        val tts = engine ?: return fail()
        try {
            val country = if (request.british) "GB" else "US"
            val voice = tts.voices.orEmpty().filter(::eligible)
                .maxWithOrNull(compareBy<Voice>(
                    { it.locale.country == country },
                    { it.locale.country == "US" || it.locale.country == "GB" },
                    { it.quality }, { -it.latency }
                )) ?: return fail()
            if (tts.setVoice(voice) != TextToSpeech.SUCCESS ||
                tts.voice?.let(::eligible) != true ||
                tts.setAudioAttributes(attributes) != TextToSpeech.SUCCESS ||
                tts.setSpeechRate(request.speed) != TextToSpeech.SUCCESS ||
                tts.setOnUtteranceProgressListener(listener) != TextToSpeech.SUCCESS
            ) return fail()
            if (!request.ready() || pending !== request) return
            if (tts.speak(request.text, TextToSpeech.QUEUE_FLUSH, null, request.id) != TextToSpeech.SUCCESS)
                fail()
        } catch (_: RuntimeException) {
            fail()
        }
    }

    private fun fail() {
        val request = pending
        close()
        request?.complete?.invoke(false)
    }

    fun stop() {
        if (pending == null) return
        pending = null
        if (!starting) runCatching { engine?.stop() }
    }

    fun close() {
        ++revision
        stop()
        starting = false
        runCatching { engine?.shutdown() }
        engine = null
    }
}
