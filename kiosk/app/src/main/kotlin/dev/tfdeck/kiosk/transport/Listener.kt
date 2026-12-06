package dev.tfdeck.kiosk.transport

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.util.Log
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.net.ServerSocket

const val PORT = 47800
private const val TAG = "tfdeck"

/**
 * 포트를 열어 두고 들어오는 연결을 [serve] 에 넘긴다.
 * USB 접속도 `adb forward` 를 거쳐 이 포트로 들어온다.
 */
suspend fun listen(port: Int = PORT, serve: suspend (Connection) -> Unit): Unit = withContext(Dispatchers.IO) {
    ServerSocket(port).use { server ->
        coroutineScope {
            while (isActive) {
                val socket = server.accept()
                socket.tcpNoDelay = true
                launch { serve(SocketConnection(socket)) }
            }
        }
    }
}

/** Wi-Fi 에서 handler 가 이 기기를 찾을 수 있게 mDNS 로 알린다. */
fun advertise(context: Context, deviceId: String, port: Int = PORT) {
    val info = NsdServiceInfo().apply {
        serviceName = "tfdeck-${deviceId.take(8)}"
        serviceType = "_tfdeck._tcp"
        this.port = port
        setAttribute("id", deviceId)
        setAttribute("v", "3")
    }
    val listener = object : NsdManager.RegistrationListener {
        override fun onServiceRegistered(info: NsdServiceInfo) = Unit
        override fun onServiceUnregistered(info: NsdServiceInfo) = Unit
        override fun onUnregistrationFailed(info: NsdServiceInfo, error: Int) = Unit
        override fun onRegistrationFailed(info: NsdServiceInfo, error: Int) {
            Log.w(TAG, "mDNS 등록 실패: $error")
        }
    }
    context.getSystemService(NsdManager::class.java).registerService(info, NsdManager.PROTOCOL_DNS_SD, listener)
}
