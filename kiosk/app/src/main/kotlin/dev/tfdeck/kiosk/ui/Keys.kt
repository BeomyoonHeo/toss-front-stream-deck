package dev.tfdeck.kiosk.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.snap
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.inset
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Appearance
import dev.tfdeck.kiosk.ui.theme.Accent
import dev.tfdeck.kiosk.ui.theme.Depth
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.LabelAlign
import dev.tfdeck.kiosk.ui.theme.Level
import dev.tfdeck.kiosk.ui.theme.Lit
import kotlin.math.max
import kotlin.math.roundToInt

private const val SEGMENTS = 12
private const val PEAK_FROM = 9
internal val numberAndUnit = Regex("""^([\d.,]+)(.*)$""")
private val digit = Regex("""\d""")

/** 키 안의 글자와 그림이 쓰는 색. [accent] 는 이 키의 장식 색(accentPalette)이다. */
internal class Ink(val color: Color, val shadow: Shadow?, val iconGlow: Color?, val accent: Color? = null)

/**
 * 키 하나의 틀. 면을 그리고, 눌림을 받고, 안쪽 색을 정해 [content] 에 넘긴다.
 * [index] 는 키마다 다른 색을 쓰는 테마에서 색을 고르는 데 쓴다. [decorated] 인 키(레이아웃의 키)에만 장식을 그린다.
 */
@Composable
internal fun KeyFrame(
    modifier: Modifier,
    onPress: () -> Unit,
    on: Boolean = false,
    enabled: Boolean = true,
    index: Int = 0,
    description: String? = null,
    decorated: Boolean = false,
    content: @Composable BoxScope.(Ink) -> Unit,
) {
    val theme = LocalTheme.current
    val c = theme.colors
    val s = theme.style
    val litFill = on && s.lit == Lit.FILL
    val accent = c.accentPalette?.let { it[index % it.size] }
    val face = if (litFill) (accent?.takeIf { s.litPalette } ?: c.lit) else c.keyPalette?.let { it[index % it.size] } ?: c.key
    val color = if (!on) c.ink else if (s.lit == Lit.FILL) c.litInk else c.lit
    val glowing = when (s.glow) {
        Glow.ALL -> !on
        Glow.LIT -> on
        Glow.NONE -> false
    }
    // 켜고 끌 때 면과 글자 색이 번지듯 바뀐다
    val shownFace by animateColorAsState(face, Motion.fade(), label = "face")
    val shownColor by animateColorAsState(color, Motion.fade(), label = "ink")
    val ink = Ink(shownColor, LocalType.current.glow.takeIf { glowing }, c.glow.takeIf { glowing }, accent)
    val interaction = remember { MutableInteractionSource() }
    val press = rememberPress(interaction)
    Box(
        modifier
            .keyFace(theme, LocalPatterns.current, shownFace, on, index, decorated) { press.value }
            .clickable(interaction, indication = null, enabled = enabled, role = Role.Button, onClick = onPress)
            .then(if (description != null) Modifier.semantics { contentDescription = description } else Modifier)
            .padding(theme.shape.border.dp),
        contentAlignment = Alignment.Center,
    ) { content(ink) }
}

/**
 * 레이아웃의 키. 값이나 막대가 있으면 계기처럼, 없으면 아이콘과 이름만 그린다.
 * 여러 칸을 차지하면([w]×[h]) 같은 모양을 크게 그린다: 2×2 이상은 1.6배, 세로로만 길면 1.25배,
 * 가로로만 길면 아이콘 옆에 이름을 쓴다.
 */
@Composable
internal fun DeckKey(a: Appearance, index: Int, compact: Boolean, w: Int, h: Int, enabled: Boolean, revision: Int, onPress: () -> Unit, modifier: Modifier) {
    val on = a.on == true
    val tint = a.tint == true
    val big = w >= 2 && h >= 2
    val scale = if (big) 1.6f else if (h >= 2) 1.25f else 1f
    val s = LocalTheme.current.style
    // 머리 띠가 있으면 그만큼 내려 쓴다
    val band = if (s.accent == Accent.BAND) 10.dp else 0.dp
    KeyFrame(modifier, onPress, on, enabled, index, decorated = true) { ink ->
        if (a.value == null && a.level == null) {
            val size = (if (tint) (if (compact) 28.dp else 34.dp) else (if (compact) 40.dp else 48.dp)) * scale
            if (s.labelAlign == LabelAlign.END) {
                // 아이콘은 왼쪽 위, 이름은 오른쪽 아래
                Box(Modifier.fillMaxSize().padding(start = 14.dp, top = 12.dp + band, end = 16.dp, bottom = 10.dp)) {
                    a.icon?.let { KeyIcon(it, tint, (if (tint) 26.dp else 30.dp) * scale, ink, on, revision, Modifier.align(Alignment.TopStart)) }
                    a.label?.let { Label(it, ink, if (w >= 2 || big) 1.2f else 1f, Modifier.align(Alignment.BottomEnd)) }
                }
            } else if (w >= 2 && h == 1) {
                Row(Modifier.fillMaxSize().padding(start = 16.dp, top = band, end = 16.dp), Arrangement.spacedBy(14.dp, Alignment.CenterHorizontally), Alignment.CenterVertically) {
                    a.icon?.let { KeyIcon(it, tint, size, ink, on, revision) }
                    a.label?.let { Label(it, ink, 1.1f, Modifier.weight(1f, fill = false)) }
                }
            } else {
                Column(
                    Modifier.fillMaxSize().padding(start = 10.dp, top = (if (compact) 8.dp else 10.dp) + band, end = 10.dp, bottom = if (compact) 8.dp else 10.dp),
                    Arrangement.spacedBy((if (compact) 6.dp else 8.dp) * scale, Alignment.CenterVertically),
                    Alignment.CenterHorizontally,
                ) {
                    a.icon?.let { KeyIcon(it, tint, size, ink, on, revision) }
                    a.label?.let { Label(it, ink, if (big) 1.2f else 1f) }
                }
            }
        } else {
            val grow = if (big) 1.4f else 1f
            val padding = if (compact) PaddingValues(11.dp * grow, 8.dp * grow + band, 11.dp * grow, 10.dp * grow) else PaddingValues(12.dp * grow, 11.dp * grow + band, 12.dp * grow, 12.dp * grow)
            val end = s.labelAlign == LabelAlign.END
            Column(Modifier.fillMaxSize().padding(padding)) {
                Row(
                    // 색 점 자리는 비워 둔다
                    Modifier.fillMaxWidth().padding(end = if (s.accent == Accent.DOT) 14.dp else 0.dp),
                    if (end) Arrangement.SpaceBetween else Arrangement.spacedBy(6.dp),
                    Alignment.CenterVertically,
                ) {
                    a.icon?.let { KeyIcon(it, tint, 16.dp * (if (big) 1.3f else 1f), ink, on, revision) }
                    a.label?.let { Label(it, ink, if (big) 1.2f else 1f) }
                }
                // 숫자는 이름과 막대 사이에 남는 자리를 쓴다. 글꼴의 줄 높이가 커도 막대를 밀어내지 않는다.
                val place = if (a.level == null) (if (end) Alignment.BottomEnd else Alignment.BottomStart) else (if (end) Alignment.CenterEnd else Alignment.CenterStart)
                Box(Modifier.weight(1f).fillMaxWidth(), place) {
                    a.value?.let { Number(it, ink, compact, ghost = !(on && LocalTheme.current.style.lit == Lit.FILL), scale) }
                }
                a.level?.let { LevelBar(it, ink.color, on, tall = big) }
            }
        }
    }
}

/**
 * 키의 아이콘. 배지를 쓰는 테마는 단색 아이콘을 이 키의 색 동그라미에 넣는다.
 * 켜지면 동그라미와 아이콘의 색이 서로 바뀐다(동그라미 litInk, 아이콘 키 색).
 */
@Composable
private fun KeyIcon(hash: String, tint: Boolean, size: Dp, ink: Ink, on: Boolean, revision: Int, modifier: Modifier = Modifier) {
    val theme = LocalTheme.current
    val accent = ink.accent
    if (theme.style.accent != Accent.BADGE || !tint || accent == null) {
        DeckIcon(hash, tint, size, ink.color, ink.iconGlow, revision, modifier)
        return
    }
    val litInk = theme.colors.litInk
    Box(modifier.size(size * 1.1f).background(if (on) litInk else accent, CircleShape), contentAlignment = Alignment.Center) {
        DeckIcon(hash, tint = true, size * .7f, if (on) accent else litInk, null, revision)
    }
}

@Composable
internal fun Label(text: String, ink: Ink, scale: Float = 1f, modifier: Modifier = Modifier) {
    BasicText(text, modifier, style = LocalType.current.label(scale).copy(color = ink.color, shadow = ink.shadow), maxLines = 1, overflow = TextOverflow.Ellipsis)
}

/** 값 텍스트. 앞의 숫자는 크게, 뒤의 단위는 작게 쓴다. */
@Composable
internal fun Number(value: String, ink: Ink, compact: Boolean, ghost: Boolean, scale: Float) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val match = numberAndUnit.matchEntire(value)
    val number = match?.groupValues?.get(1) ?: value
    val unit = match?.groupValues?.get(2).orEmpty()
    val style = type.number(compact, scale)
    Row(Modifier.wrapContentHeight(unbounded = true)) {
        Box(Modifier.alignByBaseline()) {
            // 꺼진 칸이 희미하게 비치는 표시관처럼 모든 자리에 8 을 깔아 둔다. 표시관의 숫자는 구르지 않고 칸이 바로 바뀐다.
            if (theme.style.ghostDigits && ghost) BasicText(number.replace(digit, "8"), style = style.copy(color = theme.colors.track), maxLines = 1)
            if (theme.style.ghostDigits) BasicText(number, style = style.copy(color = ink.color, shadow = ink.shadow), maxLines = 1)
            else Rolling(number, style.copy(color = ink.color, shadow = ink.shadow))
        }
        if (unit.isNotEmpty()) {
            BasicText(
                unit,
                Modifier.alignByBaseline().padding(start = 3.dp),
                style = type.unit(compact, scale).copy(color = ink.color, shadow = ink.shadow),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/**
 * 바뀐 자리만 굴러가며 바뀌는 숫자. 커지면 위로, 작아지면 아래로 구른다.
 * 커질 때는 왼쪽 자리부터, 작아질 때는 오른쪽 자리부터 시간차를 두고 움직인다.
 */
@Composable
private fun Rolling(text: String, style: TextStyle) {
    val last = remember { arrayOf(text) }
    val up = remember(text) {
        val rising = (text.toNumber() ?: 0.0) >= (last[0].toNumber() ?: 0.0)
        last[0] = text
        rising
    }
    Row(Modifier.clipToBounds()) {
        for (i in text.indices) {
            // 자리는 오른쪽부터 센다. 9 에서 10 이 되면 일의 자리는 구르고 십의 자리는 새로 생긴다.
            val fromRight = text.length - 1 - i
            key(fromRight) { Digit(text[i], up, if (up) i else fromRight, style) }
        }
    }
}

/**
 * 한 자리. 옛 글자는 굴러 나가고 새 글자가 굴러 들어온다.
 * 자리와 기준선은 보이지 않는 지금 글자가 잡고, 보이는 글자는 그 위에 그림으로만 굴린다.
 * 움직이는 글자가 기준선을 잡으면 뒤의 단위가 위아래로 어긋난다.
 */
@Composable
private fun Digit(char: Char, up: Boolean, order: Int, style: TextStyle) {
    val measurer = rememberTextMeasurer()
    var shown by remember { mutableStateOf(char) }
    var leaving by remember { mutableStateOf<Char?>(null) }
    val toward = if (up) 1f else -1f
    val t = remember { Animatable(1f) }
    LaunchedEffect(char) {
        if (char == shown) return@LaunchedEffect
        leaving = shown
        shown = char
        t.snapTo(0f)
        t.animateTo(1f, Motion.roll(order))
        leaving = null
    }
    BasicText(
        shown.toString(),
        Modifier.drawBehind {
            val p = t.value
            leaving?.let { drawText(measurer.measure(it.toString(), style), topLeft = Offset(0f, -size.height * toward * p), alpha = 1f - p) }
            drawText(measurer.measure(shown.toString(), style), topLeft = Offset(0f, size.height * toward * (1f - p)), alpha = p)
        },
        style = style.copy(color = Color.Transparent, shadow = null),
        maxLines = 1,
    )
}

private fun String.toNumber() = replace(",", "").toDoubleOrNull()

/** [tall] 은 큰 키의 굵은 막대다. 값이 바뀌면 새 값까지 차오르거나 줄어든다. [instant] 이면(손가락으로 끄는 동안) 바로 따라간다. */
@Composable
internal fun LevelBar(target: Float, ink: Color, on: Boolean, tall: Boolean, instant: Boolean = false) {
    val level by animateFloatAsState(target, if (instant) snap() else Motion.value(), label = "level")
    val theme = LocalTheme.current
    val patterns = LocalPatterns.current
    val c = theme.colors
    val s = theme.style
    val litFill = on && s.lit == Lit.FILL
    if (s.level == Level.SEGMENTS) {
        val bevel = s.depth == Depth.BEVEL
        Canvas(Modifier.fillMaxWidth().height(if (bevel) (if (tall) 22.dp else 15.dp) else (if (tall) 14.dp else 8.dp))) {
            if (bevel) {
                drawRect(c.track)
                bevel(c.edge, Color.White, Color.Black, Color(0xFFDFDFDF), topLeftOnTop = true)
            }
            inset(if (bevel) 3.dp.toPx() else 0f) {
                val recolor = litFill && !bevel
                val gap = 2.dp.toPx().roundToInt().toFloat()
                val cell = (size.width - gap * (SEGMENTS - 1)) / SEGMENTS
                val filled = (level * SEGMENTS).roundToInt()
                for (i in 0 until SEGMENTS) {
                    val left = (i * (cell + gap)).roundToInt().toFloat()
                    val area = Size((i * (cell + gap) + cell).roundToInt() - left, size.height)
                    val color = when {
                        i >= filled -> if (bevel) continue else if (recolor) ink.copy(alpha = .2f) else c.track
                        recolor -> ink
                        i >= PEAK_FROM -> c.peak ?: c.levelFill
                        else -> c.levelFill
                    }
                    if (i < filled && !on && s.glow == Glow.ALL && c.glow != null) glow(c.glow, 4.dp.toPx(), 0f, topLeft = Offset(left, 0f), area = area)
                    drawRect(color, Offset(left, 0f), area)
                }
            }
        }
    } else if (s.level == Level.BAR && (s.depth == Depth.FLAT || s.depth == Depth.OFFSET)) {
        // 평면과 그림자 방식의 막대는 테두리를 두른다
        Canvas(Modifier.fillMaxWidth().height(if (tall) 16.dp else 10.dp)) {
            val border = 2.dp.toPx().roundToInt().toFloat()
            drawRect(c.track)
            inset(border) {
                // 점 한 줄이 막대 가운데에 오게 한다
                (if (litFill) patterns.ditherLit else patterns.ditherInk)?.let { dots ->
                    val pitch = patterns.ditherPitch.toFloat()
                    translate(top = (size.height - pitch) / 2) { drawRect(dots, size = Size(size.width, pitch)) }
                }
                drawRect(if (litFill) ink else c.levelFill, size = Size(size.width * level, size.height))
            }
            drawRect(ink, Offset(border / 2, border / 2), Size(size.width - border, size.height - border), style = Stroke(border))
        }
    } else if (s.depth == Depth.GLOSS) {
        // 젤 막대: 위아래로 칠하고 위쪽에 광택
        Canvas(Modifier.fillMaxWidth().height(if (tall) 12.dp else 8.dp)) {
            val radius = CornerRadius(size.height / 2)
            val filled = Size(size.width * level, size.height)
            drawRoundRect(c.track, cornerRadius = radius)
            drawRoundRect(Brush.verticalGradient(listOf(c.levelFill, c.litBottom ?: c.levelFill)), size = filled, cornerRadius = radius)
            drawRoundRect(Color.White.copy(alpha = .4f), Offset(size.height / 4, 1.dp.toPx()), Size(max(0f, filled.width - size.height / 2), size.height * .35f), CornerRadius(size.height * .2f))
        }
    } else {
        Canvas(Modifier.fillMaxWidth().height(if (tall) 10.dp else 6.dp)) {
            val radius = CornerRadius(size.height / 2)
            drawRoundRect(c.track, cornerRadius = radius)
            drawRoundRect(if (litFill) ink else c.levelFill, size = Size(size.width * level, size.height), cornerRadius = radius)
        }
    }
}
