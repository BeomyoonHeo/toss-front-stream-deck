package dev.tfdeck.kiosk.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.waitForUpOrCancellation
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.DeckState
import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.deck.Prompt
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.Theme
import dev.tfdeck.kiosk.ui.theme.Type

internal val LocalTheme = staticCompositionLocalOf<Theme> { error("테마가 없다") }
internal val LocalType = staticCompositionLocalOf<Type> { error("테마가 없다") }
internal val LocalPatterns = staticCompositionLocalOf<Patterns> { error("테마가 없다") }
internal val LocalIcons = staticCompositionLocalOf<IconStore> { error("아이콘 캐시가 없다") }

/** 화면 전체. 크기와 배치는 모든 테마에서 같다. [themes] 의 첫 번째가 기본 테마다. */
@Composable
fun DeckScreen(
    state: DeckState,
    themes: List<Theme>,
    icons: IconStore,
    onPress: (String) -> Unit,
    onPage: (Int) -> Unit,
    onAnswer: (Boolean) -> Unit,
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
        val prompt = state.prompt
        var admin by remember { mutableStateOf(false) }
        Column(
            Modifier
                .fillMaxSize()
                .background(theme.colors.plate)
                .drawWithContent {
                    drawContent()
                    patterns.texture?.let { drawRect(it) }
                }
                .padding(12.dp),
            Arrangement.spacedBy(10.dp),
        ) {
            Legend(state.link, pages = layout?.pages?.size ?: 0, page = state.page, onHold = { admin = true })
            when {
                prompt != null -> {
                    Spacer(Modifier.weight(1f))
                    PairPrompt(prompt, onAnswer)
                }
                admin -> {
                    Spacer(Modifier.weight(1f))
                    AdminMenu(onSettings, onClose = { admin = false })
                }
                layout == null || layout.pages.isEmpty() -> {
                    Spacer(Modifier.weight(1f))
                    if (online) Notice("아직 키가 없어요", "컴퓨터에서 키를 추가하면 여기에 나타나요.")
                    else Notice("컴퓨터를 기다리고 있어요", "같은 Wi-Fi에 있는 컴퓨터의 덱 설정 앱에서\n이 덱을 골라 연결해 주세요.")
                }
                else -> {
                    val media = state.media
                    Grid(layout, state, compact = media != null || !online, enabled = online, onPress, onPage, Modifier.weight(1f))
                    if (!online) Notice("컴퓨터와 연결이 끊겼어요", "컴퓨터가 켜져 있고 같은 Wi-Fi에 있으면 다시 이어져요.")
                    else if (media != null) MediaBand(media, if (layout.landscape) layout.rows else layout.columns, layout.landscape, state.assetRevision, onPress)
                }
            }
        }
    }
}

/** 맨 윗줄. 3초 동안 누르고 있으면 관리 메뉴가 열린다. */
@Composable
private fun Legend(link: Link, pages: Int, page: Int, onHold: () -> Unit) {
    val theme = LocalTheme.current
    val type = LocalType.current
    val color = theme.colors.legend
    val hold = Modifier.pointerInput(Unit) {
        awaitEachGesture {
            awaitFirstDown()
            if (withTimeoutOrNull(3000) { waitForUpOrCancellation(); true } == null) onHold()
        }
    }
    Row(Modifier.fillMaxWidth().height(26.dp).then(hold).padding(horizontal = 4.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
        Row(Modifier.weight(1f), Arrangement.spacedBy(7.dp), Alignment.CenterVertically) {
            val dot = Modifier.size(7.dp)
            Box(if (link is Link.Online) dot.background(color, CircleShape) else dot.border(1.5.dp, color, CircleShape))
            val text = when (link) {
                is Link.Online -> "${link.hostName}에 ${if (link.usb) "USB" else "Wi-Fi"}로 연결됨"
                Link.Offline -> "연결 끊김"
            }
            BasicText(
                text,
                style = type.small.copy(color = color, shadow = type.glow.takeIf { theme.style.glow == Glow.ALL }),
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        if (pages > 1) {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                repeat(pages) { Box(Modifier.size(6.dp).alpha(if (it == page) 1f else .3f).background(color, CircleShape)) }
            }
        }
    }
}

/** 키는 읽는 순서대로 놓는다. 가로에서는 열과 행을 맞바꿔 줄바꿈 위치만 달라진다. */
@Composable
private fun Grid(layout: Layout, state: DeckState, compact: Boolean, enabled: Boolean, onPress: (String) -> Unit, onPage: (Int) -> Unit, modifier: Modifier) {
    val theme = LocalTheme.current
    val patterns = LocalPatterns.current
    val columns = if (layout.landscape) layout.rows else layout.columns
    val rows = if (layout.landscape) layout.columns else layout.rows
    val page by rememberUpdatedState(state.page.coerceIn(0, layout.pages.lastIndex))
    val keys = layout.pages[page].keys
    Column(
        modifier
            .pointerInput(layout.pages.size) {
                // 옆으로 밀어 쪽을 넘긴다
                var moved = 0f
                detectHorizontalDragGestures(
                    onDragStart = { moved = 0f },
                    onDragEnd = { if (moved < -48.dp.toPx()) onPage(page + 1) else if (moved > 48.dp.toPx()) onPage(page - 1) },
                ) { _, delta -> moved += delta }
            }
            .drawWithContent {
                drawContent()
                // 끊긴 동안에는 기본 모양을 흐리게 보여 준다
                if (!enabled) {
                    val margin = 4.dp.toPx()
                    drawRect(theme.colors.plate.copy(alpha = .55f), Offset(-margin, -margin), Size(size.width + margin * 2, size.height + margin * 2))
                }
            },
        Arrangement.spacedBy(10.dp),
    ) {
        repeat(rows) { row ->
            Row(Modifier.weight(1f).fillMaxWidth(), Arrangement.spacedBy(10.dp)) {
                repeat(columns) { column ->
                    val index = row * columns + column
                    val cell = Modifier.weight(1f).fillMaxHeight().padding(bottom = 2.dp)
                    val item = keys.getOrNull(index)
                    if (item == null) {
                        Box(cell.wellFace(theme, patterns))
                    } else {
                        key(item.id) {
                            DeckKey(state.appearance(item), index, compact, enabled, state.assetRevision, { onPress(item.id) }, cell)
                        }
                    }
                }
            }
        }
    }
}

/** 키오스크로 묶인 기기에서 Wi-Fi 를 잡거나 설정을 바꾸러 나가는 문 */
@Composable
private fun AdminMenu(onSettings: (wifi: Boolean) -> Unit, onClose: () -> Unit) {
    Column(Modifier.padding(bottom = 2.dp), Arrangement.spacedBy(12.dp)) {
        Notice("관리 메뉴", "Wi-Fi에 연결하거나 기기 설정을 바꿀 수 있어요. 설정에서 뒤로 가면 덱으로 돌아와요.")
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            KeyFrame(Modifier.weight(1f).height(56.dp), onClose) { Label("닫기", it) }
            KeyFrame(Modifier.weight(1f).height(56.dp), { onSettings(true) }) { Label("Wi-Fi 설정", it) }
            KeyFrame(Modifier.weight(1f).height(56.dp), { onSettings(false) }) { Label("기기 설정", it) }
        }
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
