package dev.tfdeck.kiosk.ui

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.DeckState
import dev.tfdeck.kiosk.deck.Draft
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.deck.Mirror
import dev.tfdeck.kiosk.deck.MirrorView
import dev.tfdeck.kiosk.deck.Prompt
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.Theme
import dev.tfdeck.kiosk.ui.theme.Type

internal val LocalTheme = staticCompositionLocalOf<Theme> { error("테마가 없다") }
internal val LocalType = staticCompositionLocalOf<Type> { error("테마가 없다") }
internal val LocalPatterns = staticCompositionLocalOf<Patterns> { error("테마가 없다") }
internal val LocalIcons = staticCompositionLocalOf<IconStore> { error("아이콘 캐시가 없다") }

/**
 * 화면 전체. 크기와 배치는 모든 테마에서 같다. [themes] 의 첫 번째가 기본 테마다.
 * [name] 은 이 덱의 이름(tfdeck-…)으로, 메뉴에 주소와 함께 보인다.
 * [handle] 은 왼쪽 손잡이의 높이(화면 높이에 대한 비율)이고, 옮기면 [onHandle] 로 알린다.
 * [mirror] 가 미러링 화면을 열고 있으면 키 대신 그것을 보여 준다.
 */
@Composable
fun DeckScreen(
    state: DeckState,
    themes: List<Theme>,
    icons: IconStore,
    deck: Deck,
    mirror: Mirror,
    name: String,
    handle: Float,
    onHandle: (Float) -> Unit,
    onSettings: (wifi: Boolean) -> Unit,
) {
    val layout = state.layout
    val theme = themes.firstOrNull { it.id == layout?.theme } ?: themes.first()
    val density = LocalDensity.current
    val resources = LocalResources.current
    val type = remember(theme, density) { Type(theme, resources, density) }
    val patterns = remember(theme, density) { Patterns(theme, density) }
    CompositionLocalProvider(LocalTheme provides theme, LocalType provides type, LocalPatterns provides patterns, LocalIcons provides icons) {
        val online = state.link is Link.Online
        val update = updateNotice(state)
        val rotation = layout?.rotation ?: 0
        val prompt = state.prompt
        val draft = state.draft
        val view by mirror.view.collectAsState()
        // 미러링 화면이 묻는 화면에 가려지지 않게, 묻는 동안에는 홈 화면 틀에 묻는 화면을 띄운다
        val watching = (view as? MirrorView.Watching)?.takeIf { prompt == null }
        // 보는 화면 위의 단추 줄. 새 화면을 고르면 다시 보인다.
        var controls by remember { mutableStateOf(true) }
        LaunchedEffect(watching?.source?.id) { controls = true }
        // 볼륨 조절 창. [held] 는 닫히는 동안에도 그릴 수 있게 마지막으로 연 자리를 남겨 둔다.
        var volume by remember { mutableStateOf<VolumeAnchor?>(null) }
        var held by remember { mutableStateOf<VolumeAnchor?>(null) }
        Box(
            Modifier
                .fillMaxSize()
                .then(remember(theme, patterns) { Modifier.cachedPlate(theme, patterns) })
                .drawWithContent {
                    drawContent()
                    // 미러링 영상에는 테마의 질감을 씌우지 않는다
                    if (watching == null) screenTexture(theme, patterns)
                },
        ) {
            // 새로 들어서는 화면과 안내는 살짝 떠오르며 나타난다. 떠날 때는 기다리지 않고 바로 바뀐다.
            if (watching != null) Arrive(from = 0.dp) { MirrorWatch(watching, state.link, mirror, controls) { controls = it } }
            else Column(Modifier.fillMaxSize().padding(12.dp), Arrangement.spacedBy(10.dp)) {
                val picking = view as? MirrorView.Picking
                if (draft != null) Arrive(from = 0.dp) { EditLegend(draft, deck) }
                else Legend(state.link, pages = if (picking == null) state.pages.size else 0, page = state.page)
                when {
                    prompt != null -> {
                        Spacer(Modifier.weight(1f))
                        Arrive(from = 24.dp) { PairPrompt(prompt, deck::answer) }
                    }
                    picking != null -> Arrive(Modifier.weight(1f).fillMaxWidth()) {
                        MirrorPicker(picking, state.link, mirror, state.assetRevision, Modifier.fillMaxSize())
                    }
                    layout == null || (draft == null && state.pages.all { it.keys.isEmpty() }) -> {
                        Spacer(Modifier.weight(1f))
                        Arrive {
                            when {
                                update != null -> Notice(update.first, update.second)
                                online -> Notice("아직 키가 없어요", "컴퓨터에서 키를 추가하면 여기에 나타나요.")
                                else -> Notice("컴퓨터를 기다리고 있어요", "같은 Wi-Fi에 있는 컴퓨터의 덱 설정 앱에서\n이 덱을 골라 연결해 주세요.")
                            }
                        }
                    }
                    else -> {
                        Grid(
                            state, layout, deck,
                            onVolume = {
                                volume = it
                                held = it
                            },
                            Modifier.weight(1f).fillMaxWidth(),
                        )
                        if (update != null) Arrive(from = 16.dp) { Notice(update.first, update.second) }
                        else if (!online) Arrive(from = 16.dp) { Notice("컴퓨터와 연결이 끊겼어요", "컴퓨터가 켜져 있고 같은 Wi-Fi에 있으면 다시 이어져요.") }
                    }
                }
            }
            // 편집 중이거나 페어링을 묻는 동안에는 손잡이를 숨긴다. 보는 화면에서는 단추 줄이 보일 때만 보인다.
            AnimatedVisibility(
                draft == null && prompt == null && (watching == null || controls || watching.ended),
                enter = fadeIn(Motion.fade()),
                exit = fadeOut(Motion.leave()),
            ) {
                EdgeMenu(
                    state.link, name, handle, onHandle,
                    mirroring = view != null,
                    rotation = rotation,
                    onHome = mirror::close,
                    onMirror = { if (view == null) mirror.open() },
                    onRotate = deck::rotate,
                    onSettings = onSettings,
                )
            }
            // 연결이 끊기거나, 편집·페어링·미러링 화면이 되거나, 배치나 쪽이 바뀌면 닫는다
            held?.let { anchor ->
                val key = layout?.key(anchor.key.id)
                val open = volume != null && key != null && online && draft == null && prompt == null && view == null &&
                    layout.hash == anchor.hash && state.page == anchor.page
                LaunchedEffect(open) { if (!open) volume = null }
                VolumeOverlay(open, anchor, key ?: anchor.key, key?.let(state::appearance) ?: anchor.key.base, deck) { volume = null }
            }
        }
    }
}

internal fun linkText(link: Link): String = when (link) {
    is Link.Online -> "${link.hostName}에 ${if (link.usb) "USB" else "Wi-Fi"}로 연결됨"
    is Link.Mismatch -> "${link.hostName}에 연결됨 · 버전 다름"
    Link.Offline -> "연결 끊김"
}

/** 덱 앱 업데이트 안내의 제목과 본문. 다른 안내보다 먼저 보여 준다. */
private fun updateNotice(state: DeckState): Pair<String, String>? {
    val u = state.updating
    return when {
        u?.installing == true -> "덱 앱 ${u.version} 설치 중" to "잠시 뒤 덱 앱이 다시 시작돼요."
        u != null -> "덱 앱 ${u.version} 받는 중 · ${u.received * 100 / u.size}%" to "다 받으면 설치하고 덱 앱이 다시 시작돼요."
        state.link is Link.Mismatch -> "덱 앱을 업데이트해 주세요" to "컴퓨터의 TF Deck과 버전이 달라요.\n컴퓨터의 덱 설정 앱에서 덱 앱 업데이트를 눌러 주세요."
        else -> null
    }
}

/** 맨 윗줄: 연결 상태와 쪽 표시 */
@Composable
private fun Legend(link: Link, pages: Int, page: Int) {
    val theme = LocalTheme.current
    theme.colors.legendBar?.let { return LegendBar(it, link, pages, page) }
    val type = LocalType.current
    val color = theme.colors.legend
    Row(Modifier.fillMaxWidth().height(26.dp).padding(horizontal = 4.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
        Row(Modifier.weight(1f), Arrangement.spacedBy(7.dp), Alignment.CenterVertically) {
            // 연결되면 고리가 차오르고, 끊기면 비워진다
            val fill by animateFloatAsState(if (link is Link.Online) 1f else 0f, Motion.fade(), label = "link")
            Box(Modifier.size(7.dp).border(1.5.dp, color, CircleShape).background(color.copy(alpha = color.alpha * fill), CircleShape))
            BasicText(
                linkText(link),
                style = type.small.copy(color = color, shadow = type.glow.takeIf { theme.style.glow == Glow.ALL }),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        if (pages > 1) {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                // 지금 쪽의 점은 길게 늘어난다
                repeat(pages) {
                    val width by animateDpAsState(if (it == page) 16.dp else 6.dp, Motion.appear(), label = "dot")
                    val shown by animateFloatAsState(if (it == page) 1f else .3f, Motion.fade(), label = "dot")
                    Box(Modifier.height(6.dp).width(width).alpha(shown).background(color, CircleShape))
                }
            }
        }
    }
}

/** 색 막대로 그린 맨 윗줄 (colors.legendBar). 막대 셋: 연결 상태, 빈 칸, 쪽 표시. */
@Composable
private fun LegendBar(bars: List<Color>, link: Link, pages: Int, page: Int) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val ink = theme.colors.ink
    val round = 13.dp
    Row(Modifier.fillMaxWidth().height(26.dp), Arrangement.spacedBy(6.dp)) {
        Row(
            Modifier.weight(1f).fillMaxHeight().background(bars[0], RoundedCornerShape(topStart = round, bottomStart = round)).padding(horizontal = 12.dp),
            Arrangement.spacedBy(7.dp),
            Alignment.CenterVertically,
        ) {
            val dot = Modifier.size(7.dp)
            Box(if (link is Link.Online) dot.background(ink, CircleShape) else dot.border(1.5.dp, ink, CircleShape))
            BasicText(linkText(link), style = type.small.copy(color = ink), maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        Box(Modifier.width(44.dp).fillMaxHeight().background(bars[1 % bars.size]))
        Row(
            Modifier.width(70.dp).fillMaxHeight().background(bars[2 % bars.size], RoundedCornerShape(topEnd = round, bottomEnd = round)),
            Arrangement.spacedBy(6.dp, Alignment.CenterHorizontally),
            Alignment.CenterVertically,
        ) {
            if (pages > 1) repeat(pages) { Box(Modifier.size(6.dp).alpha(if (it == page) 1f else .35f).background(ink, CircleShape)) }
        }
    }
}

/** 편집 모드의 맨 윗줄: 안내와 되돌리기, 완료 */
@Composable
private fun EditLegend(draft: Draft, deck: Deck) {
    val theme = LocalTheme.current
    val type = LocalType.current
    Row(Modifier.fillMaxWidth().height(26.dp).padding(horizontal = 4.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        val text = if (draft.moved > 0) "자리가 없는 키 ${draft.moved}개를 다음 쪽으로 옮겼어요" else "끌어서 옮기고, 모서리를 당겨 크기를 바꿔요"
        BasicText(
            text,
            Modifier.weight(1f),
            style = type.small.copy(color = theme.colors.legend, shadow = type.glow.takeIf { theme.style.glow == Glow.ALL }),
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        if (draft.history.isNotEmpty()) LegendButton("되돌리기", deck::undo)
        LegendButton("완료", deck::finishEdit)
    }
}

@Composable
private fun LegendButton(text: String, onPress: () -> Unit) {
    val type = LocalType.current
    KeyFrame(Modifier.fillMaxHeight(), onPress) {
        BasicText(text, Modifier.padding(horizontal = 12.dp), style = type.small.copy(color = it.color, shadow = it.shadow), maxLines = 1)
    }
}

/** 페어링할지 묻는다. 답이 없으면 덱이 60초 뒤에 거절한다. */
@Composable
private fun PairPrompt(prompt: Prompt, onAnswer: (Boolean) -> Unit) {
    val replacing = if (prompt.replacing) "\n연결하면 지금 컴퓨터와의 페어링이 지워져요." else ""
    Column(Modifier.padding(bottom = 2.dp), Arrangement.spacedBy(12.dp)) {
        if (prompt.code == null) {
            Notice("연결할 컴퓨터를 바꿀까요?", "새 컴퓨터: ${prompt.hostName}$replacing")
        } else {
            // 코드는 세 자리씩 띄워 읽기 쉽게 한다
            val code = prompt.code.chunked(3).joinToString(" ")
            Notice("이 컴퓨터와 연결할까요?", "${prompt.hostName}\n컴퓨터 화면의 숫자와 같을 때만 연결하세요.$replacing", code = code)
        }
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            KeyFrame(Modifier.weight(1f).height(56.dp), { onAnswer(false) }) { Label("취소", it) }
            KeyFrame(Modifier.weight(1f).height(56.dp), { onAnswer(true) }) { Label("연결", it) }
        }
    }
}
