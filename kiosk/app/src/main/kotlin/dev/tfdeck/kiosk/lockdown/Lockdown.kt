package dev.tfdeck.kiosk.lockdown

import android.app.Activity
import android.app.admin.DeviceAdminReceiver
import android.app.admin.DevicePolicyManager
import android.content.ComponentName
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ActivityInfo
import android.net.Uri
import android.provider.Settings
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager

/** 기기 소유자(Device Owner)로 지정받기 위해 있어야 하는 수신자. 하는 일은 없다. */
class AdminReceiver : DeviceAdminReceiver()

/**
 * 기기를 이 앱 전용으로 묶는다.
 * 기기 소유자로 지정돼 있지 않으면(개발 중인 기기, 에뮬레이터) 화면만 채우고 켜 둔다.
 */
class Lockdown(private val activity: Activity) {
    private val policy = activity.getSystemService(DevicePolicyManager::class.java)
    private val admin = ComponentName(activity, AdminReceiver::class.java)
    val isOwner get() = policy.isDeviceOwnerApp(activity.packageName)

    /** 화면을 만들 때 한 번 부른다. */
    fun prepare() {
        val window = activity.window
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        window.setDecorFitsSystemWindows(false)
        // 바를 꺼내는 방식은 숨기기 전에 정해 둔다. Android 11 은 숨긴 뒤에 정하면 그 사이에
        // "아무 데나 터치하면 바가 나온다"로 받아들여서 첫 터치를 가로챈다.
        // decorView 를 거친다: Android 11 은 화면을 넣기 전에 window.insetsController 를 부르면 죽는다.
        window.decorView.windowInsetsController?.systemBarsBehavior = BARS_BY_SWIPE
        // 가장자리를 쓸면 바가 나온다. 나오는 즉시 다시 숨긴다.
        window.decorView.setOnApplyWindowInsetsListener { view, insets ->
            // isVisible 은 물은 종류가 모두 보일 때만 참이라 하나씩 묻는다
            val shown = insets.isVisible(WindowInsets.Type.statusBars()) || insets.isVisible(WindowInsets.Type.navigationBars())
            if (shown && activity.hasWindowFocus()) hideBars()
            view.onApplyWindowInsets(insets)
        }
    }

    /**
     * 상태 표시줄과 내비게이션 바를 숨긴다. 창이 초점을 받을 때마다 부른다.
     * Android 11 에서는 화면을 만들 때 한 번 숨기는 것으로는 숨겨지지 않았다.
     */
    fun hideBars() {
        activity.window.insetsController?.hide(WindowInsets.Type.systemBars())
    }

    /**
     * 화면이 앞에 올 때마다 부른다. 홈·최근 앱·알림창으로 빠져나갈 수 없게 된다.
     * 앱이 떠 있는 동안 기기 소유자로 지정되거나 앱이 새로 설치돼도 다음에 화면이 앞에 올 때 묶인다.
     * 이미 묶여 있을 때 다시 불러도 달라지는 것은 없다.
     */
    fun lock() {
        if (!isOwner) return
        // 덱 메뉴에서 Wi-Fi 를 잡을 수 있게 설정 앱만 같이 허용한다
        policy.setLockTaskPackages(admin, arrayOf(activity.packageName, SETTINGS_PACKAGE))
        val home = IntentFilter(Intent.ACTION_MAIN).apply {
            addCategory(Intent.CATEGORY_HOME)
            addCategory(Intent.CATEGORY_DEFAULT)
        }
        policy.clearPackagePersistentPreferredActivities(admin, activity.packageName)
        policy.addPersistentPreferredActivity(admin, home, activity.componentName)
        activity.startLockTask()
    }

    /**
     * 기기 소유자를 스스로 내려놓는다. 덱 앱을 지우거나 다른 키로 서명한 앱으로 바꿀 때 덱 메뉴에서 부른다.
     * release 빌드는 testOnly 가 아니라서 PC 에서 adb 로 풀 수 없고, 이 방법이 아니면 공장 초기화뿐이다.
     * 화면 고정과 홈 지정은 권한이 있을 때만 풀 수 있어서 먼저 푼다.
     * 다시 묶으려면 PC 에서 python tf.py kiosk 를 다시 실행한다.
     */
    fun release() {
        if (!isOwner) return
        activity.stopLockTask()
        policy.setLockTaskPackages(admin, emptyArray())
        policy.clearPackagePersistentPreferredActivities(admin, activity.packageName)
        // 기기 소유자 앱이 스스로 내려놓는 방법은 이것뿐이다. 다른 앱에 넘기는 방법만 새로 생겼다.
        @Suppress("DEPRECATION")
        policy.clearDeviceOwnerApp(activity.packageName)
        // 풀자마자 지울 수 있게 이 앱의 정보 화면(제거 단추가 있다)을 연다
        activity.startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", activity.packageName, null)))
    }

    fun openSettings(wifi: Boolean) {
        activity.startActivity(Intent(if (wifi) Settings.ACTION_WIFI_SETTINGS else Settings.ACTION_SETTINGS))
    }

    /** 방향은 레이아웃이 정한다. 센서로 돌리지 않는다. */
    fun rotate(degrees: Int) {
        activity.requestedOrientation = when (degrees) {
            90 -> ActivityInfo.SCREEN_ORIENTATION_LANDSCAPE
            180 -> ActivityInfo.SCREEN_ORIENTATION_REVERSE_PORTRAIT
            270 -> ActivityInfo.SCREEN_ORIENTATION_REVERSE_LANDSCAPE
            else -> ActivityInfo.SCREEN_ORIENTATION_PORTRAIT
        }
    }

    /** 화면을 끄지는 않고 가장 어둡게 한다. 터치는 계속 받는다. */
    fun dim(dimmed: Boolean) {
        val window = activity.window
        val brightness = if (dimmed) 0.01f else WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
        if (window.attributes.screenBrightness == brightness) return
        window.attributes = window.attributes.apply { screenBrightness = brightness }
        // Android 11 은 창 속성을 다시 넣으면 바를 꺼내는 방식이 기본값(아무 데나 터치)으로 돌아간다.
        // 그대로 두면 다음 터치가 바를 꺼내는 데 쓰이고 키에는 닿지 않는다.
        window.insetsController?.systemBarsBehavior = BARS_BY_SWIPE
    }

    private companion object {
        const val SETTINGS_PACKAGE = "com.android.settings"

        /**
         * 가장자리를 쓸면 바가 나오고, 앱이 숨길 때까지 남는다.
         * "잠깐 보였다가 스스로 사라지는" 방식(BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE)은 쓰지 않는다.
         * 실기(Android 11)에서 바가 사라지지 않고 남아 키를 가렸고, 그 상태에서는 앱이 숨길 수도 없었다.
         * 값 1 은 Android 11 의 BEHAVIOR_SHOW_BARS_BY_SWIPE 이고 12 부터는 이름이 BEHAVIOR_DEFAULT 다.
         */
        const val BARS_BY_SWIPE = WindowInsetsController.BEHAVIOR_DEFAULT
    }
}
