import Foundation

extension Action {
    /// 키 이름을 따로 정하지 않았을 때 쓰는 이름
    public var defaultLabel: String {
        switch self {
        case .app(let path): URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
        case .volume: "볼륨"
        case .volumeUp: "볼륨 크게"
        case .volumeDown: "볼륨 작게"
        case .mic: "마이크"
        case .media: "음악"
        case .system: "시스템"
        }
    }

    /// 음악 위젯과 시스템 위젯은 아이콘이 없다.
    public var icon: IconSource? {
        switch self {
        case .app(let path): .app(path: path)
        case .volume: .symbol("speaker.wave.2.fill")
        case .volumeUp: .symbol("speaker.plus.fill")
        case .volumeDown: .symbol("speaker.minus.fill")
        case .mic: .symbol("mic.fill")
        case .media, .system: nil
        }
    }

    /// 상태를 보여 주는 키인지. 이런 키만 update 를 받는다.
    var hasStatus: Bool {
        switch self {
        case .volume, .mic: true
        case .app, .volumeUp, .volumeDown, .media, .system: false
        }
    }

    /// layout 에 넣는 기본 모양. 연결 직후와 끊긴 동안 이 모양으로 보인다.
    func base(label: String?, icon hash: String?) -> Appearance {
        var look = Appearance(icon: hash, label: label ?? defaultLabel)
        // 앱 아이콘만 원래 색으로 그린다. 기호 아이콘은 테마 글자색으로 칠한다. 볼륨 위젯은 스피커를 덱이 그린다.
        switch self {
        case .app: break
        case .volume: look.icon = nil
        default: look.tint = true
        }
        switch self {
        case .volume:
            look.value = "--"
            look.level = 0
            look.on = false
        case .mic:
            look.on = false
        case .app, .volumeUp, .volumeDown, .media, .system:
            break
        }
        return look
    }

    /// 지금 값으로 덱에 보일 모양. 설정 앱의 미리 보기에 쓴다. 아이콘 해시는 넣지 않는다.
    public func look(label: String?, readings: Readings) -> Appearance {
        var look = base(label: label, icon: nil)
        let now = status(readings)
        if let value = now.value { look.value = value }
        if let on = now.on { look.on = on }
        if let level = now.level { look.level = level }
        return look
    }

    /// 지금 값으로 바뀌는 부분. nil 인 필드는 기본 모양을 쓴다.
    func status(_ r: Readings) -> Appearance {
        switch self {
        case .volume:
            Appearance(value: r.volume.map(percent), on: r.muted, level: r.volume)
        case .mic:
            Appearance(on: r.micOn ?? false)
        case .app, .volumeUp, .volumeDown, .media, .system:
            Appearance()
        }
    }
}

private func percent(_ fraction: Double) -> String {
    "\(Int((fraction * 100).rounded()))%"
}

extension Profile {
    public var keys: [Key] { pages.flatMap(\.keys) }

    /// 아이콘으로 그려야 하는 것 전부. 볼륨 위젯은 스피커를 덱이 그리므로 빠진다.
    public var iconSources: Set<IconSource> { Set(keys.filter { $0.action != .volume }.compactMap(\.action.icon)) }

    /// 덱에 보낼 layout. [iconHash] 는 아이콘 이미지의 해시를 돌려주고, 아직 없으면 nil 이다.
    public func layout(iconHash: (IconSource) -> String?) -> Layout {
        Layout(
            rotation: rotation,
            columns: columns,
            rows: rows,
            theme: theme,
            pages: pages.map { page in
                page.keys.sorted(by: readingOrder).map { key in
                    if key.action == .media {
                        return LayoutKey(id: key.id, media: true, x: key.x, y: key.y, w: key.w, h: key.h, buttons: key.buttons)
                    }
                    if key.action == .system {
                        return LayoutKey(id: key.id, system: true, x: key.x, y: key.y, w: key.w, h: key.h)
                    }
                    if key.action == .volume {
                        return LayoutKey(id: key.id, volume: true, x: key.x, y: key.y, w: key.w, h: key.h, appearance: key.action.base(label: key.label, icon: nil))
                    }
                    let look = key.action.base(label: key.label, icon: key.action.icon.flatMap(iconHash))
                    return LayoutKey(id: key.id, x: key.x, y: key.y, w: key.w, h: key.h, appearance: look)
                }
            },
            idle: idleOn ? idle : nil
        )
    }

    /// 덱에 보낼 수 있는 프로필인가. 규격의 layout 조건과 같다: 방향은 0·90·180·270, 칸 수와 쪽은 하나 이상,
    /// id 는 비지 않고 하나뿐이며 `media.`·`volume.` 로 시작하지 않는다. 음악 위젯과 시스템 위젯은 하나까지, 키는 칸 안에 있고 같은 쪽에서 겹치지 않는다.
    public var isValid: Bool {
        guard [0, 90, 180, 270].contains(rotation), columns >= 1, rows >= 1, !pages.isEmpty else { return false }
        let ids = keys.map(\.id)
        guard Set(ids).count == ids.count, !ids.contains(where: { $0.isEmpty || $0.hasPrefix("media.") || $0.hasPrefix("volume.") }),
              keys.filter({ $0.action == .media }).count <= 1, keys.filter({ $0.action == .system }).count <= 1
        else { return false }
        return pages.allSatisfy { page in
            page.keys.indices.allSatisfy { i in
                page.keys[i].inside(columns: columns, rows: rows) && !page.keys[..<i].contains { $0.overlaps(page.keys[i]) }
            }
        }
    }

    /// 덱에서 누른 id 가 뜻하는 것. 모르는 id 면 nil 이다.
    public func command(for id: String) -> Command? {
        if let media = MediaCommand(rawValue: id) { return .media(media) }
        if let button = VolumeButton(rawValue: id) { return .action(button == .up ? .volumeUp : .volumeDown) }
        return keys.first { $0.id == id }.map { .action($0.action) }
    }

    /// 방향을 `rotation`(0 세로, 90·270 가로)으로 바꾼 프로필과 다음 쪽으로 넘긴 키 수.
    /// 세로와 가로가 바뀌면 칸 수를 맞바꾸고 키를 읽는 순서대로 다시 놓는다. 가로끼리(90 ↔ 270)는 방향만 바꾼다.
    /// 이미 그 방향이면 그대로다. 설정 앱의 방향과 덱의 `rotate` 가 함께 쓴다.
    public func turned(rotation: Int) -> (profile: Profile, moved: Int) {
        var next = self
        next.rotation = rotation
        guard (rotation % 180 != 0) != (self.rotation % 180 != 0) else { return (next, 0) }
        (next.columns, next.rows) = (rows, columns)
        var keys = pages.map(\.keys)
        let moved = Arrange.refit(&keys, columns: next.columns, rows: next.rows, keep: false)
        next.pages = keys.map(Page.init(keys:))
        return (next, moved)
    }

    /// 덱에서 편집한 배치를 적용한 프로필. 규격의 `edit` 확인을 통과하지 못하면 nil 이다.
    /// 빠진 키는 지우고, 남은 키는 자리와 크기만 바꾼다.
    public func applying(_ edit: [[Placement]]) -> Profile? {
        let known = Dictionary(uniqueKeysWithValues: keys.map { ($0.id, $0) })
        let ids = edit.flatMap { $0.map(\.id) }
        guard !edit.isEmpty, Set(ids).count == ids.count, ids.allSatisfy({ known[$0] != nil }) else { return nil }
        var next = self
        next.pages = []
        for placements in edit {
            for (i, p) in placements.enumerated() {
                guard p.inside(columns: columns, rows: rows), !placements[..<i].contains(where: { $0.overlaps(p) }) else { return nil }
            }
            next.pages.append(Page(keys: placements.map { p in
                var key = known[p.id]!
                (key.x, key.y, key.w, key.h) = (p.x, p.y, p.w, p.h)
                return key
            }.sorted(by: readingOrder)))
        }
        return next
    }
}

/// 덱에 보낸 상태를 기억했다가 바뀐 것만 update 로 만든다.
public struct StatusBoard: Sendable {
    private var sent: [String: Appearance] = [:]

    public init() {}

    /// 새 연결이나 새 layout 뒤에 부른다. 덱은 그때 상태를 모두 버린다.
    public mutating func reset() {
        sent = [:]
    }

    public mutating func updates(for profile: Profile, readings: Readings) -> [Update] {
        profile.keys.filter(\.action.hasStatus).compactMap { key in
            let now = key.action.status(readings)
            let before = sent[key.id] ?? Appearance()
            guard now != before else { return nil }
            sent[key.id] = now
            return Update(id: key.id, changing: before, to: now)
        }
    }
}

extension Update {
    /// [before] 에서 [after] 로 바꾸는 update. nil 이 된 필드는 기본 모양으로 되돌린다.
    init(id: String, changing before: Appearance, to after: Appearance) {
        var set = Appearance()
        var reset = Set<Field>()
        func diff<T: Equatable>(_ field: Field, _ path: WritableKeyPath<Appearance, T?>) {
            guard after[keyPath: path] != before[keyPath: path] else { return }
            if after[keyPath: path] == nil { reset.insert(field) } else { set[keyPath: path] = after[keyPath: path] }
        }
        diff(.icon, \.icon)
        diff(.tint, \.tint)
        diff(.label, \.label)
        diff(.value, \.value)
        diff(.on, \.on)
        diff(.level, \.level)
        self.init(id: id, set: set, reset: reset)
    }
}
