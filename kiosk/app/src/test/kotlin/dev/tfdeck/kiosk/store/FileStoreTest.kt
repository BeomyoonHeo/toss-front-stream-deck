package dev.tfdeck.kiosk.store

import dev.tfdeck.kiosk.deck.IdleFile
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.security.MessageDigest

class FileStoreTest {
    @get:Rule
    val temp = TemporaryFolder()

    private val store by lazy { FileStore(temp.root) }

    private fun idle(text: String, video: Boolean = false): Pair<IdleFile, ByteArray> {
        val data = text.encodeToByteArray()
        val hash = MessageDigest.getInstance("SHA-256").digest(data).joinToString("") { "%02x".format(it) }
        return IdleFile(hash, video, data.size.toLong()) to data
    }

    private fun idleFiles() = File(temp.root, "idle").list().orEmpty().sorted()

    @Test
    fun `새 파일을 다 받을 때까지 이전 파일을 보여 주고, 다 받으면 이전 파일을 지운다`() {
        val (photo, photoData) = idle("photo")
        val (video, videoData) = idle("video bytes", video = true)
        store.append(photo.hash, photoData)
        assertTrue(store.finish(photo))

        store.prune(video)
        store.append(video.hash, videoData.copyOf(4))
        assertEquals(4L, store.received(video.hash))
        assertEquals("아직은 이전 사진", false, store.shown(video)!!.video)

        store.append(video.hash, videoData.copyOfRange(4, videoData.size))
        assertTrue(store.finish(video))
        assertEquals(true, store.shown(video)!!.video)
        assertEquals(listOf("${video.hash}.video"), idleFiles())
    }

    @Test
    fun `해시가 틀리면 받은 것을 지운다`() {
        val (photo, _) = idle("photo")
        store.append(photo.hash, "other".encodeToByteArray())

        assertFalse(store.finish(photo))
        assertEquals(0L, store.received(photo.hash))
        assertNull(store.shown(photo))
    }

    @Test
    fun `다른 파일로 바꾸면 덜 받은 파일을 지우고, 대기 화면을 끄면 모두 지운다`() {
        val (photo, photoData) = idle("photo")
        val (other, otherData) = idle("other")
        store.append(photo.hash, photoData)
        store.finish(photo)
        store.append(other.hash, otherData.copyOf(2))

        store.prune(photo)
        assertEquals(listOf("${photo.hash}.image"), idleFiles())
        store.prune(null)
        assertEquals(emptyList<String>(), idleFiles())
        assertNull(store.shown(null))
    }

    @Test
    fun `규격 v1 에서 저장한 레이아웃은 버린다`() {
        File(temp.root, "layout.json").writeText("""{"hash":"old","rotation":0,"columns":3,"rows":5,"theme":null,"pages":[{"keys":[null]}]}""")

        assertNull(store.layout)
        assertFalse(File(temp.root, "layout.json").exists())
    }
}
