import Foundation
import Testing
@testable import Deck

private let idle = IdleSetting(afterS: 60, file: IdleFile(hash: String(repeating: "a", count: 64), kind: .video, size: 1000))

private let profile = Profile(theme: "vfd", pages: [
    Page(keys: [
        Key(id: "safari", action: .app(path: "/Applications/Safari.app"), x: 0, y: 0),
        Key(id: "vol", label: "소리", action: .volume, x: 1, y: 0, w: 2),
        Key(id: "system", action: .system, x: 2, y: 1),
        Key(id: "mic", action: .mic, x: 0, y: 1),
        Key(id: "music", action: .media, x: 0, y: 3, w: 3, h: 2),
    ]),
    Page(keys: [Key(id: "up", action: .volumeUp, x: 0, y: 0)]),
], idle: idle)

@Test("프로필을 layout 으로 바꾸면 자리와 크기, 기본 이름과 기본 모양이 들어가고 읽는 순서로 놓인다")
func layoutFromProfile() {
    let layout = profile.layout { source in
        source == .app(path: "/Applications/Safari.app") ? "app-hash" : nil
    }
    #expect(layout.theme == "vfd")
    #expect(layout.rotation == 0 && layout.columns == 3 && layout.rows == 5)
    #expect(layout.idle == idle)

    let keys = layout.pages[0]
    #expect(keys.map(\.id) == ["safari", "vol", "mic", "system", "music"])
    #expect(keys[0] == LayoutKey(id: "safari", x: 0, y: 0, appearance: Appearance(icon: "app-hash", label: "Safari")))
    #expect(keys[1] == LayoutKey(id: "vol", volume: true, x: 1, y: 0, w: 2, appearance: Appearance(label: "소리", value: "--", on: false, level: 0)))
    #expect(keys[2].appearance.on == false)
    #expect(keys[3] == LayoutKey(id: "system", system: true, x: 2, y: 1))
    #expect(keys[4] == LayoutKey(id: "music", media: true, x: 0, y: 3, w: 3, h: 2))
    #expect(layout.pages[1][0].appearance.label == "볼륨 크게")
}

@Test("그려야 할 아이콘은 키마다 하나이고, 음악·시스템·볼륨 위젯은 아이콘이 없다")
func iconSources() {
    #expect(profile.iconSources == [
        .app(path: "/Applications/Safari.app"),
        .symbol("mic.fill"),
        .symbol("speaker.plus.fill"),
    ])
}

@Test("누른 id 를 동작으로 바꾼다")
func commands() {
    #expect(profile.command(for: "vol") == .action(.volume))
    #expect(profile.command(for: "up") == .action(.volumeUp))
    #expect(profile.command(for: "media.toggle") == .media(.toggle))
    #expect(profile.command(for: "media.prev") == .media(.previous))
    #expect(profile.command(for: "volume.up") == .action(.volumeUp))
    #expect(profile.command(for: "volume.down") == .action(.volumeDown))
    #expect(profile.command(for: "없는 키") == nil)
}

@Test("덱에서 편집한 배치를 적용한다: 빠진 키는 지우고, 남은 키는 자리와 크기만 바꾼다")
func applyEdit() throws {
    let edited = try #require(profile.applying([
        [Placement(id: "music", x: 0, y: 0, w: 3, h: 2), Placement(id: "safari", x: 2, y: 4)],
        [Placement(id: "up", x: 0, y: 0), Placement(id: "vol", x: 1, y: 0, w: 2, h: 2)],
        [],
    ]))
    #expect(edited.pages.map { $0.keys.map(\.id) } == [["music", "safari"], ["up", "vol"], []])
    #expect(edited.pages[1].keys[1] == Key(id: "vol", label: "소리", action: .volume, x: 1, y: 0, w: 2, h: 2))
    #expect(edited.idle == idle && edited.theme == "vfd")
}

@Test("세로·가로를 바꾸면 칸 수를 맞바꾸고 키를 다시 놓으며, 가로끼리는 방향만, 같은 방향이면 그대로다")
func turn() {
    let (wide, moved) = profile.turned(rotation: 90)
    #expect(wide.rotation == 90 && wide.columns == 5 && wide.rows == 3 && moved == 0)
    #expect(wide.isValid)
    #expect(wide.pages.map { Set($0.keys.map(\.id)) } == profile.pages.map { Set($0.keys.map(\.id)) })
    #expect(wide.idle == idle && wide.theme == "vfd")
    #expect(wide.turned(rotation: 90).profile == wide)

    let (other, none) = wide.turned(rotation: 270)
    #expect(other.rotation == 270 && none == 0)
    #expect(other.columns == wide.columns && other.rows == wide.rows && other.pages == wide.pages)

    let (tall, _) = other.turned(rotation: 0)
    #expect(tall.rotation == 0 && tall.columns == 3 && tall.rows == 5 && tall.isValid)
}

@Test("규격의 edit 확인을 통과하지 못하면 적용하지 않는다", arguments: [
    ("쪽이 없다", [[Placement]]()),
    ("모르는 id", [[Placement(id: "없는 키", x: 0, y: 0)]]),
    ("같은 id 가 두 번", [[Placement(id: "system", x: 0, y: 0)], [Placement(id: "system", x: 0, y: 0)]]),
    ("칸 밖", [[Placement(id: "system", x: 2, y: 0, w: 2)]]),
    ("크기가 0", [[Placement(id: "system", x: 0, y: 0, w: 0)]]),
    ("겹친다", [[Placement(id: "system", x: 0, y: 0, w: 2), Placement(id: "mic", x: 1, y: 0)]]),
])
func rejectEdit(_ reason: String, _ edit: [[Placement]]) {
    #expect(profile.applying(edit) == nil, "\(reason)")
}

@Test("v2 프로필 파일을 저장하고 그대로 읽는다")
func profileFileRoundTrip() throws {
    let data = try JSONEncoder().encode(profile)
    #expect((try JSONSerialization.jsonObject(with: data) as! [String: Any])["version"] as? Int == 2)
    #expect(try JSONDecoder().decode(Profile.self, from: data) == profile)
}

@Test("대기 화면을 꺼도 설정은 남고, layout 에는 넣지 않는다. 켜짐 값이 없던 파일은 켜진 것으로 읽는다")
func idleOff() throws {
    var off = profile
    off.idleOn = false
    #expect(off.layout { _ in nil }.idle == nil)
    let read = try JSONDecoder().decode(Profile.self, from: JSONEncoder().encode(off))
    #expect(read.idle == idle && !read.idleOn)

    var old = try JSONSerialization.jsonObject(with: JSONEncoder().encode(profile)) as! [String: Any]
    old["idleOn"] = nil
    #expect(try JSONDecoder().decode(Profile.self, from: JSONSerialization.data(withJSONObject: old)).idleOn)
}

@Test("덱에 보낼 수 있는 프로필만 맞다고 한다", arguments: ["방향", "칸 수", "쪽이 없다", "같은 id", "예약된 id", "볼륨 예약 id", "음악 위젯 둘", "시스템 위젯 둘", "칸 밖", "겹친다"])
func invalidProfile(_ reason: String) {
    #expect(profile.isValid)
    var p = profile
    switch reason {
    case "방향": p.rotation = 45
    case "칸 수": p.columns = 0
    case "쪽이 없다": p.pages = []
    case "같은 id": p.pages[1].keys[0].id = "system"
    case "예약된 id": p.pages[1].keys[0].id = "media.next"
    case "볼륨 예약 id": p.pages[1].keys[0].id = "volume.up"
    case "음악 위젯 둘": p.pages[1].keys[0].action = .media
    case "시스템 위젯 둘": p.pages[1].keys[0].action = .system
    case "칸 밖": p.pages[0].keys[2].x = 3
    default: p.pages[0].keys[3].w = 3 // 겹친다: (0,1) 의 마이크가 (2,1) 의 시스템 위젯까지 덮는다
    }
    #expect(!p.isValid, "\(reason)")
}

@Test("v1 프로필은 칸 번호대로 자리를 주고, 음악 띠 자리에 음악 위젯을 넣는다. CPU 키는 시스템 위젯이 된다")
func migrateV1() throws {
    let v1 = #"""
    {"columns":3,"rows":5,"rotation":0,"theme":"vfd","pages":[{"keys":[
      {"id":"a","action":{"volume":{}}},null,{"id":"b","label":"비","action":{"cpu":{}}},
      {"id":"c","action":{"app":{"path":"/Applications/Safari.app"}}}
    ]}]}
    """#
    let migrated = try JSONDecoder().decode(Profile.self, from: Data(v1.utf8))
    #expect(migrated.columns == 3 && migrated.rows == 5 && migrated.theme == "vfd" && migrated.idle == nil)
    #expect(migrated.pages == [Page(keys: [
        Key(id: "a", action: .volume, x: 0, y: 0),
        Key(id: "b", action: .system, x: 2, y: 0),
        Key(id: "c", action: .app(path: "/Applications/Safari.app"), x: 0, y: 1),
        Key(id: "music", action: .media, x: 0, y: 2, w: 3, h: 2),
    ])])
}

@Test("v1 가로 프로필은 칸 수를 맞바꾸고 읽는 순서대로 다시 놓는다")
func migrateV1Landscape() throws {
    let keys = (0..<9).map { #"{"id":"k\#($0)","action":{"mic":{}}}"# }.joined(separator: ",")
    let v1 = #"{"columns":3,"rows":5,"rotation":90,"pages":[{"keys":[\#(keys)]}]}"#
    let migrated = try JSONDecoder().decode(Profile.self, from: Data(v1.utf8))
    #expect(migrated.columns == 5 && migrated.rows == 3)
    let first = migrated.pages.single?.keys ?? []
    #expect(first.dropLast().map { "\($0.id)@\($0.x),\($0.y)" } == ["k0@0,0", "k1@1,0", "k2@2,0", "k3@3,0", "k4@4,0", "k5@0,1", "k6@1,1", "k7@2,1", "k8@3,1"])
    // 줄이 셋뿐이라 높이 1 의 위젯이 비어 있는 셋째 줄에 들어간다
    #expect(first.last == Key(id: "music", action: .media, x: 0, y: 2, w: 5, h: 1))
}

/// 예전 CPU·메모리 키가 든 v2 프로필 파일. [pages] 는 쪽마다 키 JSON 이다.
private func v2(_ pages: [[String]]) throws -> Profile {
    let body = pages.map { #"{"keys":[\#($0.joined(separator: ","))]}"# }.joined(separator: ",")
    return try JSONDecoder().decode(Profile.self, from: Data(#"{"version":2,"rotation":0,"columns":3,"rows":5,"idleOn":true,"pages":[\#(body)]}"#.utf8))
}

private func old(_ id: String, _ kind: String, x: Int, y: Int, w: Int = 1, h: Int = 1, label: String? = nil) -> String {
    let name = label.map { #","label":"\#($0)""# } ?? ""
    return #"{"id":"\#(id)","action":{"\#(kind)":{}},"x":\#(x),"y":\#(y),"w":\#(w),"h":\#(h)\#(name)}"#
}

private let volumeKey = #"{"id":"vol","action":{"volume":{}},"x":0,"y":1,"w":1,"h":1}"#

@Test("나란히 붙은 CPU·메모리 키는 두 칸을 차지하는 시스템 위젯 하나가 된다")
func migrateAdjacentStats() throws {
    let p = try v2([[old("cpu", "cpu", x: 1, y: 1, label: "씨피유"), old("memory", "memory", x: 2, y: 1), volumeKey]])
    #expect(p.pages == [Page(keys: [Key(id: "cpu", action: .system, x: 1, y: 1, w: 2), Key(id: "vol", action: .volume, x: 0, y: 1)])])
    #expect(p.isValid)
}

@Test("붙어 있지 않은 CPU·메모리 키는 읽는 순서로 첫 것의 자리와 크기에 시스템 위젯을 두고 나머지는 뺀다", arguments: [
    ("다른 줄", [[old("memory", "memory", x: 2, y: 2), old("cpu", "cpu", x: 0, y: 1, w: 2)]], Key(id: "cpu", action: .system, x: 0, y: 1, w: 2)),
    ("사이가 떴다", [[old("cpu", "cpu", x: 0, y: 1), old("memory", "memory", x: 2, y: 1)]], Key(id: "cpu", action: .system, x: 0, y: 1)),
    ("높이가 다르다", [[old("cpu", "cpu", x: 0, y: 0, h: 2), old("memory", "memory", x: 1, y: 0)]], Key(id: "cpu", action: .system, x: 0, y: 0, h: 2)),
    ("다른 쪽", [[old("memory", "memory", x: 2, y: 3)], [old("cpu", "cpu", x: 0, y: 0)]], Key(id: "memory", action: .system, x: 2, y: 3)),
])
func migrateSeparateStats(_ reason: String, _ pages: [[String]], _ widget: Key) throws {
    let p = try v2(pages)
    #expect(p.keys == [widget], "\(reason)")
    #expect(p.pages.count == pages.count && p.isValid, "\(reason)")
}

@Test("CPU 나 메모리 키 하나만 있으면 그 자리의 시스템 위젯이 되고, 둘 다 없으면 그대로다")
func migrateSingleStat() throws {
    let p = try v2([[volumeKey, old("ram", "memory", x: 2, y: 2, label: "램")]])
    #expect(p.pages == [Page(keys: [Key(id: "vol", action: .volume, x: 0, y: 1), Key(id: "ram", action: .system, x: 2, y: 2)])])

    let plain = try v2([[volumeKey]])
    #expect(plain.pages == [Page(keys: [Key(id: "vol", action: .volume, x: 0, y: 1)])])
}

@Test("시스템 위젯은 모양 값 없이 layout 에 들어간다")
func systemLayout() {
    let p = Profile(pages: [Page(keys: [Key(id: "system", label: "무시", action: .system, x: 0, y: 0, w: 3, h: 2)])])
    #expect(p.layout { _ in "hash" }.pages == [[LayoutKey(id: "system", system: true, x: 0, y: 0, w: 3, h: 2)]])
}

@Test("음악 위젯의 재생 버튼 크기는 저장한 뒤 그대로 읽고, layout 에 들어가며, 덱에서 옮겨도 남는다")
func mediaButtons() throws {
    let p = Profile(pages: [Page(keys: [Key(id: "music", action: .media, x: 0, y: 0, w: 3, h: 2, buttons: .medium)])])
    #expect(try JSONDecoder().decode(Profile.self, from: JSONEncoder().encode(p)) == p)
    #expect(p.layout { _ in nil }.pages == [[LayoutKey(id: "music", media: true, x: 0, y: 0, w: 3, h: 2, buttons: .medium)]])
    #expect(p.applying([[Placement(id: "music", x: 0, y: 1, w: 2, h: 1)]])?.keys.single?.buttons == .medium)
}

private extension Array {
    var single: Element? { count == 1 ? first : nil }
}

@Test("처음에는 상태 키 전부를, 그다음에는 바뀐 필드만 보낸다")
func statusChanges() {
    var board = StatusBoard()
    let first = board.updates(for: profile, readings: Readings(volume: 0.45, muted: false, micOn: true))
    #expect(first == [
        Update(id: "vol", set: Appearance(value: "45%", on: false, level: 0.45)),
        Update(id: "mic", set: Appearance(on: true)),
    ])

    #expect(board.updates(for: profile, readings: Readings(volume: 0.45, muted: false, micOn: true)).isEmpty)

    let muted = board.updates(for: profile, readings: Readings(volume: 0.45, muted: true, micOn: true))
    #expect(muted == [Update(id: "vol", set: Appearance(on: true))])
}

@Test("읽을 수 없게 된 값은 기본 모양으로 되돌린다")
func unreadable() {
    var board = StatusBoard()
    _ = board.updates(for: profile, readings: Readings(volume: 0.5))
    let lost = board.updates(for: profile, readings: Readings(volume: nil))
    #expect(lost == [Update(id: "vol", set: Appearance(), reset: [.value, .level])])
}

@Test("다시 연결하면 처음부터 다시 보낸다")
func resetAfterReconnect() {
    var board = StatusBoard()
    let readings = Readings(volume: 0.5, micOn: false)
    let first = board.updates(for: profile, readings: readings)
    board.reset()
    #expect(board.updates(for: profile, readings: readings) == first)
}

@Test("직접 입력한 덱 주소는 포트를 빼면 47800 이고, 주소 모양이 아니면 받지 않는다")
func typedAddress() {
    #expect(ConnectionSettings.parse("192.168.0.23")! == ("192.168.0.23", 47800))
    #expect(ConnectionSettings.parse(" 127.0.0.1:47801 ")! == ("127.0.0.1", 47801))
    #expect(ConnectionSettings.parse("tfdeck.local")! == ("tfdeck.local", 47800))
    #expect(ConnectionSettings.parse("fe80::1")! == ("fe80::1", 47800))
    #expect(ConnectionSettings.parse("") == nil)
    #expect(ConnectionSettings.parse("192.168.0.23:") == nil)
    #expect(ConnectionSettings.parse("192.168.0.23:99999") == nil)
    #expect(ConnectionSettings.parse("192.168 0.23") == nil)
}
