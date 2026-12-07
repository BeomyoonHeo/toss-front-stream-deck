/// profile.json 의 형식. 규격 v2 부터 키에 자리와 크기가 있다 (`version` 2).
/// 그 전 파일은 읽을 때 옮긴다. 저장은 늘 v2 로 한다.
/// 예전의 CPU·메모리 키는 읽을 때 시스템 위젯 하나로 바꾼다.
extension Profile: Codable {
    private enum CodingKeys: String, CodingKey {
        case version, theme, rotation, columns, rows, pages, idle, idleOn
    }

    public init(from decoder: any Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let theme = try c.decodeIfPresent(String.self, forKey: .theme)
        let rotation = try c.decode(Int.self, forKey: .rotation)
        let columns = try c.decode(Int.self, forKey: .columns)
        let rows = try c.decode(Int.self, forKey: .rows)
        let idle = try c.decodeIfPresent(IdleSetting.self, forKey: .idle)
        // 없던 때의 파일은 idle 이 있으면 켜진 것이었다
        let idleOn = try c.decodeIfPresent(Bool.self, forKey: .idleOn) ?? true
        if try c.decodeIfPresent(Int.self, forKey: .version) ?? 1 >= 2 {
            let pages = try c.decode([StoredPage].self, forKey: .pages).map { Page(keys: $0.keys.map(\.key)) }
            self.init(theme: theme, rotation: rotation, columns: columns, rows: rows, pages: pages, idle: idle, idleOn: idleOn)
        } else {
            self.init(theme: theme, rotation: rotation, columns: columns, rows: rows, pages: [], idle: idle, idleOn: idleOn)
            migrate(try c.decode([OldPage].self, forKey: .pages))
        }
        mergeSystem()
    }

    public func encode(to encoder: any Encoder) throws {
        var c = encoder.container(keyedBy: CodingKeys.self)
        try c.encode(2, forKey: .version)
        try c.encodeIfPresent(theme, forKey: .theme)
        try c.encode(rotation, forKey: .rotation)
        try c.encode(columns, forKey: .columns)
        try c.encode(rows, forKey: .rows)
        try c.encode(pages, forKey: .pages)
        try c.encodeIfPresent(idle, forKey: .idle)
        try c.encode(idleOn, forKey: .idleOn)
    }

    /// v1 의 쪽은 세로 기준 칸 수로 읽는 순서의 칸 목록이었고, 빈칸은 null 이었다.
    /// 가로였으면 칸 수를 맞바꾸고 읽는 순서대로 다시 놓는다.
    /// v1 은 음악 띠를 늘 아래에 띄웠으므로, 같은 자리에 음악 위젯을 넣는다 (자리가 없으면 다음 쪽).
    private mutating func migrate(_ old: [OldPage]) {
        var placed: [[Key]] = old.map { page in
            page.keys.enumerated().compactMap { i, key in
                key.map { Key(id: $0.id, label: $0.label, action: $0.action.action, x: i % columns, y: i / columns) }
            }
        }
        if rotation % 180 == 0 {
            // 칸 수보다 많던 키만 다시 놓인다
            Arrange.refit(&placed, columns: columns, rows: rows, keep: true)
        } else {
            (columns, rows) = (rows, columns)
            Arrange.refit(&placed, columns: columns, rows: rows, keep: false)
        }
        if placed.isEmpty { placed = [[]] }
        var id = "music"
        while placed.joined().contains(where: { $0.id == id }) { id += "-1" }
        let music = Key(id: id, action: .media, x: 0, y: 0, w: columns, h: rows >= 4 ? 2 : 1)
        Arrange.putFrom(&placed, columns: columns, rows: rows, page: 0, music)
        pages = placed.map(Page.init(keys:))
    }

    /// CPU·메모리 키는 시스템 위젯으로 읽히므로 여럿일 수 있다. 읽는 순서로 첫 것만 남긴다.
    /// 첫 것의 바로 오른쪽에 같은 줄, 같은 높이의 것이 붙어 있으면 그 칸까지 넓힌다. 나머지는 뺀다.
    private mutating func mergeSystem() {
        let found = pages.indices.flatMap { p in pages[p].keys.sorted(by: readingOrder).filter { $0.action == .system }.map { (p, $0) } }
        guard let (page, first) = found.first else { return }
        let next = pages[page].keys.first { $0.action == .system && $0.y == first.y && $0.h == first.h && $0.x == first.x + first.w }
        for p in pages.indices { pages[p].keys.removeAll { $0.action == .system && $0.id != first.id } }
        let i = pages[page].keys.firstIndex { $0.id == first.id }!
        // 시스템 위젯은 이름을 쓰지 않는다
        pages[page].keys[i].label = nil
        pages[page].keys[i].w += next?.w ?? 0
    }
}

/// v2 의 쪽. 예전 CPU·메모리 키를 읽으려고 [Page] 대신 쓴다.
private struct StoredPage: Decodable {
    var keys: [StoredKey]
}

private struct StoredKey: Decodable {
    var id: String
    var label: String?
    var action: StoredAction
    var x: Int
    var y: Int
    var w: Int
    var h: Int
    var buttons: MediaButtons?

    var key: Key { Key(id: id, label: label, action: action.action, x: x, y: y, w: w, h: h, buttons: buttons) }
}

/// 키의 동작. 예전 CPU·메모리 키(`{"cpu":{}}`, `{"memory":{}}`)는 시스템 위젯으로 읽는다.
private struct StoredAction: Decodable {
    var action: Action

    init(from decoder: any Decoder) throws {
        do {
            action = try Action(from: decoder)
        } catch {
            let old = try? decoder.singleValueContainer().decode([String: [String: String]].self)
            guard let name = old?.keys.first, old?.count == 1, ["cpu", "memory"].contains(name) else { throw error }
            action = .system
        }
    }
}

private struct OldPage: Decodable {
    var keys: [OldKey?]
}

private struct OldKey: Decodable {
    var id: String
    var label: String?
    var action: StoredAction
}
