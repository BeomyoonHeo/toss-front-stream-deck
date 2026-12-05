package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Appearance
import dev.tfdeck.kiosk.deck.Field
import dev.tfdeck.kiosk.fixture
import dev.tfdeck.kiosk.json
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.EOFException
import java.io.IOException
import java.util.Base64

class CodecTest {
    private fun decode(name: String) = Codec.decode(fixture(name))
    private fun bytes(text: String) = Base64.getDecoder().decode(text)

    @Test
    fun `handler 의 hello, pair, auth 를 읽는다`() {
        val hello = decode("handler/hello.json") as HostHello
        assertEquals(1, hello.protocol)
        assertEquals("8f1c2d3e-4a5b-4c6d-8e7f-90a1b2c3d4e5", hello.hostId)
        assertEquals("작업용 Mac", hello.hostName)
        assertEquals(16, hello.nonce.size)

        assertEquals(32, (decode("handler/pair.json") as PairKey).key.size)
        assertEquals(32, (decode("handler/auth.json") as Auth).mac.size)
    }

    @Test
    fun `코드 페어링 메시지를 읽는다`() {
        assertEquals(32, (decode("handler/pair_begin.json") as PairBegin).commitment.size)
        val reveal = decode("handler/pair_reveal.json") as PairReveal
        assertEquals(65 to 16, reveal.publicKey.size to reveal.nonce.size)
        assertEquals(PairConfirm, decode("handler/pair_confirm.json"))
    }

    @Test
    fun `layout 을 읽는다`() {
        val layout = (decode("handler/layout.json") as LayoutMsg).layout

        assertEquals("b7e2", layout.hash)
        assertEquals(0, layout.rotation)
        assertEquals(3 to 5, layout.columns to layout.rows)
        assertEquals("vfd", layout.theme)
        val keys = layout.pages.single().keys
        assertEquals(listOf("browser", "volume", null, "mute", "cpu"), keys.map { it?.id })
        assertEquals(Appearance(icon = keys[1]!!.base.icon, tint = true, label = "볼륨", value = "--", level = 0f), keys[1]!!.base)
        assertEquals(false, keys[3]!!.base.on)
        assertEquals(2, layout.icons.size)
    }

    @Test
    fun `update 는 들어 있는 필드와 null 인 필드를 구분한다`() {
        val update = decode("handler/update.json") as Update
        assertEquals("volume", update.id)
        assertEquals(Appearance(value = "45%", on = false, level = 0.45f), update.patch.set)
        assertTrue(update.patch.reset.isEmpty())

        val reset = decode("handler/update_reset.json") as Update
        assertEquals(Appearance(), reset.patch.set)
        assertEquals(setOf(Field.VALUE), reset.patch.reset)
    }

    @Test
    fun `media, asset, ping, error 를 읽는다`() {
        val media = (decode("handler/media.json") as Media).session!!
        assertEquals("Spotify", media.app)
        assertEquals("곡 제목", media.title)
        assertEquals(true, media.playing)
        assertEquals(63000L to 215000L, media.positionMs to media.durationMs)
        assertNull((decode("handler/media_none.json") as Media).session)

        val asset = decode("handler/asset.json") as Asset
        assertEquals(64, asset.hash.length)
        assertArrayEquals(byteArrayOf(0x89.toByte(), 'P'.code.toByte(), 'N'.code.toByte(), 'G'.code.toByte()), asset.data.copyOf(4))

        assertEquals(Ping, decode("handler/ping.json"))
        assertEquals("auth_failed", (decode("error.json") as ErrorMsg).code)
    }

    @Test
    fun `app 이 보내는 메시지는 예제와 같다`() {
        val hello = json(fixture("app/hello.json"))
        val sent = DeviceHello(
            deviceId = "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30",
            nonce = bytes(hello["nonce"].toString().trim('"')),
            screen = Screen(800, 1280, 1.75f),
            themes = listOf(ThemeInfo("vfd", "형광 표시창"), ThemeInfo("cockpit", "조종석")),
            pairedHostId = "8f1c2d3e-4a5b-4c6d-8e7f-90a1b2c3d4e5",
            layoutHash = "b7e2",
        )
        assertEquals(hello, json(Codec.encode(sent)))

        val needed = (decode("handler/layout.json") as LayoutMsg).layout.pages.single().keys.mapNotNull { it?.base?.icon }
        assertEquals(json(fixture("app/need_assets.json")), json(Codec.encode(NeedAssets(needed))))
        assertEquals(json(fixture("app/pair_result.json")), json(Codec.encode(PairResult(true))))
        val appPublic = json(fixture("app/pair_public.json"))["public_key"].toString().trim('"')
        assertEquals(json(fixture("app/pair_public.json")), json(Codec.encode(PairPublic(bytes(appPublic)))))
        assertEquals(json(fixture("app/press.json")), json(Codec.encode(Press("browser"))))
        assertEquals(json(fixture("app/pong.json")), json(Codec.encode(Pong)))
        assertEquals(json(fixture("error.json")), json(Codec.encode(ErrorMsg("auth_failed", "페어링된 컴퓨터가 아니다"))))
    }

    @Test
    fun `페어링 전의 hello 는 빈 값을 null 로 보낸다`() {
        val sent = json(Codec.encode(DeviceHello("d", ByteArray(16), Screen(800, 1280, 1.75f), emptyList(), null, null)))

        assertEquals("null", sent["paired_host_id"].toString())
        assertEquals("null", sent["layout_hash"].toString())
    }

    @Test
    fun `모르는 type 과 모르는 필드는 무시한다`() {
        assertNull(Codec.decode("""{"type":"from_the_future","x":1}""".encodeToByteArray()))
        assertEquals(Ping, Codec.decode("""{"type":"ping","extra":[1,2]}""".encodeToByteArray()))
    }

    @Test
    fun `해석할 수 없으면 BadMessage 다`() {
        assertThrows(BadMessage::class.java) { Codec.decode("not json".encodeToByteArray()) }
        assertThrows(BadMessage::class.java) { Codec.decode("""{"type":"update"}""".encodeToByteArray()) }
        assertThrows(BadMessage::class.java) {
            Codec.decode("""{"type":"layout","hash":"h","columns":3,"rows":5,"pages":[{"keys":[{"id":"media.next"}]}]}""".encodeToByteArray())
        }
    }

    @Test
    fun `프레임은 4바이트 길이와 본문이다`() {
        val out = ByteArrayOutputStream()
        out.writeFrame("{}".encodeToByteArray())
        out.writeFrame("""{"type":"ping"}""".encodeToByteArray())

        val bytes = out.toByteArray()
        assertArrayEquals(byteArrayOf(0, 0, 0, 2, '{'.code.toByte(), '}'.code.toByte()), bytes.copyOf(6))
        val input = ByteArrayInputStream(bytes)
        assertEquals("{}", input.readFrame().decodeToString())
        assertEquals("""{"type":"ping"}""", input.readFrame().decodeToString())
        assertThrows(EOFException::class.java) { input.readFrame() }
    }

    @Test
    fun `1 MiB 를 넘는 프레임은 받지 않는다`() {
        val tooLong = byteArrayOf(0, 0x10, 0, 1)

        assertThrows(IOException::class.java) { ByteArrayInputStream(tooLong).readFrame() }
    }
}
