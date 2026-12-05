package dev.tfdeck.kiosk.transport

import java.io.Closeable
import java.io.InputStream
import java.io.OutputStream

/** 연결 하나. 안에 무엇이 오가는지는 모른다. */
interface Connection : Closeable {
    val input: InputStream
    val output: OutputStream

    /** 기기 안(127.0.0.1)에서 들어온 접속. `adb forward` 로 들어온 USB 접속이 이렇게 보인다. */
    val isLoopback: Boolean

    /** 이 시간 동안 아무것도 오지 않으면 읽기가 IOException 으로 끝난다. 0 은 끝없이 기다린다. */
    var readTimeoutMs: Int
}
