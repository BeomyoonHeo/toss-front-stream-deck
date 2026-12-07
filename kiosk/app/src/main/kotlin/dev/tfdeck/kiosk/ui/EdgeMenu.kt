package dev.tfdeck.kiosk.ui

import android.content.Context
import android.graphics.BlurMaskFilter
import android.graphics.Paint
import android.media.AudioManager
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.Crossfade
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
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.PressInteraction
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.systemGestureExclusion
import androidx.compose.foundation.text.BasicText
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.asAndroidPath
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.compose.ui.unit.max
import androidx.compose.ui.unit.min
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.transport.localAddress
import dev.tfdeck.kiosk.ui.theme.Depth
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.Lit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

private val HandleWidth = 22.dp
private val HandleHeight = 64.dp

/** 손잡이는 작게 그리지만 손가락으로 잡기 쉽게 오른쪽과 위아래로 넓게 받는다. */
private val TouchWidth = 44.dp
private val TouchHeight = 84.dp

/** 손잡이 가운데가 화면 위아래 끝에서 떨어지는 거리. 맨 윗줄과 화면 아래 끝(시스템 바를 꺼내는 곳)을 피한다. */
private val HandleMargin = 76.dp

/** 메뉴가 화면 끝에서 떨어지는 거리 */
private val MenuEdge = 12.dp

/**
 * 왼쪽 가장자리의 손잡이와 그 옆에 뜨는 메뉴. 덱 화면 위에 겹쳐 그린다.
 * 손잡이는 짧게 누르면 메뉴를 열고 닫고, 위아래로 끌면 옮긴다. 메뉴가 열린 채로 끌면 메뉴를 닫는다.
 * [position] 은 손잡이 가운데의 높이를 화면 높이에 대한 비율로 나타낸 것이다. 놓으면 [onMove] 로 알린다.
 * 메뉴에는 이 덱의 [name] 과 주소를 보여, Mac 에서 주소를 직접 넣을 때 읽어 가게 한다.
 * [mirroring] 이면 메뉴에서 화면 미러링 줄이, 아니면 홈 줄이 켜져 있다.
 * [rotation] 은 지금 배치의 방향(layout 의 rotation)이다. 덱에는 방향 센서가 없어서 세로와 왼쪽·오른쪽 가로를 메뉴에서 고른다.
 */
@Composable
internal fun EdgeMenu(
    link: Link,
    name: String,
    position: Float,
    onMove: (Float) -> Unit,
    mirroring: Boolean,
    rotation: Int,
    onHome: () -> Unit,
    onMirror: () -> Unit,
    onRotate: (Int) -> Unit,
    onSettings: (wifi: Boolean) -> Unit,
) {
    val theme = LocalTheme.current
    val patterns = LocalPatterns.current
    var open by remember { mutableStateOf(false) }
    val interaction = remember { MutableInteractionSource() }
    val press = rememberPress(interaction)

    /** 끄는 동안의 손잡이 가운데(px). 끌지 않을 때는 null. */
    var dragged by remember { mutableStateOf<Float?>(null) }
    val moved by rememberUpdatedState(onMove)

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val height = constraints.maxHeight.toFloat()
        val margin = with(LocalDensity.current) { HandleMargin.toPx() }
        val center = (dragged ?: (position * height)).coerceIn(margin, height - margin)

        // 뒤 화면은 서서히 어두워지고, 메뉴는 손잡이 옆에서 가볍게 떠오른다
        AnimatedVisibility(open, enter = fadeIn(Motion.fade()), exit = fadeOut(Motion.leave())) {
            Box(Modifier.fillMaxSize().background(theme.colors.plate.copy(alpha = .55f)).pointerInput(Unit) { detectTapGestures { open = false } })
        }
        val from = TransformOrigin(0f, .5f)
        AnimatedVisibility(
            open,
            Modifier.beside(center),
            enter = fadeIn(Motion.fade()) + scaleIn(Motion.appear(), initialScale = .9f, transformOrigin = from),
            exit = fadeOut(Motion.leave()) + scaleOut(Motion.leave(), targetScale = .96f, transformOrigin = from),
        ) {
            Menu(
                link,
                name,
                mirroring,
                rotation,
                Modifier.width(min(290.dp, maxWidth - 60.dp)),
                onHome = {
                    open = false
                    onHome()
                },
                onMirror = {
                    open = false
                    onMirror()
                },
                onRotate = {
                    open = false
                    onRotate(it)
                },
                onSettings = { wifi ->
                    open = false
                    onSettings(wifi)
                },
            )
        }

        // 왼쪽 둥근 모서리와 테두리는 화면 밖으로 밀어 두어, 가장자리에 붙은 탭처럼 보이게 한다
        val hidden = max(12.dp, theme.shape.keyRadius.dp)
        val current by rememberUpdatedState(center)
        Box(
            Modifier
                .offset { IntOffset(-hidden.roundToPx(), (center - TouchHeight.toPx() / 2).roundToInt()) }
                .size(hidden + TouchWidth, TouchHeight)
                .systemGestureExclusion()
                .semantics {
                    role = Role.Button
                    contentDescription = "덱 메뉴"
                    onClick {
                        open = !open
                        true
                    }
                }
                .pointerInput(height, margin) {
                    awaitEachGesture {
                        val down = awaitFirstDown()
                        val start = current
                        var travel = 0f
                        val tap = PressInteraction.Press(down.position)
                        interaction.tryEmit(tap)
                        try {
                            while (true) {
                                val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: break
                                if (!change.pressed) {
                                    if (dragged == null) open = !open
                                    break
                                }
                                travel += change.positionChange().y
                                if (dragged == null && abs(travel) <= viewConfiguration.touchSlop) continue
                                open = false
                                dragged = (start + travel).coerceIn(margin, height - margin)
                                change.consume()
                            }
                        } finally {
                            interaction.tryEmit(PressInteraction.Release(tap))
                            dragged?.let { moved(it / height) }
                            dragged = null
                        }
                    }
                },
        ) {
            Box(
                Modifier
                    .align(Alignment.CenterStart)
                    .size(hidden + HandleWidth, HandleHeight)
                    .keyFace(theme, patterns, theme.colors.key, on = false) { press.value },
            ) {
                val glow = theme.colors.glow.takeIf { theme.style.glow == Glow.ALL }
                Box(Modifier.align(Alignment.CenterEnd).width(HandleWidth).fillMaxHeight(), Alignment.Center) {
                    Crossfade(open, animationSpec = Motion.fade(), label = "grip") { Glyph(if (it) MenuGlyph.CLOSE else MenuGlyph.GRIP, theme.colors.ink, glow, 20.dp) }
                }
            }
        }
    }
}

/**
 * 손잡이 오른쪽에 두고, 높이는 손잡이 가운데에 맞춘다. 화면 끝에 닿으면 안쪽으로 밀어 넣는다.
 * 화면보다 길면(가로일 때) 화면 안에 맞추고 메뉴가 스크롤된다.
 */
private fun Modifier.beside(center: Float) = layout { measurable, constraints ->
    val edge = MenuEdge.roundToPx()
    val placeable = measurable.measure(constraints.copy(minWidth = 0, minHeight = 0, maxHeight = max(0, constraints.maxHeight - 2 * edge)))
    val top = (center - placeable.height / 2f).roundToInt().coerceIn(edge, max(edge, constraints.maxHeight - edge - placeable.height))
    layout(constraints.maxWidth, constraints.maxHeight) { placeable.place((HandleWidth + 8.dp).roundToPx(), top) }
}

@Composable
private fun Menu(
    link: Link,
    name: String,
    mirroring: Boolean,
    rotation: Int,
    modifier: Modifier,
    onHome: () -> Unit,
    onMirror: () -> Unit,
    onRotate: (Int) -> Unit,
    onSettings: (wifi: Boolean) -> Unit,
) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val c = theme.colors
    val shape = RoundedCornerShape(theme.shape.windowRadius.dp)
    val lifted = if (theme.style.depth == Depth.OFFSET) {
        Modifier.drawBehind { roundRect(c.edge, theme.shape.windowRadius.dp.toPx(), Offset(4.dp.toPx(), 4.dp.toPx())) }
    } else {
        Modifier.shadow(14.dp, shape)
    }
    val legend = type.small.copy(color = c.legend, shadow = type.glow.takeIf { theme.style.glow == Glow.ALL })
    Column(
        modifier
            .then(lifted)
            .background(c.plate, shape)
            .border(max(1f, theme.shape.border).dp, c.edge, shape)
            .verticalScroll(rememberScrollState())
            .padding(10.dp),
        Arrangement.spacedBy(8.dp),
    ) {
        Row(Modifier.padding(horizontal = 6.dp, vertical = 4.dp), Arrangement.spacedBy(7.dp), Alignment.CenterVertically) {
            val dot = Modifier.size(7.dp)
            Box(if (link is Link.Online) dot.background(c.legend, CircleShape) else dot.border(1.5.dp, c.legend, CircleShape))
            BasicText(linkText(link), style = legend, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        // 메뉴를 열 때마다 읽는다. Wi-Fi 를 바꾸면 주소도 바뀐다.
        val address by produceState<String?>(null) { value = withContext(Dispatchers.IO) { localAddress() } }
        BasicText(
            "이 덱: $name · ${address ?: "주소 없음"}",
            Modifier.padding(horizontal = 6.dp).alpha(.7f),
            style = legend,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        // 앞자리가 컴퓨터 프로그램과 같아야 연결된다
        val context = LocalContext.current
        val version = remember { context.packageManager.getPackageInfo(context.packageName, 0).versionName }
        BasicText("덱 앱 $version", Modifier.padding(horizontal = 6.dp).alpha(.7f), style = legend, maxLines = 1)
        val online = link is Link.Online
        MenuRow(MenuGlyph.HOME, "홈", null, on = !mirroring, out = false, onPress = onHome)
        MenuRow(
            MenuGlyph.MIRROR, "화면 미러링", if (online) "컴퓨터 화면을 덱에 띄워요" else "컴퓨터와 연결되면 쓸 수 있어요",
            on = mirroring, out = false, enabled = online || mirroring, onPress = onMirror,
        )
        Box(Modifier.padding(horizontal = 6.dp, vertical = 2.dp).fillMaxWidth().height(1.dp).background(c.edge))
        BasicText("기기", Modifier.padding(horizontal = 6.dp).alpha(.7f), style = legend)
        VolumeRow()
        DirectionRow(rotation, online, onRotate)
        MenuRow(MenuGlyph.WIFI, "Wi-Fi", "Wi-Fi를 고르거나 바꿔요") { onSettings(true) }
        MenuRow(MenuGlyph.GEAR, "기기 설정", "밝기, 날짜, 개발자 옵션") { onSettings(false) }
        BasicText(
            "설정 앱에서 뒤로 가면 덱으로 돌아와요.",
            Modifier.padding(horizontal = 6.dp).alpha(.7f),
            style = legend.copy(lineHeight = 1.45.em),
        )
    }
}

/**
 * 메뉴의 줄. [on] 은 지금 보고 있는 화면이라는 표시다.
 * [out] 이면 덱 밖(설정 앱)으로 나가는 줄이고, 오른쪽 끝의 ↗ 가 그 표시다.
 */
@Composable
private fun MenuRow(
    glyph: MenuGlyph,
    title: String,
    subtitle: String?,
    on: Boolean = false,
    out: Boolean = true,
    enabled: Boolean = true,
    onPress: () -> Unit,
) {
    val type = LocalType.current
    KeyFrame(Modifier.fillMaxWidth().heightIn(min = if (subtitle == null) 50.dp else 58.dp).alpha(if (enabled) 1f else .4f), onPress, on = on, enabled = enabled) { ink ->
        Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Glyph(glyph, ink.color, ink.iconGlow, 22.dp)
            Column(Modifier.weight(1f)) {
                Label(title, ink, 1.08f)
                subtitle?.let {
                    BasicText(
                        it,
                        Modifier.alpha(.75f),
                        style = type.small.copy(color = ink.color, shadow = ink.shadow),
                        // 글꼴이 큰 테마에서도 잘리지 않게 두 줄까지 쓴다
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
            if (out) Glyph(MenuGlyph.OUT, ink.color, ink.iconGlow, 16.dp)
        }
    }
}

/**
 * 덱 스피커의 미디어 소리 크기. 토스 프론트에는 소리 단추가 없어서 메뉴에서 바꾼다.
 * 메뉴를 열 때마다 새로 만들어 지금 값을 읽는다.
 */
private class Volume(context: Context) {
    private val audio = context.getSystemService(AudioManager::class.java)
    private val min = audio.getStreamMinVolume(AudioManager.STREAM_MUSIC)
    private val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
    val fixed = audio.isVolumeFixed || max <= min
    var step by mutableIntStateOf(audio.getStreamVolume(AudioManager.STREAM_MUSIC))
        private set
    val level get() = if (fixed) 0f else (step - min).toFloat() / (max - min)

    fun set(next: Int) {
        val target = next.coerceIn(min, max)
        if (fixed || target == step) return
        // 플래그 0: 시스템 소리 창을 띄우지 않는다
        audio.setStreamVolume(AudioManager.STREAM_MUSIC, target, 0)
        step = audio.getStreamVolume(AudioManager.STREAM_MUSIC)
    }

    fun setLevel(level: Float) = set(min + (level.coerceIn(0f, 1f) * (max - min)).roundToInt())
}

/** 소리 크기 줄. 막대를 누르거나 끌어 맞추고, − + 로 한 칸씩 바꾼다. 메뉴의 다른 줄과 같은 면에 그린다. */
@Composable
private fun VolumeRow() {
    val context = LocalContext.current
    val volume = remember { Volume(context) }
    val theme = LocalTheme.current
    val c = theme.colors
    val glowing = theme.style.glow == Glow.ALL
    val ink = Ink(c.ink, LocalType.current.glow.takeIf { glowing }, c.glow.takeIf { glowing })
    val enabled = !volume.fixed
    var dragging by remember { mutableStateOf(false) }
    Column(
        Modifier
            .fillMaxWidth()
            .alpha(if (enabled) 1f else .4f)
            .keyFace(theme, LocalPatterns.current, c.keyPalette?.first() ?: c.key, on = false) { 0f }
            .padding(theme.shape.border.dp)
            .padding(horizontal = 1.dp, vertical = 4.dp),
    ) {
        // 그림과 글자는 다른 줄과 같은 자리에, − + 그림은 그 아래 같은 세로줄에 온다
        Row(Modifier.padding(horizontal = 11.dp, vertical = 4.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Glyph(MenuGlyph.SPEAKER, ink.color, ink.iconGlow, 22.dp)
            Label("소리 크기", ink, 1.08f, Modifier.weight(1f))
            Label(if (enabled) "${(volume.level * 100).roundToInt()}%" else "바꿀 수 없음", ink)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            StepButton(MenuGlyph.MINUS, "소리 줄이기", ink, enabled) { volume.set(volume.step - 1) }
            Box(
                Modifier
                    .weight(1f)
                    .height(44.dp)
                    .semantics {
                        contentDescription = "소리 크기"
                        progressBarRangeInfo = ProgressBarRangeInfo(volume.level, 0f..1f)
                        if (enabled) {
                            setProgress {
                                volume.setLevel(it)
                                true
                            }
                        }
                    }
                    .pointerInput(enabled) {
                        if (!enabled) return@pointerInput
                        awaitEachGesture {
                            val down = awaitFirstDown()
                            down.consume()
                            dragging = true
                            try {
                                volume.setLevel(down.position.x / size.width)
                                drag(down.id) {
                                    volume.setLevel(it.position.x / size.width)
                                    it.consume()
                                }
                            } finally {
                                dragging = false
                            }
                        }
                    },
                Alignment.Center,
            ) { LevelBar(volume.level, ink.color, on = false, tall = true, instant = dragging) }
            StepButton(MenuGlyph.PLUS, "소리 키우기", ink, enabled) { volume.set(volume.step + 1) }
        }
    }
}

/** 덱 메뉴에서 고르는 방향. [rotation] 은 layout 의 rotation 이다. */
private enum class Direction(val rotation: Int, val glyph: MenuGlyph, val title: String, val hint: String) {
    UPRIGHT(0, MenuGlyph.UPRIGHT, "세로", "덱을 세워서 써요"),
    LEFT(90, MenuGlyph.LYING_LEFT, "왼쪽", "덱 위쪽이 왼쪽으로 가게 눕혀요"),
    RIGHT(270, MenuGlyph.LYING_RIGHT, "오른쪽", "덱 위쪽이 오른쪽으로 가게 눕혀요"),
}

/** 화면 방향 줄. 세 칸 중 지금 방향이 켜져 있고, 다른 칸을 누르면 [onRotate] 로 그 방향을 알린다. 소리 크기 줄과 같은 면에 그린다. */
@Composable
private fun DirectionRow(rotation: Int, enabled: Boolean, onRotate: (Int) -> Unit) {
    val theme = LocalTheme.current
    val c = theme.colors
    val glowing = theme.style.glow == Glow.ALL
    val ink = Ink(c.ink, LocalType.current.glow.takeIf { glowing }, c.glow.takeIf { glowing })
    Column(
        Modifier
            .fillMaxWidth()
            .alpha(if (enabled) 1f else .4f)
            .keyFace(theme, LocalPatterns.current, c.keyPalette?.first() ?: c.key, on = false) { 0f }
            .padding(theme.shape.border.dp)
            .padding(horizontal = 12.dp, vertical = 10.dp),
        Arrangement.spacedBy(8.dp),
    ) {
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
            Glyph(MenuGlyph.ROTATE, ink.color, ink.iconGlow, 22.dp)
            Label("화면 방향", ink, 1.08f)
        }
        Row(Modifier.selectableGroup(), Arrangement.spacedBy(6.dp)) {
            Direction.entries.forEach { d ->
                DirectionButton(d, on = d.rotation == rotation, enabled, Modifier.weight(1f)) {
                    if (d.rotation != rotation) onRotate(d.rotation)
                }
            }
        }
        BasicText(
            if (enabled) (Direction.entries.firstOrNull { it.rotation == rotation } ?: Direction.UPRIGHT).hint else "컴퓨터와 연결되면 바꿀 수 있어요",
            Modifier.alpha(.75f),
            style = LocalType.current.small.copy(color = ink.color, shadow = ink.shadow),
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

/** 방향 한 칸. 켜진 칸은 테마의 켜진 키처럼 칠하거나(fill) 글자만 켜진 색으로 쓴다(caption). */
@Composable
private fun DirectionButton(direction: Direction, on: Boolean, enabled: Boolean, modifier: Modifier, onPress: () -> Unit) {
    val theme = LocalTheme.current
    val c = theme.colors
    val s = theme.style
    val fill = on && s.lit == Lit.FILL
    val glowing = when (s.glow) {
        Glow.ALL -> !on
        Glow.LIT -> on
        Glow.NONE -> false
    }
    val ink = Ink(if (!on) c.ink else if (fill) c.litInk else c.lit, LocalType.current.glow.takeIf { glowing }, c.glow.takeIf { glowing })
    val shape = RoundedCornerShape((theme.shape.keyRadius * .6f).dp)
    val interaction = remember { MutableInteractionSource() }
    val press = rememberPress(interaction)
    Column(
        modifier
            .heightIn(min = 58.dp)
            .graphicsLayer {
                val scale = 1f - .06f * press.value
                scaleX = scale
                scaleY = scale
            }
            .background(if (fill) c.lit else Color.Transparent, shape)
            .border(1.5.dp, if (on) c.litEdge ?: c.lit else c.ink.copy(alpha = .3f), shape)
            .selectable(on, interaction, indication = null, enabled = enabled, role = Role.RadioButton, onClick = onPress)
            .padding(vertical = 8.dp),
        Arrangement.spacedBy(4.dp, Alignment.CenterVertically),
        Alignment.CenterHorizontally,
    ) {
        Glyph(direction.glyph, ink.color, ink.iconGlow, 22.dp)
        Label(direction.title, ink)
    }
}

@Composable
private fun StepButton(glyph: MenuGlyph, description: String, ink: Ink, enabled: Boolean, onPress: () -> Unit) {
    val interaction = remember { MutableInteractionSource() }
    val press = rememberPress(interaction)
    Box(
        Modifier
            .size(44.dp)
            .clickable(interaction, indication = null, enabled = enabled, role = Role.Button, onClick = onPress)
            .semantics { contentDescription = description }
            .graphicsLayer {
                val scale = 1f - .15f * press.value
                scaleX = scale
                scaleY = scale
            },
        Alignment.Center,
    ) { Glyph(glyph, ink.color, ink.iconGlow, 22.dp) }
}

/** 둥근 사각형의 SVG 경로 */
private fun box(x: Float, y: Float, w: Float, h: Float, r: Float) =
    "M${x + r} ${y}h${w - 2 * r}a$r $r 0 0 1 $r ${r}v${h - 2 * r}a$r $r 0 0 1-$r ${r}h-${w - 2 * r}a$r $r 0 0 1-$r-${r}v-${h - 2 * r}a$r $r 0 0 1 $r-${r}z"

/** 메뉴와 미러링 화면의 선 그림. 24×24 칸에 굵기 2 로 그린다. [dots] 는 칠한 점이다. */
internal enum class MenuGlyph(lines: String?, val dots: List<Offset> = emptyList(), val dotRadius: Float = 1.3f) {
    WIFI("M2.5 9a14 14 0 0 1 19 0M5.8 12.4a9.2 9.2 0 0 1 12.4 0M9.1 15.8a4.5 4.5 0 0 1 5.8 0", listOf(Offset(12f, 19f))),
    GEAR(
        "M18.4 12a6.4 6.4 0 1 1-12.8 0a6.4 6.4 0 1 1 12.8 0zM14.5 12a2.5 2.5 0 1 1-5 0a2.5 2.5 0 1 1 5 0z" +
            "M12 2.6v3M12 18.4v3M2.6 12h3M18.4 12h3M5.4 5.4l2.1 2.1M16.5 16.5l2.1 2.1M5.4 18.6l2.1-2.1M16.5 7.5l2.1-2.1",
    ),
    OUT("M14 4.5h5.5V10M19.5 4.5L11 13M18 14v4.5a1 1 0 0 1-1 1H5.5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1H10"),
    /** 왼쪽 꺾쇠. 메뉴 닫기와 홈으로 돌아가기에 쓴다. */
    CLOSE("M14.5 5.5L8 12l6.5 6.5"),
    HOME(box(3.5f, 3.5f, 7f, 7f, 1.6f) + box(13.5f, 3.5f, 7f, 7f, 1.6f) + box(3.5f, 13.5f, 7f, 7f, 1.6f) + box(13.5f, 13.5f, 7f, 7f, 1.6f)),
    MIRROR(box(2.5f, 4f, 19f, 12.5f, 1.8f) + "M8 20.5h8M12 16.5v4"),
    ROTATE("M20 12a8 8 0 1 1-2.4-5.7M20 4.2v4.7h-4.7"),
    /** 세운 덱. 짧은 선이 덱 위쪽(1.5세대의 가로 홈)이다. */
    UPRIGHT(box(6.5f, 2f, 11f, 20f, 2.2f) + "M10 6.5h4"),
    /** 위쪽이 왼쪽으로 가게 눕힌 덱 */
    LYING_LEFT(box(2f, 6.5f, 20f, 11f, 2.2f) + "M6.5 10v4"),
    /** 위쪽이 오른쪽으로 가게 눕힌 덱 */
    LYING_RIGHT(box(2f, 6.5f, 20f, 11f, 2.2f) + "M17.5 10v4"),
    SWAP(box(3f, 4.5f, 12f, 9f, 1.5f) + box(9f, 10.5f, 12f, 9f, 1.5f)),
    SPEAKER("M4 9.5h3.5L12 5.5v13l-4.5-4H4zM15.5 9.2a4 4 0 0 1 0 5.6M18.3 6.5a7.8 7.8 0 0 1 0 11"),
    MINUS("M6 12h12"),
    PLUS("M6 12h12M12 6v12"),

    /** 잡는 곳임을 알리는 점 여섯 개 */
    GRIP(null, listOf(9 to 6, 15 to 6, 9 to 12, 15 to 12, 9 to 18, 15 to 18).map { Offset(it.first.toFloat(), it.second.toFloat()) }, 1.6f);

    val path = lines?.let { PathParser().parsePathString(it).toPath() }
}

@Composable
internal fun Glyph(glyph: MenuGlyph, color: Color, glow: Color?, size: Dp) {
    Canvas(Modifier.size(size)) {
        scale(this.size.width / 24f, pivot = Offset.Zero) {
            if (glow != null) {
                val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                    this.color = glow.toArgb()
                    maskFilter = BlurMaskFilter(1.4f, BlurMaskFilter.Blur.NORMAL)
                    style = Paint.Style.STROKE
                    strokeWidth = 2f
                    strokeCap = Paint.Cap.ROUND
                    strokeJoin = Paint.Join.ROUND
                }
                drawIntoCanvas { canvas ->
                    glyph.path?.let { canvas.nativeCanvas.drawPath(it.asAndroidPath(), paint) }
                    paint.style = Paint.Style.FILL
                    glyph.dots.forEach { canvas.nativeCanvas.drawCircle(it.x, it.y, glyph.dotRadius, paint) }
                }
            }
            glyph.path?.let { drawPath(it, color, style = Stroke(2f, cap = StrokeCap.Round, join = StrokeJoin.Round)) }
            glyph.dots.forEach { drawCircle(color, glyph.dotRadius, it) }
        }
    }
}
