package dev.tfdeck.kiosk.lockdown

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageInstaller
import android.os.Build
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import kotlin.coroutines.resume

/**
 * 컴퓨터에서 받은 덱 앱으로 이 앱을 바꾼다.
 * 기기 소유자면 묻지 않고 설치한다. 아니면(개발 중인 기기, 에뮬레이터) 설치 확인 화면을 띄운다.
 * 같은 서명 키인지, 버전이 낮아지지 않는지는 Android 가 확인한다. 설치되면 이 앱은 끝나고 [Replaced] 가 새 앱을 띄운다.
 */
class SelfInstaller(private val context: Context) {
    /** 설치하지 못하면 사람이 읽을 까닭을 돌려준다. 설치되면 돌아오기 전에 앱이 끝나기도 한다. */
    suspend fun install(apk: File): String? = withContext(Dispatchers.IO) {
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(context.packageName)
        }
        val id = try {
            installer.createSession(params)
        } catch (e: IOException) {
            return@withContext "덱 앱을 설치하지 못했어요: ${e.message}"
        }
        try {
            installer.openSession(id).use { session ->
                session.openWrite("base.apk", 0, apk.length()).use { out ->
                    apk.inputStream().use { it.copyTo(out) }
                    session.fsync(out)
                }
                commit(session, id)
            }
        } catch (e: IOException) {
            installer.abandonSession(id)
            "덱 앱을 설치하지 못했어요: ${e.message}"
        } catch (e: SecurityException) {
            installer.abandonSession(id)
            "덱 앱을 설치하지 못했어요: ${e.message}"
        }
    }

    /** 설치를 맡기고 결과를 기다린다 */
    private suspend fun commit(session: PackageInstaller.Session, id: Int): String? = suspendCancellableCoroutine { done ->
        val action = "${context.packageName}.INSTALL_RESULT.$id"
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(c: Context, intent: Intent) {
                val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
                if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                    // 기기 소유자가 아니면 사람이 설치를 눌러야 한다
                    @Suppress("DEPRECATION")
                    intent.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)?.let { context.startActivity(it.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
                    return
                }
                context.unregisterReceiver(this)
                done.resume(if (status == PackageInstaller.STATUS_SUCCESS) null else reason(status, intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE)))
            }
        }
        val filter = IntentFilter(action)
        if (Build.VERSION.SDK_INT >= 33) context.registerReceiver(receiver, filter, Context.RECEIVER_NOT_EXPORTED)
        else context.registerReceiver(receiver, filter)
        done.invokeOnCancellation { runCatching { context.unregisterReceiver(receiver) } }
        // 설치 쪽이 결과를 채워 넣으므로 바꿀 수 있는 PendingIntent 여야 한다
        val mutable = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
        val result = PendingIntent.getBroadcast(context, id, Intent(action).setPackage(context.packageName), PendingIntent.FLAG_UPDATE_CURRENT or mutable)
        session.commit(result.intentSender)
    }

    private fun reason(status: Int, detail: String?): String = when (status) {
        PackageInstaller.STATUS_FAILURE_CONFLICT -> "덱에 다른 서명 키로 만든 덱 앱이 있어요. 덱 앱을 USB 로 다시 설치해 주세요."
        PackageInstaller.STATUS_FAILURE_INCOMPATIBLE -> "덱에 있는 덱 앱보다 옛것이거나 이 덱에 맞지 않아요."
        PackageInstaller.STATUS_FAILURE_STORAGE -> "덱의 저장 공간이 부족해요."
        PackageInstaller.STATUS_FAILURE_ABORTED -> "덱에서 설치를 취소했어요."
        else -> "덱 앱을 설치하지 못했어요" + (detail?.let { ": $it" } ?: "")
    }

    /**
     * 바뀐 새 앱이 받는다. 덱 화면을 다시 띄우면 화면 고정도 다시 걸린다.
     * 바꾸는 동안 이 앱이 없어서 다른 홈 앱이 떠 있다. 덱 화면을 홈으로 띄워야 그 홈 앱에 밀려나지 않는다.
     */
    class Replaced : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action != Intent.ACTION_MY_PACKAGE_REPLACED) return
            val home = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME).setPackage(context.packageName)
            context.startActivity(home.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        }
    }
}
