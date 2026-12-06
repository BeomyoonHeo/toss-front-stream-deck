package dev.tfdeck.kiosk.ui

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class IdleScreenTest {
    private val portrait = 800f / 1280
    private val landscape = 1280f / 800

    @Test
    fun `비율이 비슷하면 채우고 많이 다르면 전체를 보여 준다`() {
        assertTrue(fills(16f / 9, landscape))
        assertTrue(fills(3f / 4, portrait))
        assertTrue(fills(9f / 16, portrait))
        assertFalse(fills(3f / 4, landscape))
        assertFalse(fills(16f / 9, portrait))
        assertFalse(fills(1f, landscape))
    }
}
