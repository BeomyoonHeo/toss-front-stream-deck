package dev.tfdeck.kiosk.ui

import android.graphics.BlurMaskFilter
import android.graphics.Paint
import android.os.SystemClock
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.EnterExitState
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.gestures.drag
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.PressInteraction
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.asAndroidPath
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.drawscope.inset
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Appearance
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.Key
import dev.tfdeck.kiosk.deck.VOLUME_DOWN
import dev.tfdeck.kiosk.deck.VOLUME_UP
import dev.tfdeck.kiosk.ui.theme.Accent
import dev.tfdeck.kiosk.ui.theme.Depth
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.LabelAlign
import dev.tfdeck.kiosk.ui.theme.Level
import dev.tfdeck.kiosk.ui.theme.Lit
import kotlinx.coroutines.Job
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** 조절 창의 높이(칸) */
private const val PANEL_ROWS = 3

/** 이만큼 만지지 않으면 조절 창을 닫는다 */
private const val CLOSE_MS = 3000L

/** 막대를 끄는 동안 소리 크기를 보내는 가장 짧은 간격 (규격) */
private const val SEND_MS = 50L

/** 막대에서 손을 뗀 뒤 손가락의 값을 보여 주는 시간 (규격) */
private const val HOLD_MS = 600L

/** −·+ 를 누르고 있으면 이만큼 뒤부터 [REPEAT_MS] 마다 되풀이한다 */
private const val REPEAT_AFTER_MS = 400L
private const val REPEAT_MS = 110L

/** 형광 표시창처럼 칸으로 끊는 막대의 칸 수. 볼륨 키 한 칸(1/16)과 같다. */
private const val SEGMENTS = 16

/**
 * 조절 창을 띄운 볼륨 위젯과 그 쪽의 칸 크기. 좌표는 화면(root) 기준 px 다.
 * [hash] 나 [page] 가 지금과 달라지면 창을 닫는다.
 */
internal class VolumeAnchor(
    val key: Key,
    val index: Int,
    val compact: Boolean,
    val hash: String,
    val page: Int,
    private val origin: Offset,
    private val cell: Size,
    private val gap: Float,
    private val columns: Int,
    private val rows: Int,
) {
    fun rect(x: Int, y: Int, w: Int, h: Int) = Rect(
        Offset(origin.x + x * (cell.width + gap), origin.y + y * (cell.height + gap)),
        Size(w * cell.width + (w - 1) * gap, h * cell.height + (h - 1) * gap),
    )

    val keyRect get() = rect(key.x, key.y, key.w, key.h)

    /**
     * 조절 창 자리. 키 오른쪽 칸, 없으면 왼쪽 칸에 세 칸 높이로 두고 키와 가운데를 맞춘다.
     * 키가 줄 전체를 차지하면 키 위나 아래에 둔다. 칸이 세 줄보다 적으면 그만큼 줄인다.
     * [Panel.pivot] 은 창이 떠오를 때 커지는 기준점으로, 키 쪽이다.
     */
    fun panel(): Panel {
        val n = min(PANEL_ROWS, rows)
        val k = key
        val middle = k.y + (k.h - 1) / 2
        val beside = when {
            k.x + k.w < columns -> k.x + k.w
            k.x > 0 -> k.x - 1
            else -> null
        }
        val keyCenter = keyRect.center
        if (beside != null) {
            val r = rect(beside, (middle - (n - 1) / 2).coerceIn(0, rows - n), 1, n)
            val y = ((keyCenter.y - r.top) / r.height).coerceIn(0f, 1f)
            return Panel(r, TransformOrigin(if (beside > k.x) 0f else 1f, y))
        }
        val column = k.x + k.w - 1
        val top = when {
            k.y >= n -> k.y - n
            rows - (k.y + k.h) >= n -> k.y + k.h
            else -> (middle - (n - 1) / 2).coerceIn(0, rows - n)
        }
        return Panel(rect(column, top, 1, n), TransformOrigin(.5f, if (top < k.y) 1f else 0f))
    }

    class Panel(val rect: Rect, val pivot: TransformOrigin)
}

/**
 * 볼륨 위젯 (규격의 '볼륨 위젯'). 1×1 은 누르면 조절 창을 연다([onOpen]).
 * 큰 크기는 이름·소리 크기·막대 부분이 조절 창을 열고, 음소거·−·+ 단추가 누름을 보낸다.
 * 음소거([Appearance.on])면 켜진 키로 그리고 꺼진 스피커를 그린다.
 */
@Composable
internal fun VolumeWidget(
    id: String,
    a: Appearance,
    w: Int,
    h: Int,
    index: Int,
    compact: Boolean,
    enabled: Boolean,
    onOpen: () -> Unit,
    onPress: (String) -> Unit,
    modifier: Modifier,
) {
    val muted = a.on == true
    val theme = LocalTheme.current
    val litFace = muted && theme.style.lit == Lit.FILL
    if (w == 1 && h == 1) {
        val band = if (theme.style.accent == Accent.BAND) 10.dp else 0.dp
        val padding = if (compact) PaddingValues(11.dp, 8.dp + band, 11.dp, 10.dp) else PaddingValues(12.dp, 11.dp + band, 12.dp, 12.dp)
        KeyFrame(modifier, onOpen, muted, enabled, index, description = "볼륨 ${a.value ?: ""}, 눌러서 조절", decorated = true) { ink ->
            VolumeValue(a, ink, compact, big = false, Modifier.fillMaxSize().padding(padding))
        }
        return
    }
    val band = if (theme.style.accent == Accent.BAND) 10.dp else 0.dp
    // 한 줄짜리는 오른쪽 + 단추가 색 점 자리를 덮으므로 점을 그리지 않는다
    KeyFrame(modifier, {}, muted, enabled = false, index, decorated = h > 1 || theme.style.accent != Accent.DOT) { ink ->
        val opener = Modifier.clickable(enabled = enabled, role = Role.Button, onClickLabel = "조절 창 열기", onClick = onOpen)
        val mute = @Composable { m: Modifier -> VolumeButton(VolumeGlyph.MUTED, ink, muted, litFace, enabled, "음소거", m) { onPress(id) } }
        val down = @Composable { m: Modifier -> VolumeButton(VolumeGlyph.MINUS, ink, false, litFace, enabled, "소리 작게", m) { onPress(VOLUME_DOWN) } }
        val up = @Composable { m: Modifier -> VolumeButton(VolumeGlyph.PLUS, ink, false, litFace, enabled, "소리 크게", m) { onPress(VOLUME_UP) } }
        if (h == 1) {
            Row(Modifier.fillMaxSize().padding(start = 8.dp, top = 8.dp + band, end = 8.dp, bottom = 8.dp), Arrangement.spacedBy(8.dp)) {
                val side = Modifier.width(56.dp).fillMaxHeight()
                if (w >= 3) mute(side)
                down(side)
                VolumeValue(a, ink, compact, big = false, Modifier.weight(1f).fillMaxHeight().then(opener).padding(4.dp, 3.dp, 4.dp, 4.dp))
                up(side)
            }
        } else {
            val big = w >= 2
            Column(Modifier.fillMaxSize().padding(start = 8.dp, top = 8.dp + band, end = 8.dp, bottom = 8.dp), Arrangement.spacedBy(8.dp)) {
                VolumeValue(a, ink, compact, big, Modifier.weight(1f).fillMaxWidth().then(opener).padding(4.dp, 3.dp, 4.dp, 2.dp))
                Row(Modifier.fillMaxWidth().height(if (big) 60.dp else 52.dp), Arrangement.spacedBy(8.dp)) {
                    val part = Modifier.weight(1f).fillMaxHeight()
                    if (big) mute(part)
                    down(part)
                    up(part)
                }
            }
        }
    }
}

/** 이름 줄(스피커와 이름), 소리 크기, 막대. 값이 있는 보통 키(DeckKey)와 같은 배치다. */
@Composable
private fun VolumeValue(a: Appearance, ink: Ink, compact: Boolean, big: Boolean, modifier: Modifier) {
    val theme = LocalTheme.current
    val s = theme.style
    val muted = a.on == true
    val end = s.labelAlign == LabelAlign.END
    val scale = if (big) 1.6f else 1f
    Column(modifier) {
        Row(
            Modifier.fillMaxWidth().padding(end = if (s.accent == Accent.DOT) 14.dp else 0.dp),
            if (end) Arrangement.SpaceBetween else Arrangement.spacedBy(6.dp),
            Alignment.CenterVertically,
        ) {
            VolumeIcon(if (muted) VolumeGlyph.MUTED else VolumeGlyph.SPEAKER, ink.color, ink.iconGlow, 16.dp * (if (big) 1.3f else 1f))
            Label(a.label ?: "볼륨", ink, if (big) 1.2f else 1f)
        }
        Box(Modifier.weight(1f).fillMaxWidth(), if (end) Alignment.CenterEnd else Alignment.CenterStart) {
            Number(a.value ?: "--", ink, compact, ghost = !(muted && s.lit == Lit.FILL), scale)
        }
        LevelBar(a.level ?: 0f, ink.color, muted, tall = big)
    }
}

/**
 * 볼륨 위젯 안의 단추. [on] 이면(음소거 중인 음소거 단추) 켜진 색으로 칠하고, 키 면이 이미 켜진 색이면([litFace]) 색을 서로 바꾼다.
 * [repeat] 이면 누르고 있는 동안 되풀이한다. 덱 바닥에서는 길게 누르면 편집 모드라 조절 창에서만 쓴다.
 */
@Composable
private fun VolumeButton(
    glyph: VolumeGlyph,
    ink: Ink,
    on: Boolean,
    litFace: Boolean,
    enabled: Boolean,
    description: String,
    modifier: Modifier,
    repeat: Boolean = false,
    onPress: () -> Unit,
) {
    val theme = LocalTheme.current
    val c = theme.colors
    val outlined = theme.style.depth == Depth.FLAT || theme.style.depth == Depth.OFFSET || theme.style.depth == Depth.BEVEL
    val caption = theme.style.lit == Lit.CAPTION
    val (fill, color) = when {
        on && litFace -> c.litInk to c.lit
        // 켜짐을 테두리로 나타내는 테마는 lit 과 litInk 가 같은 색이라 칠하지 않고 테두리와 그림만 켠다
        on && caption -> c.lit.copy(alpha = .14f) to c.lit
        on -> c.lit to c.litInk
        else -> ink.color.copy(alpha = if (outlined) .05f else .08f) to ink.color
    }
    val edge = when {
        on && caption -> c.lit
        outlined && !on -> ink.color.copy(alpha = .35f)
        else -> null
    }
    val shape = RoundedCornerShape(max(4f, theme.shape.keyRadius - 4f).dp)
    val interaction = remember { MutableInteractionSource() }
    val press = rememberPress(interaction)
    val latest by rememberUpdatedState(onPress)
    val input = if (!repeat) {
        Modifier.clickable(interaction, indication = null, enabled = enabled, role = Role.Button, onClick = onPress)
    } else {
        Modifier
            .semantics {
                role = Role.Button
                onClick { latest(); true }
            }
            .pointerInput(enabled) {
                if (!enabled) return@pointerInput
                coroutineScope {
                    awaitEachGesture {
                        val down = awaitFirstDown()
                        down.consume()
                        val tap = PressInteraction.Press(down.position)
                        interaction.tryEmit(tap)
                        latest()
                        val again = launch {
                            delay(REPEAT_AFTER_MS)
                            while (isActive) {
                                latest()
                                delay(REPEAT_MS)
                            }
                        }
                        val up = waitForUpOrCancellation()
                        again.cancel()
                        interaction.tryEmit(if (up != null) PressInteraction.Release(tap) else PressInteraction.Cancel(tap))
                    }
                }
            }
    }
    Box(
        modifier
            .graphicsLayer {
                val p = press.value
                scaleX = 1f - .04f * p
                scaleY = 1f - .04f * p
                alpha = 1f - .25f * p
            }
            .background(fill, shape)
            .then(if (edge != null) Modifier.border(if (on) 1.5.dp else 1.dp, edge, shape) else Modifier)
            .then(input)
            .semantics { contentDescription = description },
        contentAlignment = Alignment.Center,
    ) {
        VolumeIcon(glyph, color, if (on && !caption) null else ink.iconGlow, 22.dp)
    }
}

/**
 * 볼륨 위젯을 눌러 뜨는 조절 창 (규격의 '볼륨 위젯'). 화면 전체를 덮는다.
 * 나머지 화면은 흐리게 덮고, 누른 위젯은 그 위에 테두리를 둘러 조금 크게 다시 그린다.
 * 창 밖이나 위젯을 누르거나 [CLOSE_MS] 동안 만지지 않으면 [onClose] 를 부른다.
 */
@Composable
internal fun VolumeOverlay(visible: Boolean, anchor: VolumeAnchor, key: Key, a: Appearance, deck: Deck, onClose: () -> Unit) {
    val theme = LocalTheme.current
    val c = theme.colors
    var origin by remember { mutableStateOf(Offset.Zero) }
    var holding by remember { mutableStateOf(false) }
    var touches by remember { mutableIntStateOf(0) }
    val close by rememberUpdatedState(onClose)
    LaunchedEffect(visible, holding, touches) {
        if (visible && !holding) {
            delay(CLOSE_MS)
            close()
        }
    }
    AnimatedVisibility(visible, enter = fadeIn(Motion.fade()), exit = fadeOut(Motion.leave())) {
        Box(
            Modifier
                .fillMaxSize()
                .onGloballyPositioned { origin = it.positionInRoot() }
                // 어디를 만지든 닫는 시간을 처음부터 다시 센다. 손가락이 닿아 있는 동안에는 닫지 않는다.
                .pointerInput(Unit) {
                    awaitEachGesture {
                        awaitFirstDown(requireUnconsumed = false, pass = PointerEventPass.Initial)
                        holding = true
                        do {
                            val event = awaitPointerEvent(PointerEventPass.Initial)
                        } while (event.changes.any { it.pressed })
                        holding = false
                        touches++
                    }
                },
        ) {
            Box(Modifier.fillMaxSize().background(c.plate.copy(alpha = .55f)).pointerInput(Unit) { detectTapGestures { close() } })

            // 누른 위젯: 테두리를 두르고 조금 커진다. 누르면 닫는다(큰 위젯은 단추를 그대로 쓸 수 있다).
            val grow by transition.animateFloat({ Motion.appear() }, label = "grow") { if (it == EnterExitState.Visible) 1.05f else 1f }
            Box(
                Modifier
                    .at { anchor.keyRect.translate(-origin) }
                    .padding(bottom = 2.dp)
                    .graphicsLayer {
                        scaleX = grow
                        scaleY = grow
                    }
                    .drawWithContent {
                        val off = 4.dp.toPx()
                        val ring = 3.dp.toPx()
                        val radius = theme.shape.keyRadius.dp.toPx() + off
                        inset(-off) {
                            if (theme.style.glow != Glow.NONE) c.glow?.let { glow(it, 8.dp.toPx(), radius, stroke = ring) }
                        }
                        drawContent()
                        drawRoundRect(c.ink, Offset(-off, -off), Size(size.width + off * 2, size.height + off * 2), CornerRadius(radius), Stroke(ring))
                    },
            ) {
                VolumeWidget(key.id, a, key.w, key.h, anchor.index, anchor.compact, enabled = true, onOpen = { close() }, onPress = deck::press, modifier = Modifier.fillMaxSize())
            }

            val panel = remember(anchor) { anchor.panel() }
            Box(
                Modifier
                    .at { panel.rect.translate(-origin) }
                    .padding(bottom = 2.dp)
                    .animateEnterExit(
                        enter = scaleIn(Motion.appear(), initialScale = .94f, transformOrigin = panel.pivot),
                        exit = scaleOut(Motion.leave(), targetScale = .94f, transformOrigin = panel.pivot),
                    ),
            ) {
                VolumePanel(key.id, a, anchor.index, deck)
            }
        }
    }
}

/** 조절 창의 내용: 소리 크기와 음소거, +, 세로 막대, −. 막대를 끄는 동안에는 손가락의 값을 그린다. */
@Composable
private fun VolumePanel(id: String, a: Appearance, index: Int, deck: Deck) {
    val theme = LocalTheme.current
    val patterns = LocalPatterns.current
    val c = theme.colors
    val glowing = theme.style.glow == Glow.ALL
    val ink = Ink(c.ink, LocalType.current.glow.takeIf { glowing }, c.glow.takeIf { glowing })
    val muted = a.on == true
    val shape = RoundedCornerShape(theme.shape.keyRadius.dp)
    val lifted = if (theme.style.depth == Depth.OFFSET) Modifier else Modifier.shadow(14.dp, shape)

    // 끄는 동안과 뗀 뒤 잠깐은 손가락의 값을 그린다
    var local by remember { mutableStateOf<Float?>(null) }
    var dragging by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val sent = remember { longArrayOf(0L) }
    val hold = remember { arrayOfNulls<Job>(1) }
    fun slide(level: Float) {
        val next = (level.coerceIn(0f, 1f) * 100).roundToInt() / 100f
        hold[0]?.cancel()
        dragging = true
        local = next
        val now = SystemClock.uptimeMillis()
        if (now - sent[0] >= SEND_MS) {
            deck.volume(next)
            sent[0] = now
        }
    }
    fun release() {
        dragging = false
        local?.let { deck.volume(it) }
        hold[0] = scope.launch {
            delay(HOLD_MS)
            local = null
        }
    }
    fun step(id: String) {
        hold[0]?.cancel()
        local = null
        deck.press(id)
    }

    val level = local ?: a.level ?: 0f
    val text = local?.let { "${(it * 100).roundToInt()}%" } ?: a.value ?: "--"
    Column(
        Modifier
            .fillMaxSize()
            .then(lifted)
            .keyFace(theme, patterns, c.keyPalette?.let { it[index % it.size] } ?: c.key, on = false) { 0f }
            .padding(theme.shape.border.dp)
            .padding(10.dp),
        Arrangement.spacedBy(8.dp),
    ) {
        Row(Modifier.fillMaxWidth().height(40.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.weight(1f).padding(start = 4.dp)) { Number(text, ink, compact = true, ghost = true, scale = 1f) }
            VolumeButton(VolumeGlyph.MUTED, ink, muted, litFace = false, enabled = true, "음소거", Modifier.size(40.dp)) { step(id) }
        }
        VolumeButton(VolumeGlyph.PLUS, ink, false, litFace = false, enabled = true, "소리 크게", Modifier.fillMaxWidth().height(40.dp), repeat = true) { step(VOLUME_UP) }
        VolumeTrack(level, muted, dragging, Modifier.weight(1f).fillMaxWidth(), ::slide, ::release)
        VolumeButton(VolumeGlyph.MINUS, ink, false, litFace = false, enabled = true, "소리 작게", Modifier.fillMaxWidth().height(40.dp), repeat = true) { step(VOLUME_DOWN) }
    }
}

/**
 * 세로 막대. 누른 높이의 값으로 [onSlide] 를 부르고, 끄는 동안 계속 부른다. 손을 떼면 [onRelease].
 * 칸으로 끊는 테마는 [SEGMENTS] 칸으로 그린다. 음소거면 채운 부분을 흐리게 그린다.
 */
@Composable
private fun VolumeTrack(level: Float, muted: Boolean, dragging: Boolean, modifier: Modifier, onSlide: (Float) -> Unit, onRelease: () -> Unit) {
    val theme = LocalTheme.current
    val c = theme.colors
    val shown by animateFloatAsState(level, if (dragging) snap() else Motion.value(), label = "volume")
    val fillAlpha by animateFloatAsState(if (muted) .35f else 1f, Motion.fade(), label = "muted")
    val slide by rememberUpdatedState(onSlide)
    val release by rememberUpdatedState(onRelease)
    Canvas(
        modifier
            .pointerInput(Unit) {
                awaitEachGesture {
                    val down = awaitFirstDown()
                    down.consume()
                    slide(1f - down.position.y / size.height)
                    drag(down.id) { change ->
                        change.consume()
                        slide(1f - change.position.y / size.height)
                    }
                    release()
                }
            }
            .semantics {
                contentDescription = "소리 크기"
                progressBarRangeInfo = ProgressBarRangeInfo(level, 0f..1f, steps = 99)
                setProgress { value ->
                    slide(value)
                    release()
                    true
                }
            },
    ) {
        val fill = c.levelFill.copy(alpha = c.levelFill.alpha * fillAlpha)
        if (theme.style.level == Level.SEGMENTS) {
            val gap = 3.dp.toPx()
            val cell = (size.height - gap * (SEGMENTS - 1)) / SEGMENTS
            val filled = (shown * SEGMENTS).roundToInt()
            for (i in 0 until SEGMENTS) {
                val top = size.height - (i + 1) * cell - i * gap
                drawRect(if (i < filled) fill else c.track, Offset(0f, top), Size(size.width, cell))
            }
        } else {
            // 평면과 그림자 방식의 막대는 키의 막대처럼 각지게 그리고 테두리를 두른다
            val framed = theme.style.level == Level.BAR && (theme.style.depth == Depth.FLAT || theme.style.depth == Depth.OFFSET)
            val radius = if (framed) CornerRadius.Zero else CornerRadius(max(4.dp.toPx(), theme.shape.keyRadius.dp.toPx() - 2.dp.toPx()))
            drawRoundRect(c.track, cornerRadius = radius)
            val height = size.height * shown
            clipPath(Path().apply { addRoundRect(RoundRect(Rect(Offset.Zero, size), radius)) }) {
                drawRect(fill, Offset(0f, size.height - height), Size(size.width, height))
            }
            if (framed) {
                val border = 2.dp.toPx().roundToInt().toFloat()
                drawRect(c.ink, Offset(border / 2, border / 2), Size(size.width - border, size.height - border), style = Stroke(border))
            }
            // 잡는 곳 표시
            if (height > 14.dp.toPx()) {
                val grip = Size(22.dp.toPx(), 3.dp.toPx())
                drawRoundRect(
                    c.key.copy(alpha = .6f),
                    Offset((size.width - grip.width) / 2, size.height - height + 7.dp.toPx()),
                    grip,
                    CornerRadius(grip.height / 2),
                )
            }
        }
    }
}

private const val BODY = "M3.5 9.2h3.3l4.7-3.9v13.4l-4.7-3.9H3.5z"

/** 볼륨 위젯의 그림. 24×24 칸에 [fill] 은 칠하고 [lines] 는 [width] 굵기 선으로 그린다. */
private enum class VolumeGlyph(fill: String?, lines: String, val width: Float = 2f) {
    SPEAKER(BODY, "M15 9.2a3.8 3.8 0 0 1 0 5.6M17.6 6.6a7.5 7.5 0 0 1 0 10.8"),
    MUTED(BODY, "M15.5 9.5l5 5M20.5 9.5l-5 5"),
    MINUS(null, "M5.5 12h13", 2.4f),
    PLUS(null, "M12 5.5v13M5.5 12h13", 2.4f),
    ;

    val fillPath = fill?.let { PathParser().parsePathString(it).toPath() }
    val linePath = PathParser().parsePathString(lines).toPath()
}

@Composable
private fun VolumeIcon(glyph: VolumeGlyph, color: Color, glow: Color?, size: Dp) {
    Canvas(Modifier.size(size)) {
        scale(this.size.width / 24f, pivot = Offset.Zero) {
            if (glow != null) {
                val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                    this.color = glow.toArgb()
                    maskFilter = BlurMaskFilter(1.4f, BlurMaskFilter.Blur.NORMAL)
                    strokeCap = Paint.Cap.ROUND
                    strokeJoin = Paint.Join.ROUND
                }
                drawIntoCanvas { canvas ->
                    glyph.fillPath?.let {
                        paint.style = Paint.Style.FILL
                        canvas.nativeCanvas.drawPath(it.asAndroidPath(), paint)
                    }
                    paint.style = Paint.Style.STROKE
                    paint.strokeWidth = glyph.width
                    canvas.nativeCanvas.drawPath(glyph.linePath.asAndroidPath(), paint)
                }
            }
            glyph.fillPath?.let { drawPath(it, color) }
            drawPath(glyph.linePath, color, style = Stroke(glyph.width, cap = StrokeCap.Round, join = StrokeJoin.Round))
        }
    }
}
