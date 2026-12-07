package dev.tfdeck.kiosk

import android.os.Bundle
import android.view.MotionEvent
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import dev.tfdeck.kiosk.deck.Link
import dev.tfdeck.kiosk.lockdown.Lockdown
import dev.tfdeck.kiosk.ui.Arrive
import dev.tfdeck.kiosk.ui.DeckScreen
import dev.tfdeck.kiosk.ui.IdleScreen
import kotlinx.coroutines.delay

private const val DIM_AFTER_MS = 60_000L
private const val HANDLE = "handle"

class MainActivity : ComponentActivity() {
    private lateinit var lockdown: Lockdown
    private var touches by mutableIntStateOf(0)

    /** 기기 소유자로 지정돼 있다. 덱 메뉴에 풀기 줄을 보일지 정한다. */
    private var owner by mutableStateOf(false)

    /** 대기 화면이 떠 있다 */
    private var idle by mutableStateOf(false)

    /** 대기 화면을 닫은 터치가 아직 손을 떼지 않았다 */
    private var waking = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val app = application as DeckApplication
        lockdown = Lockdown(this).apply { prepare() }
        // 메뉴 손잡이를 놓은 높이. 다시 켜도 그 자리에 둔다.
        val prefs = getSharedPreferences("ui", MODE_PRIVATE)
        var handle by mutableFloatStateOf(prefs.getFloat(HANDLE, .42f))
        val moveHandle = { position: Float ->
            handle = position
            prefs.edit().putFloat(HANDLE, position).apply()
        }
        setContent {
            val state by app.deck.state.collectAsState()
            val mirroring by app.mirror.view.collectAsState()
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
            // 대기 화면: 마지막으로 만진 뒤 정한 시간이 지나면 띄운다. 편집 중이거나 묻는 화면, 미러링 화면이 있으면 띄우지 않는다.
            // 새 배치를 받으면 설정 화면에서 바꾼 것을 바로 볼 수 있게 닫고 처음부터 다시 센다.
            val setting = state.layout?.idle
            val busy = state.draft != null || state.prompt != null || mirroring != null
            LaunchedEffect(touches, state.layout?.hash, setting, busy) {
                idle = false
                if (setting == null || busy) return@LaunchedEffect
                delay(setting.afterS * 1000L)
                idle = true
            }
            Box(Modifier.fillMaxSize()) {
                DeckScreen(
                    state, app.themes, app.icons, app.deck, app.mirror, app.name, handle, moveHandle, lockdown::openSettings,
                    onRelease = if (owner) ::release else null,
                )
                // 대기 화면은 서서히 떠오르고, 만지면 바로 사라진다
                if (idle) Arrive(from = 0.dp) { IdleScreen(remember(setting?.file, state.assetRevision) { app.idleFiles.shown(setting?.file) }) }
            }
        }
    }

    override fun onResume() {
        super.onResume()
        lockdown.lock()
        owner = lockdown.isOwner
    }

    private fun release() {
        lockdown.release()
        owner = lockdown.isOwner
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) lockdown.hideBars()
    }

    /** 대기 화면에서 첫 터치는 대기 화면만 닫는다. 손을 뗄 때까지 그 터치를 키에 넘기지 않는다. */
    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_DOWN) {
            touches++
            waking = idle
            idle = false
        }
        if (waking) {
            if (event.actionMasked == MotionEvent.ACTION_UP || event.actionMasked == MotionEvent.ACTION_CANCEL) waking = false
            return true
        }
        return super.dispatchTouchEvent(event)
    }
}
