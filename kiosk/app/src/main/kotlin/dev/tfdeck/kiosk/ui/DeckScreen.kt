package dev.tfdeck.kiosk.ui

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
import androidx.compose.runtime.remember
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
 */
@Composable
fun DeckScreen(
    state: DeckState,
    themes: List<Theme>,
    icons: IconStore,
    deck: Deck,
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
        val prompt = state.prompt
        val draft = state.draft
        Box(
            Modifier
                .fillMaxSize()
                .then(remember(theme, patterns) { Modifier.cachedPlate(theme, patterns) })
                .drawWithContent {
                    drawContent()
                    screenTexture(theme, patterns)
                },
        ) {
            Column(Modifier.fillMaxSize().padding(12.dp), Arrangement.spacedBy(10.dp)) {
                if (draft != null) EditLegend(draft, deck)
                else Legend(state.link, pages = state.pages.size, page = state.page)
                when {
                    prompt != null -> {
                        Spacer(Modifier.weight(1f))
                        PairPrompt(prompt, deck::answer)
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
            // 편집 중이거나 페어링을 묻는 동안에는 손잡이를 숨긴다
            if (draft == null && prompt == null) EdgeMenu(state.link, name, handle, onHandle, onSettings)
        }
    }
}

internal fun linkText(link: Link): String = when (link) {
    is Link.Online -> "${link.hostName}에 ${if (link.usb) "USB" else "Wi-Fi"}로 연결됨"
    Link.Offline -> "연결 끊김"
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
            val dot = Modifier.size(7.dp)
            Box(if (link is Link.Online) dot.background(color, CircleShape) else dot.border(1.5.dp, color, CircleShape))
            BasicText(
                linkText(link),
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
