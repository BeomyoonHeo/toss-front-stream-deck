package dev.tfdeck.kiosk.ui

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Stat

private val TilePadding = 8.dp

/** 칸 이름과 막대가 차지하는 높이 */
private val TileChrome = 30.dp

/** 줄이지 않은 숫자의 줄 높이. 칸이 이보다 낮으면 숫자를 줄인다. */
private val TallValue = 34.dp

/** 숫자와 단위 사이 ([Number] 와 같다) */
private val UnitGap = 3.dp

/**
 * 시스템 위젯. 컴퓨터 상태를 작은 칸으로 나눠 앞에서부터 들어가는 만큼 그린다 (규격의 '시스템 위젯').
 * 칸마다 이름, 값, 막대(있을 때)를 지금 테마의 계기 키와 같은 모양으로 그린다. 눌러도 아무 일도 없다.
 */
@Composable
internal fun SystemWidget(stats: List<Stat>, w: Int, h: Int, index: Int, modifier: Modifier) {
    val (columns, rows) = systemCells(w, h)
    val shown = stats.take(columns * rows)
    val track = LocalTheme.current.colors.track
    KeyFrame(modifier, onPress = {}, enabled = false, index = index, description = "컴퓨터 상태") { ink ->
        if (shown.isEmpty()) {
            Label("컴퓨터 상태를 기다리고 있어요", ink, modifier = Modifier.padding(12.dp))
            return@KeyFrame
        }
        val lines = (shown.size + columns - 1) / columns
        BoxWithConstraints(Modifier.fillMaxSize()) {
            // 칸이 낮으면 모든 칸의 숫자를 같은 비율로 줄인다
            val tall = ((maxHeight / lines - TilePadding * 2 - TileChrome) / TallValue).coerceIn(Scales.last(), 1f)
            Column(
                Modifier.fillMaxSize().drawBehind {
                    // 칸 사이에 가는 선을 긋는다
                    val line = 1.dp.toPx()
                    val inset = TilePadding.toPx()
                    for (c in 1 until columns) {
                        drawRect(track, Offset(size.width * c / columns - line / 2, inset), Size(line, size.height - inset * 2))
                    }
                    for (r in 1 until lines) {
                        drawRect(track, Offset(inset, size.height * r / lines - line / 2), Size(size.width - inset * 2, line))
                    }
                },
            ) {
                for (r in 0 until lines) {
                    Row(Modifier.weight(1f).fillMaxWidth()) {
                        for (c in 0 until columns) {
                            Box(Modifier.weight(1f).fillMaxHeight()) {
                                shown.getOrNull(r * columns + c)?.let { Tile(it, ink, tall) }
                            }
                        }
                    }
                }
            }
        }
    }
}

/**
 * [w]×[h] 칸의 시스템 위젯에 들어가는 (한 줄의 칸 수, 줄 수).
 * 너비 1 이면 키 한 칸 높이에 두 개씩 위아래로, 너비 2 이상이면 키 한 칸 높이에 한 줄, 한 줄에 너비×5÷3 개다.
 */
internal fun systemCells(w: Int, h: Int): Pair<Int, Int> = if (w <= 1) 1 to 2 * h else w * 5 / 3 to h

/**
 * 칸 하나. 숫자는 칸 너비에 들어가는 가장 큰 크기로 그린다. 이 칸에서 본 가장 넓은 값에 맞추므로,
 * 값이 바뀔 때마다 크기가 출렁이지 않는다. 막대가 없는 칸도 막대 자리를 비워 두어 옆 칸과 숫자 높이를 맞춘다.
 */
@Composable
private fun Tile(stat: Stat, ink: Ink, tall: Float) {
    val type = LocalType.current
    val measurer = rememberTextMeasurer()
    // 단위는 숫자와 같은 비율로 줄지 않아서, 크기마다 실제로 재 본다
    fun width(value: String, scale: Float): Int {
        val match = numberAndUnit.matchEntire(value)
        val number = match?.groupValues?.get(1) ?: value
        val unit = match?.groupValues?.get(2).orEmpty()
        val n = measurer.measure(number, type.number(compact = true, scale), maxLines = 1).size.width
        return if (unit.isEmpty()) n else n + measurer.measure(unit, type.unit(compact = true, scale), maxLines = 1).size.width
    }
    // 그리는 동안 함께 계산하는 값이라 상태로 두지 않는다. 테마가 바뀌면 글꼴이 달라지므로 다시 잰다.
    val widest = remember(stat.label, type) { Widest(stat.value, 0) }
    val now = width(stat.value, 1f)
    if (now > widest.px) {
        widest.value = stat.value
        widest.px = now
    }
    BoxWithConstraints(Modifier.fillMaxSize().padding(TilePadding)) {
        val room = with(LocalDensity.current) { constraints.maxWidth - UnitGap.roundToPx() } * .96f
        val scale = remember(widest.value, room, tall, type) { Scales.firstOrNull { it <= tall && width(widest.value, it) <= room } ?: Scales.last() }
        Column(Modifier.fillMaxSize()) {
            Label(stat.label, ink, scale = .9f)
            Box(Modifier.weight(1f).fillMaxWidth(), Alignment.CenterStart) {
                Number(stat.value, ink, compact = true, ghost = true, scale = scale)
            }
            Box(if (stat.level == null) Modifier.alpha(0f) else Modifier) { LevelBar(stat.level ?: 0f, ink.color, on = false, tall = false) }
        }
    }
}

/** 칸에서 본 가장 넓은 값과 그 너비(줄이지 않은 크기, px) */
private class Widest(var value: String, var px: Int)

/** 숫자 크기 후보. 큰 것부터 들어가는 것을 고른다. */
private val Scales = List(12) { 1f - it * .05f }
