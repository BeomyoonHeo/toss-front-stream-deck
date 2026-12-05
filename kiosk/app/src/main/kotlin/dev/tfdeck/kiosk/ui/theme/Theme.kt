@file:UseSerializers(ColorText::class)

package dev.tfdeck.kiosk.ui.theme

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import kotlinx.serialization.KSerializer
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.UseSerializers
import kotlinx.serialization.descriptors.PrimitiveKind
import kotlinx.serialization.descriptors.PrimitiveSerialDescriptor
import kotlinx.serialization.encoding.Decoder
import kotlinx.serialization.encoding.Encoder
import kotlinx.serialization.json.Json
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

/**
 * 테마는 값 묶음이다 (assets/themes.json). 테마마다 따로 짠 그리기 코드는 없다.
 * 길이의 단위는 dp 다. 키의 위치와 크기, 눌리는 영역은 테마가 바꾸지 못한다.
 */
@Serializable
data class Theme(
    val id: String,
    val name: String,
    val colors: Colors,
    val shape: Shape,
    val style: Style,
    val icons: IconStyle,
    val fonts: Fonts,
)

@Serializable
data class Colors(
    val plate: Color,
    val legend: Color,
    val key: Color,
    /** 있으면 키마다 차례로 돌려 쓴다 */
    val keyPalette: List<Color>? = null,
    val edge: Color,
    val ink: Color,
    val well: Color,
    val lit: Color,
    val litInk: Color,
    val litEdge: Color? = null,
    val levelFill: Color,
    val track: Color,
    /** 칸 막대의 끝 세 칸 */
    val peak: Color? = null,
    val glass: Color,
    val glassInk: Color,
    val glassInk2: Color,
    val progress: Color,
    val glow: Color? = null,
)

@Serializable
data class Shape(val keyRadius: Float, val windowRadius: Float, val border: Float)

@Serializable
data class Style(
    val depth: Depth,
    val lit: Lit,
    val level: Level,
    val glow: Glow,
    val glowRadius: Float = 0f,
    val texture: Texture,
    val ghostDigits: Boolean,
    val dither: Boolean,
    val pixelFont: Boolean,
)

/** 입체 방식 */
@Serializable
enum class Depth {
    @SerialName("raised") RAISED,
    @SerialName("flat") FLAT,
    @SerialName("offset") OFFSET,
    @SerialName("bevel") BEVEL,
}

/** 켜짐 방식: 키 전체를 채우거나, 글자에만 불을 켠다 */
@Serializable
enum class Lit {
    @SerialName("fill") FILL,
    @SerialName("caption") CAPTION,
}

@Serializable
enum class Level {
    @SerialName("bar") BAR,
    @SerialName("segments") SEGMENTS,
}

@Serializable
enum class Glow {
    @SerialName("none") NONE,
    @SerialName("lit") LIT,
    @SerialName("all") ALL,
}

@Serializable
enum class Texture {
    @SerialName("none") NONE,
    @SerialName("mesh") MESH,
    @SerialName("pixels") PIXELS,
}

@Serializable
enum class IconMode {
    @SerialName("original") ORIGINAL,
    @SerialName("ramp") RAMP,
    @SerialName("threshold") THRESHOLD,
    @SerialName("steps") STEPS,
}

/** tint 가 없는 아이콘(앱 아이콘)을 어떻게 그릴지 */
@Serializable
data class IconStyle(
    val mode: IconMode,
    val dark: Color? = null,
    val light: Color? = null,
    val gamma: Float = 1f,
    val threshold: Float? = null,
    val colors: List<Color>? = null,
) {
    /** 밝기(0~1)만 남겨 테마 색으로 바꾼다 */
    fun colorFor(luma: Float): Color {
        val t = if (threshold != null) (if (luma > threshold) 1f else 0f) else luma.pow(gamma)
        return if (mode == IconMode.STEPS) colors!![min(colors.size - 1, (t * colors.size).toInt())] else lerp(dark!!, light!!, t)
    }
}

@Serializable
data class Fonts(val label: FontSpec, val number: FontSpec, val title: FontSpec, val small: FontSpec)

@Serializable
data class FontSpec(
    /** 앞 글꼴에 없는 글자는 뒤 글꼴로 그린다 */
    val families: List<String>,
    val weight: Int? = null,
    val size: Float,
    /** em */
    val tracking: Float = 0f,
    /** 미디어 패널이 떠서 키가 낮아졌을 때의 숫자 크기 */
    val sizeCompact: Float? = null,
    val unitSize: Float? = null,
    val unitScale: Float? = null,
)

@Serializable
private class ThemeFile(val themes: List<Theme>)

fun parseThemes(json: String): List<Theme> =
    Json { ignoreUnknownKeys = true }.decodeFromString(ThemeFile.serializer(), json).themes

internal object ColorText : KSerializer<Color> {
    private val rgba = Regex("""rgba\((\d+),\s*(\d+),\s*(\d+),\s*([\d.]+)\)""")

    override val descriptor = PrimitiveSerialDescriptor("Color", PrimitiveKind.STRING)

    override fun deserialize(decoder: Decoder): Color {
        val text = decoder.decodeString()
        if (text == "transparent") return Color.Transparent
        if (text.length == 7 && text[0] == '#') return Color(0xFF000000 or text.substring(1).toLong(16))
        val (r, g, b, a) = rgba.matchEntire(text)?.destructured ?: throw SerializationException("색을 읽을 수 없다: $text")
        return Color(r.toInt(), g.toInt(), b.toInt(), (a.toFloat() * 255).roundToInt())
    }

    override fun serialize(encoder: Encoder, value: Color) = throw SerializationException("테마는 읽기만 한다")
}
