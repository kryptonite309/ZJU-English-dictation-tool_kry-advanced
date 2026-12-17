package io.github.kryptonite309.kry

import android.content.res.AssetManager
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.PlaybackParams
import android.os.SystemClock
import java.io.ByteArrayOutputStream

/** Decode one embedded Ogg stream off the playback thread. Cache only its mono PCM, never a codec. */
internal class SpeechPcm private constructor(private val samples: ByteArray) {
    val frames = samples.size / 2

    fun play(attributes: AudioAttributes, speed: Float): AudioTrack {
        val builder = AudioTrack.Builder()
            .setAudioAttributes(attributes)
            .setAudioFormat(format)
            .setTransferMode(AudioTrack.MODE_STATIC)
            .setBufferSizeInBytes(samples.size)
        if (speed == 1f) builder.setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
        val track = builder.build()
        try {
            check(track.write(samples, 0, samples.size) == samples.size)
            if (speed != 1f)
                track.playbackParams = PlaybackParams().setPitch(1f).setSpeed(speed)
            track.play()
            return track
        } catch (error: Exception) {
            track.release()
            throw error
        }
    }

    companion object {
        const val RATE = 48_000
        private val format = AudioFormat.Builder()
            .setSampleRate(RATE)
            .setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .build()

        fun decode(assets: AssetManager, offset: Long, size: Long): SpeechPcm {
            val input = MediaExtractor()
            try {
                assets.openFd("voices.kry").use { fd ->
                    require(offset >= 0 && size > 0 && offset <= fd.length - size)
                    input.setDataSource(fd.fileDescriptor, fd.startOffset + offset, size)
                }
                val source = input.getTrackFormat(0)
                require(source.getString(MediaFormat.KEY_MIME) == MediaFormat.MIMETYPE_AUDIO_OPUS)
                input.selectTrack(0)
                val codec = MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_AUDIO_OPUS)
                try {
                    codec.configure(source, null, null, 0)
                    codec.start()
                    return decodeStream(input, codec)
                } finally {
                    codec.release()
                }
            } finally {
                input.release()
            }
        }

        private fun decodeStream(input: MediaExtractor, codec: MediaCodec): SpeechPcm {
            val info = MediaCodec.BufferInfo()
            val pcm = ByteArrayOutputStream(RATE * 2)
            var chunk = ByteArray(4096)
            var sentEnd = false
            val until = SystemClock.elapsedRealtime() + 2500
            while (!Thread.currentThread().isInterrupted && SystemClock.elapsedRealtime() < until) {
                val slot = if (sentEnd) -1 else codec.dequeueInputBuffer(0)
                if (slot >= 0) {
                    val buffer = checkNotNull(codec.getInputBuffer(slot))
                    val length = input.readSampleData(buffer, 0)
                    if (length < 0) {
                        codec.queueInputBuffer(slot, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM)
                        sentEnd = true
                    } else {
                        codec.queueInputBuffer(slot, 0, length, input.sampleTime.coerceAtLeast(0), 0)
                        input.advance()
                    }
                }
                val index = codec.dequeueOutputBuffer(info, if (slot < 0) 4000 else 0)
                if (index == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    val out = codec.outputFormat
                    check(out.getInteger(MediaFormat.KEY_CHANNEL_COUNT) == 1)
                    check(out.getInteger(MediaFormat.KEY_SAMPLE_RATE) == RATE)
                    if (out.containsKey(MediaFormat.KEY_PCM_ENCODING))
                        check(out.getInteger(MediaFormat.KEY_PCM_ENCODING) == AudioFormat.ENCODING_PCM_16BIT)
                }
                if (index < 0) continue
                if (info.size > 0) {
                    check(info.size <= RATE * 16 - pcm.size())
                    val buffer = checkNotNull(codec.getOutputBuffer(index))
                    if (info.size > chunk.size) chunk = ByteArray(info.size)
                    buffer.position(info.offset)
                    buffer.get(chunk, 0, info.size)
                    pcm.write(chunk, 0, info.size)
                }
                codec.releaseOutputBuffer(index, false)
                if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) {
                    check(pcm.size() >= RATE / 4 && pcm.size() % 2 == 0)
                    return SpeechPcm(pcm.toByteArray())
                }
            }
            error("Opus clip decode interrupted or timed out")
        }
    }
}
