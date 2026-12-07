package dev.tfdeck.kiosk.lockdown

import android.annotation.SuppressLint
import android.app.admin.DevicePolicyManager
import android.content.Context
import android.os.PowerManager
import android.util.Log

/**
 * 컴퓨터가 화면을 끄거나 잠들거나 꺼지면 덱 화면도 끈다. 덱은 깨어 있다가 컴퓨터가 켜라고 하면 켠다.
 * 화면이 꺼져 있으면 Compose 가 돌지 않으므로 화면이 아니라 세션이 부른다.
 * 기기 소유자가 아니면(개발 중인 기기, 에뮬레이터) 아무것도 하지 않는다.
 */
class ScreenPower(private val context: Context) {
    private val policy = context.getSystemService(DevicePolicyManager::class.java)
    private val power = context.getSystemService(PowerManager::class.java)

    /** 화면이 꺼진 동안 CPU 가 잠들면 다시 접속하는 컴퓨터를 받지 못한다 */
    private val listening = power.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "tfdeck:listening").apply { setReferenceCounted(false) }

    // 화면이 꺼져 있는 동안 내내 잡으므로 시간을 정하지 않는다
    @SuppressLint("WakelockTimeout")
    @Synchronized
    fun set(on: Boolean) {
        if (!policy.isDeviceOwnerApp(context.packageName)) return
        if (on) {
            // 앱 밖에서 화면을 켜는 방법이다. 켜진 뒤에는 화면의 FLAG_KEEP_SCREEN_ON 이 켜 둔다.
            @Suppress("DEPRECATION")
            power.newWakeLock(PowerManager.SCREEN_BRIGHT_WAKE_LOCK or PowerManager.ACQUIRE_CAUSES_WAKEUP, "tfdeck:wake").acquire(WAKE_MS)
            if (listening.isHeld) listening.release()
        } else {
            listening.acquire()
            try {
                policy.lockNow()
            } catch (e: SecurityException) {
                // 화면 끄기(force-lock) 권한을 선언하기 전에 기기 소유자로 지정된 기기다
                Log.w(TAG, "화면을 끄지 못함", e)
            }
        }
    }

    private companion object {
        const val TAG = "ScreenPower"
        const val WAKE_MS = 3_000L
    }
}
