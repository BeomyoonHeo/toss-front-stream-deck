package dev.tfdeck.kiosk.session

import java.math.BigInteger
import java.nio.ByteBuffer
import java.security.KeyFactory
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.PrivateKey
import java.security.PublicKey
import java.security.interfaces.ECPublicKey
import java.security.spec.ECFieldFp
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/** 코드 페어링의 계산. 규격의 "코드 페어링" 절을 그대로 따른다. */
object Pairing {
    private const val COORDINATE = 32

    private val curve: ECParameterSpec by lazy { (newKeyPair().public as ECPublicKey).params }

    /** 일회용 P-256 키 쌍 */
    fun newKeyPair(): KeyPair =
        KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()

    /** 압축하지 않은 X9.63 형식: 04 + X + Y */
    fun encode(key: PublicKey): ByteArray {
        val w = (key as ECPublicKey).w
        return byteArrayOf(4) + w.affineX.unsigned() + w.affineY.unsigned()
    }

    /** 곡선 위의 점이 아니면 null 이다. */
    fun decode(bytes: ByteArray): PublicKey? {
        if (bytes.size != 1 + COORDINATE * 2 || bytes[0] != 4.toByte()) return null
        val x = BigInteger(1, bytes.copyOfRange(1, 1 + COORDINATE))
        val y = BigInteger(1, bytes.copyOfRange(1 + COORDINATE, bytes.size))
        val p = (curve.curve.field as ECFieldFp).p
        if (x >= p || y >= p) return null
        // y² = x³ + ax + b (mod p) 를 확인한다. 곡선 밖의 점으로 비밀 키를 캐내는 공격을 막는다.
        val left = y.modPow(BigInteger.valueOf(2), p)
        val right = (x.modPow(BigInteger.valueOf(3), p) + curve.curve.a * x + curve.curve.b).mod(p)
        if (left != right) return null
        return KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(ECPoint(x, y), curve))
    }

    fun commitment(handlerPublic: ByteArray, nonce: ByteArray): ByteArray = sha256(handlerPublic + nonce)

    /** 0 을 채운 6자리 */
    fun code(handlerPublic: ByteArray, appPublic: ByteArray, nonce: ByteArray): String {
        val c = sha256("tfdeck pair code".encodeToByteArray() + handlerPublic + appPublic + nonce)
        val n = ByteBuffer.wrap(c, 0, 4).int.toLong() and 0xFFFF_FFFFL
        return "%06d".format(n % 1_000_000)
    }

    /** ECDH 공유값(x 좌표) */
    fun shared(mine: PrivateKey, theirs: PublicKey): ByteArray =
        KeyAgreement.getInstance("ECDH").run {
            init(mine)
            doPhase(theirs, true)
            generateSecret()
        }

    /** HKDF-SHA256 으로 32바이트 키를 만든다. 한 블록이면 충분하다. */
    fun key(shared: ByteArray, nonce: ByteArray, handlerPublic: ByteArray, appPublic: ByteArray): ByteArray {
        val prk = hmac(nonce, shared)
        return hmac(prk, "tfdeck pair key".encodeToByteArray() + handlerPublic + appPublic + byteArrayOf(1))
    }

    private fun BigInteger.unsigned(): ByteArray {
        val bytes = toByteArray()
        return when {
            bytes.size == COORDINATE -> bytes
            bytes.size > COORDINATE -> bytes.copyOfRange(bytes.size - COORDINATE, bytes.size)
            else -> ByteArray(COORDINATE - bytes.size) + bytes
        }
    }

    private fun sha256(data: ByteArray) = MessageDigest.getInstance("SHA-256").digest(data)

    private fun hmac(key: ByteArray, data: ByteArray): ByteArray =
        Mac.getInstance("HmacSHA256").run {
            init(SecretKeySpec(key, "HmacSHA256"))
            doFinal(data)
        }
}
