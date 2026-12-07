package dev.tfdeck.kiosk.session

import java.nio.ByteBuffer
import java.security.GeneralSecurityException
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/** 연결 하나의 프레임 암호화 키. 규격의 "프레임 암호화" 절을 따른다. */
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

/** 한 방향의 AES-256-GCM. 프레임마다 순번이 1 씩 늘므로 보내는 순서대로, 받은 순서대로 불러야 한다. */
class FrameCipher(key: ByteArray) {
    private val key = SecretKeySpec(key, "AES")
    private var sequence = 0L

    /** 암호문 뒤에 태그를 붙인다. */
    fun seal(body: ByteArray): ByteArray = cipher(Cipher.ENCRYPT_MODE).doFinal(body)

    /** 태그를 확인하고 푼 본문. 틀리면 null 이다. */
    fun open(frame: ByteArray): ByteArray? {
        if (frame.size < TAG) return null
        return try {
            cipher(Cipher.DECRYPT_MODE).doFinal(frame)
        } catch (e: GeneralSecurityException) {
            null
        }
    }

    /** IV 는 0 네 바이트 다음에 순번 8바이트다. */
    private fun cipher(mode: Int): Cipher = Cipher.getInstance("AES/GCM/NoPadding").apply {
        init(mode, key, GCMParameterSpec(TAG * 8, ByteBuffer.allocate(12).putLong(4, sequence++).array()))
    }

    companion object {
        const val TAG = 16
    }
}
