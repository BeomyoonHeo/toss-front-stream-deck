package dev.tfdeck.kiosk.ui

import android.graphics.Bitmap
import android.graphics.BlurMaskFilter
import android.graphics.Paint
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageShader
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.ShaderBrush
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.ui.theme.Depth
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.Lit
import dev.tfdeck.kiosk.ui.theme.Texture
import dev.tfdeck.kiosk.ui.theme.Theme
import kotlin.math.max
import kotlin.math.roundToInt

private val BevelLight = Color(0xFFDFDFDF)

/** 반복해서 칠하는 무늬. 간격은 기기 픽셀의 정수배로 맞춘다. */
internal class Patterns(theme: Theme, density: Density) {
    private val scale = density.density

    /** 화면 전체를 덮는 질감 */
    val texture: Brush? = when (theme.style.texture) {
        Texture.MESH -> tile(px(3f, 2)) { size, paint ->
            paint.color = Color(0f, 0f, 0f, .6f).toArgb()
            drawCircle(size / 2f, size / 2f, .55f * scale, paint)
        }
        Texture.PIXELS -> tile(px(3f, 2)) { size, paint ->
            paint.color = Color(15, 56, 15, 33).toArgb()
            val line = px(1f).toFloat()
            drawRect(0f, 0f, size.toFloat(), line, paint)
            drawRect(0f, line, line, size.toFloat(), paint)
        }
        Texture.NONE -> null
    }

    /** 회색 대신 쓰는 점 무늬. [ditherPitch] 는 점 사이 간격(px)이다. */
    val ditherPitch = px(4f, 2)
    val ditherInk: Brush? = if (theme.style.dither) dots(theme.colors.ink) else null
    val ditherLit: Brush? = if (theme.style.dither) dots(theme.colors.litInk) else null

    /** 베벨 키가 켜졌을 때의 바둑판 면 */
    val checker: Brush? = if (theme.style.depth == Depth.BEVEL) {
        val cell = px(1f)
        tile(cell * 2) { size, paint ->
            paint.color = theme.colors.key.toArgb()
            drawRect(0f, 0f, size.toFloat(), size.toFloat(), paint)
            paint.color = Color.White.toArgb()
            drawRect(cell.toFloat(), 0f, size.toFloat(), cell.toFloat(), paint)
            drawRect(0f, cell.toFloat(), cell.toFloat(), size.toFloat(), paint)
        }
    } else {
        null
    }

    private fun px(dp: Float, min: Int = 1) = max(min, (dp * scale).roundToInt())

    private fun dots(color: Color) = tile(ditherPitch) { size, paint ->
        paint.color = color.toArgb()
        drawCircle(size / 2f, size / 2f, .8f * scale, paint)
    }

    private fun tile(size: Int, draw: android.graphics.Canvas.(Int, Paint) -> Unit): Brush {
        val bitmap = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        android.graphics.Canvas(bitmap).draw(size, Paint(Paint.ANTI_ALIAS_FLAG))
        return ShaderBrush(ImageShader(bitmap.asImageBitmap(), TileMode.Repeated, TileMode.Repeated))
    }
}

/**
 * 키의 면. 입체 방식과 켜짐 방식에 따라 그린다. 눌렸을 때의 움직임도 여기서 정한다.
 * [press] 는 누름의 진행(0~1)이다. 그리기 단계에서 읽어서 움직이는 동안 다시 구성하지 않는다.
 * 튀어나온 키는 내려가고, 그림자가 있는 키는 그림자 자리로 밀려 들어가고, 평평한 키는 조금 작아지며 흐려진다.
 * 베벨 키는 오래된 PC 단추처럼 눌린 순간 바로 뒤집힌다.
 */
internal fun Modifier.keyFace(theme: Theme, patterns: Patterns, face: Color, on: Boolean, press: () -> Float): Modifier {
    val c = theme.colors
    val s = theme.style
    return graphicsLayer {
        val p = press()
        when (s.depth) {
            Depth.RAISED -> translationY = 2.dp.toPx() * p
            Depth.OFFSET -> {
                translationX = 4.dp.toPx() * p
                translationY = 4.dp.toPx() * p
            }
            Depth.FLAT -> {
                alpha = 1f - .3f * p
                scaleX = 1f - .03f * p
                scaleY = 1f - .03f * p
            }
            Depth.BEVEL -> Unit
        }
    }.drawBehind {
        val p = press()
        val radius = theme.shape.keyRadius.dp.toPx()
        val border = theme.shape.border.dp.toPx()
        val litFill = on && s.lit == Lit.FILL
        if (on && s.glow == Glow.ALL && c.glow != null) glow(c.glow, 10.dp.toPx(), radius)
        when (s.depth) {
            Depth.RAISED -> {
                // 면이 내려가는 만큼 아래 테두리가 가려진다
                if (p < 1f) roundRect(if (litFill) c.litEdge ?: c.edge else c.edge, radius, Offset(0f, 2.dp.toPx() * (1f - p)))
                roundRect(face, radius)
            }
            Depth.FLAT -> {
                roundRect(face, radius)
                frame(if (litFill) c.lit else c.edge, border, radius)
            }
            Depth.OFFSET -> {
                // 면이 움직여도 그림자는 제자리에 남는다
                if (p < 1f) roundRect(c.edge, radius, Offset(4.dp.toPx() * (1f - p), 4.dp.toPx() * (1f - p)))
                roundRect(face, radius)
                frame(c.edge, border, radius)
            }
            Depth.BEVEL -> {
                if (on && patterns.checker != null) drawRect(patterns.checker) else drawRect(face)
                if (on || p > .5f) bevel(Color.Black, Color.White, c.edge, BevelLight, topLeftOnTop = true)
                else bevel(Color.White, Color.Black, BevelLight, c.edge, topLeftOnTop = false)
            }
        }
        if (on && s.lit == Lit.CAPTION) {
            // 키는 그대로 두고 안쪽 테두리에 불이 들어온다
            val ring = 2.dp.toPx()
            val inner = RoundRect(Rect(Offset.Zero, size).deflate(border), CornerRadius(max(0f, radius - border)))
            clipPath(Path().apply { addRoundRect(inner) }) {
                glow(c.lit.copy(alpha = .35f), 7.dp.toPx(), radius, stroke = 5.dp.toPx())
            }
            frame(c.lit, ring, max(0f, radius - border), inset = border)
        }
    }
}

/** 빈칸 */
internal fun Modifier.wellFace(theme: Theme, patterns: Patterns): Modifier = drawBehind {
    val c = theme.colors
    val radius = theme.shape.keyRadius.dp.toPx()
    roundRect(c.well, radius)
    patterns.ditherInk?.let { drawRoundRect(it, cornerRadius = CornerRadius(radius)) }
    when (theme.style.depth) {
        Depth.RAISED -> sunkenTop(Color(29, 33, 37, 46), 4.dp.toPx(), radius)
        Depth.OFFSET -> {
            val border = theme.shape.border.dp.toPx()
            frame(c.edge, border, radius, dash = PathEffect.dashPathEffect(floatArrayOf(border * 3, border * 2)))
        }
        Depth.BEVEL -> {
            val line = hairline()
            insetLines(Color(0f, 0f, 0f, .45f), topLeft = true, line)
            insetLines(Color(1f, 1f, 1f, .35f), topLeft = false, line)
        }
        Depth.FLAT -> Unit
    }
}

/** 미디어 표시창과 안내문의 면 */
internal fun Modifier.windowFace(theme: Theme): Modifier = drawBehind {
    val c = theme.colors
    val radius = theme.shape.windowRadius.dp.toPx()
    val border = theme.shape.border.dp.toPx()
    if (theme.style.depth == Depth.OFFSET) roundRect(c.edge, radius, Offset(4.dp.toPx(), 4.dp.toPx()))
    roundRect(c.glass, radius)
    when (theme.style.depth) {
        Depth.RAISED -> sunkenTop(Color(0f, 0f, 0f, .5f), 5.dp.toPx(), radius)
        Depth.FLAT, Depth.OFFSET -> frame(c.edge, border, radius)
        Depth.BEVEL -> bevel(c.edge, Color.White, Color.Black, BevelLight, topLeftOnTop = true)
    }
}

internal fun DrawScope.roundRect(color: Color, radius: Float, offset: Offset = Offset.Zero) =
    drawRoundRect(color, offset, size, CornerRadius(radius))

/** 상자 안쪽에 두르는 테두리 */
internal fun DrawScope.frame(color: Color, width: Float, radius: Float, inset: Float = 0f, dash: PathEffect? = null) {
    if (width <= 0f) return
    val half = inset + width / 2
    drawRoundRect(
        color,
        Offset(half, half),
        Size(size.width - half * 2, size.height - half * 2),
        CornerRadius(max(0f, radius - width / 2)),
        Stroke(width, pathEffect = dash),
    )
}

/** 베벨: 위·왼쪽과 아래·오른쪽에 두 줄씩. 모서리에서 어느 쪽이 위에 오는지도 정한다. */
internal fun DrawScope.bevel(outerTopLeft: Color, outerBottomRight: Color, innerTopLeft: Color, innerBottomRight: Color, topLeftOnTop: Boolean) {
    val line = hairline()
    if (topLeftOnTop) {
        insetLines(innerBottomRight, topLeft = false, line * 2)
        insetLines(innerTopLeft, topLeft = true, line * 2)
        insetLines(outerBottomRight, topLeft = false, line)
        insetLines(outerTopLeft, topLeft = true, line)
    } else {
        insetLines(innerTopLeft, topLeft = true, line * 2)
        insetLines(innerBottomRight, topLeft = false, line * 2)
        insetLines(outerTopLeft, topLeft = true, line)
        insetLines(outerBottomRight, topLeft = false, line)
    }
}

internal fun DrawScope.hairline(): Float = max(1f, 1.dp.toPx().roundToInt().toFloat())

private fun DrawScope.insetLines(color: Color, topLeft: Boolean, width: Float) {
    if (topLeft) {
        drawRect(color, size = Size(size.width, width))
        drawRect(color, size = Size(width, size.height))
    } else {
        drawRect(color, Offset(0f, size.height - width), Size(size.width, width))
        drawRect(color, Offset(size.width - width, 0f), Size(width, size.height))
    }
}

/** 위쪽 안에 드리운 그림자 */
private fun DrawScope.sunkenTop(color: Color, depth: Float, radius: Float) {
    clipPath(Path().apply { addRoundRect(RoundRect(Rect(Offset.Zero, size), CornerRadius(radius))) }) {
        drawRect(Brush.verticalGradient(listOf(color, Color.Transparent), endY = depth), size = Size(size.width, depth))
    }
}

/** 흐리게 번진 빛. [stroke] 가 있으면 테두리만 번진다. */
internal fun DrawScope.glow(color: Color, blur: Float, radius: Float, stroke: Float = 0f, topLeft: Offset = Offset.Zero, area: Size = size) {
    val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        this.color = color.toArgb()
        maskFilter = BlurMaskFilter(blur, BlurMaskFilter.Blur.NORMAL)
        if (stroke > 0f) {
            style = Paint.Style.STROKE
            strokeWidth = stroke
        }
    }
    drawIntoCanvas {
        it.nativeCanvas.drawRoundRect(topLeft.x, topLeft.y, topLeft.x + area.width, topLeft.y + area.height, radius, radius, paint)
    }
}
