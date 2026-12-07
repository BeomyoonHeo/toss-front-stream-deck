package dev.tfdeck.kiosk.ui.theme

import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

class FontLicenseTest {
    // 글꼴은 OFL 이라 배포본마다 저작권 줄과 라이선스 전문을 같이 넣어야 한다. Mac·Windows 앱도 이 파일을 넣는다.
    @Test
    fun `넣은 글꼴은 모두 라이선스 문서에 적혀 있다`() {
        val notice = File("src/main/assets/FONT-LICENSES.txt").readText()
        val missing = File("src/main/res/font").list().orEmpty().filter { it.endsWith(".ttf") }
            .filterNot { notice.contains("$it - ") }
        assertEquals("src/main/assets/FONT-LICENSES.txt 에 글꼴 이름과 저작권 줄을 더하세요", emptyList<String>(), missing)
    }
}
