package dev.tfdeck.kiosk.ui

import dev.tfdeck.kiosk.fixture
import dev.tfdeck.kiosk.json
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.util.Base64

class MirrorVideoTest {
    private val keyFrame = Base64.getDecoder().decode(json(fixture("handler/mirror_frame.json"))["data"]!!.jsonPrimitive.content)

    @Test
    fun `키 프레임을 NAL 단위로 나누고 SPS 와 PPS 를 시작 코드째 꺼낸다`() {
        assertEquals(listOf(7, 8, 5), nalUnits(keyFrame).map { it.type })
        val start = byteArrayOf(0, 0, 0, 1)
        val expected = start + keyFrame.copyOfRange(4, 12) + start + keyFrame.copyOfRange(16, 20)
        assertArrayEquals(expected, parameterSets(keyFrame))
    }

    @Test
    fun `세 바이트 시작 코드도 읽고, SPS 나 PPS 가 없으면 null 이다`() {
        val short = byteArrayOf(0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3, 0, 0, 1, 0x41, 9)
        assertEquals(listOf(7, 8, 1), nalUnits(short).map { it.type })
        assertArrayEquals(byteArrayOf(0, 0, 0, 1, 0x67, 1, 2, 0, 0, 0, 1, 0x68, 3), parameterSets(short))
        assertNull(parameterSets(byteArrayOf(0, 0, 0, 1, 0x41, 1, 2)))
    }
}
