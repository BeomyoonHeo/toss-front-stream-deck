package dev.tfdeck.kiosk.store

import dev.tfdeck.kiosk.deck.Assets
import dev.tfdeck.kiosk.deck.Host
import dev.tfdeck.kiosk.deck.IdleFile
import dev.tfdeck.kiosk.deck.IdleFiles
import dev.tfdeck.kiosk.deck.IdleMedia
import dev.tfdeck.kiosk.deck.Layout
import dev.tfdeck.kiosk.deck.Persisted
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import java.io.File
import java.io.FileOutputStream
import java.security.MessageDigest
import java.util.Base64
import java.util.UUID

private const val MAX_ASSETS = 256
private val hashName = Regex("[0-9a-f]{64}")

/** 앱 전용 폴더에 파일로 저장한다. 연결 중에 받은 상태는 저장하지 않는다. */
class FileStore(private val dir: File) : Persisted, Assets, IdleFiles {
    private val assetDir = File(dir, "assets").apply { mkdirs() }

    /** 다 받은 파일은 `<hash>.image`, `<hash>.video`, 받는 중인 파일은 `<hash>.part` 다. */
    private val idleDir = File(dir, "idle").apply { mkdirs() }
    private val hostFile = File(dir, "host.json")
    private val layoutFile = File(dir, "layout-v2.json")
    private val json = Json { ignoreUnknownKeys = true }

    init {
        // 규격 v1 의 레이아웃은 버린다. 처음 v2 로 접속할 때 layout_hash 를 null 로 보내게 된다.
        File(dir, "layout.json").delete()
    }

    override val deviceId: String = File(dir, "device_id").let { file ->
        file.takeIf { it.isFile }?.readText()?.trim()?.takeIf { it.isNotEmpty() }
            ?: UUID.randomUUID().toString().also { write(file, it.encodeToByteArray()) }
    }

    @Volatile
    private var savedHost: Host? = read(hostFile, SavedHost.serializer())?.let { Host(it.id, it.name, Base64.getDecoder().decode(it.key)) }

    override var host: Host?
        get() = savedHost
        set(value) {
            savedHost = value
            save(hostFile, SavedHost.serializer(), value?.let { SavedHost(it.id, it.name, Base64.getEncoder().encodeToString(it.key)) })
        }

    @Volatile
    private var savedLayout: Layout? = read(layoutFile, Layout.serializer())

    override var layout: Layout?
        get() = savedLayout
        set(value) {
            savedLayout = value
            save(layoutFile, Layout.serializer(), value)
        }

    override fun get(hash: String): ByteArray? = file(hash)?.takeIf { it.isFile }?.readBytes()

    override fun contains(hash: String): Boolean = file(hash)?.isFile == true

    @Synchronized
    override fun put(hash: String, data: ByteArray) {
        write(file(hash) ?: return, data)
        // 앨범 그림이 끝없이 쌓이지 않게 오래된 것부터 지운다. 지금 레이아웃의 아이콘은 남긴다.
        val files = assetDir.listFiles().orEmpty()
        if (files.size <= MAX_ASSETS) return
        val inUse = savedLayout?.icons.orEmpty()
        files.filter { it.name !in inUse }.sortedBy { it.lastModified() }.take(files.size - MAX_ASSETS).forEach { it.delete() }
    }

    override fun has(file: IdleFile): Boolean = complete(file)?.isFile == true

    override fun received(hash: String): Long = part(hash)?.length() ?: 0

    override fun append(hash: String, data: ByteArray) {
        FileOutputStream(part(hash) ?: return, true).use { it.write(data) }
    }

    @Synchronized
    override fun finish(file: IdleFile): Boolean {
        val part = part(file.hash) ?: return false
        val target = complete(file) ?: return false
        if (sha256(part) != file.hash) {
            part.delete()
            return false
        }
        part.renameTo(target)
        idleDir.listFiles().orEmpty().filter { it != target && !it.name.endsWith(".part") }.forEach { it.delete() }
        return true
    }

    @Synchronized
    override fun prune(current: IdleFile?) {
        val keep = current?.let { setOfNotNull(complete(it)?.name, part(it.hash)?.name) }.orEmpty()
        val waiting = current != null && !has(current)
        for (f in idleDir.listFiles().orEmpty()) {
            // 이전 파일은 새 파일을 다 받을 때까지 남긴다
            if (f.name !in keep && !(waiting && !f.name.endsWith(".part"))) f.delete()
        }
    }

    override fun shown(current: IdleFile?): IdleMedia? {
        current ?: return null
        complete(current)?.takeIf { it.isFile }?.let { return IdleMedia(it.path, current.video) }
        val previous = idleDir.listFiles().orEmpty().firstOrNull { it.name.endsWith(".image") || it.name.endsWith(".video") } ?: return null
        return IdleMedia(previous.path, previous.name.endsWith(".video"))
    }

    /** 이름은 컴퓨터가 보낸 값이다. 해시 모양이 아니면 파일로 다루지 않는다. */
    private fun file(hash: String): File? = if (hashName.matches(hash)) File(assetDir, hash) else null

    private fun complete(file: IdleFile): File? =
        if (hashName.matches(file.hash)) File(idleDir, file.hash + if (file.video) ".video" else ".image") else null

    private fun part(hash: String): File? = if (hashName.matches(hash)) File(idleDir, "$hash.part") else null

    private fun sha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(64 * 1024)
            while (true) {
                val n = input.read(buffer)
                if (n < 0) break
                digest.update(buffer, 0, n)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    private fun <T> read(file: File, serializer: kotlinx.serialization.KSerializer<T>): T? = try {
        file.takeIf { it.isFile }?.let { json.decodeFromString(serializer, it.readText()) }
    } catch (e: SerializationException) {
        null
    } catch (e: IllegalArgumentException) {
        null
    }

    private fun <T> save(file: File, serializer: kotlinx.serialization.KSerializer<T>, value: T?) {
        if (value == null) file.delete() else write(file, json.encodeToString(serializer, value).encodeToByteArray())
    }

    /** 쓰다가 꺼져도 반쯤 쓴 파일이 남지 않게 한다. */
    private fun write(file: File, data: ByteArray) {
        val temp = File(file.parentFile, file.name + ".tmp")
        temp.writeBytes(data)
        temp.renameTo(file)
    }

    @Serializable
    private class SavedHost(val id: String, val name: String, val key: String)
}
