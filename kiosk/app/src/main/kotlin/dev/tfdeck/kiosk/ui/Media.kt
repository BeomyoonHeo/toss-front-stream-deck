package dev.tfdeck.kiosk.ui

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.slideInVertically
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.compose.ui.unit.min
import dev.tfdeck.kiosk.deck.Buttons
import dev.tfdeck.kiosk.deck.MediaSession
import dev.tfdeck.kiosk.ui.theme.Depth
import dev.tfdeck.kiosk.ui.theme.Glow
import kotlinx.coroutines.delay
import kotlin.math.max
import kotlin.math.min

private val Gap = 10.dp

/**
 * 재생 버튼 크기 (규격의 음악 위젯 `buttons` 표). 두 줄 이상이면 버튼 줄 높이가 [row] 이고 칸 높이의 [rowShare] 를 넘지 않는다.
 * 한 줄이면 버튼 너비가 칸 너비의 [width] 배다.
 */
private class ButtonSize(val row: Dp, val rowShare: Float, val width: Float, val icon: Dp)

private fun Buttons.size() = when (this) {
    Buttons.LARGE -> ButtonSize(56.dp, .55f, 1f, 26.dp)
    Buttons.MEDIUM -> ButtonSize(44.dp, .42f, .72f, 22.dp)
    Buttons.SMALL -> ButtonSize(32.dp, .3f, .5f, 18.dp)
}

/**
 * 음악 위젯. 크기에 따라 보이는 것이 다르다 (규격의 '음악 위젯').
 * 1×1 은 재생/정지 키, 한 줄이면 표시창 옆에 재생 키(너비 5 이상이면 이전·다음도),
 * 두 줄 이상이면 표시창 아래에 재생 키 줄(너비 2 이상이면 이전·다음도)이다. 재생 키 크기는 [buttons] 로 정한다.
 * 재생 중인 음악이 없으면 키를 흐리게 그리지만 누를 수는 있다.
 */
@Composable
internal fun MediaWidget(media: MediaSession?, w: Int, h: Int, buttons: Buttons, cellWidth: Dp, cellHeight: Dp, enabled: Boolean, revision: Int, onPress: (String) -> Unit, modifier: Modifier) {
    val dim = media == null
    val size = buttons.size()
    if (w == 1 && h == 1) {
        Box(modifier) { Toggle(media, size.icon, enabled, dim, onPress, Modifier.fillMaxSize()) }
    } else if (h >= 2) {
        Column(modifier, Arrangement.spacedBy(12.dp)) {
            MediaWindow(media, revision, Modifier.fillMaxWidth().weight(1f))
            Row(Modifier.fillMaxWidth().height(min(size.row, cellHeight * size.rowShare)), Arrangement.spacedBy(Gap)) {
                TransportKeys(media, all = w >= 2, size.icon, enabled, dim, onPress, Modifier.weight(1f).fillMaxHeight())
            }
        }
    } else {
        Row(modifier, Arrangement.spacedBy(Gap)) {
            MediaWindow(media, revision, Modifier.weight(1f).fillMaxHeight())
            TransportKeys(media, all = w >= 5, size.icon, enabled, dim, onPress, Modifier.width(cellWidth * size.width).fillMaxHeight())
        }
    }
}

@Composable
private fun TransportKeys(media: MediaSession?, all: Boolean, icon: Dp, enabled: Boolean, dim: Boolean, onPress: (String) -> Unit, modifier: Modifier) {
    // 음악이 생기면 흐렸던 키가 서서히 밝아진다
    val alpha by animateFloatAsState(if (dim) .4f else 1f, Motion.fade(), label = "dim")
    if (all) {
        KeyFrame(modifier.alpha(alpha), { onPress("media.prev") }, enabled = enabled, description = "이전 곡") { TransportIcon(TransportGlyph.PREVIOUS, it.color, it.iconGlow, icon) }
    }
    Toggle(media, icon, enabled, dim, onPress, modifier)
    if (all) {
        KeyFrame(modifier.alpha(alpha), { onPress("media.next") }, enabled = enabled, description = "다음 곡") { TransportIcon(TransportGlyph.NEXT, it.color, it.iconGlow, icon) }
    }
}

@Composable
private fun Toggle(media: MediaSession?, icon: Dp, enabled: Boolean, dim: Boolean, onPress: (String) -> Unit, modifier: Modifier) {
    val playing = media?.playing == true
    val alpha by animateFloatAsState(if (dim) .4f else 1f, Motion.fade(), label = "dim")
    KeyFrame(modifier.alpha(alpha), { onPress("media.toggle") }, enabled = enabled, description = if (playing) "일시정지" else "재생") { ink ->
        // 재생과 일시정지 모양이 작아졌다 커지며 바뀐다
        AnimatedContent(playing, transitionSpec = { swap() }, label = "toggle") {
            TransportIcon(if (it) TransportGlyph.PAUSE else TransportGlyph.PLAY, ink.color, ink.iconGlow, icon)
        }
    }
}

/** 곡 정보 창. 앨범 그림은 창 크기에 맞춰 키우고, 넓으면 오른쪽에 앱 이름과 시간을 쓴다. */
@Composable
private fun MediaWindow(media: MediaSession?, revision: Int, modifier: Modifier) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val c = theme.colors
    val shadow = type.glow.takeIf { theme.style.glow == Glow.ALL }
    // 재생 중에는 받은 위치에서 스스로 늘려 그린다
    val now by produceState(System.currentTimeMillis(), media) {
        while (media?.playing == true) {
            value = System.currentTimeMillis()
            delay(500)
        }
    }
    fun position(m: MediaSession?) = m?.positionMs?.let {
        val elapsed = if (m.playing) max(0, now - m.receivedAt) else 0
        min(it + elapsed, m.durationMs ?: Long.MAX_VALUE)
    }
    val position = position(media)
    Window(modifier) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val art = (min(maxHeight - 20.dp, maxWidth * .42f)).coerceIn(30.dp, 132.dp)
            val showMeta = maxWidth - art > 250.dp
            // 곡이 바뀔 때만 곡 정보가 바뀌며 떠오른다. 재생 위치나 재생 상태만 바뀔 때는 그대로 둔다.
            AnimatedContent(
                media,
                Modifier.fillMaxSize(),
                transitionSpec = { nextTrack() },
                contentKey = { it?.let { m -> listOf(m.title, m.artist, m.app, m.art) } },
                label = "track",
            ) { media ->
                Row(Modifier.fillMaxSize().padding(start = 10.dp, end = 14.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                    if (media == null) {
                        NoteIcon(c.glassInk2, Modifier.size(art * .6f))
                        BasicText(
                            "재생 중인 음악이 없어요",
                            Modifier.weight(1f),
                            style = type.small.copy(color = c.glassInk2, shadow = shadow, lineHeight = 1.4.em),
                        )
                        return@Row
                    }
                    media.art?.let {
                        val corner = min(6f, theme.shape.windowRadius).dp
                        DeckIcon(it, tint = false, art, c.glassInk, null, revision, Modifier.clip(RoundedCornerShape(corner)))
                    }
                    MediaText(media, position(media), showMeta, big = art > 80.dp, Modifier.weight(1f))
                }
            }
        }
        val duration = media?.durationMs
        if (position != null && duration != null && duration > 0) {
            // 0.5초마다 받는 위치 사이를 이어 그려 막대가 끊기지 않고 흐른다
            val fraction by animateFloatAsState(position.toFloat() / duration, Motion.value(), label = "progress")
            if (theme.style.depth == Depth.OFFSET) {
                Box(Modifier.align(Alignment.BottomStart).fillMaxWidth().height(8.dp).background(c.glass).drawBehind {
                    drawRect(c.progress, size = Size(size.width * fraction, size.height))
                    drawRect(c.edge, size = Size(size.width, 2.dp.toPx()))
                })
            } else {
                Box(Modifier.align(Alignment.BottomStart).fillMaxWidth().height(3.dp).background(c.glassInk.copy(alpha = .16f))) {
                    Box(Modifier.fillMaxWidth(fraction).fillMaxHeight().background(c.progress))
                }
            }
        }
    }
}

@Composable
private fun MediaText(media: MediaSession, position: Long?, showMeta: Boolean, big: Boolean, modifier: Modifier) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val c = theme.colors
    val shadow = type.glow.takeIf { theme.style.glow == Glow.ALL }
    Row(modifier, Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            (media.title ?: media.app)?.let {
                val title = type.title.copy(color = c.glassInk, shadow = shadow, lineHeight = 1.25.em)
                BasicText(it, style = if (big) title.copy(fontSize = title.fontSize * 1.2f) else title, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            media.artist?.let {
                BasicText(it, Modifier.padding(top = 2.dp), style = type.small.copy(color = c.glassInk2, shadow = shadow), maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        if (showMeta) {
            Column(horizontalAlignment = Alignment.End) {
                media.app?.takeIf { media.title != null }?.let {
                    BasicText(it, style = type.small.copy(color = c.glassInk2, shadow = shadow, lineHeight = 1.5.em), maxLines = 1)
                }
                position?.let {
                    val text = clock(it) + (media.durationMs?.let { total -> " / " + clock(total) } ?: "")
                    BasicText(text, style = type.small.copy(color = c.glassInk, shadow = shadow, lineHeight = 1.5.em, fontFeatureSettings = "tnum"), maxLines = 1)
                }
            }
        }
    }
}

private fun swap() = ContentTransform(
    fadeIn(Motion.fade()) + scaleIn(Motion.appear(), initialScale = .6f),
    fadeOut(Motion.leave()) + scaleOut(Motion.leave(), targetScale = .6f),
)

private fun nextTrack() = ContentTransform(
    fadeIn(Motion.fade()) + slideInVertically(Motion.appear()) { it / 6 },
    fadeOut(Motion.leave()),
)

/** 음표. 24×24 칸에 그린 것이다. */
private val Note = Path().apply {
    addOval(Rect(Offset(7.5f, 17.5f), 2.6f))
    addOval(Rect(Offset(16.5f, 15.5f), 2.6f))
    addRect(Rect(8.9f, 5.5f, 10.3f, 17.5f))
    addRect(Rect(17.9f, 3.5f, 19.3f, 15.5f))
    moveTo(8.9f, 5.5f)
    lineTo(19.3f, 3.5f)
    lineTo(19.3f, 6.5f)
    lineTo(8.9f, 8.5f)
    close()
}

@Composable
private fun NoteIcon(color: Color, modifier: Modifier) {
    Canvas(modifier) { scale(size.width / 24f, pivot = Offset.Zero) { drawPath(Note, color) } }
}

/** 표시창 모양의 안내문. [code] 가 있으면 제목 아래에 크게 보여 준다. */
@Composable
internal fun Notice(title: String, body: String, modifier: Modifier = Modifier, code: String? = null) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val shadow = type.glow.takeIf { theme.style.glow == Glow.ALL }
    Window(modifier.fillMaxWidth().padding(bottom = 2.dp).heightIn(min = 68.dp)) {
        Column(Modifier.align(Alignment.CenterStart).padding(horizontal = 16.dp, vertical = 12.dp)) {
            BasicText(title, style = type.title.copy(color = theme.colors.glassInk, shadow = shadow, lineHeight = 1.25.em))
            code?.let {
                BasicText(it, Modifier.padding(vertical = 8.dp), style = type.number(compact = false).copy(color = theme.colors.glassInk, shadow = shadow), maxLines = 1)
            }
            BasicText(body, Modifier.padding(top = 2.dp), style = type.small.copy(color = theme.colors.glassInk2, shadow = shadow, lineHeight = 1.4.em))
        }
    }
}

@Composable
private fun Window(modifier: Modifier, content: @Composable BoxScope.() -> Unit) {
    val theme = LocalTheme.current
    val framed = theme.style.depth == Depth.FLAT || theme.style.depth == Depth.OFFSET || theme.style.depth == Depth.GLOSS
    val border = if (framed) theme.shape.border else 0f
    Box(
        modifier.windowFace(theme)
            .padding(start = if (theme.colors.windowBar != null) WindowBar else 0.dp)
            .padding(border.dp)
            .clip(RoundedCornerShape(max(0f, theme.shape.windowRadius - border).dp)),
        content = content,
    )
}

private fun clock(ms: Long): String = "%d:%02d".format(ms / 60_000, ms / 1000 % 60)
