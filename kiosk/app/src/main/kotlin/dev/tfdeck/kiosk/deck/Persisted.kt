package dev.tfdeck.kiosk.deck

import java.io.File

/** 페어링된 컴퓨터 */
class Host(val id: String, val name: String, val key: ByteArray)

/** 꺼져도 남는 것. 연결 중에 받은 상태는 여기에 없다. */
interface Persisted {
    val deviceId: String
    var host: Host?
    var layout: Layout?
}

/** 아이콘 캐시. 이름은 내용의 SHA-256 이다. */
interface Assets {
    operator fun get(hash: String): ByteArray?
    operator fun contains(hash: String): Boolean
    fun put(hash: String, data: ByteArray)
}

/** 보여 줄 대기 화면 파일 */
class IdleMedia(val path: String, val video: Boolean)

/**
 * 대기 화면 파일. 나눠 받으므로 덜 받은 파일도 남겨 두었다가 이어 받는다.
 * 새 파일을 다 받을 때까지는 이전 파일을 보여 준다.
 */
interface IdleFiles {
    /** 다 받아 확인했는가 */
    fun has(file: IdleFile): Boolean

    /** 받은 바이트 수 */
    fun received(hash: String): Long

    fun append(hash: String, data: ByteArray)

    /** 다 받은 파일의 해시를 확인한다. 맞으면 보관하고 이전 파일을 지운다. 틀리면 지우고 false 다. */
    fun finish(file: IdleFile): Boolean

    /** [current] 와, [current] 를 다 받기 전까지 보여 줄 이전 파일만 남긴다. */
    fun prune(current: IdleFile?)

    /** 보여 줄 파일. [current] 를 다 받았으면 그것, 아니면 이전 파일이다. 없으면 null(검은 화면). */
    fun shown(current: IdleFile?): IdleMedia?
}

/** 덱 앱 업데이트로 받는 APK. 나눠 받으므로 덜 받은 파일도 남겨 두었다가 이어 받는다. 한 번에 하나만 둔다. */
interface UpdateFiles {
    /** 받은 바이트 수 */
    fun received(hash: String): Long

    fun append(hash: String, data: ByteArray)

    /** 다 받은 파일의 해시를 확인한다. 맞으면 그 파일이고, 틀리면 지우고 null 이다. */
    fun finish(hash: String): File?

    /** [hash] 가 아닌 파일을 지운다 */
    fun keep(hash: String)
}
