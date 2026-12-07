package dev.tfdeck.kiosk.ui

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.AnimationVector1D
import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.FiniteAnimationSpec
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.interaction.InteractionSource
import androidx.compose.foundation.interaction.PressInteraction
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/**
 * 움직임 값. Mac 설정 앱(`macos/Sources/TFDeck/Motion.swift`)과 같은 값을 쓴다.
 * 감속 곡선과 스프링 두 가지만 쓴다. 스프링 강성은 SwiftUI 의 반응 시간에서 (2π / 반응 시간)² 로 옮겼다.
 */
internal object Motion {
    /** SwiftUI 의 easeOut, easeIn 과 같은 곡선 */
    private val EaseOut = CubicBezierEasing(0f, 0f, .58f, 1f)
    private val EaseIn = CubicBezierEasing(.42f, 0f, 1f, 1f)

    /** 누를 때: 바로 내려간다 */
    val pressIn = tween<Float>(70, easing = EaseOut)

    /** 뗄 때: 살짝 튀며 올라온다 (반응 0.30초, 감쇠 0.60) */
    val pressOut = spring<Float>(dampingRatio = .6f, stiffness = 440f)

    /** 떠오르는 것: 빠르게 시작해 부드럽게 멈추고 끝에 아주 조금 넘친다 (반응 0.32초, 감쇠 0.82) */
    fun <T> appear(): FiniteAnimationSpec<T> = spring(dampingRatio = .82f, stiffness = 385f)

    /** 색과 투명도가 바뀔 때 */
    fun <T> fade(): FiniteAnimationSpec<T> = tween(180, easing = EaseOut)

    /** 값 막대와 진행 막대 */
    fun <T> value(): FiniteAnimationSpec<T> = tween(320, easing = EaseOut)

    /** 쪽 넘김 (반응 0.28초, 감쇠 0.90) */
    fun <T> slide(): FiniteAnimationSpec<T> = spring(dampingRatio = .9f, stiffness = 500f)

    /** 사라지는 것 */
    fun <T> leave(): FiniteAnimationSpec<T> = tween(140, easing = EaseIn)

    /** 숫자 한 자리가 넘어가는 움직임. 자리마다 [ROLL_STAGGER_MS] 씩 늦게 시작한다. */
    fun <T> roll(order: Int): FiniteAnimationSpec<T> = tween(ROLL_MS, order * ROLL_STAGGER_MS, EaseOut)

    private const val ROLL_MS = 260
    private const val ROLL_STAGGER_MS = 40
}

/**
 * 누름의 진행(0 은 뗀 상태, 1 은 끝까지 눌린 상태). 톡 짧게 쳐도 끝까지 눌렸다가 올라오게,
 * 누름이 끝난 뒤에야 올라오기 시작한다.
 */
@Composable
internal fun rememberPress(interaction: InteractionSource): Animatable<Float, AnimationVector1D> {
    val press = remember { Animatable(0f) }
    LaunchedEffect(interaction) {
        var down: Job? = null
        interaction.interactions.collect {
            when (it) {
                is PressInteraction.Press -> {
                    down?.cancel()
                    down = launch { press.animateTo(1f, Motion.pressIn) }
                }
                is PressInteraction.Release, is PressInteraction.Cancel -> {
                    val held = down
                    down = launch {
                        held?.join()
                        press.animateTo(0f, Motion.pressOut)
                    }
                }
            }
        }
    }
    return press
}

/** 처음 나타날 때 [from] 만큼 아래에서 떠오르며 보인다. 사라질 때는 바로 사라진다. */
@Composable
internal fun Arrive(modifier: Modifier = Modifier, from: Dp = 12.dp, content: @Composable BoxScope.() -> Unit) {
    val shown = remember { Animatable(0f) }
    LaunchedEffect(Unit) { shown.animateTo(1f, Motion.appear()) }
    Box(
        modifier.graphicsLayer {
            alpha = shown.value.coerceIn(0f, 1f)
            translationY = (1f - shown.value) * from.toPx()
        },
        content = content,
    )
}
