package dev.tfdeck.kiosk.ui

import android.graphics.SurfaceTexture
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import android.os.Handler
import android.os.HandlerThread
import android.view.Surface
import android.view.TextureView
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.viewinterop.AndroidView
import dev.tfdeck.kiosk.deck.Mirror
import dev.tfdeck.kiosk.deck.MirrorView
import dev.tfdeck.kiosk.deck.VideoFrame
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream

private const val AVC = "video/avc"

/** 받은 H.264 프레임을 풀어 그린다. 영상은 이 뷰 크기로 늘려 그리므로 부른 쪽이 비율을 맞춘다. */
@Composable
internal fun MirrorVideo(mirror: Mirror, modifier: Modifier) {
    var surface by remember { mutableStateOf<Surface?>(null) }
    AndroidView(
        { context ->
            TextureView(context).apply {
                surfaceTextureListener = object : TextureView.SurfaceTextureListener {
                    override fun onSurfaceTextureAvailable(texture: SurfaceTexture, width: Int, height: Int) {
                        surface = Surface(texture)
                    }

                    override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, width: Int, height: Int) = Unit

                    override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean {
                        surface?.release()
                        surface = null
                        return true
                    }

                    override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit
                }
            }
        },
        // 덱의 디코더는 너비를 줄 간격에 맞춰 늘린 버퍼(720 → 768)를 내고, TextureView 는 영상을 뷰에 맞춘 채 남는 칸(초록)을 뷰 밖까지 그린다
        modifier.clipToBounds(),
    )
    surface?.let { s ->
        LaunchedEffect(s) { withContext(Dispatchers.IO) { decode(mirror, s) } }
    }
}

/**
 * 프레임을 받는 대로 디코더에 넣고, 넣은 프레임을 컴퓨터에 알린다. 풀린 화면은 바로 그린다.
 * 키 프레임의 SPS, PPS 가 바뀌면(크기가 바뀌면) 디코더를 새로 만든다.
 * 키 프레임을 놓쳤거나(그릴 곳이 새로 생겼다) 디코더가 망가지면 새 번호로 다시 받는다. 새 번호의 첫 프레임은 키 프레임이다.
 */
private suspend fun decode(mirror: Mirror, surface: Surface) {
    val thread = HandlerThread("mirror-decoder").apply { start() }
    var decoder: Decoder? = null
    // 다시 받기를 이미 요청한 번호와, 디코더를 만들지 못한 횟수. 계속 실패하면 그만 요청한다.
    var retried = -1
    var failures = 0
    try {
        for (frame in mirror.frames) {
            val watching = mirror.view.value as? MirrorView.Watching
            if (watching?.stream != frame.stream) continue
            if (frame.key) {
                val sets = parameterSets(frame.data)
                if (sets != null && (decoder == null || !decoder.uses(sets))) {
                    decoder?.release()
                    val video = watching.video
                    decoder = Decoder.create(sets, video?.width ?: 1280, video?.height ?: 720, surface, Handler(thread.looper))
                    failures = if (decoder == null) failures + 1 else 0
                }
            }
            val current = decoder
            if (current == null) {
                // 풀 수 없는 프레임이다. 흐름이 멈추지 않게 받았다고만 알린다.
                mirror.ack(frame)
                if (!frame.key && retried != frame.stream && failures < 3) {
                    retried = frame.stream
                    mirror.retry()
                }
                continue
            }
            current.queue(frame)
            mirror.ack(frame)
            if (current.broken) {
                current.release()
                decoder = null
                failures++
                if (failures < 3) mirror.retry()
            }
        }
    } finally {
        decoder?.release()
        thread.quitSafely()
    }
}

/** MediaCodec 하나. 입력 버퍼가 비면 콜백이 알려 주고, 풀린 화면은 콜백에서 바로 그린다. */
private class Decoder private constructor(private val codec: MediaCodec, private val sets: ByteArray) {
    private val inputs = Channel<Int>(Channel.UNLIMITED)

    @Volatile
    var broken = false
        private set

    fun uses(other: ByteArray) = sets.contentEquals(other)

    suspend fun queue(frame: VideoFrame) {
        try {
            val index = inputs.receive()
            if (index < 0) return
            val buffer = codec.getInputBuffer(index) ?: return
            buffer.clear()
            if (frame.data.size > buffer.capacity()) return
            buffer.put(frame.data)
            codec.queueInputBuffer(index, 0, frame.data.size, System.nanoTime() / 1000, 0)
        } catch (e: IllegalStateException) {
            broken = true
        }
    }

    fun release() {
        inputs.close()
        runCatching { codec.stop() }
        codec.release()
    }

    companion object {
        fun create(sets: ByteArray, width: Int, height: Int, surface: Surface, handler: Handler): Decoder? {
            val (sps, pps) = splitSets(sets) ?: return null
            val codec = try {
                MediaCodec.createDecoderByType(AVC)
            } catch (e: Exception) {
                return null
            }
            val decoder = Decoder(codec, sets)
            codec.setCallback(
                object : MediaCodec.Callback() {
                    override fun onInputBufferAvailable(codec: MediaCodec, index: Int) {
                        decoder.inputs.trySend(index)
                    }

                    override fun onOutputBufferAvailable(codec: MediaCodec, index: Int, info: MediaCodec.BufferInfo) {
                        runCatching { codec.releaseOutputBuffer(index, true) }
                    }

                    override fun onError(codec: MediaCodec, e: MediaCodec.CodecException) {
                        decoder.broken = true
                        decoder.inputs.trySend(-1)
                    }

                    override fun onOutputFormatChanged(codec: MediaCodec, format: MediaFormat) = Unit
                },
                handler,
            )
            val format = MediaFormat.createVideoFormat(AVC, width, height).apply {
                setByteBuffer("csd-0", java.nio.ByteBuffer.wrap(sps))
                setByteBuffer("csd-1", java.nio.ByteBuffer.wrap(pps))
                // 받은 화면을 모아 두지 말고 바로 내보내게 한다. 지원하는 디코더에서만 듣는다.
                val low = codec.codecInfo.getCapabilitiesForType(AVC).isFeatureSupported(MediaCodecInfo.CodecCapabilities.FEATURE_LowLatency)
                if (low) setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
            }
            return try {
                codec.configure(format, surface, null, 0)
                codec.start()
                decoder
            } catch (e: Exception) {
                codec.release()
                null
            }
        }

        /** [parameterSets] 의 결과를 SPS 와 PPS 로 나눈다. */
        private fun splitSets(sets: ByteArray): Pair<ByteArray, ByteArray>? {
            val units = nalUnits(sets)
            val sps = units.firstOrNull { it.type == 7 } ?: return null
            val pps = units.firstOrNull { it.type == 8 } ?: return null
            return withStart(sps.bytes(sets)) to withStart(pps.bytes(sets))
        }
    }
}

private val START = byteArrayOf(0, 0, 0, 1)

private fun withStart(nal: ByteArray) = START + nal

/** Annex B 안의 NAL 단위 하나. [from] 부터 [to] 앞까지가 시작 코드를 뺀 본문이다. */
internal class NalUnit(val from: Int, val to: Int, val type: Int) {
    fun bytes(data: ByteArray): ByteArray = data.copyOfRange(from, to)
}

/** 시작 코드(00 00 01, 00 00 00 01)로 나눈다. */
internal fun nalUnits(data: ByteArray): List<NalUnit> {
    val starts = mutableListOf<Pair<Int, Int>>() // (시작 코드 자리, 본문 자리)
    var i = 0
    while (i + 3 <= data.size) {
        if (data[i] == 0.toByte() && data[i + 1] == 0.toByte() && data[i + 2] == 1.toByte()) {
            val code = if (i > 0 && data[i - 1] == 0.toByte()) i - 1 else i
            starts += code to i + 3
            i += 3
        } else {
            i++
        }
    }
    return starts.mapIndexedNotNull { n, (_, body) ->
        val end = starts.getOrNull(n + 1)?.first ?: data.size
        if (body >= end) null else NalUnit(body, end, data[body].toInt() and 0x1f)
    }
}

/** 키 프레임 앞의 SPS 와 PPS 를 시작 코드째 이은 것. 둘 중 하나라도 없으면 null 이다. */
internal fun parameterSets(data: ByteArray): ByteArray? {
    val units = nalUnits(data)
    val sps = units.firstOrNull { it.type == 7 } ?: return null
    val pps = units.firstOrNull { it.type == 8 } ?: return null
    return ByteArrayOutputStream().apply {
        write(withStart(sps.bytes(data)))
        write(withStart(pps.bytes(data)))
    }.toByteArray()
}
