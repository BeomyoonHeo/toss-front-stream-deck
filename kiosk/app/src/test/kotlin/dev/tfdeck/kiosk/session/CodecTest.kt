package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Appearance
import dev.tfdeck.kiosk.deck.Buttons
import dev.tfdeck.kiosk.deck.Field
import dev.tfdeck.kiosk.deck.Idle
import dev.tfdeck.kiosk.deck.IdleFile
import dev.tfdeck.kiosk.deck.Key
import dev.tfdeck.kiosk.deck.MEDIA
import dev.tfdeck.kiosk.deck.Page
import dev.tfdeck.kiosk.deck.SYSTEM
import dev.tfdeck.kiosk.deck.Stat
import dev.tfdeck.kiosk.deck.VOLUME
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
        assertEquals(4, hello.protocol)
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
        val keys = layout.pages[0].keys
        assertEquals(listOf("browser", "volume", "mute", "cpu", "music"), keys.map { it.id })
        assertEquals(Key("volume", 1, 0, 2, 1, base = Appearance(icon = keys[1].base.icon, tint = true, label = "볼륨", value = "--", level = 0f)), keys[1])
        assertEquals(false, keys[2].base.on)
        assertEquals(Key("music", 0, 3, 3, 2, kind = MEDIA, buttons = Buttons.SMALL), keys[4])
        assertEquals(keys[4], layout.media)
        assertEquals(listOf("memory"), layout.pages[1].keys.map { it.id })
        assertEquals(2, layout.icons.size)

        val file = layout.idle!!.file!!
        assertEquals(300, layout.idle!!.afterS)
        assertEquals(64, file.hash.length)
        assertEquals(false, file.video)
        assertEquals(166L, file.size)
    }

    @Test
    fun `칸을 벗어나거나 앞의 키와 겹치거나 id 가 겹치는 키는 빼고 읽는 순서로 놓는다`() {
        val layout = (
            Codec.decode(
                """{"type":"layout","hash":"h","columns":3,"rows":2,"pages":[{"keys":[
                  {"id":"b","x":1,"y":1,"w":1,"h":1},
                  {"id":"a","x":0,"y":0,"w":2,"h":1},
                  {"id":"over","x":1,"y":0,"w":1,"h":1},
                  {"id":"out","x":2,"y":1,"w":2,"h":1},
                  {"id":"zero","x":2,"y":0,"w":0,"h":1},
                  {"id":"b","x":2,"y":0,"w":1,"h":1},
                  {"id":"future","kind":"slider","x":0,"y":1,"w":1,"h":1}
                ]}]}""".encodeToByteArray(),
            ) as LayoutMsg
            ).layout

        assertEquals(listOf("a", "future", "b"), layout.pages.single().keys.map { it.id })
        assertNull(layout.idle)
    }

    @Test
    fun `재생 버튼 크기가 없거나 모르는 값이면 크게로 읽는다`() {
        fun buttons(field: String) = (
            Codec.decode("""{"type":"layout","hash":"h","columns":3,"rows":2,"pages":[{"keys":[{"id":"m","kind":"media","x":0,"y":0,"w":3,"h":2$field}]}]}""".encodeToByteArray()) as LayoutMsg
            ).layout.media!!.buttons

        assertEquals(Buttons.LARGE, buttons(""))
        assertEquals(Buttons.LARGE, buttons(",\"buttons\":\"huge\""))
        assertEquals(Buttons.MEDIUM, buttons(",\"buttons\":\"medium\""))
    }

    @Test
    fun `대기 화면 파일이 너무 크거나 모르는 종류면 파일이 없는 것으로 본다`() {
        fun idle(json: String) = (Codec.decode("""{"type":"layout","hash":"h","columns":1,"rows":1,"pages":[{"keys":[]}],"idle":$json}""".encodeToByteArray()) as LayoutMsg).layout.idle

        val hash = "0".repeat(64)
        assertEquals(Idle(30, IdleFile(hash, video = true, 1000)), idle("""{"after_s":30,"file":{"hash":"$hash","kind":"video","size":1000}}"""))
        assertEquals(Idle(30, null), idle("""{"after_s":30,"file":{"hash":"$hash","kind":"video","size":${(64L shl 20) + 1}}}"""))
        assertEquals(Idle(30, null), idle("""{"after_s":30,"file":{"hash":"$hash","kind":"gif","size":1000}}"""))
        assertEquals("10초보다 짧으면 10초", Idle(10, null), idle("""{"after_s":3,"file":null}"""))
    }

    @Test
    fun `chunk 와 edit_result 를 읽는다`() {
        val first = decode("handler/chunk.json") as Chunk
        val rest = decode("handler/chunk_rest.json") as Chunk
        assertEquals(0L to 64, first.offset to first.data.size)
        assertEquals(64L, rest.offset)
        assertEquals(first.hash, rest.hash)

        assertEquals(true, (decode("handler/edit_result.json") as EditResult).accepted)
        val stale = decode("handler/edit_result_stale.json") as EditResult
        assertEquals(false to "stale", stale.accepted to stale.reason)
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
    fun `media, stats, asset, ping, error 를 읽는다`() {
        val media = (decode("handler/media.json") as Media).session!!
        assertEquals("Spotify", media.app)
        assertEquals("곡 제목", media.title)
        assertEquals(true, media.playing)
        assertEquals(63000L to 215000L, media.positionMs to media.durationMs)
        assertNull((decode("handler/media_none.json") as Media).session)

        val stats = (decode("handler/stats.json") as Stats).items
        assertEquals(listOf(Stat("CPU", "12%", .12f), Stat("온도", "51°C", .51f), Stat("전력", "6W")), stats)
        val system = (decode("handler/layout_system.json") as LayoutMsg).layout
        assertEquals(Key("system", 0, 0, 3, 2, kind = SYSTEM), system.pages.single().keys.single())
        assertEquals("system", system.system?.id)
        val volume = (decode("handler/layout_volume.json") as LayoutMsg).layout
        val widget = Key("volume", 1, 1, 1, 1, kind = VOLUME, base = Appearance(label = "볼륨", value = "--", on = false, level = 0f))
        assertEquals(widget, volume.pages.single().keys.single())

        val asset = decode("handler/asset.json") as Asset
        assertEquals(64, asset.hash.length)
        assertArrayEquals(byteArrayOf(0x89.toByte(), 'P'.code.toByte(), 'N'.code.toByte(), 'G'.code.toByte()), asset.data.copyOf(4))

        assertEquals(Ping, decode("handler/ping.json"))
        assertEquals("auth_failed", (decode("error.json") as ErrorMsg).code)
    }

    @Test
    fun `power 를 읽는다`() {
        assertEquals(false, (decode("handler/power.json") as Power).screenOn)
    }

    @Test
    fun `덱 앱 업데이트 메시지는 예제와 같다`() {
        val update = decode("handler/app_update.json") as AppUpdate
        assertEquals("4.1.0", update.version)
        assertEquals(22L, update.size)
        assertEquals(sha256("TF Deck 덱 앱 예제".encodeToByteArray()), update.hash)

        assertEquals(json(fixture("app/app_update_status.json")), json(Codec.encode(AppUpdateStatus("installing"))))
        assertEquals(json(fixture("app/app_update_failed.json")), json(Codec.encode(AppUpdateStatus("failed", "덱 앱을 설치하지 못했어요"))))
    }

    private fun sha256(data: ByteArray) = java.security.MessageDigest.getInstance("SHA-256").digest(data).joinToString("") { "%02x".format(it) }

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
            appVersion = "4.0.0",
        )
        assertEquals(hello, json(Codec.encode(sent)))

        val layout = (decode("handler/layout.json") as LayoutMsg).layout
        assertEquals(json(fixture("app/need_assets.json")), json(Codec.encode(NeedAssets(layout.icons.toList()))))
        val file = layout.idle!!.file!!
        assertEquals(json(fixture("app/need_chunk.json")), json(Codec.encode(NeedChunk(file.hash, 0))))
        assertEquals(json(fixture("app/need_chunk_rest.json")), json(Codec.encode(NeedChunk(file.hash, 64))))
        assertEquals(json(fixture("app/editing.json")), json(Codec.encode(Editing(true))))
        assertEquals(json(fixture("app/pair_result.json")), json(Codec.encode(PairResult(true))))
        val appPublic = json(fixture("app/pair_public.json"))["public_key"].toString().trim('"')
        assertEquals(json(fixture("app/pair_public.json")), json(Codec.encode(PairPublic(bytes(appPublic)))))
        assertEquals(json(fixture("app/press.json")), json(Codec.encode(Press("browser"))))
        assertEquals(json(fixture("app/rotate.json")), json(Codec.encode(Rotate(270))))
        assertEquals(json(fixture("app/volume.json")), json(Codec.encode(Volume(.52f))))
        assertEquals(json(fixture("app/pong.json")), json(Codec.encode(Pong)))
        assertEquals(json(fixture("error.json")), json(Codec.encode(ErrorMsg("auth_failed", "페어링된 컴퓨터가 아니다"))))
    }

    @Test
    fun `미러링 메시지를 읽고 보낸다`() {
        val list = decode("handler/mirror_sources.json") as MirrorSources
        assertTrue(list.allowed)
        val (display, window) = list.sources
        assertEquals(listOf("display:1", "window:4021"), list.sources.map { it.id })
        assertTrue(display.display)
        assertEquals("내장 디스플레이" to (1512 to 982), display.name to (display.width to display.height))
        assertTrue(display.thumb!!.size > 2 && display.thumb!![0] == 0xFF.toByte() && display.thumb!![1] == 0xD8.toByte())
        assertEquals(Triple("회의록", "메모", json(fixture("handler/asset.json"))["hash"].toString().trim('"')), Triple(window.name, window.app, window.icon))
        assertEquals(false, (decode("handler/mirror_sources_denied.json") as MirrorSources).allowed)

        val playing = decode("handler/mirror_state.json") as MirrorState
        assertEquals(listOf<Any?>(1, "playing", 1280, 832), listOf(playing.stream, playing.state, playing.width, playing.height))
        val ended = decode("handler/mirror_state_ended.json") as MirrorState
        assertEquals(listOf<Any?>("ended", null), listOf(ended.state, ended.width))
        val frame = decode("handler/mirror_frame.json") as MirrorFrame
        assertEquals(listOf<Any?>(1, 0L, true), listOf(frame.stream, frame.seq, frame.key))
        assertArrayEquals(byteArrayOf(0, 0, 0, 1, 0x67), frame.data.copyOf(5))

        assertEquals(json(fixture("app/mirror_sources.json")), json(Codec.encode(MirrorSourcesAsk)))
        assertEquals(json(fixture("app/mirror_start.json")), json(Codec.encode(MirrorStart(1, "display:1", 1280))))
        assertEquals(json(fixture("app/mirror_ack.json")), json(Codec.encode(MirrorAck(1, 0))))
        assertEquals(json(fixture("app/mirror_stop.json")), json(Codec.encode(MirrorStop(1))))
        // 모르는 종류의 화면은 건너뛴다
        val future = Codec.decode("""{"type":"mirror_sources","allowed":true,"sources":[{"id":"x","kind":"tab"}]}""".encodeToByteArray()) as MirrorSources
        assertEquals(0, future.sources.size)
    }

    @Test
    fun `edit 는 키마다 자리와 크기만 읽는 순서로 보낸다`() {
        val layout = (decode("handler/layout.json") as LayoutMsg).layout
        // mute 를 빼고 browser 를 cpu 자리로 옮겨 cpu 가 비킨 배치. 순서는 일부러 섞었다.
        val first = layout.pages[0].keys.filter { it.id != "mute" }.map {
            when (it.id) {
                "browser" -> it.copy(x = 1, y = 1)
                "cpu" -> it.copy(x = 0, y = 1)
                else -> it
            }
        }

        val sent = Codec.encode(Edit("b7e2", listOf(Page(first), layout.pages[1])))

        assertEquals(json(fixture("app/edit.json")), json(sent))
    }

    @Test
    fun `페어링 전의 hello 는 빈 값을 null 로 보낸다`() {
        val sent = json(Codec.encode(DeviceHello("d", ByteArray(16), Screen(800, 1280, 1.75f), emptyList(), null, null)))

        assertEquals("null", sent["paired_host_id"].toString())
        assertEquals("null", sent["layout_hash"].toString())
        assertNull(sent["app_version"])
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
