package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Appearance
import dev.tfdeck.kiosk.deck.Buttons
import dev.tfdeck.kiosk.deck.Field
import dev.tfdeck.kiosk.deck.Idle
import dev.tfdeck.kiosk.deck.IdleFile
import dev.tfdeck.kiosk.deck.Key
import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.MediaSession
import dev.tfdeck.kiosk.deck.MirrorSource
import dev.tfdeck.kiosk.deck.Page
import dev.tfdeck.kiosk.deck.Patch
import dev.tfdeck.kiosk.deck.Reading
import dev.tfdeck.kiosk.deck.Stat
import java.io.DataInputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import java.util.Base64
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonObjectBuilder
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.floatOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.put

const val MAX_FRAME = 1 shl 20
const val MAX_IDLE_FILE = 64L shl 20
const val MAX_APP_FILE = 128L shl 20

/** 해석할 수 없는 메시지 */
class BadMessage(message: String) : Exception(message)

/** 프레임: 4바이트 길이(빅 엔디언) + JSON 본문. 연결이 끝났으면 EOFException. */
fun InputStream.readFrame(): ByteArray {
    val data = DataInputStream(this)
    val length = data.readInt()
    if (length !in 0..MAX_FRAME) throw IOException("프레임이 너무 크다: $length")
    return ByteArray(length).also(data::readFully)
}

fun OutputStream.writeFrame(body: ByteArray) {
    write(ByteBuffer.allocate(4).putInt(body.size).array())
    write(body)
    flush()
}

object Codec {
    /** 모르는 type 은 null 이다 (무시한다). 형식이 틀리면 [BadMessage]. */
    fun decode(body: ByteArray): Message? {
        val o = try {
            Json.parseToJsonElement(body.decodeToString()).jsonObject
        } catch (e: Exception) {
            throw BadMessage("JSON 객체가 아니다")
        }
        return when (o.string("type")) {
            "hello" -> HostHello(o.need("protocol") { it.intOrNull }, o.needString("host_id"), o.string("host_name") ?: "", o.needBytes("nonce"))
            "pair" -> PairKey(o.needBytes("key"))
            "pair_begin" -> PairBegin(o.needBytes("commitment"))
            "pair_reveal" -> PairReveal(o.needBytes("public_key"), o.needBytes("nonce"))
            "pair_confirm" -> PairConfirm
            "auth" -> Auth(o.needBytes("mac"))
            "layout" -> LayoutMsg(layout(o))
            "asset" -> Asset(o.needString("hash"), o.needBytes("data"))
            "update" -> Update(o.needString("id"), patch(o))
            "media" -> Media((o["session"] as? JsonObject)?.let(::media))
            "stats" -> Stats((o["items"] as? JsonArray ?: throw BadMessage("items")).map { stat(it as? JsonObject ?: throw BadMessage("item")) })
            "chunk" -> Chunk(o.needString("hash"), o.need("offset") { it.longOrNull }, o.needBytes("data"))
            "edit_result" -> EditResult(o.need("accepted") { it.booleanOrNull }, o.string("reason"))
            "mirror_sources" -> MirrorSources(
                o.need("allowed") { it.booleanOrNull },
                (o["sources"] as? JsonArray ?: throw BadMessage("sources")).mapNotNull { mirrorSource(it as? JsonObject ?: throw BadMessage("source")) },
            )
            "mirror_state" -> MirrorState(
                o.need("stream") { it.intOrNull }, o.needString("state"),
                o["width"].primitive()?.intOrNull, o["height"].primitive()?.intOrNull,
            )
            "mirror_frame" -> MirrorFrame(
                o.need("stream") { it.intOrNull }, o.need("seq") { it.longOrNull },
                o["key"].primitive()?.booleanOrNull ?: false, o.needBytes("data"),
            )
            "power" -> Power(o.need("screen_on") { it.booleanOrNull })
            "app_update" -> AppUpdate(o.needString("version"), o.needString("hash"), o.need("size") { it.longOrNull })
            "ping" -> Ping
            "error" -> ErrorMsg(o.string("code") ?: "", o.string("message") ?: "")
            else -> null
        }
    }

    fun encode(message: Message): ByteArray = buildJsonObject {
        when (message) {
            is DeviceHello -> {
                put("type", "hello")
                put("protocol", PROTOCOL)
                put("device_id", message.deviceId)
                put("nonce", message.nonce.base64())
                put("screen", buildJsonObject {
                    put("width_px", message.screen.widthPx)
                    put("height_px", message.screen.heightPx)
                    put("density", message.screen.density)
                })
                put("themes", buildJsonArray {
                    message.themes.forEach { add(buildJsonObject { put("id", it.id); put("name", it.name) }) }
                })
                put("paired_host_id", message.pairedHostId)
                put("layout_hash", message.layoutHash)
                message.appVersion?.let { put("app_version", it) }
            }
            is PairPublic -> { put("type", "pair_public"); put("public_key", message.publicKey.base64()) }
            is PairResult -> { put("type", "pair_result"); put("accepted", message.accepted) }
            is NeedAssets -> { put("type", "need_assets"); put("hashes", JsonArray(message.hashes.map(::JsonPrimitive))) }
            is NeedChunk -> { put("type", "need_chunk"); put("hash", message.hash); put("offset", message.offset) }
            is Press -> { put("type", "press"); put("id", message.id) }
            is Editing -> { put("type", "editing"); put("active", message.active) }
            is Rotate -> { put("type", "rotate"); put("rotation", message.rotation) }
            is Volume -> { put("type", "volume"); put("level", message.level) }
            is AppUpdateStatus -> { put("type", "app_update_status"); put("state", message.state); message.message?.let { put("message", it) } }
            is Edit -> {
                put("type", "edit")
                put("base", message.base)
                put("pages", buildJsonArray {
                    message.pages.forEach { page ->
                        add(buildJsonObject {
                            put("keys", buildJsonArray {
                                page.keys.sortedWith(Reading).forEach {
                                    add(buildJsonObject { put("id", it.id); put("x", it.x); put("y", it.y); put("w", it.w); put("h", it.h) })
                                }
                            })
                        })
                    }
                })
            }
            is Pong -> put("type", "pong")
            is MirrorSourcesAsk -> put("type", "mirror_sources")
            is MirrorStart -> { put("type", "mirror_start"); put("stream", message.stream); put("source", message.source); put("max_px", message.maxPx) }
            is MirrorAck -> { put("type", "mirror_ack"); put("stream", message.stream); put("seq", message.seq) }
            is MirrorStop -> { put("type", "mirror_stop"); put("stream", message.stream) }
            is Auth -> { put("type", "auth"); put("mac", message.mac.base64()) }
            is ErrorMsg -> { put("type", "error"); put("code", message.code); put("message", message.message) }
            else -> throw IllegalArgumentException("app 이 보내는 메시지가 아니다: $message")
        }
    }.toString().encodeToByteArray()

    private fun layout(o: JsonObject): Layout {
        val rotation = o["rotation"].primitive()?.intOrNull ?: 0
        if (rotation !in setOf(0, 90, 180, 270)) throw BadMessage("rotation: $rotation")
        val columns = o.need("columns") { it.intOrNull }
        val rows = o.need("rows") { it.intOrNull }
        if (columns !in 1..12 || rows !in 1..12) throw BadMessage("columns, rows: $columns, $rows")
        val ids = mutableSetOf<String>()
        val pages = (o["pages"] as? JsonArray ?: throw BadMessage("pages")).map { page ->
            val keys = (page as? JsonObject)?.get("keys") as? JsonArray ?: throw BadMessage("keys")
            val placed = mutableListOf<Key>()
            for (k in keys) {
                val key = k as? JsonObject ?: throw BadMessage("key")
                val id = key.needString("id")
                if (id.startsWith("media.")) throw BadMessage("예약된 id: $id")
                val item = Key(
                    id,
                    key.need("x") { it.intOrNull }, key.need("y") { it.intOrNull },
                    key.need("w") { it.intOrNull }, key.need("h") { it.intOrNull },
                    key.string("kind"), appearance(key),
                    Buttons.entries.firstOrNull { it.name.lowercase() == key.string("buttons") } ?: Buttons.LARGE,
                )
                // 칸을 벗어나거나, 앞에 나온 키와 겹치거나, id 가 이미 나온 키는 그리지 않는다
                if (item.inside(columns, rows) && placed.none { it overlaps item } && ids.add(id)) placed += item
            }
            Page(placed.sortedWith(Reading))
        }.ifEmpty { listOf(Page(emptyList())) }
        return Layout(o.needString("hash"), rotation, columns, rows, o.string("theme"), pages, (o["idle"] as? JsonObject)?.let(::idle))
    }

    /** 대기 화면. 모르는 종류나 64 MiB 를 넘는 파일은 없는 것으로 본다. */
    private fun idle(o: JsonObject): Idle {
        val file = (o["file"] as? JsonObject)?.let { f ->
            val kind = f.needString("kind")
            val size = f.need("size") { it.longOrNull }
            IdleFile(f.needString("hash"), video = kind == "video", size).takeIf { kind in setOf("image", "video") && size in 1..MAX_IDLE_FILE }
        }
        return Idle(o.need("after_s") { it.intOrNull }.coerceAtLeast(10), file)
    }

    /** 모르는 종류는 건너뛴다. 미리보기를 읽지 못하면 미리보기 없이 둔다. */
    private fun mirrorSource(o: JsonObject): MirrorSource? {
        val kind = o.needString("kind")
        if (kind != "display" && kind != "window") return null
        return MirrorSource(
            id = o.needString("id"),
            display = kind == "display",
            name = o.string("name") ?: "",
            app = o.string("app"),
            icon = o.string("icon"),
            width = o["width"].primitive()?.intOrNull ?: 0,
            height = o["height"].primitive()?.intOrNull ?: 0,
            thumb = o.string("thumb")?.let { runCatching { Base64.getDecoder().decode(it) }.getOrNull() },
        )
    }

    private fun appearance(o: JsonObject) = Appearance(
        icon = o.string("icon"),
        tint = o["tint"].primitive()?.booleanOrNull,
        label = o.string("label"),
        value = o.string("value"),
        on = o["on"].primitive()?.booleanOrNull,
        level = o["level"].primitive()?.floatOrNull?.coerceIn(0f, 1f),
    )

    /** 들어 있는 필드만 바뀐다. null 은 기본 모양으로 되돌린다는 뜻이다. */
    private fun patch(o: JsonObject): Patch {
        val names = mapOf(
            "icon" to Field.ICON, "tint" to Field.TINT, "label" to Field.LABEL,
            "value" to Field.VALUE, "on" to Field.ON, "level" to Field.LEVEL,
        )
        val reset = names.filterKeys { o[it] is JsonNull }.values.toSet()
        return Patch(appearance(o), reset)
    }

    private fun media(o: JsonObject) = MediaSession(
        app = o.string("app"),
        title = o.string("title"),
        artist = o.string("artist"),
        art = o.string("art"),
        playing = o.need("playing") { it.booleanOrNull },
        positionMs = o["position_ms"].primitive()?.longOrNull,
        durationMs = o["duration_ms"].primitive()?.longOrNull,
    )

    private fun stat(o: JsonObject) = Stat(o.needString("label"), o.needString("value"), o["level"].primitive()?.floatOrNull?.coerceIn(0f, 1f))

    private fun Any?.primitive(): JsonPrimitive? = (this as? JsonPrimitive)?.takeUnless { it is JsonNull }

    private fun JsonObject.string(name: String): String? = this[name].primitive()?.takeIf { it.isString }?.content

    private fun JsonObject.needString(name: String): String = string(name) ?: throw BadMessage(name)

    private fun <T : Any> JsonObject.need(name: String, read: (JsonPrimitive) -> T?): T =
        this[name].primitive()?.let(read) ?: throw BadMessage(name)

    private fun JsonObject.needBytes(name: String): ByteArray = try {
        Base64.getDecoder().decode(needString(name))
    } catch (e: IllegalArgumentException) {
        throw BadMessage(name)
    }

    private fun ByteArray.base64(): String = Base64.getEncoder().encodeToString(this)

    private fun JsonObjectBuilder.put(name: String, value: String?) =
        put(name, value?.let(::JsonPrimitive) ?: JsonNull)
}
