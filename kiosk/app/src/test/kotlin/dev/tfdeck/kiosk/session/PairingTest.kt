package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.fixture
import dev.tfdeck.kiosk.json
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.math.BigInteger
import java.security.KeyFactory
import java.security.interfaces.ECPublicKey
import java.security.spec.ECPrivateKeySpec
import java.util.Base64

/** 예제 값은 openssl 과 Python 으로 따로 계산한 것이다 (protocol/README.md 의 "예제 메시지"). */
class PairingTest {
    private fun field(file: String, name: String) =
        Base64.getDecoder().decode(json(fixture(file))[name]!!.jsonPrimitive.content)

    private val handlerPublic = field("handler/pair_reveal.json", "public_key")
    private val nonce = field("handler/pair_reveal.json", "nonce")
    private val appPublic = field("app/pair_public.json", "public_key")
    private val shared = field("pairing.json", "shared_secret")

    @Test
    fun `commitment 와 코드와 키가 예제와 같다`() {
        assertArrayEquals(field("handler/pair_begin.json", "commitment"), Pairing.commitment(handlerPublic, nonce))
        assertEquals(json(fixture("pairing.json"))["code"]!!.jsonPrimitive.content, Pairing.code(handlerPublic, appPublic, nonce))
        assertArrayEquals(field("pairing.json", "key"), Pairing.key(shared, nonce, handlerPublic, appPublic))
    }

    @Test
    fun `ECDH 공유값이 예제와 같다`() {
        val theirs = Pairing.decode(handlerPublic)!!
        val params = (theirs as ECPublicKey).params
        val mine = KeyFactory.getInstance("EC").generatePrivate(ECPrivateKeySpec(BigInteger(1, field("pairing.json", "app_private_key")), params))

        assertArrayEquals(shared, Pairing.shared(mine, theirs))
    }

    @Test
    fun `공개 키는 65바이트 형식으로 오간다`() {
        assertArrayEquals(appPublic, Pairing.encode(Pairing.decode(appPublic)!!))
        assertEquals(65, Pairing.encode(Pairing.newKeyPair().public).size)
    }

    @Test
    fun `곡선 밖의 점이나 형식이 틀린 공개 키는 받지 않는다`() {
        assertNull(Pairing.decode(appPublic.copyOf().also { it[64] = (it[64] + 1).toByte() }))
        assertNull(Pairing.decode(appPublic.copyOf(33)))
        assertNull(Pairing.decode(appPublic.copyOf().also { it[0] = 2 }))
    }
}
