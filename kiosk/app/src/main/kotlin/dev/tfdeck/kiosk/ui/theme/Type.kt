package dev.tfdeck.kiosk.ui.theme

import android.content.res.Resources
import android.graphics.Typeface
import android.graphics.fonts.Font
import android.graphics.fonts.FontStyle
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.text.PlatformTextStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontSynthesis
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.LineHeightStyle
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.em
import dev.tfdeck.kiosk.R
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.math.sqrt

/** [grid] 는 픽셀 글꼴의 한 글자 칸(px)이다. 글자 크기가 이 값의 정수배여야 선명하다. */
private class FontFile(val resource: Int, val grid: Int = 0)

private val fontFiles = mapOf(
    ("Orbit" to 400) to FontFile(R.font.orbit_regular),
    ("DSEG7-Classic" to 700) to FontFile(R.font.dseg7_classic_bold),
    ("B612" to 700) to FontFile(R.font.b612_bold),
    ("B612 Mono" to 700) to FontFile(R.font.b612_mono_bold),
    ("Gothic A1" to 700) to FontFile(R.font.gothic_a1_bold),
    ("Gothic A1" to 800) to FontFile(R.font.gothic_a1_extrabold),
    ("Gowun Batang" to 700) to FontFile(R.font.gowun_batang_bold),
    ("Archivo Black" to 400) to FontFile(R.font.archivo_black_regular),
    ("Galmuri14" to 400) to FontFile(R.font.galmuri14, grid = 15),
    ("Galmuri11" to 400) to FontFile(R.font.galmuri11, grid = 12),
    ("Galmuri11" to 700) to FontFile(R.font.galmuri11_bold, grid = 12),
    ("IBM Plex Sans KR" to 500) to FontFile(R.font.ibm_plex_sans_kr_medium),
    ("IBM Plex Sans KR" to 600) to FontFile(R.font.ibm_plex_sans_kr_semibold),
    ("IBM Plex Sans Condensed" to 600) to FontFile(R.font.ibm_plex_sans_condensed_semibold),
    ("Nanum Gothic Coding" to 400) to FontFile(R.font.nanum_gothic_coding_regular),
    ("Nanum Gothic Coding" to 700) to FontFile(R.font.nanum_gothic_coding_bold),
    ("VT323" to 400) to FontFile(R.font.vt323_regular),
    ("Michroma" to 400) to FontFile(R.font.michroma_regular),
    ("Antonio" to 700) to FontFile(R.font.antonio_bold),
    ("Do Hyeon" to 400) to FontFile(R.font.do_hyeon_regular),
    ("Space Mono" to 700) to FontFile(R.font.space_mono_bold),
    ("Share Tech Mono" to 400) to FontFile(R.font.share_tech_mono_regular),
    ("Black Han Sans" to 400) to FontFile(R.font.black_han_sans_regular),
    ("Audiowide" to 400) to FontFile(R.font.audiowide_regular),
)

private val families = HashMap<Pair<List<String>, Int>, FontFamily>()

/** 테마의 글꼴 값으로 만든 글자 모양. 크기는 화면 글자 크기 설정을 따르지 않는다. */
class Type(private val theme: Theme, private val resources: Resources, private val density: Density) {
    private val fonts = theme.fonts
    private val labelWeight = fonts.label.weight ?: 400

    val label = style(fonts.label, fonts.label.size)
    val small = style(fonts.small, fonts.small.size)
    val title = style(fonts.title, fonts.title.size)

    /** 빛 번짐. 테마에 없으면 null. */
    val glow: Shadow? = theme.colors.glow?.takeIf { theme.style.glow != Glow.NONE }?.let {
        Shadow(it, Offset.Zero, theme.style.glowRadius * density.density * .75f)
    }

    /** 여러 칸을 차지하는 키는 [scale] 배로 키운다. */
    fun label(scale: Float): TextStyle = if (scale == 1f) label else style(fonts.label, fonts.label.size * scale)

    fun number(compact: Boolean, scale: Float = 1f): TextStyle =
        style(fonts.number, numberSize(compact) * scale, lineHeight = 1f).copy(fontFeatureSettings = "tnum")

    /** 단위 크기가 정해진 테마는 키가 커져도 덜 키운다. */
    fun unit(compact: Boolean, scale: Float = 1f): TextStyle = style(
        fonts.small,
        fonts.number.unitSize?.let { it * sqrt(scale) } ?: (numberSize(compact) * scale * (fonts.number.unitScale ?: .45f)),
        lineHeight = 1f,
    )

    private fun numberSize(compact: Boolean) = if (compact) fonts.number.sizeCompact ?: fonts.number.size else fonts.number.size

    private fun style(spec: FontSpec, sizeDp: Float, lineHeight: Float = 1.2f): TextStyle {
        val weight = spec.weight ?: labelWeight
        val grid = spec.families.firstNotNullOfOrNull { fontFiles[it to weight] }?.grid ?: 0
        val px = sizeDp * density.density
        val snapped = if (theme.style.pixelFont && grid > 0) max(1, (px / grid).roundToInt()) * grid.toFloat() else px
        return TextStyle(
            fontFamily = family(spec.families, weight),
            fontWeight = FontWeight(weight),
            fontSynthesis = FontSynthesis.None,
            fontSize = with(density) { snapped.toSp() },
            letterSpacing = spec.tracking.em,
            lineHeight = lineHeight.em,
            lineHeightStyle = LineHeightStyle(LineHeightStyle.Alignment.Center, LineHeightStyle.Trim.None),
            platformStyle = PlatformTextStyle(includeFontPadding = false),
        )
    }

    private fun family(names: List<String>, weight: Int): FontFamily = families.getOrPut(names to weight) {
        val files = names.mapNotNull { fontFiles[it to weight] }.map {
            android.graphics.fonts.FontFamily.Builder(Font.Builder(resources, it.resource).build()).build()
        }
        if (files.isEmpty()) return@getOrPut FontFamily.Default
        val typeface = Typeface.CustomFallbackBuilder(files.first())
            .apply { files.drop(1).forEach(::addCustomFallback) }
            .setStyle(FontStyle(weight, FontStyle.FONT_SLANT_UPRIGHT))
            .build()
        FontFamily(typeface)
    }
}
