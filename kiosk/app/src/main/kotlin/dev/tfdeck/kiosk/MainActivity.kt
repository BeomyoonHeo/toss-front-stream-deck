package dev.tfdeck.kiosk

import android.os.Bundle
import android.view.MotionEvent
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.setValue
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.lockdown.Lockdown
import dev.tfdeck.kiosk.ui.DeckScreen
import kotlinx.coroutines.delay

private const val DIM_AFTER_MS = 60_000L

class MainActivity : ComponentActivity() {
    private lateinit var lockdown: Lockdown
    private var touches by mutableIntStateOf(0)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val app = application as DeckApplication
        lockdown = Lockdown(this).apply { prepare() }
        setContent {
            val state by app.deck.state.collectAsState()
            val online = state.link is Link.Online
            LaunchedEffect(state.layout?.rotation) { lockdown.rotate(state.layout?.rotation ?: 0) }
            // 컴퓨터가 꺼져 있는 동안 밤새 밝게 켜져 있지 않게 한다. 만지거나 다시 연결되면 밝아진다.
            LaunchedEffect(online, touches) {
                lockdown.dim(false)
                if (!online) {
                    delay(DIM_AFTER_MS)
                    lockdown.dim(true)
                }
            }
            DeckScreen(state, app.themes, app.icons, app.deck::press, app.deck::showPage, app.deck::answer, lockdown::openSettings)
        }
    }

    override fun onResume() {
        super.onResume()
        lockdown.lock()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) lockdown.hideBars()
    }

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN) touches++
        return super.dispatchTouchEvent(event)
    }
}
