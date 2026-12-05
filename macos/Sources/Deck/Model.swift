import Foundation

/// 사용자가 편집하는 덱 설정. 에이전트가 저장하고 덱에 보낸다.
public struct Profile: Codable, Equatable, Sendable {
    /// 덱이 알려 준 테마 id. nil 이면 덱의 기본 테마다.
    public var theme: String?
    /// 0, 90, 180, 270
    public var rotation: Int
    public var columns: Int
    public var rows: Int
    public var pages: [Page]

    public init(theme: String? = nil, rotation: Int = 0, columns: Int = 3, rows: Int = 5, pages: [Page]) {
        self.theme = theme
        self.rotation = rotation
        self.columns = columns
        self.rows = rows
        self.pages = pages
    }
}

/// 한 쪽의 칸. 읽는 순서대로이고, 빈칸은 nil 이다.
public struct Page: Codable, Equatable, Sendable {
    public var keys: [Key?]

    public init(keys: [Key?]) {
        self.keys = keys
    }
}

public struct Key: Codable, Equatable, Sendable, Identifiable {
    /// 덱이 누름을 알릴 때 쓰는 id. `media.` 로 시작하면 안 된다.
    public var id: String
    /// nil 이면 동작에 맞는 기본 이름을 쓴다.
    public var label: String?
    public var action: Action

    public init(id: String, label: String? = nil, action: Action) {
        self.id = id
        self.label = label
        self.action = action
    }
}

public enum Action: Codable, Equatable, Sendable {
    /// 앱 번들 경로
    case app(path: String)
    /// 볼륨 값을 보여 주고, 누르면 음소거를 전환한다.
    case volume
    case volumeUp
    case volumeDown
    /// 마이크가 켜져 있는지 보여 주고, 누르면 입력 음소거를 전환한다.
    case mic
    case cpu
    case memory
}

/// 덱 아래 음악 띠의 버튼. 규격의 예약된 id 다.
public enum MediaCommand: String, Sendable, CaseIterable {
    case previous = "media.prev"
    case toggle = "media.toggle"
    case next = "media.next"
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
    public var pages: [[LayoutKey?]]

    public init(rotation: Int, columns: Int, rows: Int, theme: String?, pages: [[LayoutKey?]]) {
        self.rotation = rotation
        self.columns = columns
        self.rows = rows
        self.theme = theme
        self.pages = pages
    }
}

public struct LayoutKey: Equatable, Sendable {
    public var id: String
    public var appearance: Appearance

    public init(id: String, appearance: Appearance) {
        self.id = id
        self.appearance = appearance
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

/// 덱 아래 음악 띠에 보이는 것
public struct MediaInfo: Equatable, Sendable {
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
public struct Readings: Equatable, Sendable {
    /// 0...1
    public var volume: Double?
    public var muted: Bool
    /// 입력 장치가 없으면 nil
    public var micOn: Bool?
    /// 0...1
    public var cpu: Double?
    /// 0...1
    public var memory: Double?

    public init(volume: Double? = nil, muted: Bool = false, micOn: Bool? = nil, cpu: Double? = nil, memory: Double? = nil) {
        self.volume = volume
        self.muted = muted
        self.micOn = micOn
        self.cpu = cpu
        self.memory = memory
    }
}
