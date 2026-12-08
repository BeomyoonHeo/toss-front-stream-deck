package dev.tfdeck.kiosk.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateRectAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.AwaitPointerEventScope
import androidx.compose.ui.input.pointer.PointerInputChange
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.ui.input.pointer.util.VelocityTracker
import androidx.compose.ui.input.pointer.util.addPointerInputChange
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Arrange
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.DeckState
import dev.tfdeck.kiosk.deck.Key
import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.deck.MEDIA
import dev.tfdeck.kiosk.deck.Page
import dev.tfdeck.kiosk.deck.SYSTEM
import dev.tfdeck.kiosk.deck.VOLUME
import kotlinx.coroutines.launch
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.roundToInt

private val Gap = 10.dp

/** 키의 빛 번짐이 키 밖으로 나가는 거리 (빛 번짐 10dp 에 여유를 더했다) */
private val Spill = 12.dp

/** 이보다 빨리 밀고 놓으면 반을 못 넘겨도 민 쪽으로 넘긴다 (초당) */
private val FlingSpeed = 300.dp

/** 첫 쪽 앞과 마지막 쪽 뒤로 끌 때 손가락을 따라가는 비율 */
private const val EDGE_FOLLOW = .3f
private const val HOLD_MS = 550L
private val Accent = Color(0xFF0A84FF)
private val MinusFill = Color(0xFF5B5B60)

/** 칸 크기와 위치(px) */
private class Geometry(val columns: Int, val rows: Int, val cell: Size, val gap: Float, val margin: Float) {
    fun rect(k: Key) = Rect(
        Offset(k.x * (cell.width + gap), k.y * (cell.height + gap)),
        Size(k.w * cell.width + (k.w - 1) * gap, k.h * cell.height + (k.h - 1) * gap),
    )

    /** 손가락 아래의 칸. 칸 사이 틈은 가까운 쪽으로 친다. */
    fun cellAt(p: Offset) = IntOffset(
        floor((p.x + gap / 2) / (cell.width + gap)).toInt(),
        floor((p.y + gap / 2) / (cell.height + gap)).toInt(),
    )

    /** 그리드 둘레를 조금 벗어나도 그리드 위로 본다. */
    fun over(p: Offset) = p.x > -margin && p.y > -margin &&
        p.x < columns * (cell.width + gap) - gap + margin && p.y < rows * (cell.height + gap) - gap + margin
}

/** 끄는 키. [grab] 은 키 왼쪽 위에서 잡은 곳까지(px)다. */
private class Drag(val key: Key, val resize: Boolean, val grab: Offset) {
    var finger by mutableStateOf(Offset.Zero)

    /** 지금 놓으면 갈 자리. 그리드 밖이면 null. */
    var target by mutableStateOf<Key?>(null)
}

/**
 * 쪽 하나의 키. 키는 누르면 누름을 보내고, 길게 누르면 편집 모드가 된다. 옆으로 밀면 쪽을 넘긴다.
 * 편집 모드에서는 끌어서 옮기고, 고른 키의 모서리 손잡이로 크기를 바꾸고, 왼쪽 위의 − 로 뺀다.
 * 끄는 동안에는 놓으면 어떻게 될지 [Arrange] 로 미리 그린다.
 * 볼륨 위젯을 누르면 [onVolume] 으로 조절 창을 띄울 자리를 알린다.
 */
@Composable
internal fun Grid(state: DeckState, layout: Layout, deck: Deck, onVolume: (VolumeAnchor) -> Unit, modifier: Modifier) {
    val theme = LocalTheme.current
    val patterns = LocalPatterns.current
    val density = LocalDensity.current
    val pages = state.pages
    val page = state.page.coerceIn(0, pages.lastIndex)
    val online = state.link is Link.Online
    val editing = state.draft != null
    var selected by remember { mutableStateOf<String?>(null) }
    var drag by remember { mutableStateOf<Drag?>(null) }
    LaunchedEffect(editing) { if (!editing) selected = null }
    // 테마의 키 색은 자리가 아니라 키마다 정해 둔다. 끄는 동안 색이 바뀌지 않게 한다.
    val colorIndex = remember(layout) { layout.pages.flatMap { it.keys }.withIndex().associate { it.value.id to it.index } }
    // 모든 쪽의 아이콘을 미리 읽어 둔다. 덱 앱이 막 켜진 뒤 처음 넘기는 쪽의 아이콘이 늦게 떠 비어 보이지 않게 한다.
    val icons = LocalIcons.current
    LaunchedEffect(pages, theme, state.assetRevision) {
        for (k in pages.flatMap { it.keys }) {
            val a = state.appearance(k)
            a.icon?.let { icons.load(it, theme, a.tint == true) }
        }
    }
    val dim by animateFloatAsState(if (online) 0f else .55f, Motion.fade(), label = "offline")
    // 지금 보이는 자리(쪽 단위). 끄는 동안은 [dragging], 놓은 뒤와 쪽이 바뀔 때는 [scroll] 이 움직인다.
    val scope = rememberCoroutineScope()
    val scroll = remember { Animatable(page.toFloat(), visibilityThreshold = .0005f) }
    var dragging by remember { mutableStateOf<Float?>(null) }
    LaunchedEffect(page) {
        if (dragging == null && scroll.targetValue != page.toFloat()) scroll.animateTo(page.toFloat(), Motion.slide())
    }
    // 그리드 왼쪽 위의 화면 좌표. 볼륨 조절 창 자리를 셀 때만 읽는다.
    val origin = remember { arrayOf(Offset.Zero) }

    BoxWithConstraints(
        modifier.onGloballyPositioned { origin[0] = it.positionInRoot() }.drawWithContent {
            drawContent()
            // 끊긴 동안에는 기본 모양을 흐리게 보여 준다
            if (dim > 0f) {
                val margin = 4.dp.toPx()
                drawRect(theme.colors.plate.copy(alpha = dim), Offset(-margin, -margin), Size(size.width + margin * 2, size.height + margin * 2))
            }
        },
    ) {
        val columns = layout.columns
        val rows = layout.rows
        val cellWidth = (maxWidth - Gap * (columns - 1)) / columns
        val cellHeight = (maxHeight - Gap * (rows - 1)) / rows
        val compact = cellHeight < 100.dp
        val g = with(density) { Geometry(columns, rows, Size(cellWidth.toPx(), cellHeight.toPx()), Gap.toPx(), 24.dp.toPx()) }

        val d = drag
        val target = d?.target
        val shown = if (d != null && target != null) {
            Arrange.place(pages, columns, rows, page, target, vacated = d.key.takeUnless { d.resize }, resize = d.resize).pages[page].keys
        } else {
            pages[page].keys
        }
        val moving = d?.key?.id?.takeUnless { d.resize }

        val latest by rememberUpdatedState(Snapshot(pages, page, g, editing, online, selected))
        val input = Modifier.pointerInput(deck) {
            awaitEachGesture {
                val down = awaitFirstDown(requireUnconsumed = false)
                val now = latest
                val keys = now.pages.getOrNull(now.page)?.keys.orEmpty()
                val hit = keys.lastOrNull { now.g.rect(it).contains(down.position) }

                // 쪽을 손가락을 따라 옮기고, 놓으면 가까운 쪽으로, 빨리 밀었으면 민 쪽으로 넘긴다
                suspend fun AwaitPointerEventScope.follow() {
                    val distance = size.width + Spill.toPx() * 2
                    val last = now.pages.lastIndex
                    // 넘어가는 중에 잡으면 그 자리에서 이어 간다
                    val from = dragging ?: scroll.value
                    scope.launch { scroll.stop() }
                    // addPosition 으로 직접 넣으면 뗀 순간(마지막 자리, 늦은 시각)이 멈춤으로 들어가 빠르기가 깎인다.
                    // addPointerInputChange 는 뗀 순간을 빼고 프레임 사이 표본도 넣는다.
                    val tracker = VelocityTracker()
                    tracker.addPointerInputChange(down)
                    var at = from
                    while (true) {
                        val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: break
                        if (change.positionChanged()) change.consume()
                        tracker.addPointerInputChange(change)
                        // 처음 닿은 자리부터 잰다. 쪽이 손가락에 붙어 움직인다.
                        at = edge(from - (change.position.x - down.position.x) / distance, last)
                        dragging = at
                        if (!change.pressed) break
                    }
                    val speed = -tracker.calculateVelocity().x / distance
                    val fling = FlingSpeed.toPx() / distance
                    val near = when {
                        speed > fling -> ceil(at)
                        speed < -fling -> floor(at)
                        else -> at.roundToInt().toFloat()
                    }
                    val target = near.toInt().coerceIn(now.page - 1, now.page + 1).coerceIn(0, last)
                    if (target != now.page) deck.showPage(target)
                    scope.launch {
                        scroll.snapTo(at)
                        dragging = null
                        scroll.animateTo(target.toFloat(), Motion.slide(), initialVelocity = speed)
                    }
                }

                suspend fun AwaitPointerEventScope.dragKey(key: Key, resize: Boolean) {
                    if (!slopOrUp(down)) {
                        selected = key.id
                        return
                    }
                    val start = now.g.rect(key)
                    val dragging = Drag(key, resize, down.position - start.topLeft)
                    drag = dragging
                    val end = track(down) { p ->
                        dragging.finger = p
                        dragging.target = targetOf(dragging, p, now.g)
                    }
                    drag = null
                    val t = dragging.target
                    if (end != null && t != null) {
                        if (resize) deck.resize(key.id, t.w, t.h) else deck.move(key.id, t.x, t.y)
                    }
                    selected = key.id
                }

                if (!now.editing) {
                    // 누르기는 키가 받는다. 여기서는 길게 누르기와 쪽 넘기기만 본다.
                    when (withTimeoutOrNull(HOLD_MS) { slopOrUp(down) }) {
                        true -> follow()
                        false -> Unit
                        null -> if (hit != null && now.online) {
                            deck.startEdit()
                            // 길게 누른 채로 끌면 바로 옮긴다
                            if (deck.state.value.draft != null) dragKey(hit, resize = false) else track(down) {}
                        } else {
                            track(down) {}
                        }
                    }
                    return@awaitEachGesture
                }
                // 빼기 버튼과 손잡이는 작게 그리지만 손가락으로 누르기 쉽게 넓게 받는다
                val handle = keys.firstOrNull { it.id == now.selected }
                    ?.takeIf { Rect(handleCenter(now.g.rect(it), this), 28.dp.toPx()).contains(down.position) }
                val minus = keys.lastOrNull { Rect(minusCenter(now.g.rect(it), this), 24.dp.toPx()).contains(down.position) }
                when {
                    handle != null -> dragKey(handle, resize = true)
                    minus != null -> if (!slopOrUp(down)) deck.remove(minus.id)
                    hit != null -> dragKey(hit, resize = false)
                    slopOrUp(down) -> follow()
                    else -> selected = null
                }
            }
        }

        Box(Modifier.fillMaxSize().then(input)) {
            // 쪽은 옆으로 나란히 놓여 있고 보이는 자리만큼 밀려 그려진다. 넘어가는 동안에는 두 쪽을 그린다.
            // 나간 쪽이 화면 여백에 남아 보이지 않게, 빛 번짐 자리만 남기고 자르고 그 밖까지 밀어 낸다.
            val spill = with(density) { Spill.toPx() }
            val at = { dragging ?: scroll.value }
            val visible by remember { derivedStateOf { at().let { floor(it).toInt()..ceil(it).toInt() } } }
            Box(
                Modifier.fillMaxSize().drawWithContent {
                    clipRect(-spill, -spill, size.width + spill, size.height + spill) { this@drawWithContent.drawContent() }
                },
            ) {
                // 반복 안에서 건너뛰면(continue) 옆 쪽이 들고 날 때 보이던 쪽까지 새로 만들어져 아이콘이 한 번 비어 보인다. 범위를 먼저 줄인다.
                for (p in visible.first.coerceAtLeast(0)..visible.last.coerceAtMost(pages.lastIndex)) {
                    key(p) {
                        val keys = if (p == page) shown else pages[p].keys
                        Box(Modifier.fillMaxSize().graphicsLayer { translationX = (p - at()) * (size.width + spill * 2) }) {
                            // 빈칸
                            val taken = keys.flatMap { k -> (k.y until k.y + k.h).flatMap { y -> (k.x until k.x + k.w).map { x -> x to y } } }.toSet()
                            for (y in 0 until rows) for (x in 0 until columns) {
                                if (x to y in taken) continue
                                val r = g.rect(Key("", x, y, 1, 1))
                                Box(
                                    Modifier.at { r }.padding(bottom = 2.dp).wellFace(theme, patterns).drawWithContent {
                                        drawContent()
                                        if (editing) {
                                            val radius = theme.shape.keyRadius.dp.toPx()
                                            val line = 1.dp.toPx()
                                            drawRoundRect(
                                                Color(127, 127, 127, 115),
                                                Offset(line / 2, line / 2),
                                                Size(size.width - line, size.height - line),
                                                CornerRadius(radius),
                                                Stroke(line, pathEffect = PathEffect.dashPathEffect(floatArrayOf(4.dp.toPx(), 3.dp.toPx()))),
                                            )
                                        }
                                    },
                                )
                            }

                            // 키
                            val wiggle = if (editing) {
                                rememberInfiniteTransition(label = "wiggle").animateFloat(-.6f, .6f, infiniteRepeatable(tween(260), RepeatMode.Reverse), label = "wiggle").value
                            } else {
                                0f
                            }
                            for (k in keys) {
                                key(k.id) {
                                    val rect by animateRectAsState(g.rect(k), label = "key")
                                    val index = colorIndex[k.id] ?: 0
                                    val placeholder = p == page && k.id == moving
                                    Box(
                                        Modifier.at { rect }.padding(bottom = 2.dp).graphicsLayer {
                                            rotationZ = if (editing && !placeholder) (if (index % 2 == 0) wiggle else -wiggle) else 0f
                                            alpha = if (placeholder) .28f else 1f
                                        },
                                    ) {
                                        Item(state, layout, k, index, compact, cellWidth, cellHeight, enabled = online && !editing, deck::press) {
                                            onVolume(VolumeAnchor(k, index, compact, layout.hash, page, origin[0], g.cell, g.gap, columns, rows))
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // 편집 표시: 옮기는 자리, 빼기 버튼, 고른 키의 테두리와 손잡이. 지금 쪽과 함께 밀린다.
            if (editing) Box(Modifier.fillMaxSize().graphicsLayer { translationX = (page - at()) * (size.width + spill * 2) }) {
                for (k in shown) {
                    key("mark-" + k.id) {
                        val rect by animateRectAsState(g.rect(k), label = "mark")
                        when {
                            k.id == moving -> Box(
                                Modifier.at { rect.inflate(with(density) { 5.dp.toPx() }) }
                                    .background(Accent.copy(alpha = .12f), RoundedCornerShape(12.dp))
                                    .dashedBorder(Accent, 2.dp, 12.dp),
                            )
                            d == null -> {
                                if (k.id == selected) {
                                    Box(Modifier.at { rect.inflate(with(density) { 5.dp.toPx() }) }.border(2.5.dp, Accent, RoundedCornerShape(12.dp)))
                                }
                                MinusBadge(Modifier.at { badge(minusCenter(rect, density), 24.dp, density) })
                                if (k.id == selected) {
                                    ResizeHandle(Modifier.at { badge(handleCenter(rect, density), 18.dp, density) })
                                }
                            }
                            d.resize && d.key.id == k.id -> {
                                Box(Modifier.at { rect.inflate(with(density) { 5.dp.toPx() }) }.border(2.5.dp, Accent, RoundedCornerShape(12.dp)))
                                ResizeHandle(Modifier.at { badge(handleCenter(rect, density), 18.dp, density) })
                            }
                        }
                    }
                }
            }

            // 손가락을 따라오는 키
            if (d != null && !d.resize) {
                val size = g.rect(d.key).size
                Box(
                    Modifier.at { Rect(d.finger - d.grab, size) }.padding(bottom = 2.dp).graphicsLayer {
                        scaleX = 1.04f
                        scaleY = 1.04f
                        alpha = .95f
                    },
                ) {
                    Item(state, layout, d.key, colorIndex[d.key.id] ?: 0, compact, cellWidth, cellHeight, enabled = false, {}) {}
                }
            }
        }
    }
}

/** 끄는 자리 [at](쪽 단위)를 첫 쪽 앞과 [last] 쪽 뒤에서는 덜 나가게 줄인다. */
internal fun edge(at: Float, last: Int): Float = when {
    at < 0f -> at * EDGE_FOLLOW
    at > last -> last + (at - last) * EDGE_FOLLOW
    else -> at
}

/** 키 하나의 그림. 음악 위젯과 시스템 위젯은 하나만 그리고, 모르는 종류는 자리만 차지한다. 볼륨 위젯은 [onVolume] 으로 조절 창을 연다. */
@Composable
private fun Item(state: DeckState, layout: Layout, k: Key, index: Int, compact: Boolean, cellWidth: Dp, cellHeight: Dp, enabled: Boolean, onPress: (String) -> Unit, onVolume: () -> Unit) {
    when {
        k.kind == null -> DeckKey(state.appearance(k), index, compact, k.w, k.h, enabled, state.assetRevision, { onPress(k.id) }, Modifier.fillMaxSize())
        k.kind == MEDIA && k.id == layout.media?.id -> MediaWidget(state.media, k.w, k.h, k.buttons, cellWidth, cellHeight, enabled, state.assetRevision, onPress, Modifier.fillMaxSize())
        k.kind == SYSTEM && k.id == layout.system?.id -> SystemWidget(state.stats, k.w, k.h, index, Modifier.fillMaxSize())
        k.kind == VOLUME -> VolumeWidget(k.id, state.appearance(k), k.w, k.h, index, compact, enabled, onVolume, onPress, Modifier.fillMaxSize())
    }
}

@Composable
private fun MinusBadge(modifier: Modifier) {
    Canvas(modifier.background(MinusFill, CircleShape)) {
        val half = 5.5.dp.toPx()
        drawLine(Color.White, Offset(center.x - half, center.y), Offset(center.x + half, center.y), 2.5.dp.toPx(), StrokeCap.Round)
    }
}

@Composable
private fun ResizeHandle(modifier: Modifier) {
    Box(modifier.border(3.dp, Accent, CircleShape).padding(3.dp).background(Color.White, CircleShape))
}

/** 제스처가 시작될 때의 값 */
private class Snapshot(val pages: List<Page>, val page: Int, val g: Geometry, val editing: Boolean, val online: Boolean, val selected: String?)

/** 손가락 위치에서 놓을 자리. 옮기기는 잡은 칸을 기준으로, 크기 바꾸기는 손가락이 있는 칸까지다. */
private fun targetOf(d: Drag, p: Offset, g: Geometry): Key? {
    val cell = g.cellAt(p)
    if (d.resize) {
        return d.key.copy(w = (cell.x - d.key.x + 1).coerceIn(1, g.columns - d.key.x), h = (cell.y - d.key.y + 1).coerceIn(1, g.rows - d.key.y))
    }
    if (!g.over(p)) return null
    val grabbed = g.cellAt(d.grab)
    return d.key.copy(x = cell.x - grabbed.x, y = cell.y - grabbed.y)
}

/** 빼기 버튼은 키의 왼쪽 위 모서리에, 손잡이는 오른쪽 아래 모서리에 걸친다. */
private fun minusCenter(key: Rect, density: Density) = with(density) { key.topLeft + Offset(3.dp.toPx(), 3.dp.toPx()) }

private fun handleCenter(key: Rect, density: Density) = with(density) { Offset(key.right, key.bottom - 2.dp.toPx()) }

private fun badge(center: Offset, size: Dp, density: Density) = Rect(center, with(density) { size.toPx() } / 2)

/** 넓이를 [rect] 로 정하고 그 자리에 둔다. 위치를 그리기 단계에서 읽어서 움직일 때 다시 구성하지 않는다. */
internal fun Modifier.at(rect: () -> Rect) = layout { measurable, _ ->
    val r = rect()
    val placeable = measurable.measure(Constraints.fixed(r.width.roundToInt().coerceAtLeast(0), r.height.roundToInt().coerceAtLeast(0)))
    layout(placeable.width, placeable.height) { placeable.place(r.left.roundToInt(), r.top.roundToInt()) }
}

private fun Modifier.dashedBorder(color: Color, width: Dp, radius: Dp) = drawWithContent {
    drawContent()
    val w = width.toPx()
    drawRoundRect(
        color,
        Offset(w / 2, w / 2),
        Size(size.width - w, size.height - w),
        CornerRadius(radius.toPx()),
        Stroke(w, pathEffect = PathEffect.dashPathEffect(floatArrayOf(6.dp.toPx(), 4.dp.toPx()))),
    )
}

/** 손가락이 조금이라도 움직였으면 true, 움직이지 않고 뗐으면 false. 움직였으면 그 움직임을 가져와 키의 누름을 취소한다. */
private suspend fun AwaitPointerEventScope.slopOrUp(down: PointerInputChange): Boolean {
    while (true) {
        val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: return false
        if (!change.pressed) return false
        if ((change.position - down.position).getDistance() > viewConfiguration.touchSlop) {
            change.consume()
            return true
        }
    }
}

/** 손가락을 뗄 때까지 따라간다. 뗀 자리를 돌려주고, 취소되면 null 이다. */
private suspend fun AwaitPointerEventScope.track(down: PointerInputChange, onMove: (Offset) -> Unit): Offset? {
    while (true) {
        val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: return null
        if (change.positionChanged()) change.consume()
        if (!change.pressed) return change.position
        onMove(change.position)
    }
}
