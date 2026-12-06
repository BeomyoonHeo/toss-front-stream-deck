package dev.tfdeck.kiosk.deck

import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.ReceiveChannel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.getAndUpdate
import kotlinx.coroutines.flow.update
import java.util.concurrent.atomic.AtomicInteger

/** 컴퓨터에서 띄울 수 있는 화면 전체나 창 하나. [thumb] 는 미리보기 JPEG 이다. */
class MirrorSource(
    val id: String,
    val display: Boolean,
    val name: String,
    val app: String?,
    val icon: String?,
    val width: Int,
    val height: Int,
    val thumb: ByteArray?,
)

data class VideoSize(val width: Int, val height: Int)

/** 디코더에 넣을 H.264 접근 단위 하나 */
class VideoFrame(val stream: Int, val seq: Long, val key: Boolean, val data: ByteArray)

/** 미러링 화면이 보여 주는 것. 없으면(null) 키를 보여 준다. */
sealed interface MirrorView {
    /** 고르는 화면. [sources] 가 null 이면 아직 목록을 받지 못했다. [allowed] 가 false 면 컴퓨터에 화면 기록 권한이 없다. */
    data class Picking(val sources: List<MirrorSource>? = null, val allowed: Boolean = true) : MirrorView

    /** 보는 화면. [video] 는 받기 전이거나 끊겼으면 null 이다. [ended] 면 고른 화면을 더 볼 수 없다. */
    data class Watching(val source: MirrorSource, val stream: Int, val video: VideoSize? = null, val ended: Boolean = false) : MirrorView
}

/** 미러링이 컴퓨터에 알리는 것 */
sealed interface MirrorEvent {
    data object Sources : MirrorEvent
    data class Start(val stream: Int, val source: String, val maxPx: Int) : MirrorEvent
    data class Ack(val stream: Int, val seq: Long) : MirrorEvent
    data class Stop(val stream: Int) : MirrorEvent
}

/**
 * 미러링의 상태와 규칙. 화면도 통신도 모른다.
 * 화면(메인 스레드)과 통신(IO 스레드)이 함께 부르므로 상태는 원자적으로만 바꾼다.
 * [maxPx] 는 영상의 긴 변 한도로, 덱 화면의 긴 변이다.
 */
class Mirror(private val maxPx: Int) {
    private val _view = MutableStateFlow<MirrorView?>(null)
    val view: StateFlow<MirrorView?> = _view.asStateFlow()

    private val _events = Channel<MirrorEvent>(Channel.UNLIMITED)

    /** 컴퓨터에 보낼 것. 연결된 동안만 쌓인다. */
    val events: ReceiveChannel<MirrorEvent> = _events

    private val _frames = Channel<VideoFrame>(Channel.UNLIMITED)

    /** 지금 보는 화면의 프레임. 컴퓨터는 답하지 않은 프레임을 셋까지만 보내므로 쌓이지 않는다. */
    val frames: ReceiveChannel<VideoFrame> = _frames

    private val streams = AtomicInteger()

    @Volatile
    private var online = false

    /** 고르는 화면을 연다. */
    fun open() = toPicking()

    /** 고르는 화면이 떠 있는 동안 목록을 다시 받는다. */
    fun refresh() {
        if (_view.value is MirrorView.Picking) send(MirrorEvent.Sources)
    }

    fun pick(source: MirrorSource) {
        val stream = streams.incrementAndGet()
        stopWatching(_view.getAndUpdate { MirrorView.Watching(source, stream) })
        send(MirrorEvent.Start(stream, source.id, maxPx))
    }

    /** 보던 화면을 멈추고 다른 화면을 고른다. */
    fun change() = toPicking()

    /** 홈으로 돌아간다. */
    fun close() = stopWatching(_view.getAndUpdate { null })

    fun connected() {
        online = true
        when (val v = _view.value) {
            is MirrorView.Picking -> send(MirrorEvent.Sources)
            // 끊기기 전에 보던 화면을 새 번호로 다시 요청한다
            is MirrorView.Watching -> if (!v.ended) restart(v)
            null -> Unit
        }
    }

    /** 끊기면 아직 못 보낸 것과 받은 프레임을 버린다. 보던 화면은 다시 연결되면 이어 본다. */
    fun disconnected() {
        online = false
        _events.drain()
        _frames.drain()
        _view.update {
            when (it) {
                is MirrorView.Picking -> MirrorView.Picking()
                is MirrorView.Watching -> it.copy(video = null)
                null -> null
            }
        }
    }

    fun sourcesArrived(allowed: Boolean, sources: List<MirrorSource>) = _view.update {
        if (it is MirrorView.Picking) MirrorView.Picking(sources, allowed) else it
    }

    /** 지금 보는 화면의 것이 아니면 버린다. */
    fun stateArrived(stream: Int, state: String, video: VideoSize?) {
        val denied = state == "denied"
        _view.update {
            if (it !is MirrorView.Watching || it.stream != stream) return@update it
            when (state) {
                "playing" -> if (video != null) it.copy(video = video) else it
                // 권한을 켜면 고르는 화면에 목록이 뜬다
                "denied" -> MirrorView.Picking(allowed = false)
                "ended" -> it.copy(ended = true)
                else -> it
            }
        }
        if (denied) refresh()
    }

    fun frameArrived(frame: VideoFrame) {
        val v = _view.value
        if (v is MirrorView.Watching && v.stream == frame.stream && !v.ended) _frames.trySend(frame)
    }

    /** 디코더에 넣은 프레임을 알린다. */
    fun ack(frame: VideoFrame) = send(MirrorEvent.Ack(frame.stream, frame.seq))

    /** 보던 화면을 새 번호로 다시 요청한다. 키 프레임을 놓쳤거나 디코더가 망가졌을 때 쓴다. */
    fun retry() {
        val v = _view.value
        if (v is MirrorView.Watching && !v.ended) restart(v)
    }

    private fun toPicking() {
        stopWatching(_view.getAndUpdate { MirrorView.Picking() })
        send(MirrorEvent.Sources)
    }

    private fun restart(watching: MirrorView.Watching) {
        val stream = streams.incrementAndGet()
        val swapped = _view.compareAndSet(watching, watching.copy(stream = stream, video = null))
        if (swapped) send(MirrorEvent.Start(stream, watching.source.id, maxPx))
    }

    private fun stopWatching(previous: MirrorView?) {
        if (previous is MirrorView.Watching && !previous.ended) send(MirrorEvent.Stop(previous.stream))
        _frames.drain()
    }

    private fun send(event: MirrorEvent) {
        if (online) _events.trySend(event)
    }
}

private fun <T> Channel<T>.drain() {
    while (tryReceive().isSuccess) continue
}
