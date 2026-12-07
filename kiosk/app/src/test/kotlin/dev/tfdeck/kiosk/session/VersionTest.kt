package dev.tfdeck.kiosk.session

import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

class VersionTest {
    @Test
    fun `덱 앱 버전의 앞자리는 통신 규격 번호와 같다`() {
        // 시험은 kiosk/app 에서 돈다
        val version = File("../VERSION").readText().trim()
        assertEquals("kiosk/VERSION($version)의 앞자리를 규격 번호에 맞추세요", PROTOCOL, version.substringBefore('.').toInt())
    }
}
