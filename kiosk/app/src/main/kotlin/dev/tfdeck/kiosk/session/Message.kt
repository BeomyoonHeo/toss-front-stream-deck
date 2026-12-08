package dev.tfdeck.kiosk.session

import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.MediaSession
import dev.tfdeck.kiosk.deck.MirrorSource
import dev.tfdeck.kiosk.deck.Page
import dev.tfdeck.kiosk.deck.Patch
import dev.tfdeck.kiosk.deck.Stat

const val PROTOCOL = 4

/** 규격(protocol/README.md)의 메시지. 이름은 규격의 type 을 따른다. */
sealed interface Message

// handler → app
class HostHello(val protocol: Int, val hostId: String, val hostName: String, val nonce: ByteArray) : Message
class PairKey(val key: ByteArray) : Message
class PairBegin(val commitment: ByteArray) : Message
class PairReveal(val publicKey: ByteArray, val nonce: ByteArray) : Message
data object PairConfirm : Message
class LayoutMsg(val layout: Layout) : Message
class Asset(val hash: String, val data: ByteArray) : Message
class Update(val id: String, val patch: Patch) : Message
class Media(val session: MediaSession?) : Message
class Stats(val items: List<Stat>) : Message
class Chunk(val hash: String, val offset: Long, val data: ByteArray) : Message
class EditResult(val accepted: Boolean, val reason: String?) : Message
data object Ping : Message
class MirrorSources(val allowed: Boolean, val sources: List<MirrorSource>) : Message
class MirrorState(val stream: Int, val state: String, val width: Int?, val height: Int?) : Message
class MirrorFrame(val stream: Int, val seq: Long, val key: Boolean, val data: ByteArray) : Message
class Power(val screenOn: Boolean) : Message
class AppUpdate(val version: String, val hash: String, val size: Long) : Message

// app → handler
class DeviceHello(
    val deviceId: String,
    val nonce: ByteArray,
    val screen: Screen,
    val themes: List<ThemeInfo>,
    val pairedHostId: String?,
    val layoutHash: String?,
    val appVersion: String? = null,
) : Message
class PairPublic(val publicKey: ByteArray) : Message
class PairResult(val accepted: Boolean) : Message
class NeedAssets(val hashes: List<String>) : Message
class NeedChunk(val hash: String, val offset: Long) : Message
class Press(val id: String) : Message
class Editing(val active: Boolean) : Message
class Edit(val base: String, val pages: List<Page>) : Message
class Rotate(val rotation: Int) : Message
class Volume(val level: Float) : Message
data object Pong : Message
/** 미러링 목록을 달라는 것. 답은 [MirrorSources] 다. */
data object MirrorSourcesAsk : Message
class MirrorStart(val stream: Int, val source: String, val maxPx: Int) : Message
class MirrorAck(val stream: Int, val seq: Long) : Message
class MirrorStop(val stream: Int) : Message
/** [state] 는 "installing" 이나 "failed" 다. [message] 는 failed 일 때 사람이 읽을 까닭이다. */
class AppUpdateStatus(val state: String, val message: String? = null) : Message

// 양쪽
class Auth(val mac: ByteArray) : Message
class ErrorMsg(val code: String, val message: String) : Message

/** 회전하지 않은 상태의 화면 */
class Screen(val widthPx: Int, val heightPx: Int, val density: Float)

class ThemeInfo(val id: String, val name: String)
