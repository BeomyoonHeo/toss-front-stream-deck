package dev.tfdeck.kiosk.ui

import android.content.Context
import android.graphics.Bitmap
import android.graphics.ImageDecoder
import android.graphics.Matrix
import android.graphics.SurfaceTexture
import android.media.MediaMetadataRetriever
import android.media.MediaPlayer
import android.view.Surface
import android.view.TextureView
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.viewinterop.AndroidView
import dev.tfdeck.kiosk.deck.IdleMedia
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.math.max
import kotlin.math.min

/** 긴 변이 이보다 크면 줄여서 읽는다. handler 는 1280 px 이하로 보낸다. */
private const val MAX_SIDE = 2560

/** 자르고도 이만큼 넘게 보이면 화면을 꽉 채운다. 더 잘려야 하면 자르지 않고 전체를 보여 준다. */
private const val CROP_KEEPS = .8f

/** 남는 자리에 깔 흐린 그림의 긴 변. 작게 읽어 늘려 그리면 흐려진다. */
private const val BACKDROP_SIDE = 24

/**
 * 대기 화면. 화면과 비율이 비슷하면 꽉 채우고 넘치는 가장자리는 가운데를 기준으로 자른다.
 * 비율이 많이 다르면(세로 사진을 가로 덱에 띄울 때처럼) 전체를 보여 주고, 남는 자리는 같은 그림을 흐리고 어둡게 깔아 채운다.
 * 파일이 없거나 읽지 못하면 검은 화면이다.
 */
@Composable
fun IdleScreen(media: IdleMedia?) {
    BoxWithConstraints(Modifier.fillMaxSize().background(Color.Black)) {
        val screen = constraints.maxWidth.toFloat() / constraints.maxHeight
        if (media != null) {
            key(media.path) {
                if (media.video) {
                    val poster by produceState<ImageBitmap?>(null, media.path) { value = withContext(Dispatchers.IO) { poster(media.path) } }
                    poster?.takeUnless { fills(it.width.toFloat() / it.height, screen) }?.let { Backdrop(it) }
                    AndroidView({ LoopingVideo(it, media.path) }, Modifier.fillMaxSize())
                } else {
                    IdleImage(media.path, screen)
                }
            }
        }
    }
}

/** [media] 비율의 그림을 [screen] 비율의 화면에 꽉 채워도 될 만큼 비슷한가 */
internal fun fills(media: Float, screen: Float): Boolean = min(media / screen, screen / media) >= CROP_KEEPS

@Composable
private fun IdleImage(path: String, screen: Float) {
    val image by produceState<ImageBitmap?>(null, path) { value = withContext(Dispatchers.IO) { decode(path, MAX_SIDE) } }
    val small by produceState<ImageBitmap?>(null, path) { value = withContext(Dispatchers.IO) { decode(path, BACKDROP_SIDE) } }
    image?.let {
        val fill = fills(it.width.toFloat() / it.height, screen)
        if (!fill) small?.let { b -> Backdrop(b) }
        Image(it, contentDescription = null, Modifier.fillMaxSize(), contentScale = if (fill) ContentScale.Crop else ContentScale.Fit)
    }
}

/** 남는 자리를 채우는 흐리고 어두운 그림 */
@Composable
private fun Backdrop(small: ImageBitmap) {
    Image(small, contentDescription = null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop, filterQuality = FilterQuality.High)
    Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha = .45f)))
}

/** 긴 변이 [side] 이하가 되게 줄여 읽는다. 읽지 못하면 null 이다. */
private fun decode(path: String, side: Int): ImageBitmap? = try {
    ImageDecoder.decodeBitmap(ImageDecoder.createSource(File(path))) { decoder, info, _ ->
        val long = max(info.size.width, info.size.height)
        if (side >= MAX_SIDE) {
            var sample = 1
            while (long / sample > side) sample *= 2
            decoder.setTargetSampleSize(sample)
        } else if (long > side) {
            decoder.setTargetSize(max(1, info.size.width * side / long), max(1, info.size.height * side / long))
        }
    }.asImageBitmap()
} catch (e: Exception) {
    null
}

/** 동영상의 첫 장면을 남는 자리에 깔 크기로 줄여 읽는다. 읽지 못하면 null 이다. */
private fun poster(path: String): ImageBitmap? = try {
    val retriever = MediaMetadataRetriever()
    try {
        retriever.setDataSource(path)
        retriever.getFrameAtTime(0)?.let { frame ->
            val long = max(frame.width, frame.height)
            Bitmap.createScaledBitmap(frame, max(1, frame.width * BACKDROP_SIDE / long), max(1, frame.height * BACKDROP_SIDE / long), true).asImageBitmap()
        }
    } finally {
        retriever.release()
    }
} catch (e: Exception) {
    null
}

/** 소리 없이 반복하는 동영상. 화면에서 빠지면 재생기를 놓는다. */
private class LoopingVideo(context: Context, private val path: String) : TextureView(context), TextureView.SurfaceTextureListener {
    private var player: MediaPlayer? = null
    private var surface: Surface? = null

    init {
        surfaceTextureListener = this
        // 전체를 보여 줄 때 영상 밖은 비워 두어 뒤의 흐린 그림이 보이게 한다
        isOpaque = false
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

    /**
     * TextureView 는 영상을 뷰 크기로 늘려 그린다. 원래 비율로 되돌린 뒤, 비율이 비슷하면 뷰를 꽉 채우게,
     * 많이 다르면 전체가 들어오게 키운다.
     */
    private fun crop(videoWidth: Int, videoHeight: Int) {
        if (videoWidth <= 0 || videoHeight <= 0 || width <= 0 || height <= 0) return
        val sx = width.toFloat() / videoWidth
        val sy = height.toFloat() / videoHeight
        val scale = if (fills(videoWidth.toFloat() / videoHeight, width.toFloat() / height)) max(sx, sy) else min(sx, sy)
        setTransform(Matrix().apply { setScale(videoWidth * scale / width, videoHeight * scale / height, width / 2f, height / 2f) })
    }
}
