package dev.tfdeck.kiosk.transport

import java.io.InputStream
import java.io.OutputStream
import java.net.Socket

class SocketConnection(
    private val socket: Socket,
    override val isLoopback: Boolean = socket.inetAddress.isLoopbackAddress,
) : Connection {
    override val input: InputStream = socket.getInputStream()
    override val output: OutputStream = socket.getOutputStream()

    override var readTimeoutMs: Int
        get() = socket.soTimeout
        set(value) {
            socket.soTimeout = value
        }

    override fun close() = socket.close()
}
