package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.fixture
import dev.tfdeck.kiosk.json
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.util.Base64

/** 예제 값은 protocol/tools/signing.py 로 따로 계산한 것이다. */
class SigningTest {
    private val example = json(fixture("signing.json"))
    private fun bytes(text: String) = Base64.getDecoder().decode(text)
    private fun field(file: String, name: String) = bytes(json(fixture(file))[name]!!.jsonPrimitive.content)

    private val keys = FrameKeys.of(field("handler/pair.json", "key"), field("handler/hello.json", "nonce"), field("app/hello.json", "nonce"))

    @Test
    fun `방향마다의 키가 예제와 같다`() {
        assertArrayEquals(bytes(example["handler_frame_key"]!!.jsonPrimitive.content), keys.handler)
        assertArrayEquals(bytes(example["app_frame_key"]!!.jsonPrimitive.content), keys.app)
    }

    @Test
    fun `순번대로 붙인 서명이 예제와 같고 확인하면 본문이 나온다`() {
        for (from in listOf("handler", "app")) {
            val key = if (from == "handler") keys.handler else keys.app
            val sealer = FrameSigner(key)
            val opener = FrameSigner(key)
            val frames = example["frames"]!!.jsonArray.map { it.jsonObject }.filter { it["from"]!!.jsonPrimitive.content == from }
            for (f in frames.sortedBy { it["sequence"]!!.jsonPrimitive.int }) {
                val body = f["body"]!!.jsonPrimitive.content.encodeToByteArray()
                val sealed = sealer.seal(body)
                assertArrayEquals(body + bytes(f["signature"]!!.jsonPrimitive.content), sealed)
                assertArrayEquals(body, opener.open(sealed))
            }
        }
    }

    @Test
    fun `서명이 틀리거나 짧으면 받지 않는다`() {
        val sealed = FrameSigner(keys.handler).seal("""{"type":"ping"}""".encodeToByteArray())
        assertNull(FrameSigner(keys.app).open(sealed))
        assertNull(FrameSigner(keys.handler).open(sealed.copyOf().also { it[0] = 'x'.code.toByte() }))
        assertNull(FrameSigner(keys.handler).open(ByteArray(31)))
    }
}
