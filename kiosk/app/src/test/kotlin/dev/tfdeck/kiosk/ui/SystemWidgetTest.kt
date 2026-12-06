package dev.tfdeck.kiosk.ui

import org.junit.Assert.assertEquals
import org.junit.Test

class SystemWidgetTest {
    @Test
    fun `크기마다 규격의 칸 수를 쓴다`() {
        assertEquals(1 to 2, systemCells(1, 1))
        assertEquals(1 to 4, systemCells(1, 2))
        assertEquals(3 to 1, systemCells(2, 1))
        assertEquals(5 to 1, systemCells(3, 1))
        assertEquals(5 to 2, systemCells(3, 2))
        assertEquals(6 to 1, systemCells(4, 1))
        assertEquals(8 to 3, systemCells(5, 3))
    }
}
