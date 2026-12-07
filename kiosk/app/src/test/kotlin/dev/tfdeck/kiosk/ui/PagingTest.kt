package dev.tfdeck.kiosk.ui

import org.junit.Assert.assertEquals
import org.junit.Test

class PagingTest {
    @Test
    fun `쪽 사이에서는 손가락을 그대로 따라가고 양 끝 밖에서는 덜 나간다`() {
        assertEquals(.4f, edge(.4f, 2), 1e-6f)
        assertEquals(2f, edge(2f, 2), 1e-6f)
        assertEquals(-.15f, edge(-.5f, 2), 1e-6f)
        assertEquals(2.15f, edge(2.5f, 2), 1e-6f)
        assertEquals(.15f, edge(.5f, 0), 1e-6f)
    }
}
