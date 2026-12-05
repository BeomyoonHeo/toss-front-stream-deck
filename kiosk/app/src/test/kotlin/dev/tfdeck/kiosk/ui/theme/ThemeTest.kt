package dev.tfdeck.kiosk.ui.theme

import androidx.compose.ui.graphics.Color
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.File

class ThemeTest {
    private val themes = parseThemes(File("src/main/assets/themes.json").readText())

    @Test
    fun `themes json 의 일곱 테마를 모두 읽는다`() {
        assertEquals(listOf("vfd", "cockpit", "paper", "pop", "retro", "lcd", "keypad"), themes.map { it.id })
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
