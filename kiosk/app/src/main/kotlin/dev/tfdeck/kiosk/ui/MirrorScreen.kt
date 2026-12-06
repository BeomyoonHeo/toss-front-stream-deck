package dev.tfdeck.kiosk.ui

import android.graphics.BitmapFactory
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.deck.Mirror
import dev.tfdeck.kiosk.deck.MirrorSource
import dev.tfdeck.kiosk.deck.MirrorView
import dev.tfdeck.kiosk.ui.theme.Glow
import kotlinx.coroutines.delay

/** 고르는 화면이 떠 있는 동안 목록을 다시 받는 간격. 권한을 켜거나 창을 열면 그만큼 뒤에 보인다. */
private const val REFRESH_MS = 3_000L

/** 화면 전체나 창 하나를 고르는 화면. 덱의 맨 윗줄 아래에 그린다. */
@Composable
internal fun MirrorPicker(view: MirrorView.Picking, link: Link, mirror: Mirror, revision: Int, modifier: Modifier) {
    LaunchedEffect(Unit) {
        while (true) {
            delay(REFRESH_MS)
            mirror.refresh()
        }
    }
    val theme = LocalTheme.current
    val type = LocalType.current
    val section = type.small.copy(color = theme.colors.legend, shadow = type.glow.takeIf { theme.style.glow == Glow.ALL })
    val sources = view.sources
    Column(modifier, Arrangement.spacedBy(10.dp)) {
        when {
            link !is Link.Online -> {
                Box(Modifier.weight(1f))
                Notice("컴퓨터와 연결이 끊겼어요", "다시 이어지면 띄울 수 있는 화면이 나타나요.")
                KeyButton("홈으로", mirror::close)
            }
            !view.allowed -> {
                Box(Modifier.weight(1f))
                Notice(
                    "Mac에서 화면 기록을 허용해 주세요",
                    "Mac에 뜬 창에서 ‘허용’을 눌러 주세요. 창을 닫았다면 Mac의 시스템 설정 › 개인정보 보호 및 보안 › " +
                        "화면 및 시스템 오디오 녹음에서 TFDeckAgent를 켜 주세요.\n허용하면 여기에 바로 보여요.",
                )
                KeyButton("홈으로", mirror::close)
            }
            sources == null -> {
                Box(Modifier.weight(1f))
                Notice("화면 목록을 받고 있어요", "${link.hostName}에서 띄울 수 있는 화면을 찾고 있어요.")
            }
            else -> {
                Notice("어떤 화면을 볼까요?", "${link.hostName}에서 덱에 띄울 화면이나 창을 골라요.")
                BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
                    val wide = maxWidth > 520.dp
                    val displays = sources.filter { it.display }
                    val windows = sources.filter { !it.display }
                    val displayList = @Composable { m: Modifier ->
                        Column(m, Arrangement.spacedBy(10.dp)) {
                            BasicText("화면 전체", Modifier.padding(horizontal = 4.dp), style = section)
                            displays.chunked(2).forEach { pair ->
                                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                                    pair.forEach { DisplayCard(it, Modifier.weight(1f)) { mirror.pick(it) } }
                                    if (pair.size == 1) Box(Modifier.weight(1f))
                                }
                            }
                        }
                    }
                    val windowList = @Composable { m: Modifier ->
                        Column(m, Arrangement.spacedBy(10.dp)) {
                            BasicText("창 하나", Modifier.padding(horizontal = 4.dp), style = section)
                            if (windows.isEmpty()) BasicText("띄울 수 있는 창이 없어요.", Modifier.padding(horizontal = 4.dp).alpha(.7f), style = section)
                            windows.forEach { WindowRow(it, revision) { mirror.pick(it) } }
                        }
                    }
                    if (wide) {
                        Row(Modifier.fillMaxSize(), Arrangement.spacedBy(14.dp)) {
                            displayList(Modifier.weight(1.25f).verticalScroll(rememberScrollState()))
                            windowList(Modifier.weight(1f).verticalScroll(rememberScrollState()))
                        }
                    } else {
                        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()), Arrangement.spacedBy(16.dp)) {
                            displayList(Modifier)
                            windowList(Modifier)
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun DisplayCard(source: MirrorSource, modifier: Modifier, onPick: () -> Unit) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val thumb = remember(source.thumb) {
        source.thumb?.let { runCatching { BitmapFactory.decodeByteArray(it, 0, it.size)?.asImageBitmap() }.getOrNull() }
    }
    val aspect = if (source.width > 0 && source.height > 0) source.width.toFloat() / source.height else 16f / 10f
    KeyFrame(modifier, onPick, description = source.name) { ink ->
        Column(Modifier.fillMaxWidth().padding(10.dp), Arrangement.spacedBy(4.dp)) {
            Box(
                Modifier.fillMaxWidth().aspectRatio(aspect).clip(RoundedCornerShape(minOf(4f, theme.shape.keyRadius).dp)).background(Color.Black),
            ) {
                thumb?.let { Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) }
            }
            Label(source.name, ink)
            BasicText("화면 전체", Modifier.alpha(.7f), style = type.small.copy(color = ink.color, shadow = ink.shadow), maxLines = 1)
        }
    }
}

@Composable
private fun WindowRow(source: MirrorSource, revision: Int, onPick: () -> Unit) {
    val type = LocalType.current
    KeyFrame(Modifier.fillMaxWidth().height(56.dp), onPick, description = source.name) { ink ->
        Row(Modifier.fillMaxSize().padding(horizontal = 14.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            source.icon?.let { DeckIcon(it, tint = false, 30.dp, ink.color, null, revision) } ?: Glyph(MenuGlyph.MIRROR, ink.color, ink.iconGlow, 26.dp)
            Column(Modifier.weight(1f)) {
                Label(source.name.ifEmpty { source.app ?: "" }, ink)
                source.app?.let {
                    BasicText(it, Modifier.alpha(.7f), style = type.small.copy(color = ink.color, shadow = ink.shadow), maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}

@Composable
private fun KeyButton(text: String, onPress: () -> Unit, modifier: Modifier = Modifier) {
    KeyFrame(modifier.fillMaxWidth().height(56.dp), onPress) { Label(text, it) }
}

/**
 * 고른 화면을 보는 화면. 화면 전체를 검게 칠하고 영상을 비율대로 가운데에 둔다.
 * 누르면 위의 단추 줄([controls])을 보이고 숨긴다. 덱을 눕혀 볼 때는 화면 전체를 90도 돌린다.
 */
@Composable
internal fun MirrorWatch(view: MirrorView.Watching, link: Link, mirror: Mirror, controls: Boolean, onControls: (Boolean) -> Unit) {
    var turned by remember(view.source.id) { mutableStateOf(false) }
    BoxWithConstraints(Modifier.fillMaxSize().background(Color.Black)) {
        val landscape = maxWidth > maxHeight
        val source = view.source
        val aspect = view.video?.let { it.width.toFloat() / it.height }
            ?: if (source.width > 0 && source.height > 0) source.width.toFloat() / source.height else 16f / 10f
        val canTurn = !landscape && aspect > 1f
        val turn = turned && canTurn
        val w = if (turn) maxHeight else maxWidth
        val h = if (turn) maxWidth else maxHeight
        Box(
            Modifier
                .align(Alignment.Center)
                .requiredSize(w, h)
                .graphicsLayer { rotationZ = if (turn) 90f else 0f }
                .pointerInput(controls) { detectTapGestures { onControls(!controls) } },
        ) {
            val (vw, vh) = fit(aspect, w, h)
            if (!view.ended) MirrorVideo(mirror, Modifier.align(Alignment.Center).requiredSize(vw, vh))
            when {
                view.ended -> Column(Modifier.align(Alignment.BottomCenter).padding(12.dp), Arrangement.spacedBy(10.dp)) {
                    Notice("이 화면은 더 볼 수 없어요", "창이 닫혔거나 화면이 꺼졌어요.")
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        KeyButton("홈으로", mirror::close, Modifier.weight(1f))
                        KeyButton("다른 화면 고르기", mirror::change, Modifier.weight(1f))
                    }
                }
                link !is Link.Online -> Notice(
                    "컴퓨터와 연결이 끊겼어요", "다시 이어지면 이어서 보여 줘요.",
                    Modifier.align(Alignment.BottomCenter).padding(12.dp),
                )
                view.video == null -> Hint("화면을 받고 있어요", Modifier.align(Alignment.Center))
                controls && canTurn && !turn -> Hint("덱을 눕히고 ‘눕혀 보기’를 누르면 화면 가득 보여요", Modifier.align(Alignment.BottomCenter).padding(bottom = 22.dp))
            }
            AnimatedVisibility(controls && !view.ended, enter = fadeIn(Motion.fade()), exit = fadeOut(Motion.leave())) {
                ControlBar(view, link, turn, canTurn, onTurn = { turned = !turn }, mirror)
            }
        }
    }
}

/** [aspect] 비율의 영상이 [w]×[h] 에 들어가는 가장 큰 크기 */
private fun fit(aspect: Float, w: Dp, h: Dp): Pair<Dp, Dp> = if (w / h > aspect) h * aspect to h else w to w / aspect

@Composable
private fun ControlBar(view: MirrorView.Watching, link: Link, turned: Boolean, canTurn: Boolean, onTurn: () -> Unit, mirror: Mirror) {
    val type = LocalType.current
    val host = (link as? Link.Online)?.hostName
    val from = listOfNotNull(view.source.app, host).joinToString(" · ")
    Row(
        Modifier
            .fillMaxWidth()
            .background(Brush.verticalGradient(listOf(Color.Black.copy(alpha = .78f), Color.Transparent)))
            .padding(start = 12.dp, top = 12.dp, end = 12.dp, bottom = 30.dp),
        Arrangement.spacedBy(8.dp),
        Alignment.CenterVertically,
    ) {
        BarButton(MenuGlyph.CLOSE, "홈으로", mirror::close)
        Column(Modifier.weight(1f).padding(horizontal = 4.dp)) {
            val style = type.small.copy(color = Color.White, lineHeight = 1.3.em)
            BasicText(view.source.name, style = style, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (from.isNotEmpty()) BasicText(from, Modifier.alpha(.65f), style = style, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        if (canTurn) BarButton(MenuGlyph.ROTATE, if (turned) "세워 보기" else "눕혀 보기", onTurn)
        BarButton(MenuGlyph.SWAP, "바꾸기", mirror::change)
    }
}

@Composable
private fun BarButton(glyph: MenuGlyph, text: String, onPress: () -> Unit) {
    val type = LocalType.current
    KeyFrame(Modifier.height(36.dp), onPress) { ink ->
        Row(Modifier.padding(horizontal = 12.dp), Arrangement.spacedBy(6.dp), Alignment.CenterVertically) {
            Glyph(glyph, ink.color, ink.iconGlow, 16.dp)
            BasicText(text, style = type.small.copy(color = ink.color, shadow = ink.shadow), maxLines = 1)
        }
    }
}

/** 영상 위에 띄우는 짧은 안내 */
@Composable
private fun Hint(text: String, modifier: Modifier) {
    val type = LocalType.current
    BasicText(
        text,
        modifier
            .background(Color.Black.copy(alpha = .75f), RoundedCornerShape(99.dp))
            .padding(horizontal = 15.dp, vertical = 9.dp),
        style = type.small.copy(color = Color.White),
        maxLines = 1,
    )
}
