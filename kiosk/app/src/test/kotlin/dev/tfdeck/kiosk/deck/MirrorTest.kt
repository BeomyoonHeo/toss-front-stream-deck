package dev.tfdeck.kiosk.deck

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MirrorTest {
    private val mirror = Mirror(1280)
    private val screen = MirrorSource("display:1", true, "내장 디스플레이", null, null, 1512, 982, null)
    private val window = MirrorSource("window:7", false, "회의록", "메모", null, 1100, 820, null)

    private fun sent(): List<MirrorEvent> = generateSequence { mirror.events.tryReceive().getOrNull() }.toList()
    private fun frames(): List<VideoFrame> = generateSequence { mirror.frames.tryReceive().getOrNull() }.toList()
    private fun frame(stream: Int, seq: Long) = VideoFrame(stream, seq, seq == 0L, ByteArray(1))

    @Test
    fun `끊긴 동안에는 보내지 않고 연결되면 고르는 화면의 목록을 요청한다`() {
        mirror.open()
        assertEquals(emptyList<MirrorEvent>(), sent())
        mirror.connected()
        assertEquals(listOf(MirrorEvent.Sources), sent())
        mirror.refresh()
        assertEquals(listOf(MirrorEvent.Sources), sent())
    }

    @Test
    fun `고르면 새 번호로 시작하고 다른 번호의 상태와 프레임은 버린다`() {
        mirror.connected()
        mirror.open()
        mirror.sourcesArrived(true, listOf(screen, window))
        mirror.pick(screen)
        mirror.pick(window)
        assertEquals(
            listOf(MirrorEvent.Sources, MirrorEvent.Start(1, "display:1", 1280), MirrorEvent.Stop(1), MirrorEvent.Start(2, "window:7", 1280)),
            sent(),
        )
        mirror.stateArrived(1, "playing", VideoSize(1280, 832))
        mirror.frameArrived(frame(1, 0))
        assertNull((mirror.view.value as MirrorView.Watching).video)
        assertEquals(emptyList<VideoFrame>(), frames())

        mirror.stateArrived(2, "playing", VideoSize(1280, 954))
        mirror.frameArrived(frame(2, 0))
        assertEquals(VideoSize(1280, 954), (mirror.view.value as MirrorView.Watching).video)
        assertEquals(listOf(2 to 0L), frames().map { it.stream to it.seq })
    }

    @Test
    fun `끊기면 받은 프레임을 버리고 다시 연결되면 보던 화면을 새 번호로 요청한다`() {
        mirror.connected()
        mirror.pick(screen)
        mirror.stateArrived(1, "playing", VideoSize(1280, 832))
        mirror.frameArrived(frame(1, 0))
        sent()

        mirror.disconnected()
        assertEquals(emptyList<VideoFrame>(), frames())
        assertNull((mirror.view.value as MirrorView.Watching).video)
        mirror.close()
        mirror.pick(screen)
        assertEquals(emptyList<MirrorEvent>(), sent())

        mirror.connected()
        assertEquals(listOf(MirrorEvent.Start(3, "display:1", 1280)), sent())
    }

    @Test
    fun `권한이 없으면 고르는 화면에서 다시 묻고, 끝난 화면은 멈춤을 보내지 않는다`() {
        mirror.connected()
        mirror.pick(screen)
        mirror.stateArrived(1, "denied", null)
        assertEquals(MirrorView.Picking(allowed = false), mirror.view.value)
        assertEquals(listOf(MirrorEvent.Start(1, "display:1", 1280), MirrorEvent.Sources), sent())

        mirror.sourcesArrived(true, listOf(window))
        mirror.pick(window)
        mirror.stateArrived(2, "ended", null)
        assertTrue((mirror.view.value as MirrorView.Watching).ended)
        mirror.frameArrived(frame(2, 0))
        mirror.close()
        assertEquals(listOf(MirrorEvent.Start(2, "window:7", 1280)), sent())
        assertEquals(emptyList<VideoFrame>(), frames())
        assertNull(mirror.view.value)
    }
}
