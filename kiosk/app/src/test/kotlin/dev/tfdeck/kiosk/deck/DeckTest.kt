package dev.tfdeck.kiosk.deck

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DeckTest {
    private val volume = Key("volume", 0, 0, 1, 1, base = Appearance(label = "볼륨", value = "--", level = 0f))
    private val mute = Key("mute", 1, 0, 1, 1, base = Appearance(label = "음소거"))
    private val music = Key("music", 0, 1, 2, 1, kind = MEDIA)
    private val layout = Layout("h1", 0, 3, 2, "vfd", listOf(Page(listOf(volume, mute, music))))
    private val deck = Deck(layout).apply { connected("Mac", usb = true) }

    private fun shown() = deck.state.value.appearance(volume)

    private fun events() = generateSequence { deck.events.tryReceive().getOrNull() }.toList()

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
    fun `모르는 키와 음악 위젯의 update 는 무시한다`() {
        deck.update("nope", Patch(Appearance(value = "1")))
        deck.update("music", Patch(Appearance(value = "1")))

        assertTrue(deck.state.value.overlays.isEmpty())
    }

    @Test
    fun `새 레이아웃을 받으면 이전 상태를 버린다`() {
        deck.update("volume", Patch(Appearance(value = "45%")))
        deck.setStats(listOf(Stat("CPU", "12%", .12f)))
        deck.setLayout(layout.copy(hash = "h2"))

        assertEquals("--", shown().value)
        assertEquals(emptyList<Stat>(), deck.state.value.stats)
    }

    @Test
    fun `끊기면 상태는 버리고 레이아웃은 남긴다`() {
        deck.update("volume", Patch(Appearance(value = "45%")))
        deck.setMedia(MediaSession(playing = true))
        deck.setStats(listOf(Stat("CPU", "12%", .12f)))
        deck.disconnected()

        val state = deck.state.value
        assertEquals(Link.Offline, state.link)
        assertEquals(layout, state.layout)
        assertEquals("--", shown().value)
        assertNull(state.media)
        assertEquals(emptyList<Stat>(), state.stats)
    }

    @Test
    fun `누른 키는 순서대로 나온다`() {
        deck.press("a")
        deck.press("b")

        assertEquals(listOf(DeckEvent.Press("a"), DeckEvent.Press("b")), events())
    }

    @Test
    fun `끊긴 동안 누른 키와 아직 못 보낸 키는 버린다`() {
        deck.press("before")
        deck.disconnected()
        deck.press("while offline")
        deck.connected("Mac", usb = true)

        assertEquals(emptyList<DeckEvent>(), events())
    }

    @Test
    fun `방향 바꾸기는 연결돼 있고 편집 중이 아닐 때만 보낸다`() {
        val offline = Deck(layout)
        offline.rotate(landscape = true)
        assertNull(offline.events.tryReceive().getOrNull())

        deck.startEdit()
        deck.rotate(landscape = true)
        deck.finishEdit()
        deck.rotate(landscape = true)

        assertEquals(listOf(DeckEvent.Editing(true), DeckEvent.Editing(false), DeckEvent.Rotate(true)), events())
    }

    @Test
    fun `볼륨 막대의 값은 연결돼 있고 편집 중이 아닐 때만 0~1 로 보낸다`() {
        deck.volume(.52f)
        deck.volume(1.4f)
        assertEquals(listOf(DeckEvent.Volume(.52f), DeckEvent.Volume(1f)), events())

        val offline = Deck(layout)
        offline.volume(.3f)
        assertEquals(null, offline.events.tryReceive().getOrNull())

        deck.startEdit()
        deck.volume(.3f)
        assertEquals(listOf(DeckEvent.Editing(true)), events())
    }

    @Test
    fun `편집 모드는 연결돼 있을 때만 들어가고 그동안의 누름은 보내지 않는다`() {
        val offline = Deck(layout)
        offline.startEdit()
        assertNull(offline.state.value.draft)

        deck.startEdit()
        deck.press("volume")

        assertEquals(layout.pages, deck.state.value.draft!!.pages)
        assertEquals(listOf(DeckEvent.Editing(true)), events())
    }

    @Test
    fun `옮기면 겹친 키가 비키고, 완료하면 바뀐 배치를 보내고 답이 올 때까지 보여 준다`() {
        deck.startEdit()
        deck.move("mute", 0, 0)

        val moved = listOf(Page(listOf(mute.copy(x = 0), volume.copy(x = 1), music)))
        assertEquals(moved, deck.state.value.pages)
        deck.finishEdit()

        assertEquals(listOf(DeckEvent.Editing(true), DeckEvent.Edit("h1", moved), DeckEvent.Editing(false)), events())
        assertNull(deck.state.value.draft)
        assertEquals(moved, deck.state.value.pages)
        deck.press("mute")
        assertEquals("편집이 끝나면 다시 누를 수 있다", listOf(DeckEvent.Press("mute")), events())
    }

    @Test
    fun `거절되면 받은 레이아웃으로 돌아가고, 받아들여지면 새 레이아웃이 올 때까지 기다린다`() {
        deck.startEdit()
        deck.remove("mute")
        deck.finishEdit()
        deck.editResult(accepted = true)
        assertEquals(listOf(volume, music), deck.state.value.pages.single().keys)

        deck.setLayout(layout.copy(hash = "h2", pages = listOf(Page(listOf(volume, music)))))
        assertNull(deck.state.value.sent)

        deck.startEdit()
        deck.resize("volume", 3, 1)
        deck.finishEdit()
        deck.editResult(accepted = false)
        assertEquals(listOf(volume, music), deck.state.value.pages.single().keys)
    }

    @Test
    fun `바뀐 것이 없으면 edit 를 보내지 않는다`() {
        deck.startEdit()
        deck.move("mute", 0, 0)
        deck.undo()
        deck.finishEdit()

        assertEquals(listOf(DeckEvent.Editing(true), DeckEvent.Editing(false)), events())
        assertNull(deck.state.value.sent)
    }

    @Test
    fun `자리가 없으면 다음 쪽으로 넘기고 넘긴 수를 알린다`() {
        deck.startEdit()
        deck.resize("volume", 3, 2)

        val draft = deck.state.value.draft!!
        assertEquals(2, draft.moved)
        assertEquals(listOf("volume"), draft.pages[0].keys.map { it.id })
        assertEquals(listOf("mute", "music"), draft.pages[1].keys.map { it.id })
    }

    @Test
    fun `편집 중에 레이아웃을 받거나 끊기면 바꾼 것을 버린다`() {
        deck.startEdit()
        deck.remove("mute")
        deck.setLayout(layout.copy(hash = "h2"))

        assertNull(deck.state.value.draft)
        assertEquals(listOf(DeckEvent.Editing(true), DeckEvent.Editing(false)), events())

        deck.startEdit()
        deck.remove("mute")
        deck.disconnected()
        assertNull(deck.state.value.draft)
        assertEquals(layout.copy(hash = "h2").pages, deck.state.value.pages)
    }
}
