package dev.tfdeck.kiosk.ui

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.BlurMaskFilter
import android.graphics.Paint
import android.util.LruCache
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.graphics.asAndroidPath
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Assets
import dev.tfdeck.kiosk.ui.theme.IconMode
import dev.tfdeck.kiosk.ui.theme.IconStyle
import dev.tfdeck.kiosk.ui.theme.Theme
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlin.math.roundToInt

private const val MAX_SIDE = 512

/** 캐시의 이미지를 테마에 맞게 바꿔서 내준다. */
class IconStore(private val assets: Assets) {
    private val cache = LruCache<String, ImageBitmap>(96)

    /** [tint] 아이콘은 불투명도만 쓰므로 원본 그대로다. 나머지는 테마의 아이콘 처리를 따른다. */
    internal suspend fun load(hash: String, theme: Theme, tint: Boolean): ImageBitmap? {
        val original = tint || theme.icons.mode == IconMode.ORIGINAL
        val key = key(hash, theme, tint)
        cache[key]?.let { return it }
        return withContext(Dispatchers.Default) {
            val source = assets[hash]?.let(::decode) ?: return@withContext null
            (if (original) source else recolor(source, theme.icons)).asImageBitmap().also { cache.put(key, it) }
        }
    }

    /** 이미 읽어 둔 그림. 새로 그려지는 아이콘이 첫 프레임부터 보이게 한다. */
    internal fun cached(hash: String, theme: Theme, tint: Boolean): ImageBitmap? = cache[key(hash, theme, tint)]

    private fun key(hash: String, theme: Theme, tint: Boolean) = if (tint || theme.icons.mode == IconMode.ORIGINAL) hash else "$hash@${theme.id}"

    /** 큰 그림은 줄여서 읽는다. */
    private fun decode(bytes: ByteArray): Bitmap? {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
        val options = BitmapFactory.Options()
        options.inSampleSize = 1
        while (maxOf(bounds.outWidth, bounds.outHeight) / options.inSampleSize > MAX_SIDE) options.inSampleSize *= 2
        return BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
    }

    private fun recolor(source: Bitmap, style: IconStyle): Bitmap {
        val byLuma = IntArray(256) { style.colorFor(it / 255f).toArgb() and 0xFFFFFF }
        val pixels = IntArray(source.width * source.height)
        source.getPixels(pixels, 0, source.width, 0, 0, source.width, source.height)
        for (i in pixels.indices) {
            val p = pixels[i]
            val luma = (299 * (p shr 16 and 0xFF) + 587 * (p shr 8 and 0xFF) + 114 * (p and 0xFF)) / 1000
            pixels[i] = (p and 0xFF000000.toInt()) or byLuma[luma]
        }
        return Bitmap.createBitmap(pixels, source.width, source.height, Bitmap.Config.ARGB_8888)
    }
}

/**
 * 캐시의 그림 하나. 아직 도착하지 않았으면 자리만 차지한다.
 * [revision] 이 바뀌면 다시 찾아본다.
 */
@Composable
internal fun DeckIcon(hash: String, tint: Boolean, size: Dp, ink: Color, glow: Color?, revision: Int, modifier: Modifier = Modifier) {
    val theme = LocalTheme.current
    val icons = LocalIcons.current
    val image by produceState(icons.cached(hash, theme, tint), hash, theme.id, tint, revision) { value = icons.load(hash, theme, tint) }
    val sizePx = with(LocalDensity.current) { size.toPx().roundToInt() }
    val blurPx = with(LocalDensity.current) { 3.dp.toPx() }
    val current = image
    val halo = remember(current, sizePx, glow != null && tint) {
        if (current == null || glow == null || !tint) return@remember null
        val offset = IntArray(2)
        val scaled = Bitmap.createScaledBitmap(current.asAndroidBitmap(), sizePx, sizePx, true)
        scaled.extractAlpha(Paint().apply { maskFilter = BlurMaskFilter(blurPx, BlurMaskFilter.Blur.NORMAL) }, offset) to offset
    }
    Box(
        modifier.size(size).drawBehind {
            if (halo == null || glow == null) return@drawBehind
            val paint = Paint().apply { color = glow.toArgb() }
            drawIntoCanvas { it.nativeCanvas.drawBitmap(halo.first, halo.second[0].toFloat(), halo.second[1].toFloat(), paint) }
        },
    ) {
        if (current != null) {
            Image(
                bitmap = current,
                contentDescription = null,
                modifier = Modifier.fillMaxSize(),
                colorFilter = if (tint) ColorFilter.tint(ink) else null,
                filterQuality = if (theme.style.pixelFont) FilterQuality.None else FilterQuality.Medium,
            )
        }
    }
}

/** 재생 키의 그림. 24×24 칸에 그린 것이다. */
internal enum class TransportGlyph(build: Path.() -> Unit) {
    PREVIOUS({
        bar(5f, 6f, 2.4f, 12f, 1f)
        svg("M19 6.6v10.8a.8.8 0 0 1-1.2.7l-8.4-5.4a.8.8 0 0 1 0-1.4l8.4-5.4a.8.8 0 0 1 1.2.7z")
    }),
    PLAY({
        svg("M8 5.6v12.8a.8.8 0 0 0 1.2.7l9.6-6.4a.8.8 0 0 0 0-1.4L9.2 4.9a.8.8 0 0 0-1.2.7z")
    }),
    PAUSE({
        bar(6.5f, 5.5f, 4f, 13f, 1.2f)
        bar(13.5f, 5.5f, 4f, 13f, 1.2f)
    }),
    NEXT({
        bar(16.6f, 6f, 2.4f, 12f, 1f)
        svg("M5 6.6v10.8a.8.8 0 0 0 1.2.7l8.4-5.4a.8.8 0 0 0 0-1.4L6.2 5.9a.8.8 0 0 0-1.2.7z")
    });

    val path: Path = Path().apply(build)
}

private fun Path.bar(x: Float, y: Float, width: Float, height: Float, radius: Float) =
    addRoundRect(RoundRect(x, y, x + width, y + height, CornerRadius(radius)))

private fun Path.svg(data: String) = addPath(PathParser().parsePathString(data).toPath())

@Composable
internal fun TransportIcon(glyph: TransportGlyph, ink: Color, glow: Color?, size: Dp = 26.dp) {
    Canvas(Modifier.size(size)) {
        scale(this.size.width / 24f, pivot = Offset.Zero) {
            if (glow != null) {
                val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                    color = glow.toArgb()
                    maskFilter = BlurMaskFilter(1.4f, BlurMaskFilter.Blur.NORMAL)
                }
                drawIntoCanvas { it.nativeCanvas.drawPath(glyph.path.asAndroidPath(), paint) }
            }
            drawPath(glyph.path, ink)
        }
    }
}
