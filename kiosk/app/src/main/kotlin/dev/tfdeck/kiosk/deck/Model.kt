package dev.tfdeck.kiosk.deck

import kotlinx.serialization.Serializable

/** 키 하나의 모양 값. null 은 "정해지지 않음"이다. */
@Serializable
data class Appearance(
    val icon: String? = null,
    val tint: Boolean? = null,
    val label: String? = null,
    val value: String? = null,
    val on: Boolean? = null,
    val level: Float? = null,
) {
    /** 이 값을 [base] 위에 덮어쓴 결과 */
    fun over(base: Appearance) = Appearance(
        icon = icon ?: base.icon,
        tint = tint ?: base.tint,
        label = label ?: base.label,
        value = value ?: base.value,
        on = on ?: base.on,
        level = level ?: base.level,
    )
}

enum class Field { ICON, TINT, LABEL, VALUE, ON, LEVEL }

/** update 한 건. [set] 의 null 아닌 값으로 덮어쓰고, [reset] 의 필드는 기본 모양으로 되돌린다. */
data class Patch(val set: Appearance = Appearance(), val reset: Set<Field> = emptySet()) {
    fun applyTo(a: Appearance) = Appearance(
        icon = if (Field.ICON in reset) null else set.icon ?: a.icon,
        tint = if (Field.TINT in reset) null else set.tint ?: a.tint,
        label = if (Field.LABEL in reset) null else set.label ?: a.label,
        value = if (Field.VALUE in reset) null else set.value ?: a.value,
        on = if (Field.ON in reset) null else set.on ?: a.on,
        level = if (Field.LEVEL in reset) null else set.level ?: a.level,
    )
}

const val MEDIA = "media"
const val SYSTEM = "system"
const val VOLUME = "volume"

/** 볼륨 위젯의 −·+ 단추가 보내는 예약된 id */
const val VOLUME_DOWN = "volume.down"
const val VOLUME_UP = "volume.up"

/** 키 하나. 자리 ([x], [y])와 크기 ([w], [h])는 칸 단위다. */
@Serializable
data class Key(
    val id: String,
    val x: Int,
    val y: Int,
    val w: Int,
    val h: Int,
    /** null 은 보통 키, [MEDIA] 는 음악 위젯, [SYSTEM] 은 시스템 위젯, [VOLUME] 은 볼륨 위젯. 모르는 값이면 그리지 않고 자리만 차지한다. */
    val kind: String? = null,
    val base: Appearance = Appearance(),
    /** 음악 위젯의 재생 버튼 크기. 다른 키에서는 쓰지 않는다. */
    val buttons: Buttons = Buttons.LARGE,
) {
    infix fun overlaps(o: Key) = x < o.x + o.w && o.x < x + w && y < o.y + o.h && o.y < y + h

    fun inside(columns: Int, rows: Int) = x >= 0 && y >= 0 && w >= 1 && h >= 1 && x + w <= columns && y + h <= rows
}

/** 음악 위젯의 재생 버튼 크기 (규격의 `buttons`) */
enum class Buttons { LARGE, MEDIUM, SMALL }

/** 읽는 순서: 위에서 아래로, 같은 줄이면 왼쪽에서 오른쪽으로 */
val Reading: Comparator<Key> = compareBy({ it.y }, { it.x })

/** [keys] 는 읽는 순서다. 키가 없는 칸이 빈칸이다. */
@Serializable
data class Page(val keys: List<Key>)

@Serializable
data class Layout(
    val hash: String,
    /** 0, 90, 180, 270. 0 이 세로. */
    val rotation: Int,
    /** 지금 방향에서 화면에 보이는 열 수와 행 수 */
    val columns: Int,
    val rows: Int,
    val theme: String?,
    val pages: List<Page>,
    /** 대기 화면. null 이면 쓰지 않는다. */
    val idle: Idle? = null,
) {
    fun key(id: String): Key? = pages.firstNotNullOfOrNull { page -> page.keys.firstOrNull { it.id == id } }

    val icons: Set<String> get() = pages.flatMap { it.keys }.mapNotNull { it.base.icon }.toSet()

    /** 그리는 음악 위젯. layout 에 하나까지이고 둘째부터는 그리지 않는다. */
    val media: Key? get() = pages.firstNotNullOfOrNull { page -> page.keys.firstOrNull { it.kind == MEDIA } }

    /** 그리는 시스템 위젯. layout 에 하나까지이고 둘째부터는 그리지 않는다. */
    val system: Key? get() = pages.firstNotNullOfOrNull { page -> page.keys.firstOrNull { it.kind == SYSTEM } }
}

/** 덱을 만지지 않은 채 [afterS] 초가 지나면 [file] 을 화면 가득 띄운다. [file] 이 null 이면 검은 화면이다. */
@Serializable
data class Idle(val afterS: Int, val file: IdleFile?)

/** [hash] 는 파일 바이트의 SHA-256 이다. */
@Serializable
data class IdleFile(val hash: String, val video: Boolean, val size: Long)

data class MediaSession(
    val app: String? = null,
    val title: String? = null,
    val artist: String? = null,
    val art: String? = null,
    val playing: Boolean,
    val positionMs: Long? = null,
    val durationMs: Long? = null,
    /** 이 상태를 받은 시각. 재생 중 위치를 스스로 늘려 그릴 때 쓴다. */
    val receivedAt: Long = 0,
)

/** 컴퓨터 상태 하나. 시스템 위젯의 칸 하나로 그린다. [level] 이 있으면 막대도 그린다. */
data class Stat(val label: String, val value: String, val level: Float? = null)

/**
 * 화면에서 사람에게 묻는 페어링 확인.
 * [code] 는 코드 페어링에서 컴퓨터 화면과 맞춰 볼 6자리이고, USB 페어링이면 null 이다.
 * [replacing] 이면 지금 페어링된 다른 컴퓨터가 지워진다.
 */
data class Prompt(val hostName: String, val code: String?, val replacing: Boolean)

sealed interface Link {
    data object Offline : Link
    data class Online(val hostName: String, val usb: Boolean) : Link

    /** 컴퓨터와 통신 규격 앞자리가 달라 덱 앱 업데이트만 주고받는다. 키를 눌러도 보내지 않는다. */
    data class Mismatch(val hostName: String) : Link
}

/** 컴퓨터에서 받는 덱 앱 업데이트. [installing] 이면 다 받아 설치하는 중이다. */
data class Updating(val version: String, val received: Long, val size: Long, val installing: Boolean = false)

/**
 * 덱에서 편집 중인 배치.
 * [history] 는 되돌리기에 쓰는 이전 배치들이고, [moved] 는 마지막으로 바꿀 때 다음 쪽으로 넘긴 키 수다.
 */
data class Draft(val pages: List<Page>, val history: List<List<Page>> = emptyList(), val moved: Int = 0)

/** 화면에 그릴 전부 */
data class DeckState(
    val layout: Layout? = null,
    /** 연결 중에 update 로 덮어쓴 값. 키 id 별. */
    val overlays: Map<String, Appearance> = emptyMap(),
    val media: MediaSession? = null,
    /** 컴퓨터 상태. 시스템 위젯이 앞에서부터 그린다. */
    val stats: List<Stat> = emptyList(),
    val link: Link = Link.Offline,
    val page: Int = 0,
    /** 아이콘이나 대기 화면 파일이 새로 도착할 때마다 늘어난다 */
    val assetRevision: Int = 0,
    /** 페어링할지 화면에서 묻는 중이면 그 내용 */
    val prompt: Prompt? = null,
    /** 덱에서 편집 중이면 그 배치 */
    val draft: Draft? = null,
    /** 완료를 눌러 컴퓨터에 보낸 배치. 답이 올 때까지 이것을 보여 준다. */
    val sent: List<Page>? = null,
    /** 덱 앱 업데이트를 받거나 설치하는 중이면 그 정도 */
    val updating: Updating? = null,
) {
    /** 지금 보여 줄 쪽들 */
    val pages: List<Page> get() = draft?.pages ?: sent ?: layout?.pages.orEmpty()

    fun appearance(key: Key): Appearance = overlays[key.id]?.over(key.base) ?: key.base
}
