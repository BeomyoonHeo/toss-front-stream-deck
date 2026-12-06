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
import java.net.Inet4Address
import java.net.NetworkInterface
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

/** mDNS 에 알리는 이 기기의 이름. Mac 의 덱 목록에 이 이름이 보인다. */
fun serviceName(deviceId: String): String = "tfdeck-${deviceId.take(8)}"

/** 이 기기의 IPv4 주소. 네트워크에 없으면 null. Mac 에서 덱 주소를 직접 넣을 때 사람이 읽어 간다. */
fun localAddress(): String? = NetworkInterface.getNetworkInterfaces()?.toList().orEmpty()
    .filter { it.isUp && !it.isLoopback }
    .flatMap { it.inetAddresses.toList() }
    .firstOrNull { it is Inet4Address }
    ?.hostAddress

/** Wi-Fi 에서 handler 가 이 기기를 찾을 수 있게 mDNS 로 알린다. */
fun advertise(context: Context, deviceId: String, port: Int = PORT) {
    val info = NsdServiceInfo().apply {
        serviceName = serviceName(deviceId)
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
