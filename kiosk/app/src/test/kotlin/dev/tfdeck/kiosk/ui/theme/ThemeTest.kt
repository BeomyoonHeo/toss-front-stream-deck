package dev.tfdeck.kiosk.ui.theme

import androidx.compose.ui.graphics.Color
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.File

class ThemeTest {
    private val themes = parseThemes(File("src/main/assets/themes.json").readText())

    @Test
    fun `themes json 의 열일곱 테마를 모두 읽는다`() {
        assertEquals(
            listOf(
                "vfd", "cockpit", "paper", "pop", "retro", "lcd", "keypad",
                "amber", "hifi", "console", "synth", "blueprint", "riso", "dancheong", "metro", "synthwave", "aqua",
            ),
            themes.map { it.id },
        )
    }

    @Test
    fun `새 값이 없는 테마는 기본값을 쓴다`() {
        val vfd = themes.first { it.id == "vfd" }
        assertEquals(Corners.ALL, vfd.shape.corners)
        assertEquals(Frame.NONE, vfd.style.frame)
        assertEquals(Accent.NONE, vfd.style.accent)
        assertEquals(LabelAlign.CENTER, vfd.style.labelAlign)
        assertNull(vfd.colors.plateGradient)
    }

    @Test
    fun `새 값을 읽는다`() {
        fun theme(id: String) = themes.first { it.id == id }
        assertEquals(Corners.LEFT, theme("console").shape.corners)
        assertEquals(LabelAlign.END, theme("console").style.labelAlign)
        assertEquals(3, theme("console").colors.legendBar!!.size)
        assertEquals(Color(0xFFFF9C00), theme("console").colors.windowBar)
        assertEquals(Depth.GLOSS, theme("aqua").style.depth)
        assertEquals(Color(0xFF8BCBF6), theme("aqua").colors.litBottom)
        assertEquals(Level.ROUND, theme("metro").style.level)
        assertEquals(Accent.BADGE, theme("metro").style.accent)
        assertEquals(true, theme("metro").style.litPalette)
        assertEquals(Frame.DOUBLE, theme("dancheong").style.frame)
        assertEquals(7, theme("dancheong").colors.band!!.size)
        assertEquals(Frame.TICKS, theme("blueprint").style.frame)
        assertEquals(Frame.NEON, theme("synthwave").style.frame)
        assertEquals(2, theme("synthwave").colors.edgePalette!!.size)
        assertEquals(3, theme("synthwave").colors.plateGradient!!.size)
        assertEquals(Accent.DOT, theme("synth").style.accent)
        assertEquals(Texture.CRT, theme("amber").style.texture)
        assertEquals(false, Texture.CRT.underKeys)
        assertEquals(true, Texture.BRUSHED.underKeys)
        assertEquals(Texture.GRAIN, theme("riso").style.texture)
    }

    @Test
    fun `색 표기 세 가지를 읽는다`() {
        val vfd = themes.first { it.id == "vfd" }
        assertEquals(Color(0xFF040706), vfd.colors.plate)
        assertEquals(Color(111, 255, 224, 140), vfd.colors.glow)
        assertEquals(Color.Transparent, themes.first { it.id == "paper" }.colors.well)
        assertNull(themes.first { it.id == "keypad" }.colors.glow)
        assertEquals(5, themes.first { it.id == "pop" }.colors.keyPalette!!.size)
    }

    @Test
    fun `아이콘 색은 밝기에 따라 테마 색으로 바뀐다`() {
        val ramp = themes.first { it.id == "vfd" }.icons
        assertEquals(Color(0xFF08100E), ramp.colorFor(0f))
        assertEquals(Color(0xFF6FFFE0), ramp.colorFor(1f))

        val threshold = themes.first { it.id == "paper" }.icons
        assertEquals(Color(0xFF111111), threshold.colorFor(.6f))
        assertEquals(Color(0xFFE8E6DE), threshold.colorFor(.61f))

        val steps = themes.first { it.id == "lcd" }.icons
        assertEquals(Color(0xFF0F380F), steps.colorFor(.1f))
        assertEquals(Color(0xFF9BBC0F), steps.colorFor(1f))
    }
}
