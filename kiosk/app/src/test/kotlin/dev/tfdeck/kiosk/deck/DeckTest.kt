package dev.tfdeck.kiosk.deck

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DeckTest {
    private val volume = Key("volume", Appearance(label = "볼륨", value = "--", level = 0f))
    private val layout = Layout("h1", 0, 3, 5, "vfd", listOf(Page(listOf(volume, null))))
    private val deck = Deck(layout).apply { connected("Mac", usb = true) }

    private fun shown() = deck.state.value.appearance(volume)

    @Test
    fun `update 는 들어 있는 값만 덮어쓴다`() {
        deck.update("volume", Patch(Appearance(value = "45%", level = 0.45f)))
        deck.update("volume", Patch(Appearance(on = true)))

        assertEquals(Appearance(label = "볼륨", value = "45%", on = true, level = 0.45f), shown())
    }

    @Test
    fun `null 로 온 필드는 기본 모양으로 돌아간다`() {
        deck.update("volume", Patch(Appearance(value = "45%", level = 0.45f)))
        deck.update("volume", Patch(reset = setOf(Field.VALUE)))

        assertEquals("--", shown().value)
        assertEquals(0.45f, shown().level)
    }

    @Test
    fun `모르는 키의 update 는 무시한다`() {
        deck.update("nope", Patch(Appearance(value = "1")))

        assertTrue(deck.state.value.overlays.isEmpty())
    }

    @Test
    fun `새 레이아웃을 받으면 이전 상태를 버린다`() {
        deck.update("volume", Patch(Appearance(value = "45%")))
        deck.setLayout(layout.copy(hash = "h2"))

        assertEquals("--", shown().value)
    }

    @Test
    fun `끊기면 상태는 버리고 레이아웃은 남긴다`() {
        deck.update("volume", Patch(Appearance(value = "45%")))
        deck.setMedia(MediaSession(playing = true))
        deck.disconnected()

        val state = deck.state.value
        assertEquals(Link.Offline, state.link)
        assertEquals(layout, state.layout)
        assertEquals("--", shown().value)
        assertNull(state.media)
    }

    @Test
    fun `누른 키는 순서대로 나온다`() {
        deck.press("a")
        deck.press("b")

        assertEquals("a", deck.presses.tryReceive().getOrNull())
        assertEquals("b", deck.presses.tryReceive().getOrNull())
    }

    @Test
    fun `끊긴 동안 누른 키와 아직 못 보낸 키는 버린다`() {
        deck.press("before")
        deck.disconnected()
        deck.press("while offline")
        deck.connected("Mac", usb = true)

        assertNull(deck.presses.tryReceive().getOrNull())
    }
}
