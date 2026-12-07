package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Assets
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.DeckEvent
import dev.tfdeck.kiosk.deck.Host
import dev.tfdeck.kiosk.deck.IdleFiles
import dev.tfdeck.kiosk.deck.Mirror
import dev.tfdeck.kiosk.deck.MirrorEvent
import dev.tfdeck.kiosk.deck.Persisted
import dev.tfdeck.kiosk.deck.Prompt
import dev.tfdeck.kiosk.deck.VideoFrame
import dev.tfdeck.kiosk.deck.VideoSize
import dev.tfdeck.kiosk.transport.Connection
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.ReceiveChannel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException
import java.security.KeyPair
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.concurrent.atomic.AtomicReference
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

private const val SILENCE_MS = 15_000
private const val MAX_ASSET = 512 * 1024
private const val MAX_CHUNK = 512 * 1024

/** 규격의 접속 순서를 지키고, 메시지를 덱에 옮긴다. */
class Session(
    private val deck: Deck,
    private val saved: Persisted,
    private val assets: Assets,
    private val idle: IdleFiles,
    private val screen: Screen,
    private val themes: List<ThemeInfo>,
    private val mirror: Mirror = Mirror(maxOf(screen.widthPx, screen.heightPx)),
    private val newNonce: () -> ByteArray = { ByteArray(16).also(SecureRandom()::nextBytes) },
    private val newKeyPair: () -> KeyPair = Pairing::newKeyPair,
    /** 코드 페어링에서 양쪽 승인을 기다리는 시간 */
    private val pairWaitMs: Long = 60_000,
    /** 덱 화면을 켜거나 끈다. 컴퓨터의 power 와 페어링 확인 화면이 부른다. */
    private val setScreenOn: (Boolean) -> Unit = {},
    /** hello 로 알리는 덱 앱 버전 */
    private val appVersion: String? = null,
) {
    private val current = AtomicReference<Connection?>()
    private val active = Mutex()

    /** 연결 하나를 끝날 때까지 다룬다. */
    suspend fun serve(connection: Connection): Unit = withContext(Dispatchers.IO) {
        connection.readTimeoutMs = SILENCE_MS
        val wire = Wire(connection)
        // 읽기는 여기 한 곳에서만 한다. 사람의 답을 기다리는 동안에도 ping 을 받을 수 있다.
        // 읽다가 난 예외(끊김, 해석 실패, 틀린 태그)는 받는 쪽에서 다시 던져진다.
        val inbox = Channel<Message>()
        launch {
            try {
                while (true) inbox.send(wire.receive())
            } catch (e: Exception) {
                inbox.close(e)
            }
        }
        try {
            val host = greet(wire, inbox) ?: return@withContext
            // 세션은 하나다. 이전 연결이 물러난 뒤에 이어받는다.
            current.getAndSet(connection)?.close()
            active.withLock {
                deck.connected(host.name, usb = connection.isLoopback)
                mirror.connected()
                try {
                    converse(wire, inbox, host)
                } finally {
                    deck.disconnected()
                    mirror.disconnected()
                }
            }
        } catch (e: BadMessage) {
            wire.refuse("bad_message", e.message ?: "")
        } catch (e: IOException) {
            // 끊겼다. 다시 접속하는 쪽은 handler 다.
        } finally {
            current.compareAndSet(connection, null)
            connection.close()
            // 읽은 것을 넘겨주려고 기다리는 중이어도 끝나게 한다
            inbox.cancel()
        }
    }

    /** 인사와 확인. 상대가 확인되면 그 컴퓨터를, 거절했으면 null 을 돌려준다. */
    private suspend fun greet(c: Wire, inbox: ReceiveChannel<Message>): Host? {
        val hello = inbox.receive() as? HostHello ?: throw BadMessage("hello 가 먼저 와야 한다")
        if (hello.protocol != PROTOCOL) return c.refuse("unsupported_protocol", "이 기기는 protocol $PROTOCOL 만 안다")

        val nonce = newNonce()
        val paired = saved.host
        c.send(DeviceHello(saved.deviceId, nonce, screen, themes, paired?.id, saved.layout?.hash, appVersion))

        if (c.isLoopback && paired?.id == hello.hostId) return paired
        return when (val next = inbox.receive()) {
            is PairBegin -> pairByCode(c, inbox, hello, next)?.let { authAfterPairing(c, inbox, hello, nonce, it) }
            is PairKey -> pair(c, hello.hostId, hello.hostName, next.key)
            is Auth -> {
                if (c.isLoopback) throw BadMessage("페어링되지 않은 컴퓨터다")
                if (paired == null) return c.refuse("not_paired", "먼저 페어링해야 한다")
                authenticate(c, next, hello, nonce, paired)
            }
            else -> throw BadMessage(if (c.isLoopback) "페어링되지 않은 컴퓨터다" else "auth 가 와야 한다")
        }
    }

    /** handler 의 auth 를 확인하고 답한다. 이 뒤로 오가는 프레임은 암호화한다. */
    private fun authenticate(c: Wire, auth: Auth, hello: HostHello, nonce: ByteArray, host: Host): Host? {
        val expected = hmac(host.key, "handler", nonce, hello.nonce)
        if (host.id != hello.hostId || !MessageDigest.isEqual(expected, auth.mac)) {
            return c.refuse("auth_failed", "페어링된 컴퓨터가 아니다")
        }
        c.sendThenEncrypt(Auth(hmac(host.key, "app", hello.nonce, nonce)), FrameKeys.of(host.key, hello.nonce, nonce))
        return host
    }

    /** 코드 페어링이 끝나면 새 키로 auth 를 주고받는다. 승인 전에 보낸 ping 이 먼저 올 수 있다. */
    private suspend fun authAfterPairing(c: Wire, inbox: ReceiveChannel<Message>, hello: HostHello, nonce: ByteArray, host: Host): Host? {
        while (true) {
            when (val m = inbox.receive()) {
                is Ping -> c.send(Pong)
                is Auth -> return authenticate(c, m, hello, nonce, host)
                else -> throw BadMessage("페어링 뒤에는 auth 가 와야 한다")
            }
        }
    }

    /**
     * 코드 페어링. 덱과 컴퓨터 양쪽에서 사람이 같은 코드를 보고 승인해야 키를 저장한다.
     * 승인을 기다리는 동안에도 ping 에 답한다. 컴퓨터는 15초 동안 답이 없으면 끊는다.
     */
    private suspend fun pairByCode(c: Wire, inbox: ReceiveChannel<Message>, hello: HostHello, begin: PairBegin): Host? {
        if (begin.commitment.size != 32) throw BadMessage("commitment 는 32바이트다")
        val mine = newKeyPair()
        val myPublic = Pairing.encode(mine.public)
        c.send(PairPublic(myPublic))

        val reveal = inbox.receive() as? PairReveal ?: throw BadMessage("pair_reveal 이 와야 한다")
        if (reveal.nonce.size != 16 || !MessageDigest.isEqual(Pairing.commitment(reveal.publicKey, reveal.nonce), begin.commitment)) {
            return c.refuse("pair_failed", "commitment 가 맞지 않는다")
        }
        val theirs = Pairing.decode(reveal.publicKey) ?: return c.refuse("pair_failed", "공개 키가 잘못됐다")
        val code = Pairing.code(reveal.publicKey, myPublic, reveal.nonce)
        val key = Pairing.key(Pairing.shared(mine.private, theirs), reveal.nonce, reveal.publicKey, myPublic)
        val previous = saved.host
        val prompt = Prompt(hello.hostName, code, replacing = previous != null && previous.id != hello.hostId)

        return coroutineScope {
            val answer = async { ask(prompt) }
            var deckSaid: Boolean? = null
            var confirmed = false
            var refused = false
            withTimeoutOrNull(pairWaitMs) {
                while (deckSaid != false && !refused && !(deckSaid == true && confirmed)) {
                    select {
                        if (deckSaid == null) answer.onAwait { deckSaid = it }
                        inbox.onReceive { m ->
                            when (m) {
                                is PairConfirm -> confirmed = true
                                is Ping -> c.send(Pong)
                                is ErrorMsg -> refused = true
                                else -> throw BadMessage("코드를 확인하는 중에 올 수 없는 메시지다")
                            }
                        }
                    }
                }
            }
            answer.cancel()
            when {
                // 컴퓨터가 거절했다. 끊는 쪽은 컴퓨터다.
                refused -> null
                deckSaid == true && confirmed -> adopt(hello.hostId, hello.hostName, key).also { c.send(PairResult(true)) }
                // 덱에서 거절했거나 시간이 지났다
                else -> {
                    c.send(PairResult(false))
                    null
                }
            }
        }
    }

    private suspend fun pair(c: Wire, hostId: String, hostName: String, key: ByteArray): Host? {
        if (!c.isLoopback) throw BadMessage("pair 는 USB 접속에서만 쓴다")
        if (key.size != 32) throw BadMessage("key 는 32바이트다")
        val paired = saved.host
        val accepted = paired == null || paired.id == hostId || ask(Prompt(hostName, code = null, replacing = true))
        c.send(PairResult(accepted))
        if (!accepted) return null
        return adopt(hostId, hostName, key)
    }

    /** 확인 화면은 덱 화면이 꺼져 있어도 보여야 한다 */
    private suspend fun ask(prompt: Prompt): Boolean {
        setScreenOn(true)
        return deck.ask(prompt)
    }

    /** 페어링을 저장한다. 다른 컴퓨터에서 바뀌었으면 이전 컴퓨터의 레이아웃과 대기 화면을 새 컴퓨터에 보여 주지 않는다. */
    private fun adopt(hostId: String, hostName: String, key: ByteArray): Host {
        val paired = saved.host
        if (paired != null && paired.id != hostId) {
            saved.layout = null
            deck.setLayout(null)
            idle.prune(null)
        }
        return Host(hostId, hostName, key).also { saved.host = it }
    }

    private suspend fun converse(c: Wire, inbox: ReceiveChannel<Message>, host: Host) = coroutineScope {
        val outgoing = launch {
            try {
                for (event in deck.events) {
                    c.send(
                        when (event) {
                            is DeckEvent.Press -> Press(event.id)
                            is DeckEvent.Editing -> Editing(event.active)
                            is DeckEvent.Edit -> Edit(event.base, event.pages)
                            is DeckEvent.Rotate -> Rotate(event.landscape)
                            is DeckEvent.Volume -> Volume(event.level)
                        },
                    )
                }
            } catch (e: IOException) {
                c.close()
            }
        }
        val mirroring = launch {
            try {
                for (event in mirror.events) {
                    c.send(
                        when (event) {
                            MirrorEvent.Sources -> MirrorSourcesAsk
                            is MirrorEvent.Start -> MirrorStart(event.stream, event.source, event.maxPx)
                            is MirrorEvent.Ack -> MirrorAck(event.stream, event.seq)
                            is MirrorEvent.Stop -> MirrorStop(event.stream)
                        },
                    )
                }
            } catch (e: IOException) {
                c.close()
            }
        }
        try {
            val asked = mutableSetOf<String>()
            fun need(hashes: Collection<String?>) {
                val missing = hashes.filterNotNull().filter { it !in assets && asked.add(it) }
                if (missing.isNotEmpty()) c.send(NeedAssets(missing))
            }
            val download = Download(c)
            need(deck.state.value.layout?.icons.orEmpty())
            download.next()
            while (true) {
                when (val m = inbox.receive()) {
                    is LayoutMsg -> {
                        saved.layout = m.layout
                        deck.setLayout(m.layout)
                        idle.prune(m.layout.idle?.file)
                        need(m.layout.icons)
                        download.next()
                    }
                    is Asset -> if (m.data.size <= MAX_ASSET && sha256(m.data) == m.hash) {
                        assets.put(m.hash, m.data)
                        deck.assetArrived()
                    }
                    is Chunk -> download.receive(m)
                    is Update -> {
                        deck.update(m.id, m.patch)
                        need(listOf(m.patch.set.icon))
                    }
                    is Media -> {
                        deck.setMedia(m.session)
                        need(listOf(m.session?.art))
                    }
                    is Stats -> deck.setStats(m.items)
                    is Power -> setScreenOn(m.screenOn)
                    is EditResult -> deck.editResult(m.accepted)
                    is MirrorSources -> {
                        mirror.sourcesArrived(m.allowed, m.sources)
                        need(m.sources.map { it.icon })
                    }
                    is MirrorState -> mirror.stateArrived(
                        m.stream, m.state,
                        if (m.width != null && m.height != null && m.width > 0 && m.height > 0) VideoSize(m.width, m.height) else null,
                    )
                    is MirrorFrame -> mirror.frameArrived(VideoFrame(m.stream, m.seq, m.key, m.data))
                    is Ping -> c.send(Pong)
                    is PairKey -> pair(c, host.id, host.name, m.key)
                    is ErrorMsg -> break
                    else -> throw BadMessage("순서에 맞지 않는 메시지다")
                }
            }
        } finally {
            outgoing.cancel()
            mirroring.cancel()
        }
    }

    /**
     * 대기 화면 파일을 나눠 받는다. need_chunk 하나에 chunk 하나씩, 한 번에 하나만 오간다.
     * 해시가 두 번 연달아 틀리면 이 연결에서는 더 받지 않는다.
     */
    private inner class Download(private val c: Wire) {
        /** need_chunk 를 보내고 답을 기다리는 파일 */
        private var asking: String? = null
        private var failures = 0

        /** 지금 layout 의 파일을 다 갖고 있지 않으면 받은 데부터 요청한다. */
        fun next() {
            val file = saved.layout?.idle?.file ?: return
            if (asking == file.hash || failures >= 2 || idle.has(file)) return
            asking = file.hash
            c.send(NeedChunk(file.hash, idle.received(file.hash)))
        }

        /** 지금 받는 파일이 아니거나 받은 바이트 수와 이어지지 않는 chunk 는 버린다. */
        fun receive(m: Chunk) {
            if (m.hash != asking) return
            asking = null
            val file = saved.layout?.idle?.file?.takeIf { it.hash == m.hash } ?: return
            val received = idle.received(file.hash)
            if (m.offset != received || m.data.isEmpty() || m.data.size > MAX_CHUNK || received + m.data.size > file.size) return
            idle.append(file.hash, m.data)
            if (received + m.data.size == file.size) {
                if (idle.finish(file)) {
                    failures = 0
                    deck.assetArrived()
                } else {
                    failures++
                }
            }
            next()
        }
    }

    /** 연결 하나의 프레임. [sendThenEncrypt] 뒤로는 보내는 프레임을 암호화하고 받는 프레임을 푼다. */
    private class Wire(private val connection: Connection) {
        val isLoopback get() = connection.isLoopback

        /** 읽는 쪽(한 곳)만 쓴다. 바꾸는 쪽은 [sendThenEncrypt] 이다. */
        @Volatile
        private var incoming: FrameCipher? = null

        /** 보내는 잠금 안에서만 쓴다 */
        private var outgoing: FrameCipher? = null

        /** 모르는 type 은 건너뛴다. 태그가 틀리면 끊긴 것으로 보고 아무것도 보내지 않는다. */
        fun receive(): Message {
            while (true) {
                val frame = connection.input.readFrame()
                val body = incoming?.let { it.open(frame) ?: throw IOException("태그가 맞지 않는다") } ?: frame
                Codec.decode(body)?.let { return it }
            }
        }

        fun send(message: Message) = synchronized(this) { write(message) }

        /**
         * [message] 는 그대로 보내고, 그 뒤로 오가는 프레임을 암호화한다.
         * 상대는 이 메시지를 받기 전에는 아무것도 보내지 않으므로, 푸는 쪽은 보내기 전에 켠다.
         */
        fun sendThenEncrypt(message: Message, keys: FrameKeys) = synchronized(this) {
            incoming = FrameCipher(keys.handler)
            write(message)
            outgoing = FrameCipher(keys.app)
        }

        /** error 를 보낸 쪽이 바로 끊는다. 닫는 일은 [serve] 가 한다. */
        fun refuse(code: String, message: String): Nothing? {
            try {
                send(ErrorMsg(code, message))
            } catch (e: IOException) {
                // 이미 끊겼다
            }
            return null
        }

        fun close() = connection.close()

        private fun write(message: Message) {
            val body = Codec.encode(message)
            connection.output.writeFrame(outgoing?.seal(body) ?: body)
        }
    }

    private fun hmac(key: ByteArray, role: String, first: ByteArray, second: ByteArray): ByteArray =
        Mac.getInstance("HmacSHA256").run {
            init(SecretKeySpec(key, "HmacSHA256"))
            update(role.encodeToByteArray())
            update(first)
            update(second)
            doFinal()
        }

    private fun sha256(data: ByteArray): String =
        MessageDigest.getInstance("SHA-256").digest(data).joinToString("") { "%02x".format(it) }
}
