package dev.tfdeck.kiosk.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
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
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.DeckState
import dev.tfdeck.kiosk.deck.Draft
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
    deck: Deck,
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
            val draft = state.draft
            if (draft != null) EditLegend(draft, deck)
            else Legend(state.link, pages = state.pages.size, page = state.page, onHold = { admin = true })
            when {
                prompt != null -> {
                    Spacer(Modifier.weight(1f))
                    PairPrompt(prompt, deck::answer)
                }
                admin -> {
                    Spacer(Modifier.weight(1f))
                    AdminMenu(onSettings, onClose = { admin = false })
                }
                layout == null || (draft == null && state.pages.all { it.keys.isEmpty() }) -> {
                    Spacer(Modifier.weight(1f))
                    if (online) Notice("아직 키가 없어요", "컴퓨터에서 키를 추가하면 여기에 나타나요.")
                    else Notice("컴퓨터를 기다리고 있어요", "같은 Wi-Fi에 있는 컴퓨터의 덱 설정 앱에서\n이 덱을 골라 연결해 주세요.")
                }
                else -> {
                    Grid(state, layout, deck, Modifier.weight(1f).fillMaxWidth())
                    if (!online) Notice("컴퓨터와 연결이 끊겼어요", "컴퓨터가 켜져 있고 같은 Wi-Fi에 있으면 다시 이어져요.")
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
