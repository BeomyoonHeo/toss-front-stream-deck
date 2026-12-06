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
    /** 있으면 판을 위에서 아래로 이 색들로 칠한다 (plate 대신) */
    val plateGradient: List<Color>? = null,
    /** 광택 방식 키의 아래쪽 색. 위쪽은 key 와 lit 이다. */
    val keyBottom: Color? = null,
    val litBottom: Color? = null,
    /** 있으면 키마다 차례로 돌려 쓰는 테두리 색 */
    val edgePalette: List<Color>? = null,
    /** 키 장식(점, 배지)에 키마다 차례로 돌려 쓰는 색 */
    val accentPalette: List<Color>? = null,
    /** 키 머리 띠의 줄 색. 위에서 아래로. */
    val band: List<Color>? = null,
    /** 있으면 맨 윗줄을 이 색들의 막대로 그린다. 막대 위 글자는 ink 다. */
    val legendBar: List<Color>? = null,
    /** 있으면 표시창 왼쪽 끝에 이 색의 막대를 둔다 */
    val windowBar: Color? = null,
)

@Serializable
data class Shape(val keyRadius: Float, val windowRadius: Float, val border: Float, val corners: Corners = Corners.ALL)

/** 키 모서리. left 는 왼쪽만 keyRadius 로 둥글고 오른쪽은 거의 각지다. */
@Serializable
enum class Corners {
    @SerialName("all") ALL,
    @SerialName("left") LEFT,
}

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
    val frame: Frame = Frame.NONE,
    val accent: Accent = Accent.NONE,
    /** 켜지면 lit 대신 그 키의 accentPalette 색으로 채운다 */
    val litPalette: Boolean = false,
    val labelAlign: LabelAlign = LabelAlign.CENTER,
)

/** 입체 방식. gloss 는 위쪽이 반짝이는 젤 키로, keyBottom·litBottom 까지 위아래로 칠한다. */
@Serializable
enum class Depth {
    @SerialName("raised") RAISED,
    @SerialName("flat") FLAT,
    @SerialName("offset") OFFSET,
    @SerialName("bevel") BEVEL,
    @SerialName("gloss") GLOSS,
}

/**
 * 테두리에 더하는 것. ticks 는 점선 테두리와 바깥 모서리 재단 표시, double 은 안쪽에 글자색 선 하나 더,
 * neon 은 테두리 색이 번진 빛이다.
 */
@Serializable
enum class Frame {
    @SerialName("none") NONE,
    @SerialName("ticks") TICKS,
    @SerialName("double") DOUBLE,
    @SerialName("neon") NEON,
}

/** 키 장식. dot 은 오른쪽 위 색 점, badge 는 단색 아이콘을 감싼 색 동그라미, band 는 키 머리의 색 띠다. */
@Serializable
enum class Accent {
    @SerialName("none") NONE,
    @SerialName("dot") DOT,
    @SerialName("badge") BADGE,
    @SerialName("band") BAND,
}

/** 아이콘과 이름만 있는 키의 배치. end 는 아이콘을 왼쪽 위, 이름을 오른쪽 아래에 둔다. */
@Serializable
enum class LabelAlign {
    @SerialName("center") CENTER,
    @SerialName("end") END,
}

/** 켜짐 방식: 키 전체를 채우거나, 글자에만 불을 켠다 */
@Serializable
enum class Lit {
    @SerialName("fill") FILL,
    @SerialName("caption") CAPTION,
}

/** 막대 방식. bar 는 평면·그림자 방식에서 테두리를 두르고, round 는 늘 양끝이 둥근 막대다. */
@Serializable
enum class Level {
    @SerialName("bar") BAR,
    @SerialName("segments") SEGMENTS,
    @SerialName("round") ROUND,
}

@Serializable
enum class Glow {
    @SerialName("none") NONE,
    @SerialName("lit") LIT,
    @SerialName("all") ALL,
}

/**
 * 질감. [underKeys] 인 것은 판에만 깔리고, 나머지는 화면 전체를 덮는다.
 * horizon 은 해(progress→lit)와 지평선 격자(edge)를 판 아래쪽에 그린다.
 */
@Serializable
enum class Texture(val underKeys: Boolean = false) {
    @SerialName("none") NONE,
    @SerialName("mesh") MESH,
    @SerialName("pixels") PIXELS,
    /** 주사선과 어두운 가장자리 */
    @SerialName("crt") CRT,
    /** 종이 결 */
    @SerialName("grain") GRAIN,
    /** 헤어라인 금속 */
    @SerialName("brushed") BRUSHED(underKeys = true),
    /** 모눈 */
    @SerialName("grid") GRID(underKeys = true),
    /** 가는 가로 줄무늬 */
    @SerialName("pinstripe") PINSTRIPE(underKeys = true),
    @SerialName("horizon") HORIZON(underKeys = true),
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
