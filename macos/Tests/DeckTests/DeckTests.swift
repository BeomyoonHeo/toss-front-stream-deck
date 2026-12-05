import Testing
@testable import Deck

private let profile = Profile(theme: "vfd", pages: [
    Page(keys: [
        Key(id: "safari", action: .app(path: "/Applications/Safari.app")),
        Key(id: "vol", label: "소리", action: .volume),
        nil,
        Key(id: "mic", action: .mic),
        Key(id: "cpu", action: .cpu),
    ]),
    Page(keys: [Key(id: "up", action: .volumeUp)]),
])

@Test("프로필을 layout 으로 바꾸면 기본 이름과 기본 모양이 들어간다")
func layoutFromProfile() {
    let layout = profile.layout { source in
        source == .app(path: "/Applications/Safari.app") ? "app-hash" : nil
    }
    #expect(layout.theme == "vfd")
    #expect(layout.rotation == 0 && layout.columns == 3 && layout.rows == 5)
    #expect(layout.pages.count == 2)

    let keys = layout.pages[0]
    #expect(keys[0] == LayoutKey(id: "safari", appearance: Appearance(icon: "app-hash", label: "Safari")))
    #expect(keys[1] == LayoutKey(id: "vol", appearance: Appearance(tint: true, label: "소리", value: "--", on: false, level: 0)))
    #expect(keys[2] == nil)
    #expect(keys[3]?.appearance.on == false)
    #expect(keys[4]?.appearance.value == "--")
    #expect(layout.pages[1][0]?.appearance.label == "볼륨 크게")
}

@Test("그려야 할 아이콘은 키마다 하나다")
func iconSources() {
    #expect(profile.iconSources == [
        .app(path: "/Applications/Safari.app"),
        .symbol("speaker.wave.2.fill"),
        .symbol("mic.fill"),
        .symbol("cpu"),
        .symbol("speaker.plus.fill"),
    ])
}

@Test("누른 id 를 동작으로 바꾼다")
func commands() {
    #expect(profile.command(for: "vol") == .action(.volume))
    #expect(profile.command(for: "up") == .action(.volumeUp))
    #expect(profile.command(for: "media.toggle") == .media(.toggle))
    #expect(profile.command(for: "media.prev") == .media(.previous))
    #expect(profile.command(for: "없는 키") == nil)
}

@Test("처음에는 상태 키 전부를, 그다음에는 바뀐 필드만 보낸다")
func statusChanges() {
    var board = StatusBoard()
    let first = board.updates(for: profile, readings: Readings(volume: 0.45, muted: false, micOn: true, cpu: 0.123))
    #expect(first == [
        Update(id: "vol", set: Appearance(value: "45%", on: false, level: 0.45)),
        Update(id: "mic", set: Appearance(on: true)),
        Update(id: "cpu", set: Appearance(value: "12%", level: 0.123)),
    ])

    #expect(board.updates(for: profile, readings: Readings(volume: 0.45, muted: false, micOn: true, cpu: 0.123)).isEmpty)

    let muted = board.updates(for: profile, readings: Readings(volume: 0.45, muted: true, micOn: true, cpu: 0.123))
    #expect(muted == [Update(id: "vol", set: Appearance(on: true))])
}

@Test("읽을 수 없게 된 값은 기본 모양으로 되돌린다")
func unreadable() {
    var board = StatusBoard()
    _ = board.updates(for: profile, readings: Readings(volume: 0.5, cpu: 0.2))
    let lost = board.updates(for: profile, readings: Readings(volume: 0.5, cpu: nil))
    #expect(lost == [Update(id: "cpu", set: Appearance(), reset: [.value, .level])])
}

@Test("다시 연결하면 처음부터 다시 보낸다")
func resetAfterReconnect() {
    var board = StatusBoard()
    let readings = Readings(volume: 0.5, micOn: false, cpu: 0.2)
    let first = board.updates(for: profile, readings: readings)
    board.reset()
    #expect(board.updates(for: profile, readings: readings) == first)
}
