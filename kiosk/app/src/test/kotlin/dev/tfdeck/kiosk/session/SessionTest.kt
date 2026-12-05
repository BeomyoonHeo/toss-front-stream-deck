package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Assets
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.DeckState
import dev.tfdeck.kiosk.deck.Host
import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.deck.Persisted
import dev.tfdeck.kiosk.deck.Prompt
import dev.tfdeck.kiosk.fixture
import dev.tfdeck.kiosk.json
import dev.tfdeck.kiosk.transport.SocketConnection
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.EOFException
import java.math.BigInteger
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketException
import java.security.KeyFactory
import java.security.KeyPair
import java.security.interfaces.ECPublicKey
import java.security.spec.ECPrivateKeySpec
import java.util.Base64
import java.util.concurrent.ConcurrentHashMap

class SessionTest {
    private val hostId = "8f1c2d3e-4a5b-4c6d-8e7f-90a1b2c3d4e5"
    private val key = (Codec.decode(fixture("handler/pair.json")) as PairKey).key
    private val layout = (Codec.decode(fixture("handler/layout.json")) as LayoutMsg).layout
    private val appNonce = Base64.getDecoder().decode(json(fixture("app/hello.json"))["nonce"]!!.jsonPrimitive.content)

    /** 예제(pairing.json, app/pair_public.json)의 app 키 쌍 */
    private val appKeys: KeyPair by lazy {
        val public = Pairing.decode(base64(json(fixture("app/pair_public.json"))["public_key"]!!.jsonPrimitive.content))!!
        val scalar = BigInteger(1, base64(json(fixture("pairing.json"))["app_private_key"]!!.jsonPrimitive.content))
        val private = KeyFactory.getInstance("EC").generatePrivate(ECPrivateKeySpec(scalar, (public as ECPublicKey).params))
        KeyPair(public, private)
    }
    private val pairing = json(fixture("pairing.json"))

    private val saved = object : Persisted {
        override val deviceId = "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30"
        @Volatile override var host: Host? = null
        @Volatile override var layout: Layout? = null
    }
    private val assets = object : Assets {
        val files = ConcurrentHashMap<String, ByteArray>()
        override fun get(hash: String) = files[hash]
        override fun contains(hash: String) = files.containsKey(hash)
        override fun put(hash: String, data: ByteArray) {
            files[hash] = data
        }
    }
    private val deck = Deck()
    private val session = Session(
        deck, saved, assets, Screen(800, 1280, 1.75f),
        listOf(ThemeInfo("vfd", "형광 표시창"), ThemeInfo("cockpit", "조종석")),
        newNonce = { appNonce },
        newKeyPair = { appKeys },
        pairWaitMs = 2_000,
    )

    private val server = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
    private val scope = CoroutineScope(Dispatchers.IO)
    private val accepted = mutableListOf<Socket>()

    @After
    fun tearDown() {
        scope.cancel()
        accepted.forEach(Socket::close)
        server.close()
    }

    /** handler 역할 */
    private inner class Handler(usb: Boolean) {
        private val socket = Socket(server.inetAddress, server.localPort).apply { soTimeout = 5000 }

        init {
            val peer = server.accept().also(accepted::add)
            scope.launch { session.serve(SocketConnection(peer, isLoopback = usb)) }
        }

        fun send(name: String) = socket.getOutputStream().writeFrame(fixture(name))
        fun sendText(body: String) = socket.getOutputStream().writeFrame(body.encodeToByteArray())
        fun read(): JsonObject = json(socket.getInputStream().readFrame())

        fun assertClosed() {
            try {
                socket.getInputStream().readFrame()
                throw AssertionError("연결이 열려 있다")
            } catch (e: EOFException) {
                // 닫혔다
            } catch (e: SocketException) {
                // 닫혔다
            }
        }
    }

    private fun pairedOverUsb(): Handler {
        saved.host = Host(hostId, "작업용 Mac", key)
        return Handler(usb = true).apply {
            send("handler/hello.json")
            read()
            await { it.link is Link.Online }
        }
    }

    private fun await(condition: (DeckState) -> Boolean): DeckState =
        runBlocking { withTimeout(5000) { deck.state.first(condition) } }

    private fun expected(name: String) = json(fixture(name))

    private fun base64(text: String) = Base64.getDecoder().decode(text)

    /** 코드 페어링을 코드가 화면에 뜰 때까지 진행한다. */
    private fun codePairing(usb: Boolean = false): Handler = Handler(usb).apply {
        send("handler/hello.json")
        read()
        send("handler/pair_begin.json")
        assertEquals(expected("app/pair_public.json"), read())
        send("handler/pair_reveal.json")
        await { it.prompt != null }
    }

    @Test
    fun `코드 페어링은 양쪽이 승인하면 예제의 키를 저장한다`() {
        val handler = codePairing()
        val code = pairing["code"]!!.jsonPrimitive.content
        assertEquals(Prompt("작업용 Mac", code, replacing = false), deck.state.value.prompt)

        handler.send("handler/pair_confirm.json")
        deck.answer(true)

        assertEquals(expected("app/pair_result.json"), handler.read())
        val state = await { it.link is Link.Online }
        assertEquals(Link.Online("작업용 Mac", usb = false), state.link)
        assertNull(state.prompt)
        assertEquals(hostId, saved.host!!.id)
        assertArrayEquals(base64(pairing["key"]!!.jsonPrimitive.content), saved.host!!.key)
    }

    @Test
    fun `코드 페어링은 덱에서 먼저 승인해도 컴퓨터의 승인을 기다린다`() {
        val handler = codePairing()
        deck.answer(true)
        handler.send("handler/ping.json")
        assertEquals(expected("app/pong.json"), handler.read())
        assertNull("컴퓨터가 승인하기 전에는 저장하지 않는다", saved.host)

        handler.send("handler/pair_confirm.json")
        assertEquals(true, handler.read()["accepted"]!!.jsonPrimitive.content.toBoolean())
        await { it.link is Link.Online }
    }

    @Test
    fun `컴퓨터가 먼저 승인하면 덱의 답을 기다리는 동안 ping 에 답하고 승인 직후의 layout 도 받는다`() {
        val handler = codePairing()
        handler.send("handler/pair_confirm.json")
        handler.send("handler/ping.json")
        assertEquals(expected("app/pong.json"), handler.read())
        assertNull("덱이 승인하기 전에는 저장하지 않는다", saved.host)

        deck.answer(true)
        assertEquals(expected("app/pair_result.json"), handler.read())
        // 덱이 승인할 때 막혀 있던 읽기가 이 layout 을 받는다
        handler.send("handler/layout.json")

        assertEquals(layout, await { it.layout != null }.layout)
        assertEquals(hostId, saved.host!!.id)
    }

    @Test
    fun `한쪽만 승인하고 시간이 지나면 거절한다`() {
        val handler = codePairing()
        deck.answer(true)

        assertEquals(false, handler.read()["accepted"]!!.jsonPrimitive.content.toBoolean())
        handler.assertClosed()
        assertNull(saved.host)
    }

    @Test
    fun `코드 페어링을 덱에서 거절하면 저장하지 않고 끊는다`() {
        val handler = codePairing()
        deck.answer(false)

        assertEquals(false, handler.read()["accepted"]!!.jsonPrimitive.content.toBoolean())
        handler.assertClosed()
        assertNull(saved.host)
        assertNull(await { it.prompt == null }.prompt)
    }

    @Test
    fun `코드 페어링을 컴퓨터에서 거절하면 확인 화면을 닫는다`() {
        val handler = codePairing()
        handler.sendText("""{"type":"error","code":"pair_rejected","message":"거절"}""")

        await { it.prompt == null }
        assertNull(saved.host)
        assertEquals(Link.Offline, deck.state.value.link)
    }

    @Test
    fun `commitment 가 맞지 않으면 pair_failed 로 끊는다`() {
        val handler = Handler(usb = false)
        handler.send("handler/hello.json")
        handler.read()
        handler.send("handler/pair_begin.json")
        handler.read()
        val reveal = json(fixture("handler/pair_reveal.json"))
        handler.sendText("""{"type":"pair_reveal","public_key":${reveal["public_key"]},"nonce":"AAAAAAAAAAAAAAAAAAAAAA=="}""")

        assertEquals("pair_failed", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
        assertNull(deck.state.value.prompt)
    }

    @Test
    fun `다른 컴퓨터와 페어링돼 있으면 코드 확인에서 교체를 알리고 이전 레이아웃을 버린다`() {
        saved.host = Host("someone-else", "이전 컴퓨터", ByteArray(32))
        saved.layout = layout
        deck.setLayout(layout)
        val handler = codePairing()
        assertEquals(true, deck.state.value.prompt!!.replacing)

        handler.send("handler/pair_confirm.json")
        deck.answer(true)

        handler.read()
        assertNull(await { it.link is Link.Online }.layout)
        assertNull(saved.layout)
        assertEquals(hostId, saved.host!!.id)
    }

    @Test
    fun `USB 로 처음 접속하면 pair 로 페어링한다`() {
        val handler = Handler(usb = true)
        handler.send("handler/hello.json")

        val hello = handler.read()
        assertEquals("hello", hello["type"]!!.jsonPrimitive.content)
        assertEquals(saved.deviceId, hello["device_id"]!!.jsonPrimitive.content)
        assertEquals("null", hello["paired_host_id"].toString())
        assertEquals("null", hello["layout_hash"].toString())

        handler.send("handler/pair.json")
        assertEquals(expected("app/pair_result.json"), handler.read())
        assertEquals(Link.Online("작업용 Mac", usb = true), await { it.link is Link.Online }.link)
        assertEquals(hostId, saved.host!!.id)
        assertArrayEquals(key, saved.host!!.key)
    }

    @Test
    fun `페어링된 컴퓨터는 USB 에서 pair 없이 이어진다`() {
        saved.host = Host(hostId, "작업용 Mac", key)
        val handler = Handler(usb = true)
        handler.send("handler/hello.json")

        assertEquals(hostId, handler.read()["paired_host_id"]!!.jsonPrimitive.content)
        await { it.link is Link.Online }
        handler.send("handler/ping.json")
        assertEquals(expected("app/pong.json"), handler.read())
    }

    @Test
    fun `Wi-Fi 에서는 예제의 hello 와 auth 를 주고받는다`() {
        saved.host = Host(hostId, "작업용 Mac", key)
        saved.layout = layout
        val handler = Handler(usb = false)

        handler.send("handler/hello.json")
        assertEquals(expected("app/hello.json"), handler.read())
        handler.send("handler/auth.json")
        assertEquals(expected("app/auth.json"), handler.read())
        assertEquals(Link.Online("작업용 Mac", usb = false), await { it.link is Link.Online }.link)
    }

    @Test
    fun `Wi-Fi 에서 auth 값이 틀리면 끊는다`() {
        saved.host = Host(hostId, "작업용 Mac", ByteArray(32))
        val handler = Handler(usb = false)
        handler.send("handler/hello.json")
        handler.read()
        handler.send("handler/auth.json")

        assertEquals("auth_failed", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
        assertEquals(Link.Offline, deck.state.value.link)
    }

    @Test
    fun `Wi-Fi 에서 페어링 정보가 없으면 끊는다`() {
        val handler = Handler(usb = false)
        handler.send("handler/hello.json")
        handler.read()
        handler.send("handler/auth.json")

        assertEquals("not_paired", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
    }

    @Test
    fun `Wi-Fi 에서 pair 는 받지 않는다`() {
        saved.host = Host(hostId, "작업용 Mac", key)
        val handler = Handler(usb = false)
        handler.send("handler/hello.json")
        handler.read()
        handler.send("handler/auth.json")
        handler.read()
        handler.send("handler/pair.json")

        assertEquals("bad_message", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
        await { it.link == Link.Offline }
    }

    @Test
    fun `protocol 이 다르면 끊는다`() {
        val handler = Handler(usb = true)
        handler.sendText("""{"type":"hello","protocol":2,"host_id":"h","host_name":"n","nonce":"AAAA"}""")

        assertEquals("unsupported_protocol", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
    }

    @Test
    fun `순서에 맞지 않거나 해석할 수 없으면 bad_message 로 끊는다`() {
        val outOfOrder = Handler(usb = true)
        outOfOrder.send("handler/ping.json")
        assertEquals("bad_message", outOfOrder.read()["code"]!!.jsonPrimitive.content)
        outOfOrder.assertClosed()

        val unpaired = Handler(usb = true)
        unpaired.send("handler/hello.json")
        unpaired.read()
        unpaired.send("handler/layout.json")
        assertEquals("bad_message", unpaired.read()["code"]!!.jsonPrimitive.content)

        val garbage = pairedOverUsb()
        garbage.sendText("not json")
        assertEquals("bad_message", garbage.read()["code"]!!.jsonPrimitive.content)
        garbage.assertClosed()
    }

    @Test
    fun `다른 컴퓨터로 바꿀 때는 화면에서 확인을 받는다`() {
        saved.host = Host("someone-else", "이전 컴퓨터", ByteArray(32))
        saved.layout = layout
        deck.setLayout(layout)
        val handler = Handler(usb = true)
        handler.send("handler/hello.json")
        handler.read()
        handler.send("handler/pair.json")

        assertEquals(Prompt("작업용 Mac", code = null, replacing = true), await { it.prompt != null }.prompt)
        deck.answer(true)

        assertEquals(expected("app/pair_result.json"), handler.read())
        val state = await { it.link is Link.Online }
        assertNull(state.prompt)
        assertNull("이전 컴퓨터의 레이아웃은 버린다", state.layout)
        assertNull(saved.layout)
        assertEquals(hostId, saved.host!!.id)
    }

    @Test
    fun `교체를 거절하면 이전 페어링이 남는다`() {
        saved.host = Host("someone-else", "이전 컴퓨터", ByteArray(32))
        val handler = Handler(usb = true)
        handler.send("handler/hello.json")
        handler.read()
        handler.send("handler/pair.json")
        await { it.prompt != null }
        deck.answer(false)

        assertEquals(false, handler.read()["accepted"]!!.jsonPrimitive.content.toBoolean())
        handler.assertClosed()
        assertEquals("someone-else", saved.host!!.id)
        assertEquals(Link.Offline, deck.state.value.link)
    }

    @Test
    fun `layout 을 받으면 저장하고 없는 아이콘을 요청한다`() {
        val handler = pairedOverUsb()
        handler.send("handler/layout.json")

        assertEquals(expected("app/need_assets.json"), handler.read())
        assertEquals(layout, saved.layout)
        assertEquals(layout, deck.state.value.layout)

        handler.send("handler/asset.json")
        await { it.assetRevision == 1 }
        assertTrue(layout.pages[0].keys[0]!!.base.icon!! in assets)
    }

    @Test
    fun `저장된 레이아웃에 없는 아이콘이 있으면 접속하자마자 요청한다`() {
        saved.layout = layout
        deck.setLayout(layout)
        val handler = pairedOverUsb()

        assertEquals(expected("app/need_assets.json"), handler.read())
    }

    @Test
    fun `해시가 맞지 않는 asset 은 버린다`() {
        val handler = pairedOverUsb()
        handler.sendText("""{"type":"asset","hash":"${"0".repeat(64)}","data":"AAAA"}""")
        handler.send("handler/ping.json")
        handler.read()

        assertTrue(assets.files.isEmpty())
        assertEquals(0, deck.state.value.assetRevision)
    }

    @Test
    fun `update 와 media 를 덱에 옮긴다`() {
        val handler = pairedOverUsb()
        handler.send("handler/layout.json")
        handler.read()
        handler.send("handler/update.json")
        handler.send("handler/media.json")

        val state = await { it.media != null }
        val volume = state.layout!!.key("volume")!!
        assertEquals("45%", state.appearance(volume).value)
        assertEquals(0.45f, state.appearance(volume).level)
        assertEquals("곡 제목", state.media!!.title)
        assertEquals("앨범 그림도 요청한다", "need_assets", handler.read()["type"]!!.jsonPrimitive.content)

        handler.send("handler/update_reset.json")
        handler.send("handler/media_none.json")
        val cleared = await { it.media == null }
        assertEquals("--", cleared.appearance(volume).value)
    }

    @Test
    fun `누른 키를 순서대로 보낸다`() {
        val handler = pairedOverUsb()
        deck.press("browser")
        deck.press("media.toggle")

        assertEquals(expected("app/press.json"), handler.read())
        assertEquals("media.toggle", handler.read()["id"]!!.jsonPrimitive.content)
    }

    @Test
    fun `새 연결이 확인되면 이전 연결을 닫는다`() {
        val first = pairedOverUsb()
        first.send("handler/layout.json")
        first.read()
        first.send("handler/update.json")
        first.send("handler/ping.json")
        first.read()

        val second = Handler(usb = false)
        second.send("handler/hello.json")
        second.read()
        second.send("handler/auth.json")
        second.read()

        first.assertClosed()
        val state = await { it.link == Link.Online("작업용 Mac", usb = false) }
        assertTrue("이전 연결에서 받은 상태는 버린다", state.overlays.isEmpty())
        second.send("handler/ping.json")
        assertEquals("need_assets", second.read()["type"]!!.jsonPrimitive.content)
        assertEquals(expected("app/pong.json"), second.read())
    }

    @Test
    fun `끊기면 오프라인이 되고 15초 침묵 제한이 걸려 있다`() {
        val handler = pairedOverUsb()
        assertEquals(15_000, accepted.single().soTimeout)

        handler.sendText("""{"type":"error","code":"bad_message","message":"bye"}""")
        await { it.link == Link.Offline }
    }
}
