package dev.tfdeck.kiosk.deck

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.ReceiveChannel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.getAndUpdate
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.withTimeoutOrNull

/** 덱이 컴퓨터에 알리는 것 */
sealed interface DeckEvent {
    data class Press(val id: String) : DeckEvent

    /** 편집 모드에 들어가고 나온 것 */
    data class Editing(val active: Boolean) : DeckEvent

    /** 덱에서 바꾼 배치. [base] 는 편집을 시작한 layout 의 hash 다. */
    data class Edit(val base: String, val pages: List<Page>) : DeckEvent

    /** 덱 메뉴에서 방향을 바꾼 것. [rotation] 은 layout 의 rotation 과 같은 값이다. */
    data class Rotate(val rotation: Int) : DeckEvent

    /** 볼륨 위젯의 막대로 정한 소리 크기(0~1) */
    data class Volume(val level: Float) : DeckEvent
}

/** 덱 상태를 쥐고 규칙을 지킨다. 화면도 통신도 모른다. */
class Deck(initial: Layout? = null, private val now: () -> Long = System::currentTimeMillis) {
    private val _state = MutableStateFlow(DeckState(layout = initial))
    val state: StateFlow<DeckState> = _state.asStateFlow()

    private val _events = Channel<DeckEvent>(Channel.UNLIMITED)

    /** 컴퓨터에 보낼 것. 하나도 빠지지 않고 순서대로 나온다. */
    val events: ReceiveChannel<DeckEvent> = _events

    @Volatile
    private var answer: CompletableDeferred<Boolean>? = null

    /** 새 레이아웃을 받으면 이전 상태는 모두 버린다. 편집 중이었으면 바꾼 것을 버리고 편집을 끝낸다. */
    fun setLayout(layout: Layout?) {
        val editing = _state.getAndUpdate {
            it.copy(layout = layout, overlays = emptyMap(), stats = emptyList(), draft = null, sent = null, page = it.page.coerceIn(0, lastPage(layout?.pages)))
        }.draft != null
        if (editing) _events.trySend(DeckEvent.Editing(false))
    }

    /** 모르는 id 와 음악 위젯의 id 는 무시한다. */
    fun update(id: String, patch: Patch) = _state.update { s ->
        val key = s.layout?.key(id)
        if (key == null || key.kind == MEDIA) s
        else s.copy(overlays = s.overlays + (id to patch.applyTo(s.overlays[id] ?: Appearance())))
    }

    fun setMedia(media: MediaSession?) = _state.update { it.copy(media = media?.copy(receivedAt = now())) }

    fun setStats(stats: List<Stat>) = _state.update { it.copy(stats = stats) }

    fun assetArrived() = _state.update { it.copy(assetRevision = it.assetRevision + 1) }

    fun showPage(page: Int) = _state.update { s -> s.copy(page = page.coerceIn(0, lastPage(s.pages))) }

    fun connected(hostName: String, usb: Boolean) = _state.update { it.copy(link = Link.Online(hostName, usb)) }

    fun mismatched(hostName: String) = _state.update { it.copy(link = Link.Mismatch(hostName)) }

    fun updating(updating: Updating?) = _state.update { it.copy(updating = updating) }

    /** 끊기면 받은 상태와 아직 못 보낸 입력을 버린다. 편집과 받던 덱 앱 업데이트도 버린다. 레이아웃은 남는다. */
    fun disconnected() {
        while (_events.tryReceive().isSuccess) Unit
        _state.update {
            it.copy(link = Link.Offline, overlays = emptyMap(), media = null, stats = emptyList(), draft = null, sent = null, updating = null, page = it.page.coerceIn(0, lastPage(it.layout?.pages)))
        }
    }

    /** 연결이 끊긴 동안과 편집 중의 누름은 보내지 않는다. */
    fun press(id: String) {
        val s = _state.value
        if (s.link is Link.Online && s.draft == null) _events.trySend(DeckEvent.Press(id))
    }

    /** 볼륨 위젯의 막대로 소리 크기를 정한다. 누름처럼 연결돼 있고 편집 중이 아닐 때만 보낸다. 얼마나 자주 보낼지는 부르는 쪽이 정한다. */
    fun volume(level: Float) {
        val s = _state.value
        if (s.link is Link.Online && s.draft == null) _events.trySend(DeckEvent.Volume(level.coerceIn(0f, 1f)))
    }

    /** [rotation](0 세로, 90·270 가로) 방향으로 바꿔 달라고 한다. 연결돼 있고 편집 중이 아닐 때만. 컴퓨터가 새 layout 으로 답한다. */
    fun rotate(rotation: Int) {
        val s = _state.value
        if (s.link is Link.Online && s.draft == null && s.sent == null) _events.trySend(DeckEvent.Rotate(rotation))
    }

    /** 키를 길게 누르면 편집 모드가 된다. 연결돼 있고 묻는 화면이 없고, 보낸 배치의 답을 기다리는 중이 아닐 때만. */
    fun startEdit() {
        var started = false
        _state.update { s ->
            val layout = s.layout
            started = s.link is Link.Online && layout != null && s.prompt == null && s.draft == null && s.sent == null
            if (started) s.copy(draft = Draft(layout!!.pages)) else s
        }
        if (started) _events.trySend(DeckEvent.Editing(true))
    }

    /** 같은 쪽 안에서 옮긴다. */
    fun move(id: String, x: Int, y: Int) = change { layout, pages ->
        val (page, key) = find(pages, id) ?: return@change null
        Arrange.place(pages, layout.columns, layout.rows, page, key.copy(x = x, y = y), vacated = key)
    }

    fun resize(id: String, w: Int, h: Int) = change { layout, pages ->
        val (page, key) = find(pages, id) ?: return@change null
        Arrange.place(pages, layout.columns, layout.rows, page, key.copy(w = w, h = h), resize = true)
    }

    fun remove(id: String) = change { _, pages -> Arrange.Result(pages.map { p -> Page(p.keys.filter { it.id != id }) }, moved = 0) }

    fun undo() = _state.update { s ->
        val d = s.draft ?: return@update s
        val previous = d.history.lastOrNull() ?: return@update s
        s.copy(draft = Draft(previous, d.history.dropLast(1)), page = s.page.coerceIn(0, lastPage(previous)))
    }

    /** 완료. 바뀐 것이 있으면 보내고, 답이 올 때까지 바꾼 배치를 보여 준다. */
    fun finishEdit() {
        val before = _state.getAndUpdate { s ->
            val d = s.draft ?: return@getAndUpdate s
            s.copy(draft = null, sent = d.pages.takeIf { it != s.layout?.pages })
        }
        val draft = before.draft ?: return
        val layout = before.layout ?: return
        if (draft.pages != layout.pages) _events.trySend(DeckEvent.Edit(layout.hash, draft.pages))
        _events.trySend(DeckEvent.Editing(false))
    }

    /** 받아들였으면 새 layout 이 올 때까지 보낸 배치를 그대로 두고, 거절됐으면 받은 layout 으로 돌아간다. */
    fun editResult(accepted: Boolean) {
        if (!accepted) _state.update { it.copy(sent = null, page = it.page.coerceIn(0, lastPage(it.layout?.pages))) }
    }

    /** 페어링할지 화면에서 묻는다. 60초 안에 답이 없거나 묻기를 그만두면 거절이다. */
    suspend fun ask(prompt: Prompt): Boolean {
        val answer = CompletableDeferred<Boolean>()
        this.answer = answer
        _state.update { it.copy(prompt = prompt) }
        try {
            return withTimeoutOrNull(60_000) { answer.await() } ?: false
        } finally {
            this.answer = null
            _state.update { it.copy(prompt = null) }
        }
    }

    fun answer(accept: Boolean) {
        answer?.complete(accept)
    }

    private fun change(op: (Layout, List<Page>) -> Arrange.Result?) = _state.update { s ->
        val d = s.draft ?: return@update s
        val result = op(s.layout ?: return@update s, d.pages) ?: return@update s
        if (result.pages == d.pages) s else s.copy(draft = Draft(result.pages, d.history + listOf(d.pages), result.moved))
    }

    private fun find(pages: List<Page>, id: String): Pair<Int, Key>? {
        pages.forEachIndexed { p, page -> page.keys.firstOrNull { it.id == id }?.let { return p to it } }
        return null
    }

    private fun lastPage(pages: List<Page>?) = maxOf(0, (pages?.size ?: 1) - 1)
}
