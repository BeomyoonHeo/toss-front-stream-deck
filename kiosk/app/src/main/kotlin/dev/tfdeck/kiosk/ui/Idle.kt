package dev.tfdeck.kiosk.ui

import android.content.Context
import android.graphics.ImageDecoder
import android.graphics.Matrix
import android.graphics.SurfaceTexture
import android.media.MediaPlayer
import android.view.Surface
import android.view.TextureView
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.viewinterop.AndroidView
import dev.tfdeck.kiosk.deck.IdleMedia
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.math.max

/** 긴 변이 이보다 크면 줄여서 읽는다. handler 는 1280 px 이하로 보낸다. */
private const val MAX_SIDE = 2560

/**
 * 대기 화면. 화면을 꽉 채우고 넘치는 가장자리는 가운데를 기준으로 자른다.
 * 파일이 없거나 읽지 못하면 검은 화면이다.
 */
@Composable
fun IdleScreen(media: IdleMedia?) {
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        if (media != null) {
            key(media.path) {
                if (media.video) AndroidView({ LoopingVideo(it, media.path) }, Modifier.fillMaxSize())
                else IdleImage(media.path)
            }
        }
    }
}

@Composable
private fun IdleImage(path: String) {
    val image by produceState<ImageBitmap?>(null, path) {
        value = withContext(Dispatchers.IO) {
            try {
                ImageDecoder.decodeBitmap(ImageDecoder.createSource(File(path))) { decoder, info, _ ->
                    var sample = 1
                    while (max(info.size.width, info.size.height) / sample > MAX_SIDE) sample *= 2
                    decoder.setTargetSampleSize(sample)
                }.asImageBitmap()
            } catch (e: Exception) {
                null
            }
        }
    }
    image?.let { Image(it, contentDescription = null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) }
}

/** 소리 없이 반복하는 동영상. 화면에서 빠지면 재생기를 놓는다. */
private class LoopingVideo(context: Context, private val path: String) : TextureView(context), TextureView.SurfaceTextureListener {
    private var player: MediaPlayer? = null
    private var surface: Surface? = null

    init {
        surfaceTextureListener = this
    }

    override fun onSurfaceTextureAvailable(texture: SurfaceTexture, width: Int, height: Int) {
        val surface = Surface(texture).also { this.surface = it }
        player = MediaPlayer().apply {
            setOnVideoSizeChangedListener { _, w, h -> crop(w, h) }
            setOnPreparedListener { it.start() }
            // 읽지 못하면 검은 화면으로 둔다
            setOnErrorListener { _, _, _ -> true }
            try {
                setDataSource(path)
                setSurface(surface)
                setVolume(0f, 0f)
                isLooping = true
                prepareAsync()
            } catch (e: Exception) {
                release()
                player = null
            }
        }
    }

    override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, width: Int, height: Int) {
        player?.let { crop(it.videoWidth, it.videoHeight) }
    }

    override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean {
        player?.release()
        player = null
        surface?.release()
        surface = null
        return true
    }

    override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit

    /** TextureView 는 영상을 뷰 크기로 늘려 그린다. 원래 비율로 되돌린 뒤 뷰를 꽉 채우게 키운다. */
    private fun crop(videoWidth: Int, videoHeight: Int) {
        if (videoWidth <= 0 || videoHeight <= 0 || width <= 0 || height <= 0) return
        val scale = max(width.toFloat() / videoWidth, height.toFloat() / videoHeight)
        setTransform(Matrix().apply { setScale(videoWidth * scale / width, videoHeight * scale / height, width / 2f, height / 2f) })
    }
}
