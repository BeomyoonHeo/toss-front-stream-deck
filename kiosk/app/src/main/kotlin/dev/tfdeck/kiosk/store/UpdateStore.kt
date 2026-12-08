package dev.tfdeck.kiosk.store

import dev.tfdeck.kiosk.deck.UpdateFiles
import java.io.File
import java.io.FileOutputStream

/** 덱 앱 업데이트 파일을 `<hash>.apk` 로 둔다. 앱이 다시 시작하면 모두 지운다. 설치된 뒤의 파일도 이때 지워진다. */
class UpdateStore(private val dir: File) : UpdateFiles {
    init {
        dir.deleteRecursively()
        dir.mkdirs()
    }

    override fun received(hash: String): Long = file(hash)?.length() ?: 0

    override fun append(hash: String, data: ByteArray) {
        FileOutputStream(file(hash) ?: return, true).use { it.write(data) }
    }

    override fun finish(hash: String): File? {
        val file = file(hash)?.takeIf { it.isFile } ?: return null
        if (sha256(file) == hash) return file
        file.delete()
        return null
    }

    override fun keep(hash: String) {
        dir.listFiles().orEmpty().filter { it.name != "$hash.apk" }.forEach { it.delete() }
    }

    /** 이름은 컴퓨터가 보낸 값이다. 해시 모양이 아니면 파일로 다루지 않는다. */
    private fun file(hash: String): File? = if (hashName.matches(hash)) File(dir, "$hash.apk") else null
}
