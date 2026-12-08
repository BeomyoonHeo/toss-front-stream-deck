package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Assets
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.DeckState
import dev.tfdeck.kiosk.deck.Host
import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.deck.Mirror
import dev.tfdeck.kiosk.deck.MirrorView
import dev.tfdeck.kiosk.deck.VideoSize
import dev.tfdeck.kiosk.deck.Persisted
import dev.tfdeck.kiosk.deck.Prompt
import dev.tfdeck.kiosk.deck.Updating
import dev.tfdeck.kiosk.fixture
import dev.tfdeck.kiosk.json
import dev.tfdeck.kiosk.store.FileStore
import dev.tfdeck.kiosk.store.UpdateStore
import dev.tfdeck.kiosk.transport.SocketConnection
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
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
import java.util.concurrent.CopyOnWriteArrayList
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

class SessionTest {
    private val hostId = "8f1c2d3e-4a5b-4c6d-8e7f-90a1b2c3d4e5"
    private val key = (Codec.decode(fixture("handler/pair.json")) as PairKey).key
    private val layout = (Codec.decode(fixture("handler/layout.json")) as LayoutMsg).layout
    private val appNonce = Base64.getDecoder().decode(json(fixture("app/hello.json"))["nonce"]!!.jsonPrimitive.content)
    private val handlerNonce = Base64.getDecoder().decode(json(fixture("handler/hello.json"))["nonce"]!!.jsonPrimitive.content)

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
    private val mirror = Mirror(1280)
    /** 세션이 덱 화면을 켜고(true) 끈(false) 차례 */
    private val screenOn = CopyOnWriteArrayList<Boolean>()

    @get:Rule
    val temp = TemporaryFolder()
    private val idle by lazy { FileStore(temp.newFolder()) }
    private val updates by lazy { UpdateStore(temp.newFolder()) }

    /** 세션이 설치하라고 넘긴 덱 앱 파일의 내용 */
    private val installed = CopyOnWriteArrayList<ByteArray>()

    /** 가짜 설치의 결과. null 이면 설치된 것이다. */
    @Volatile
    private var installError: String? = null

    /** app_update.json 이 가리키는 덱 앱 파일 */
    private val apk = "TF Deck 덱 앱 예제".encodeToByteArray()
    private val apkHash = json(fixture("handler/app_update.json"))["hash"]!!.jsonPrimitive.content
    private val session by lazy {
        Session(
            deck, saved, assets, idle, Screen(800, 1280, 1.75f),
            listOf(ThemeInfo("vfd", "형광 표시창"), ThemeInfo("cockpit", "조종석")),
            mirror = mirror,
            newNonce = { appNonce },
            newKeyPair = { appKeys },
            pairWaitMs = 2_000,
            setScreenOn = { screenOn.add(it) },
            appVersion = "4.0.0",
            updates = updates,
            install = { file ->
                installed.add(file.readBytes())
                installError
            },
        )
    }
    private val idleFile get() = layout.idle!!.file!!

    private val server = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
    private val scope = CoroutineScope(Dispatchers.IO)
    private val accepted = mutableListOf<Socket>()

    @After
    fun tearDown() {
        scope.cancel()
        accepted.forEach(Socket::close)
        server.close()
    }

    /** handler 역할. [encrypt] 뒤로는 보내는 프레임을 암호화하고 받는 프레임을 푼다. */
    private inner class Handler(usb: Boolean) {
        private val socket = Socket(server.inetAddress, server.localPort).apply { soTimeout = 5000 }
        private var outgoing: FrameCipher? = null
        private var incoming: FrameCipher? = null

        init {
            val peer = server.accept().also(accepted::add)
            scope.launch { session.serve(SocketConnection(peer, isLoopback = usb)) }
        }

        fun send(name: String) = write(fixture(name))
        fun sendText(body: String) = write(body.encodeToByteArray())
        fun read(): JsonObject {
            val frame = readRaw()
            return json(incoming?.let { it.open(frame) ?: throw AssertionError("app 의 태그가 틀렸다") } ?: frame)
        }
        fun close() = socket.close()

        /** 암호화와 상관없이 프레임을 그대로 주고받는다 */
        fun writeRaw(frame: ByteArray) = socket.getOutputStream().writeFrame(frame)
        fun readRaw(): ByteArray = socket.getInputStream().readFrame()

        fun encrypt(keys: FrameKeys) {
            outgoing = FrameCipher(keys.handler)
            incoming = FrameCipher(keys.app)
        }

        /** 코드 페어링 뒤 예제의 새 키로 auth 를 주고받고 암호화를 켠다. */
        fun authAfterPairing() {
            val newKey = base64(pairing["key"]!!.jsonPrimitive.content)
            sendText("""{"type":"auth","mac":"${b64(mac(newKey, "handler", appNonce, handlerNonce))}"}""")
            assertEquals(b64(mac(newKey, "app", handlerNonce, appNonce)), read()["mac"]!!.jsonPrimitive.content)
            encrypt(FrameKeys.of(newKey, handlerNonce, appNonce))
        }

        private fun write(body: ByteArray) = writeRaw(outgoing?.seal(body) ?: body)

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

    /** Wi-Fi 로 예제의 auth 를 주고받고 암호화를 켠다. */
    private fun pairedOverWifi(): Handler {
        saved.host = Host(hostId, "작업용 Mac", key)
        return Handler(usb = false).apply {
            send("handler/hello.json")
            read()
            send("handler/auth.json")
            assertEquals(expected("app/auth.json"), read())
            encrypt(FrameKeys.of(key, handlerNonce, appNonce))
            await { it.link is Link.Online }
        }
    }

    private fun mac(key: ByteArray, role: String, first: ByteArray, second: ByteArray): ByteArray =
        Mac.getInstance("HmacSHA256").run {
            init(SecretKeySpec(key, "HmacSHA256"))
            doFinal(role.encodeToByteArray() + first + second)
        }

    private fun b64(bytes: ByteArray) = Base64.getEncoder().encodeToString(bytes)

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
        handler.authAfterPairing()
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
        handler.authAfterPairing()
        await { it.link is Link.Online }
    }

    @Test
    fun `컴퓨터가 먼저 승인하면 덱의 답을 기다리는 동안 ping 에 답하고 승인 직후의 ping 과 auth 도 받는다`() {
        val handler = codePairing()
        handler.send("handler/pair_confirm.json")
        handler.send("handler/ping.json")
        assertEquals(expected("app/pong.json"), handler.read())
        assertNull("덱이 승인하기 전에는 저장하지 않는다", saved.host)

        deck.answer(true)
        assertEquals(expected("app/pair_result.json"), handler.read())
        // 덱이 승인할 때 막혀 있던 읽기가 이 ping 을 받는다. 컴퓨터가 승인 전에 보낸 것이다.
        handler.send("handler/ping.json")
        assertEquals(expected("app/pong.json"), handler.read())
        handler.authAfterPairing()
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
        handler.authAfterPairing()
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
    fun `Wi-Fi 에서는 auth 뒤의 프레임을 예제대로 암호화한다`() {
        val handler = pairedOverWifi()
        val frames = json(fixture("encryption.json"))["frames"]!!.jsonArray.map { it.jsonObject }
        fun frame(from: String, sequence: Int): ByteArray {
            val f = frames.single { it["from"]!!.jsonPrimitive.content == from && it["sequence"]!!.jsonPrimitive.int == sequence }
            return base64(f["frame"]!!.jsonPrimitive.content)
        }

        for (sequence in 0..1) {
            handler.writeRaw(frame("handler", sequence))
            assertArrayEquals(frame("app", sequence), handler.readRaw())
        }
    }

    @Test
    fun `auth 뒤에 암호화하지 않았거나 틀리거나 다시 보낸 프레임이 오면 아무것도 보내지 않고 끊는다`() {
        val plain = pairedOverWifi()
        plain.writeRaw(fixture("handler/ping.json"))
        plain.assertClosed()
        await { it.link == Link.Offline }

        val forged = pairedOverWifi()
        forged.writeRaw("""{"type":"ping"}""".encodeToByteArray() + ByteArray(FrameCipher.TAG))
        forged.assertClosed()

        val replayed = pairedOverWifi()
        val first = FrameCipher(FrameKeys.of(key, handlerNonce, appNonce).handler).seal("""{"type":"ping"}""".encodeToByteArray())
        replayed.writeRaw(first)
        replayed.readRaw()
        replayed.writeRaw(first)
        replayed.assertClosed()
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
        handler.encrypt(FrameKeys.of(key, handlerNonce, appNonce))
        handler.send("handler/pair.json")

        assertEquals("bad_message", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
        await { it.link == Link.Offline }
    }

    @Test
    fun `protocol 이 다르면 hello 로 답하지만 페어링하지 않는다`() {
        val handler = Handler(usb = true)
        handler.sendText("""{"type":"hello","protocol":2,"host_id":"h","host_name":"n","nonce":"AAAA"}""")
        assertEquals("app_version 을 알려 준다", "4.0.0", handler.read()["app_version"]!!.jsonPrimitive.content)

        handler.send("handler/pair.json")
        assertEquals("unsupported_protocol", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
        assertNull(saved.host)
    }

    @Test
    fun `protocol 이 다르면 페어링되지 않은 덱은 auth 를 받지 않는다`() {
        val handler = Handler(usb = false)
        handler.sendText(helloWithProtocol(5))
        handler.read()
        handler.send("handler/auth.json")

        assertEquals("unsupported_protocol", handler.read()["code"]!!.jsonPrimitive.content)
        handler.assertClosed()
    }

    @Test
    fun `protocol 이 다르면 페어링된 컴퓨터와 덱 앱 업데이트만 주고받는다`() {
        saved.host = Host(hostId, "작업용 Mac", key)
        val handler = Handler(usb = false)
        handler.sendText(helloWithProtocol(5))
        handler.read()
        handler.send("handler/auth.json")
        assertEquals(expected("app/auth.json"), handler.read())
        handler.encrypt(FrameKeys.of(key, handlerNonce, appNonce))
        assertEquals(Link.Mismatch("작업용 Mac"), await { it.link is Link.Mismatch }.link)

        handler.send("handler/layout.json")
        handler.sendText("""{"type":"layout","hash":"모양이 다른 레이아웃"}""")
        deck.press("browser")
        handler.send("handler/ping.json")
        assertEquals("읽지 못하는 것까지 레이아웃은 무시하고, 누름은 보내지 않는다", expected("app/pong.json"), handler.read())
        assertNull(saved.layout)

        handler.send("handler/app_update.json")
        assertEquals(needApk(0), handler.read())
        handler.sendText(apkChunk(0, apk.size))
        assertEquals(expected("app/app_update_status.json"), handler.read())
        assertArrayEquals(apk, await { it.updating?.installing == true }.let { installed.single() })
    }

    @Test
    fun `덱 앱 업데이트를 나눠 받고 해시가 맞으면 설치한다`() {
        val handler = pairedOverUsb()
        handler.send("handler/app_update.json")
        assertEquals(needApk(0), handler.read())
        assertEquals(Updating("4.1.0", 0, 22), deck.state.value.updating)

        handler.sendText(apkChunk(0, 10))
        assertEquals(needApk(10), handler.read())
        assertEquals(Updating("4.1.0", 10, 22), deck.state.value.updating)
        handler.sendText(apkChunk(10, apk.size))

        assertEquals(expected("app/app_update_status.json"), handler.read())
        await { it.updating == Updating("4.1.0", 22, 22, installing = true) }
        assertArrayEquals(apk, installed.single())
    }

    @Test
    fun `덱 앱을 설치하지 못하면 failed 를 보내고, 다시 보내면 받아 둔 파일로 다시 설치한다`() {
        installError = "덱에 다른 서명 키로 만든 덱 앱이 있어요."
        val handler = pairedOverUsb()
        handler.send("handler/app_update.json")
        handler.read()
        handler.sendText(apkChunk(0, apk.size))
        assertEquals(expected("app/app_update_status.json"), handler.read())
        val failed = handler.read()
        assertEquals("failed", failed["state"]!!.jsonPrimitive.content)
        assertEquals(installError, failed["message"]!!.jsonPrimitive.content)
        await { it.updating == null }

        installError = null
        handler.send("handler/app_update.json")
        assertEquals("다시 받지 않는다", expected("app/app_update_status.json"), handler.read())
        await { it.updating?.installing == true }
        assertEquals(2, installed.size)
    }

    @Test
    fun `받은 덱 앱의 해시가 틀리면 설치하지 않고 failed 를 보낸다`() {
        val handler = pairedOverUsb()
        handler.send("handler/app_update.json")
        handler.read()
        handler.sendText("""{"type":"chunk","hash":"$apkHash","offset":0,"data":"${b64(ByteArray(apk.size))}"}""")

        assertEquals("failed", handler.read()["state"]!!.jsonPrimitive.content)
        assertEquals(0L, updates.received(apkHash))
        assertTrue(installed.isEmpty())
    }

    @Test
    fun `덱 앱 업데이트는 끊겼다가 다시 보내면 받은 데부터 잇는다`() {
        val first = pairedOverUsb()
        first.send("handler/app_update.json")
        first.read()
        first.sendText(apkChunk(0, 10))
        first.read()
        first.close()
        await { it.link == Link.Offline && it.updating == null }

        val second = pairedOverUsb()
        second.send("handler/app_update.json")
        assertEquals(needApk(10), second.read())
    }

    @Test
    fun `덱 앱 업데이트의 크기나 해시 모양이 틀리면 failed 를 보낸다`() {
        val handler = pairedOverUsb()
        handler.sendText("""{"type":"app_update","version":"4.1.0","hash":"$apkHash","size":${(128L shl 20) + 1}}""")
        assertEquals("failed", handler.read()["state"]!!.jsonPrimitive.content)
        handler.sendText("""{"type":"app_update","version":"4.1.0","hash":"../x","size":22}""")
        assertEquals("failed", handler.read()["state"]!!.jsonPrimitive.content)
    }

    private fun helloWithProtocol(protocol: Int) =
        JsonObject(expected("handler/hello.json") + ("protocol" to JsonPrimitive(protocol))).toString()

    private fun needApk(offset: Long) = json("""{"type":"need_chunk","hash":"$apkHash","offset":$offset}""".encodeToByteArray())

    private fun apkChunk(from: Int, to: Int) =
        """{"type":"chunk","hash":"$apkHash","offset":$from,"data":"${b64(apk.copyOfRange(from, to))}"}"""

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
    fun `layout 을 받으면 저장하고 없는 아이콘과 대기 화면 파일을 요청한다`() {
        val handler = pairedOverUsb()
        handler.send("handler/layout.json")

        assertEquals(expected("app/need_assets.json"), handler.read())
        assertEquals(expected("app/need_chunk.json"), handler.read())
        assertEquals(layout, saved.layout)
        assertEquals(layout, deck.state.value.layout)

        handler.send("handler/asset.json")
        await { it.assetRevision == 1 }
        assertTrue(layout.pages[0].keys[0].base.icon!! in assets)
    }

    @Test
    fun `대기 화면 파일을 나눠 받고 다 받으면 확인해서 보관한다`() {
        val handler = pairedOverUsb()
        handler.send("handler/layout.json")
        handler.read()
        assertEquals(expected("app/need_chunk.json"), handler.read())

        handler.send("handler/chunk.json")
        assertEquals(expected("app/need_chunk_rest.json"), handler.read())
        handler.send("handler/chunk_rest.json")

        await { it.assetRevision == 1 }
        assertTrue(idle.has(idleFile))
        assertEquals(false, idle.shown(idleFile)!!.video)
        handler.send("handler/ping.json")
        assertEquals("다 받았으면 더 요청하지 않는다", expected("app/pong.json"), handler.read())
    }

    @Test
    fun `끊겼다가 다시 접속하면 받은 데부터 이어 받는다`() {
        val first = pairedOverUsb()
        first.send("handler/layout.json")
        first.read()
        first.read()
        first.send("handler/chunk.json")
        first.read()
        first.close()
        await { it.link == Link.Offline }

        val second = pairedOverUsb()
        assertEquals(expected("app/need_assets.json"), second.read())
        assertEquals(expected("app/need_chunk_rest.json"), second.read())
    }

    @Test
    fun `다른 파일의 chunk 는 버리고, 해시가 두 번 연달아 틀리면 그 연결에서는 더 받지 않는다`() {
        val handler = pairedOverUsb()
        handler.send("handler/layout.json")
        handler.read()
        handler.read()
        val wrong = Base64.getEncoder().encodeToString(ByteArray(idleFile.size.toInt()))

        handler.sendText("""{"type":"chunk","hash":"${"0".repeat(64)}","offset":0,"data":"$wrong"}""")
        handler.sendText("""{"type":"chunk","hash":"${idleFile.hash}","offset":0,"data":"$wrong"}""")
        assertEquals("처음부터 다시 받는다", expected("app/need_chunk.json"), handler.read())
        handler.sendText("""{"type":"chunk","hash":"${idleFile.hash}","offset":0,"data":"$wrong"}""")
        handler.send("handler/ping.json")

        assertEquals(expected("app/pong.json"), handler.read())
        assertEquals(false, idle.has(idleFile))
        assertEquals(0L, idle.received(idleFile.hash))
    }

    @Test
    fun `덱에서 편집한 배치를 보내고, 거절되면 받은 레이아웃으로 돌아간다`() {
        val handler = pairedOverUsb()
        handler.send("handler/layout.json")
        handler.read()
        handler.read()

        deck.startEdit()
        assertEquals(expected("app/editing.json"), handler.read())
        deck.press("cpu")
        deck.remove("mute")
        deck.move("browser", 1, 1)
        deck.finishEdit()
        assertEquals("편집 중의 누름은 보내지 않는다", expected("app/edit.json"), handler.read())
        assertEquals(json("""{"type":"editing","active":false}""".encodeToByteArray()), handler.read())

        handler.send("handler/edit_result_stale.json")
        assertEquals(layout.pages, await { it.sent == null }.pages)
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
    fun `요청하지 않은 asset 도 받아 두고, 그것을 가리키는 media 에는 다시 요청하지 않는다`() {
        val handler = pairedOverUsb()
        handler.send("handler/asset.json")
        await { it.assetRevision == 1 }
        val art = expected("handler/asset.json")["hash"]!!.jsonPrimitive.content
        handler.sendText("""{"type":"media","session":{"title":"곡 제목","art":"$art","playing":true}}""")
        handler.send("handler/ping.json")

        // need_assets 를 보냈다면 pong 보다 먼저 온다
        assertEquals(expected("app/pong.json"), handler.read())
        assertEquals(art, await { it.media != null }.media!!.art)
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
        assertEquals("need_chunk", handler.read()["type"]!!.jsonPrimitive.content)
        assertEquals("앨범 그림도 요청한다", "need_assets", handler.read()["type"]!!.jsonPrimitive.content)

        handler.send("handler/update_reset.json")
        handler.send("handler/media_none.json")
        val cleared = await { it.media == null }
        assertEquals("--", cleared.appearance(volume).value)
    }

    @Test
    fun `power 를 받으면 덱 화면을 끄고 켠다`() {
        val handler = pairedOverWifi()
        handler.send("handler/power.json")
        handler.sendText("""{"type":"power","screen_on":true}""")
        handler.send("handler/ping.json")

        assertEquals(expected("app/pong.json"), handler.read())
        assertEquals(listOf(false, true), screenOn)
    }

    @Test
    fun `페어링 확인 화면을 띄울 때는 덱 화면을 켠다`() {
        codePairing()
        assertEquals(listOf(true), screenOn)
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
        first.read()
        first.send("handler/update.json")
        first.send("handler/ping.json")
        first.read()

        val second = Handler(usb = false)
        second.send("handler/hello.json")
        second.read()
        second.send("handler/auth.json")
        second.read()
        second.encrypt(FrameKeys.of(key, handlerNonce, appNonce))

        first.assertClosed()
        val state = await { it.link == Link.Online("작업용 Mac", usb = false) }
        assertTrue("이전 연결에서 받은 상태는 버린다", state.overlays.isEmpty())
        second.send("handler/ping.json")
        assertEquals("need_assets", second.read()["type"]!!.jsonPrimitive.content)
        assertEquals("need_chunk", second.read()["type"]!!.jsonPrimitive.content)
        assertEquals(expected("app/pong.json"), second.read())
    }

    @Test
    fun `끊기면 오프라인이 되고 15초 침묵 제한이 걸려 있다`() {
        val handler = pairedOverUsb()
        assertEquals(15_000, accepted.single().soTimeout)

        handler.sendText("""{"type":"error","code":"bad_message","message":"bye"}""")
        await { it.link == Link.Offline }
    }

    @Test
    fun `미러링 목록과 영상을 덱에 옮기고 넣은 프레임과 멈춤을 알린다`() {
        val handler = pairedOverWifi()
        mirror.open()
        assertEquals(expected("app/mirror_sources.json"), handler.read())

        handler.send("handler/mirror_sources.json")
        // 창 아이콘이 캐시에 없으면 달라고 한다
        val icon = expected("handler/asset.json")["hash"]!!.jsonPrimitive.content
        assertEquals(listOf(icon), handler.read()["hashes"]!!.jsonArray.map { it.jsonPrimitive.content })
        val picking = awaitMirror { it is MirrorView.Picking && it.sources != null } as MirrorView.Picking
        assertEquals(listOf("display:1", "window:4021"), picking.sources!!.map { it.id })

        mirror.pick(picking.sources[0])
        assertEquals(expected("app/mirror_start.json"), handler.read())
        handler.send("handler/mirror_state.json")
        assertEquals(VideoSize(1280, 832), (awaitMirror { it is MirrorView.Watching && it.video != null } as MirrorView.Watching).video)

        handler.send("handler/mirror_frame.json")
        val frame = runBlocking { withTimeout(5000) { mirror.frames.receive() } }
        assertTrue(frame.key)
        mirror.ack(frame)
        assertEquals(expected("app/mirror_ack.json"), handler.read())

        mirror.close()
        assertEquals(expected("app/mirror_stop.json"), handler.read())
    }

    @Test
    fun `끊긴 동안 미러링을 멈추고 다시 연결되면 보던 화면을 새 번호로 요청한다`() {
        val first = pairedOverWifi()
        mirror.open()
        first.read()
        first.send("handler/mirror_sources.json")
        first.read()
        val source = (awaitMirror { it is MirrorView.Picking && it.sources != null } as MirrorView.Picking).sources!![0]
        mirror.pick(source)
        first.read()
        first.close()
        await { it.link == Link.Offline }

        val second = pairedOverWifi()
        val start = second.read()
        assertEquals("mirror_start", start["type"]!!.jsonPrimitive.content)
        assertEquals(2, start["stream"]!!.jsonPrimitive.int)
        assertEquals("display:1", start["source"]!!.jsonPrimitive.content)
    }

    private fun awaitMirror(condition: (MirrorView?) -> Boolean): MirrorView? =
        runBlocking { withTimeout(5000) { mirror.view.first(condition) } }
}
