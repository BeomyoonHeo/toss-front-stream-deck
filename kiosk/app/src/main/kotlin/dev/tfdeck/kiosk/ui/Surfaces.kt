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
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Canvas
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageShader
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.ShaderBrush
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.CanvasDrawScope
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.ui.theme.Accent
import dev.tfdeck.kiosk.ui.theme.Corners
import dev.tfdeck.kiosk.ui.theme.Depth
import dev.tfdeck.kiosk.ui.theme.Frame
import dev.tfdeck.kiosk.ui.theme.Glow
import dev.tfdeck.kiosk.ui.theme.Lit
import dev.tfdeck.kiosk.ui.theme.Texture
import dev.tfdeck.kiosk.ui.theme.Theme
import kotlin.math.ceil
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.random.Random

private val BevelLight = Color(0xFFDFDFDF)

/** 표시창 왼쪽 끝 막대의 너비 (colors.windowBar) */
internal val WindowBar = 24.dp

/** 반복해서 칠하는 무늬. 간격은 기기 픽셀의 정수배로 맞춘다. */
internal class Patterns(theme: Theme, density: Density) {
    private val scale = density.density

    /** 되풀이하는 질감. 판에 까는지 화면을 덮는지는 [Texture.underKeys] 가 정한다. */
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
        Texture.CRT -> tile(px(3f, 3)) { size, paint ->
            paint.color = Color(0f, 0f, 0f, .32f).toArgb()
            drawRect(0f, 0f, size.toFloat(), px(1f).toFloat(), paint)
        }
        Texture.GRAIN -> {
            val side = 128
            val random = Random(7)
            image(Bitmap.createBitmap(IntArray(side * side) { Color(0f, 0f, 0f, random.nextFloat() * .2f).toArgb() }, side, side, Bitmap.Config.ARGB_8888))
        }
        Texture.BRUSHED -> {
            // 가로로 긴 결. 줄마다 밝기와 길이를 조금씩 다르게 한다.
            val (width, height) = 512 to 128
            val random = Random(11)
            val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            val canvas = android.graphics.Canvas(bitmap)
            val paint = Paint()
            for (y in 0 until height) {
                val light = random.nextBoolean()
                var x = 0
                while (x < width) {
                    val length = 30 + random.nextInt(160)
                    val strength = random.nextFloat()
                    paint.color = (if (light) Color(1f, 1f, 1f, strength * .3f) else Color(0f, 0f, 0f, strength * .07f)).toArgb()
                    canvas.drawRect(x.toFloat(), y.toFloat(), (x + length).toFloat(), y + 1f, paint)
                    x += length
                }
            }
            image(bitmap)
        }
        Texture.GRID -> {
            val minor = px(10f)
            tile(minor * 5) { size, paint ->
                val line = px(1f).toFloat()
                paint.color = Color(1f, 1f, 1f, .07f).toArgb()
                for (i in 1 until 5) {
                    drawRect(i * minor.toFloat(), 0f, i * minor + line, size.toFloat(), paint)
                    drawRect(0f, i * minor.toFloat(), size.toFloat(), i * minor + line, paint)
                }
                paint.color = Color(1f, 1f, 1f, .2f).toArgb()
                drawRect(0f, 0f, line, size.toFloat(), paint)
                drawRect(line, 0f, size.toFloat(), line, paint)
            }
        }
        Texture.PINSTRIPE -> tile(px(2f) * 2) { size, paint ->
            paint.color = Color(1f, 1f, 1f, .55f).toArgb()
            drawRect(0f, 0f, size.toFloat(), size / 2f, paint)
        }
        Texture.NONE, Texture.HORIZON -> null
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
        return image(bitmap)
    }

    private fun image(bitmap: Bitmap): Brush = ShaderBrush(ImageShader(bitmap.asImageBitmap(), TileMode.Repeated, TileMode.Repeated))
}

/**
 * 판을 한 번 그림으로 만들어 두고 붙인다. 화면은 곡 진행 막대나 컴퓨터 상태 때문에 쉬지 않고 다시 그려지는데,
 * 그라데이션·질감·지평선을 매번 칠하면 1.5세대에서 끊긴다.
 */
internal fun Modifier.cachedPlate(theme: Theme, patterns: Patterns): Modifier = drawWithCache {
    val image = ImageBitmap(max(1, size.width.roundToInt()), max(1, size.height.roundToInt()))
    CanvasDrawScope().draw(this, layoutDirection, Canvas(image), size) { plate(theme, patterns) }
    onDrawBehind { drawImage(image) }
}

/** 판: 바탕색(또는 그라데이션)과 판에 까는 질감 */
internal fun DrawScope.plate(theme: Theme, patterns: Patterns) {
    val c = theme.colors
    c.plateGradient?.let { drawRect(Brush.verticalGradient(it)) } ?: drawRect(c.plate)
    val texture = theme.style.texture
    if (!texture.underKeys) return
    patterns.texture?.let { drawRect(it) }
    if (texture == Texture.HORIZON) horizon(theme)
}

/** 화면 전체를 덮는 질감 */
internal fun DrawScope.screenTexture(theme: Theme, patterns: Patterns) {
    val texture = theme.style.texture
    if (texture.underKeys) return
    patterns.texture?.let { drawRect(it) }
    if (texture == Texture.CRT) {
        // 둥근 화면처럼 가장자리를 어둡게. 화면 비율대로 늘린 원이다.
        scale(1f, size.height / size.width, center) {
            drawRect(
                Brush.radialGradient(0f to Color.Transparent, .65f to Color.Transparent, 1f to Color(0f, 0f, 0f, .6f), center = center, radius = size.width / 2 * 1.3f),
                Offset(0f, center.y - size.width / 2 * 1.3f),
                Size(size.width, size.width * 1.3f),
            )
        }
    }
}

/** 지는 해와 지평선 격자. 해는 progress 에서 lit 으로, 격자는 edge 로 칠한다. */
private fun DrawScope.horizon(theme: Theme) {
    val c = theme.colors
    val line = size.height * .74f
    val r = size.width * .24f
    val sun = Offset(center.x, line - r * .7f)
    glow(c.lit.copy(alpha = .45f), 36.dp.toPx(), r, topLeft = sun - Offset(r, r), area = Size(r * 2, r * 2))
    clipRect(bottom = line) {
        drawIntoCanvas { it.saveLayer(Rect(Offset.Zero, size), androidx.compose.ui.graphics.Paint()) }
        drawCircle(Brush.verticalGradient(listOf(c.progress, c.lit), startY = sun.y - r, endY = sun.y + r), r, sun)
        // 아래로 갈수록 굵어지는 틈
        for (i in 0 until 3) {
            val top = sun.y + r * (.04f + i * .24f)
            drawRect(Color.Black, Offset(sun.x - r, top), Size(r * 2, r * (.08f + i * .02f)), blendMode = BlendMode.DstOut)
        }
        drawIntoCanvas { it.restore() }
    }
    drawRect(c.plate, Offset(0f, line), Size(size.width, size.height - line))
    val stroke = 1.5.dp.toPx()
    val grid = c.edge.copy(alpha = .85f)
    val depth = size.height - line
    for (i in 1..8) {
        val y = line + depth * (i / 8f) * (i / 8f)
        drawLine(grid, Offset(0f, y), Offset(size.width, y), stroke)
    }
    val spacing = size.width / 6
    for (k in -6..6) drawLine(grid, Offset(center.x + k * spacing * .12f, line), Offset(center.x + k * spacing * 1.4f, size.height), stroke)
    drawRect(Brush.verticalGradient(listOf(c.lit.copy(alpha = .45f), Color.Transparent), startY = line, endY = line + depth * .3f), Offset(0f, line), Size(size.width, depth * .3f))
}

/**
 * 키의 면. 입체 방식과 켜짐 방식에 따라 그린다. 눌렸을 때의 움직임도 여기서 정한다.
 * [press] 는 누름의 진행(0~1)이다. 그리기 단계에서 읽어서 움직이는 동안 다시 구성하지 않는다.
 * 튀어나온 키는 내려가고, 그림자가 있는 키는 그림자 자리로 밀려 들어가고, 평평한 키와 젤 키는 조금 작아지며 흐려진다.
 * 베벨 키는 오래된 PC 단추처럼 눌린 순간 바로 뒤집힌다.
 * [index] 는 키마다 돌려 쓰는 색(edgePalette, accentPalette)을 고르는 데 쓰고, [decorated] 인 키에만 장식을 그린다.
 */
internal fun Modifier.keyFace(theme: Theme, patterns: Patterns, face: Color, on: Boolean, index: Int = 0, decorated: Boolean = false, press: () -> Float): Modifier {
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
            Depth.FLAT, Depth.GLOSS -> {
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
        val left = theme.shape.corners == Corners.LEFT
        val litFill = on && s.lit == Lit.FILL
        val edge = c.edgePalette?.let { it[index % it.size] } ?: c.edge
        if (on && s.glow == Glow.ALL && c.glow != null) glow(c.glow, 10.dp.toPx(), radius)
        when (s.depth) {
            Depth.RAISED -> {
                // 면이 내려가는 만큼 아래 테두리가 가려진다
                if (p < 1f) roundRect(if (litFill) c.litEdge ?: edge else edge, radius, Offset(0f, 2.dp.toPx() * (1f - p)), left)
                roundRect(face, radius, left = left)
            }
            Depth.FLAT -> {
                val line = if (litFill) face else edge
                if (s.frame == Frame.NEON) glow(line, 8.dp.toPx(), radius, stroke = 3.dp.toPx())
                roundRect(face, radius, left = left)
                val dashed = s.frame == Frame.TICKS && !litFill
                frame(line, border, radius, dash = if (dashed) PathEffect.dashPathEffect(floatArrayOf(4.dp.toPx(), 3.dp.toPx())) else null, left = left)
            }
            Depth.OFFSET -> {
                // 면이 움직여도 그림자는 제자리에 남는다
                if (p < 1f) roundRect(edge, radius, Offset(4.dp.toPx() * (1f - p), 4.dp.toPx() * (1f - p)), left)
                roundRect(face, radius, left = left)
                frame(edge, border, radius, left = left)
            }
            Depth.BEVEL -> {
                if (on && patterns.checker != null) drawRect(patterns.checker) else drawRect(face)
                if (on || p > .5f) bevel(Color.Black, Color.White, edge, BevelLight, topLeftOnTop = true)
                else bevel(Color.White, Color.Black, BevelLight, edge, topLeftOnTop = false)
            }
            Depth.GLOSS -> gloss(face, (if (litFill) c.litBottom else c.keyBottom) ?: face, if (litFill) c.litEdge ?: edge else edge, border, radius, litFill, p)
        }
        when (s.frame) {
            Frame.TICKS -> ticks(c.ink)
            Frame.DOUBLE -> {
                val gap = 1.5.dp.toPx()
                frame(if (litFill) c.litInk else c.ink, gap, max(0f, radius - border - gap), inset = border + gap, left = left)
            }
            Frame.NONE, Frame.NEON -> Unit
        }
        if (decorated) accent(theme, index)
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

/** 젤 키: 위아래로 칠하고, 아래에서 올라오는 반사광과 위쪽 광택을 얹는다. 누르는 만큼 그림자가 옅어진다. */
private fun DrawScope.gloss(top: Color, bottom: Color, edge: Color, border: Float, radius: Float, lit: Boolean, press: Float) {
    val corner = CornerRadius(radius)
    if (press < 1f) drawRoundRect(Color(0f, 0f, 0f, .22f * (1f - press)), Offset(0f, 1.5.dp.toPx()), size, corner)
    drawRoundRect(Brush.verticalGradient(listOf(top, bottom)), size = size, cornerRadius = corner)
    drawRoundRect(Brush.verticalGradient(listOf(Color.Transparent, Color.White.copy(alpha = .45f)), startY = size.height * .55f, endY = size.height), size = size, cornerRadius = corner)
    frame(edge, border, radius)
    val side = size.width * .07f
    val from = 3.dp.toPx()
    val to = size.height * .48f
    val r = CornerRadius(max(0f, radius - from))
    val curve = CornerRadius(size.width * .4f, 14.dp.toPx())
    val shine = RoundRect(Rect(side, from, size.width - side, to), topLeft = r, topRight = r, bottomRight = curve, bottomLeft = curve)
    drawPath(
        Path().apply { addRoundRect(shine) },
        Brush.verticalGradient(listOf(Color.White.copy(alpha = .95f), Color.White.copy(alpha = if (lit) .12f else .25f)), startY = from, endY = to),
    )
}

/** 상자 바깥 네 모서리의 재단 표시 */
private fun DrawScope.ticks(color: Color) {
    val out = 5.dp.toPx()
    val length = 11.dp.toPx()
    val width = 1.5.dp.toPx()
    val (l, t, r, b) = listOf(-out, -out, size.width + out, size.height + out)
    drawRect(color, Offset(l, t), Size(length, width))
    drawRect(color, Offset(l, t), Size(width, length))
    drawRect(color, Offset(r - length, t), Size(length, width))
    drawRect(color, Offset(r - width, t), Size(width, length))
    drawRect(color, Offset(l, b - width), Size(length, width))
    drawRect(color, Offset(l, b - length), Size(width, length))
    drawRect(color, Offset(r - length, b - width), Size(length, width))
    drawRect(color, Offset(r - width, b - length), Size(width, length))
}

/** 키 장식: 색 점이나 머리 띠. 배지는 아이콘과 함께 Keys.kt 에서 그린다. */
private fun DrawScope.accent(theme: Theme, index: Int) {
    val c = theme.colors
    when (theme.style.accent) {
        Accent.DOT -> {
            val color = c.accentPalette?.let { it[index % it.size] } ?: return
            val r = 5.dp.toPx()
            val at = Offset(size.width - 15.dp.toPx(), 15.dp.toPx())
            drawCircle(color, r, at)
            // 흰 점은 테두리를 둘러야 보인다
            if (color.luminance() > .9f) drawCircle(c.edge, r - hairline() / 2, at, style = Stroke(hairline()))
        }
        Accent.BAND -> {
            val stripes = c.band ?: return
            val inset = 6.dp.toPx()
            val height = max(1f, (9.dp.toPx() / stripes.size).roundToInt().toFloat())
            stripes.forEachIndexed { i, color -> drawRect(color, Offset(inset, inset + i * height), Size(size.width - inset * 2, height)) }
        }
        Accent.NONE, Accent.BADGE -> Unit
    }
}

/** 빈칸 */
internal fun Modifier.wellFace(theme: Theme, patterns: Patterns): Modifier = drawBehind {
    val c = theme.colors
    val radius = theme.shape.keyRadius.dp.toPx()
    roundRect(c.well, radius, left = theme.shape.corners == Corners.LEFT)
    patterns.ditherInk?.let { drawRoundRect(it, cornerRadius = CornerRadius(radius)) }
    when (theme.style.depth) {
        Depth.RAISED, Depth.GLOSS -> sunkenTop(Color(29, 33, 37, 46), 4.dp.toPx(), radius)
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

/** 미디어 표시창과 안내문의 면. 테두리 색을 키마다 돌려 쓰는 테마는 마지막 색을 쓴다. */
internal fun Modifier.windowFace(theme: Theme): Modifier = drawBehind {
    val c = theme.colors
    val s = theme.style
    val radius = theme.shape.windowRadius.dp.toPx()
    val border = theme.shape.border.dp.toPx()
    val edge = c.edgePalette?.last() ?: c.edge
    if (s.depth == Depth.OFFSET) roundRect(c.edge, radius, Offset(4.dp.toPx(), 4.dp.toPx()))
    if (s.frame == Frame.NEON) glow(edge, 8.dp.toPx(), radius, stroke = 3.dp.toPx())
    roundRect(c.glass, radius)
    when (s.depth) {
        Depth.RAISED -> sunkenTop(Color(0f, 0f, 0f, .5f), 5.dp.toPx(), radius)
        Depth.FLAT, Depth.OFFSET -> frame(edge, border, radius)
        Depth.BEVEL -> bevel(c.edge, Color.White, Color.Black, BevelLight, topLeftOnTop = true)
        Depth.GLOSS -> {
            sunkenTop(Color(0f, 0f, 0f, .25f), 4.dp.toPx(), radius)
            frame(c.edge, border, radius)
        }
    }
    when (s.frame) {
        Frame.TICKS -> ticks(c.ink)
        Frame.DOUBLE -> {
            val gap = 1.5.dp.toPx()
            frame(c.glassInk, gap, max(0f, radius - border - gap), inset = border + gap)
        }
        Frame.NONE, Frame.NEON -> Unit
    }
    c.windowBar?.let { bar ->
        val width = WindowBar.toPx()
        drawPath(Path().apply { addRoundRect(RoundRect(Rect(0f, 0f, width, size.height), topLeft = CornerRadius(width), bottomLeft = CornerRadius(width))) }, bar)
    }
}

/** [left] 면 왼쪽만 [radius] 로 둥글고 오른쪽은 거의 각지다 (Corners.LEFT) */
internal fun DrawScope.roundRect(color: Color, radius: Float, offset: Offset = Offset.Zero, left: Boolean = false) {
    if (left) drawPath(Path().apply { addRoundRect(oneSided(Rect(offset, size), radius)) }, color)
    else drawRoundRect(color, offset, size, CornerRadius(radius))
}

/** 상자 안쪽에 두르는 테두리 */
internal fun DrawScope.frame(color: Color, width: Float, radius: Float, inset: Float = 0f, dash: PathEffect? = null, left: Boolean = false) {
    if (width <= 0f) return
    val half = inset + width / 2
    val area = Rect(Offset(half, half), Size(size.width - half * 2, size.height - half * 2))
    val r = max(0f, radius - width / 2)
    if (left) drawPath(Path().apply { addRoundRect(oneSided(area, r)) }, color, style = Stroke(width, pathEffect = dash))
    else drawRoundRect(color, area.topLeft, area.size, CornerRadius(r), Stroke(width, pathEffect = dash))
}

private fun DrawScope.oneSided(rect: Rect, radius: Float): RoundRect {
    val big = CornerRadius(radius)
    val small = CornerRadius(min(radius, 4.dp.toPx()))
    return RoundRect(rect, topLeft = big, topRight = small, bottomRight = small, bottomLeft = big)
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
    val shape = GlowShape(color.toArgb(), blur, radius, stroke, area.width.roundToInt(), area.height.roundToInt())
    if (shape.width <= 0 || shape.height <= 0) return
    // 흐림이 번지는 만큼 둘레를 남긴다
    val margin = ceil(blur * 2 + stroke).toInt()
    val bitmap = glows.getOrPut(shape) {
        val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.color = shape.color
            maskFilter = BlurMaskFilter(blur, BlurMaskFilter.Blur.NORMAL)
            if (stroke > 0f) {
                style = Paint.Style.STROKE
                strokeWidth = stroke
            }
        }
        Bitmap.createBitmap(shape.width + margin * 2, shape.height + margin * 2, Bitmap.Config.ARGB_8888).also {
            val end = margin.toFloat()
            android.graphics.Canvas(it).drawRoundRect(end, end, end + shape.width, end + shape.height, radius, radius, paint)
        }
    }
    drawIntoCanvas { it.nativeCanvas.drawBitmap(bitmap, topLeft.x - margin, topLeft.y - margin, glowPaint) }
}

/**
 * 번진 빛은 모양마다 한 번만 흐려 그림으로 둔다. 흐리기는 비싸서, 화면을 다시 그릴 때마다 흐리면
 * 1.5세대에서 끊긴다(신스웨이브는 키마다 네온 테두리가 있다).
 */
private data class GlowShape(val color: Int, val blur: Float, val radius: Float, val stroke: Float, val width: Int, val height: Int)

private val glows = object : LinkedHashMap<GlowShape, Bitmap>(16, .75f, true) {
    override fun removeEldestEntry(eldest: MutableMap.MutableEntry<GlowShape, Bitmap>) = size > 32
}

private val glowPaint = Paint(Paint.FILTER_BITMAP_FLAG)
