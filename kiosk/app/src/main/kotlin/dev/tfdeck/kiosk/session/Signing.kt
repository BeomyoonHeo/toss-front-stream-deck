package dev.tfdeck.kiosk.session

import java.nio.ByteBuffer
import java.security.MessageDigest
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/** 연결 하나의 프레임 서명 키. 규격의 "프레임 서명" 절을 따른다. */
class FrameKeys(val handler: ByteArray, val app: ByteArray) {
    companion object {
        fun of(key: ByteArray, handlerNonce: ByteArray, appNonce: ByteArray) = FrameKeys(
            derive(key, "handler", handlerNonce, appNonce),
            derive(key, "app", handlerNonce, appNonce),
        )

        private fun derive(key: ByteArray, role: String, handlerNonce: ByteArray, appNonce: ByteArray): ByteArray =
            Mac.getInstance("HmacSHA256").run {
                init(SecretKeySpec(key, "HmacSHA256"))
                update("tfdeck frame $role".encodeToByteArray())
                update(handlerNonce)
                doFinal(appNonce)
            }
    }
}

/** 한 방향의 서명. 프레임마다 순번이 1 씩 늘므로 보내는 순서대로, 받은 순서대로 불러야 한다. */
class FrameSigner(key: ByteArray) {
    private val mac = Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(key, "HmacSHA256")) }
    private var sequence = 0L

    /** 본문 뒤에 서명을 붙인다. */
    fun seal(body: ByteArray): ByteArray = body + signature(body)

    /** 서명을 확인하고 떼어 낸 본문. 틀리면 null 이다. */
    fun open(frame: ByteArray): ByteArray? {
        if (frame.size < SIGNATURE) return null
        val body = frame.copyOfRange(0, frame.size - SIGNATURE)
        val signature = frame.copyOfRange(frame.size - SIGNATURE, frame.size)
        return body.takeIf { MessageDigest.isEqual(signature(it), signature) }
    }

    private fun signature(body: ByteArray): ByteArray {
        mac.update(ByteBuffer.allocate(8).putLong(sequence++).array())
        return mac.doFinal(body)
    }

    companion object {
        const val SIGNATURE = 32
    }
}
