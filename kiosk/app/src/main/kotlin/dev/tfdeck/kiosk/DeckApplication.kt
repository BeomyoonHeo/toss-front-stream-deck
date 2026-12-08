package dev.tfdeck.kiosk

import android.app.Application
import android.hardware.display.DisplayManager
import android.view.Display
import android.view.Surface
import android.view.WindowManager
import dev.tfdeck.kiosk.deck.Deck
import dev.tfdeck.kiosk.deck.IdleFiles
import dev.tfdeck.kiosk.deck.Mirror
import dev.tfdeck.kiosk.lockdown.ScreenPower
import dev.tfdeck.kiosk.lockdown.SelfInstaller
import dev.tfdeck.kiosk.session.Screen
import dev.tfdeck.kiosk.session.Session
import dev.tfdeck.kiosk.session.ThemeInfo
import dev.tfdeck.kiosk.store.FileStore
import dev.tfdeck.kiosk.store.UpdateStore
import dev.tfdeck.kiosk.transport.advertise
import dev.tfdeck.kiosk.transport.listen
import dev.tfdeck.kiosk.transport.serviceName
import dev.tfdeck.kiosk.ui.IconStore
import dev.tfdeck.kiosk.ui.theme.Theme
import dev.tfdeck.kiosk.ui.theme.parseThemes
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import java.io.File

/** 레이어를 만들어 서로 잇는 곳. 화면이 꺼져 있어도 연결은 여기서 유지된다. */
class DeckApplication : Application() {
    lateinit var deck: Deck
        private set
    lateinit var themes: List<Theme>
        private set
    lateinit var icons: IconStore
        private set
    lateinit var idleFiles: IdleFiles
        private set
    lateinit var mirror: Mirror
        private set

    /** mDNS 에 알리는 이름 (tfdeck-…) */
    lateinit var name: String
        private set

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    override fun onCreate() {
        super.onCreate()
        val store = FileStore(filesDir)
        themes = parseThemes(assets.open("themes.json").bufferedReader().use { it.readText() })
        deck = Deck(store.layout)
        icons = IconStore(store)
        idleFiles = store
        val screen = screen()
        mirror = Mirror(maxOf(screen.widthPx, screen.heightPx))
        val session = Session(
            deck, store, store, store, screen, themes.map { ThemeInfo(it.id, it.name) }, mirror,
            setScreenOn = ScreenPower(this)::set, appVersion = packageManager.getPackageInfo(packageName, 0).versionName,
            updates = UpdateStore(File(filesDir, "update")), install = SelfInstaller(this)::install,
        )
        scope.launch { listen { session.serve(it) } }
        name = serviceName(store.deviceId)
        advertise(this, store.deviceId)
    }

    /** 회전하지 않은 상태의 화면 크기 */
    private fun screen(): Screen {
        val bounds = getSystemService(WindowManager::class.java).maximumWindowMetrics.bounds
        val rotation = getSystemService(DisplayManager::class.java).getDisplay(Display.DEFAULT_DISPLAY).rotation
        val turned = rotation == Surface.ROTATION_90 || rotation == Surface.ROTATION_270
        return Screen(
            widthPx = if (turned) bounds.height() else bounds.width(),
            heightPx = if (turned) bounds.width() else bounds.height(),
            density = resources.displayMetrics.density,
        )
    }
}
