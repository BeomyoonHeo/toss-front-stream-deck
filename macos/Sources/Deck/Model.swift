import Foundation

/// 사용자가 편집하는 덱 설정. 에이전트가 저장하고 덱에 보낸다.
public struct Profile: Equatable, Sendable {
    /// 덱이 알려 준 테마 id. nil 이면 덱의 기본 테마다.
    public var theme: String?
    /// 0, 90, 180, 270
    public var rotation: Int
    /// 지금 방향에서 보이는 칸 수
    public var columns: Int
    public var rows: Int
    public var pages: [Page]
    /// 대기 화면 설정. nil 이면 정한 적이 없다.
    public var idle: IdleSetting?
    /// 대기 화면을 쓰는지. 꺼도 [idle] 은 남겨 두어 다시 켜면 같은 파일이 뜬다.
    public var idleOn: Bool

    public init(theme: String? = nil, rotation: Int = 0, columns: Int = 3, rows: Int = 5, pages: [Page], idle: IdleSetting? = nil, idleOn: Bool = true) {
        self.theme = theme
        self.rotation = rotation
        self.columns = columns
        self.rows = rows
        self.pages = pages
        self.idle = idle
        self.idleOn = idleOn
    }
}

/// 한 쪽의 키. 칸 안에 있고 서로 겹치지 않는다. 키가 없는 칸이 빈칸이다.
public struct Page: Codable, Equatable, Sendable {
    public var keys: [Key]

    public init(keys: [Key]) {
        self.keys = keys
    }
}

public struct Key: Codable, Equatable, Sendable, Identifiable, Placed {
    /// 덱이 누름을 알릴 때 쓰는 id. `media.` 로 시작하면 안 된다.
    public var id: String
    /// nil 이면 동작에 맞는 기본 이름을 쓴다.
    public var label: String?
    public var action: Action
    /// 왼쪽 위 칸과 차지하는 칸 수
    public var x: Int
    public var y: Int
    public var w: Int
    public var h: Int
    /// 음악 위젯의 재생 버튼 크기. nil 이면 크게다.
    public var buttons: MediaButtons?

    public init(id: String, label: String? = nil, action: Action, x: Int, y: Int, w: Int = 1, h: Int = 1, buttons: MediaButtons? = nil) {
        self.id = id
        self.label = label
        self.action = action
        self.x = x
        self.y = y
        self.w = w
        self.h = h
        self.buttons = buttons
    }
}

/// 음악 위젯의 재생 버튼 크기 (규격의 `buttons`)
public enum MediaButtons: String, Codable, Sendable, CaseIterable {
    case large, medium, small
}

public enum Action: Codable, Equatable, Sendable {
    /// 앱 번들 경로
    case app(path: String)
    /// 볼륨 위젯 (규격의 '볼륨 위젯'). 소리 크기를 보여 주고, 음소거·−·+ 단추와 조절 창의 막대로 바꾼다.
    /// 위젯 id 로 누르면 음소거를 전환한다.
    case volume
    /// 예전 볼륨 작게·크게 키. 새로 놓지는 않지만 이미 놓인 키는 그대로 쓴다.
    /// 볼륨 위젯의 −·+ 단추([VolumeButton])도 이 동작이다.
    case volumeUp
    case volumeDown
    /// 마이크가 켜져 있는지 보여 주고, 누르면 입력 음소거를 전환한다.
    case mic
    /// 음악 위젯. 곡 정보와 재생 버튼을 덱이 그린다. 프로필에 하나까지다.
    case media
    /// 시스템 위젯. Mac 상태를 덱이 작은 칸으로 나눠 그린다. 프로필에 하나까지다.
    case system
}

/// 대기 화면 설정
public struct IdleSetting: Codable, Equatable, Sendable {
    /// 덱을 마지막으로 만진 뒤 대기 화면을 띄울 때까지의 초. 10 이상이다.
    public var afterS: Int
    /// nil 이면 검은 화면이다.
    public var file: IdleFile?

    public init(afterS: Int, file: IdleFile?) {
        self.afterS = afterS
        self.file = file
    }
}

/// 덱에 맞게 바꿔 저장해 둔 대기 화면 파일
public struct IdleFile: Codable, Equatable, Sendable {
    /// 파일 바이트의 SHA-256 (16진수 소문자)
    public var hash: String
    public var kind: IdleKind
    public var size: Int

    public init(hash: String, kind: IdleKind, size: Int) {
        self.hash = hash
        self.kind = kind
        self.size = size
    }
}

/// 규격의 `idle.file.kind`
public enum IdleKind: String, Codable, Sendable {
    /// JPEG
    case image
    /// 소리 없는 H.264 MP4
    case video
}

/// 덱의 음악 위젯 버튼. 규격의 예약된 id 다.
public enum MediaCommand: String, Sendable, CaseIterable {
    case previous = "media.prev"
    case toggle = "media.toggle"
    case next = "media.next"
}

/// 볼륨 위젯의 −·+ 단추. 규격의 예약된 id 다.
public enum VolumeButton: String, Sendable, CaseIterable {
    case down = "volume.down"
    case up = "volume.up"
}

/// 누름이 뜻하는 것
public enum Command: Equatable, Sendable {
    case action(Action)
    case media(MediaCommand)
}

/// 키 아이콘의 출처. 그림으로 만드는 일은 system 레이어가 한다.
public enum IconSource: Hashable, Sendable {
    case app(path: String)
    case symbol(String)
}

/// 덱에 보내는 키 모양. nil 인 필드는 보내지 않는다.
public struct Appearance: Equatable, Sendable {
    /// 아이콘 이미지의 SHA-256
    public var icon: String?
    public var tint: Bool?
    public var label: String?
    public var value: String?
    public var on: Bool?
    public var level: Double?

    public init(icon: String? = nil, tint: Bool? = nil, label: String? = nil, value: String? = nil, on: Bool? = nil, level: Double? = nil) {
        self.icon = icon
        self.tint = tint
        self.label = label
        self.value = value
        self.on = on
        self.level = level
    }
}

public enum Field: String, Sendable, CaseIterable {
    case icon, tint, label, value, on, level
}

/// 규격의 layout 에서 hash 를 뺀 것. hash 는 보낼 때 session 이 만든다.
public struct Layout: Equatable, Sendable {
    public var rotation: Int
    public var columns: Int
    public var rows: Int
    public var theme: String?
    /// 쪽마다 읽는 순서의 키
    public var pages: [[LayoutKey]]
    public var idle: IdleSetting?

    public init(rotation: Int, columns: Int, rows: Int, theme: String?, pages: [[LayoutKey]], idle: IdleSetting? = nil) {
        self.rotation = rotation
        self.columns = columns
        self.rows = rows
        self.theme = theme
        self.pages = pages
        self.idle = idle
    }
}

public struct LayoutKey: Equatable, Sendable {
    public var id: String
    /// 음악 위젯이면 true. 모양 값을 넣지 않는다.
    public var media: Bool
    /// 시스템 위젯이면 true. 모양 값을 넣지 않는다.
    public var system: Bool
    /// 볼륨 위젯이면 true. 모양 값은 보통 키처럼 넣는다.
    public var volume: Bool
    public var x: Int
    public var y: Int
    public var w: Int
    public var h: Int
    public var appearance: Appearance
    /// 음악 위젯의 재생 버튼 크기. nil 이면 크게다.
    public var buttons: MediaButtons?

    public init(id: String, media: Bool = false, system: Bool = false, volume: Bool = false, x: Int, y: Int, w: Int = 1, h: Int = 1, appearance: Appearance = Appearance(), buttons: MediaButtons? = nil) {
        self.id = id
        self.media = media
        self.system = system
        self.volume = volume
        self.x = x
        self.y = y
        self.w = w
        self.h = h
        self.appearance = appearance
        self.buttons = buttons
    }
}

/// 덱에서 편집한 키 하나의 자리와 크기 (규격의 `edit`)
public struct Placement: Equatable, Sendable, Placed {
    public var id: String
    public var x: Int
    public var y: Int
    public var w: Int
    public var h: Int

    public init(id: String, x: Int, y: Int, w: Int = 1, h: Int = 1) {
        self.id = id
        self.x = x
        self.y = y
        self.w = w
        self.h = h
    }
}

/// 키 모양의 일부를 바꾼다. [set] 의 nil 이 아닌 필드는 바꾸고, [reset] 의 필드는 기본 모양으로 되돌린다.
public struct Update: Equatable, Sendable {
    public var id: String
    public var set: Appearance
    public var reset: Set<Field>

    public init(id: String, set: Appearance, reset: Set<Field> = []) {
        self.id = id
        self.set = set
        self.reset = reset
    }
}

/// 덱의 음악 위젯에 보이는 것
public struct MediaInfo: Codable, Equatable, Sendable {
    public var app: String?
    public var title: String?
    public var artist: String?
    /// 앨범 아트 이미지의 SHA-256
    public var art: String?
    public var playing: Bool
    public var positionMs: Int?
    public var durationMs: Int?

    public init(app: String? = nil, title: String? = nil, artist: String? = nil, art: String? = nil, playing: Bool, positionMs: Int? = nil, durationMs: Int? = nil) {
        self.app = app
        self.title = title
        self.artist = artist
        self.art = art
        self.playing = playing
        self.positionMs = positionMs
        self.durationMs = durationMs
    }
}

/// Mac 에서 읽은 값. nil 은 읽을 수 없다는 뜻이다.
public struct Readings: Codable, Equatable, Sendable {
    /// 0...1
    public var volume: Double?
    public var muted: Bool
    /// 입력 장치가 없으면 nil
    public var micOn: Bool?
    /// 시스템 위젯의 칸. 프로필에 시스템 위젯이 없거나 아직 읽지 않았으면 nil 이다.
    /// 예전 에이전트가 보낸 상태에도 없어서 nil 로 읽는다.
    public var stats: [Stat]?

    public init(volume: Double? = nil, muted: Bool = false, micOn: Bool? = nil, stats: [Stat]? = nil) {
        self.volume = volume
        self.muted = muted
        self.micOn = micOn
        self.stats = stats
    }
}
