import AppKit
import Deck
import Foundation
@testable import MacSystem
import Testing

@Test("CPU 는 두 번째부터 0~1 사이 값이다")
func cpuLoad() async throws {
    var load = Load()
    #expect(load.cpu() == nil)
    try await Task.sleep(for: .milliseconds(200))
    let sample = load.cpu()
    let cpu = try #require(sample)
    #expect((0...1).contains(cpu))
}

@Test("메모리는 0~1 사이 값이다")
func memoryLoad() throws {
    let memory = try #require(Load.memory())
    #expect(memory > 0 && memory <= 1)
}

@Test("SMC 와 주고받는 구조체는 C 의 SMCKeyData_t 와 같은 배치다")
func smcLayout() {
    #expect(MemoryLayout<SMCParam>.stride == 80)
    #expect(MemoryLayout<SMCParam>.offset(of: \.result) == 40)
    #expect(MemoryLayout<SMCParam>.offset(of: \.bytes) == 48)
}

@Test("이 Mac 의 상태를 1초 뒤에 읽으면 규격 순서로 읽은 값만 나온다")
func readThisMac() async throws {
    let monitor = SystemMonitor()
    try await Task.sleep(for: .seconds(1))
    let stats = await monitor.read().stats
    let order = ["cpu", "memory", "gpu", "temperature", "fps", "fan", "power", "download", "upload", "disk", "battery"]
    #expect(stats.map(\.id) == order.filter { id in stats.contains { $0.id == id } })
    // CPU 와 메모리는 어느 Mac 에서나 읽는다
    #expect(stats.prefix(2).map(\.id) == ["cpu", "memory"])
    #expect(stats.allSatisfy { !$0.value.isEmpty && !$0.value.contains("--") && (0...1).contains($0.level ?? 0) })
}

@MainActor
@Test("아이콘은 256×256 PNG 이고, 같은 아이콘은 같은 바이트다")
func icons() throws {
    for source in [IconSource.symbol("speaker.wave.2.fill"), .app(path: "/System/Library/CoreServices/Finder.app")] {
        let png = try #require(Icons.png(source))
        let image = try #require(NSBitmapImageRep(data: png))
        #expect(image.pixelsWide == 256 && image.pixelsHigh == 256)
        #expect(Icons.png(source) == png)
    }
    #expect(Icons.png(.app(path: "/Applications/없는 앱.app")) == nil)
    #expect(Icons.png(.symbol("없는.기호")) == nil)
}

@Test("소리 상태를 읽는다")
func readAudio() {
    let levels = Audio().read()
    if let volume = levels.volume { #expect((0...1).contains(volume)) }
}

@Test("어댑터가 내보낸 줄에서 곡 정보를 읽는다")
func parseNowPlaying() throws {
    let line = #"{"type":"data","diff":false,"payload":{"bundleIdentifier":"com.apple.WebKit.GPU","parentApplicationBundleIdentifier":"com.apple.Safari","title":"곡","artist":"가수","playing":true,"playbackRate":1,"durationMicros":215000000,"elapsedTimeMicros":63000000,"timestampEpochMicros":1700000000000000,"artworkData":"AQID"}}"#
    let parsed = try #require(NowPlaying.parse(Data(line.utf8)))
    let track = try #require(parsed)
    #expect(track.bundleId == "com.apple.Safari")
    #expect(track.title == "곡" && track.artist == "가수" && track.playing)
    #expect(track.durationMs == 215_000 && track.elapsedMs == 63_000)
    #expect(track.artwork == Data([1, 2, 3]))

    // 재생 중이면 기록된 시각 뒤로 흐른 만큼 위치가 늘고, 길이를 넘지 않는다
    let at = Date(timeIntervalSince1970: 1_700_000_000)
    #expect(track.positionMs(now: at.addingTimeInterval(2)) == 65_000)
    #expect(track.positionMs(now: at.addingTimeInterval(1000)) == 215_000)
    var paused = track
    paused.playing = false
    #expect(paused.positionMs(now: at.addingTimeInterval(2)) == 63_000)
}

@Test("재생 중인 것이 없거나 읽을 수 없는 줄을 구분한다")
func parseNothingPlaying() {
    #expect(NowPlaying.parse(Data(#"{"type":"data","diff":false,"payload":{}}"#.utf8)) == .some(nil))
    #expect(NowPlaying.parse(Data("garbage".utf8)) == nil)
}

/// 어댑터가 내보내는 한 줄을 찍는 perl 문장. [title] 이 nil 이면 재생 중인 것이 없다는 줄이다.
/// 길이·위치는 초, 그림은 base64 다. nil 인 값은 넣지 않는다.
private func say(_ title: String?, duration: Int? = 100, elapsed: Int? = 0, art: String? = "AQID") -> String {
    var fields: [String] = []
    if let title { fields += [#""title":"\#(title)""#, #""bundleIdentifier":"app""#, #""playing":true"#] }
    if title != nil, let duration { fields.append(#""durationMicros":\#(duration * 1_000_000)"#) }
    if title != nil, let elapsed { fields.append(#""elapsedTimeMicros":\#(elapsed * 1_000_000)"#) }
    if title != nil, let art { fields.append(#""artworkData":"\#(art)""#) }
    return #"print '{"type":"data","diff":false,"payload":{\#(fields.joined(separator: ","))}}', "\n";"#
}

private func pause(_ seconds: Double) -> String { "select(undef, undef, undef, \(seconds));" }

/// [script] 를 차례로 내보내는 가짜 어댑터로 NowPlaying 을 띄우고, 전해진 곡을 [last] 가 올 때까지 모은다.
/// 어댑터는 끝에 5초 머문다. 그보다 일찍 끝나면 NowPlaying 이 곡 정보를 지우기 때문이다.
private func delivered(_ script: [String], until last: @escaping (NowPlaying.Track?) -> Bool) async throws -> [(track: NowPlaying.Track?, at: ContinuousClock.Instant)] {
    let folder = FileManager.default.temporaryDirectory.appending(path: "tfdeck-nowplaying-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: folder.appending(path: "MediaRemoteAdapter.framework"), withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: folder) }
    try (["$| = 1;"] + script + ["sleep 5;"]).joined(separator: "\n")
        .write(to: folder.appending(path: "mediaremote-adapter.pl"), atomically: true, encoding: .utf8)

    let nowPlaying = try #require(NowPlaying(directory: folder))
    let (events, continuation) = AsyncStream.makeStream(of: (track: NowPlaying.Track?, at: ContinuousClock.Instant).self)
    nowPlaying.start { continuation.yield(($0, .now)) }
    var seen: [(track: NowPlaying.Track?, at: ContinuousClock.Instant)] = []
    for await event in events {
        seen.append(event)
        if last(event.track) { break }
    }
    return seen
}

/// 제목 자리에 perl 식 [title] 의 값을 넣어 다 온 곡 정보를 찍는 perl 문장
private func sayValue(_ title: String) -> String {
    #"print '{"type":"data","diff":false,"payload":{"title":"', \#(title), '","bundleIdentifier":"app","playing":true,"durationMicros":1000000,"artworkData":"AQID"}}', "\n";"#
}

@Test("어댑터는 띄운 쪽과 같은 프로세스 그룹에서 돈다 — launchd 가 에이전트를 끝낼 때 함께 끝내도록")
func adapterSharesProcessGroup() async throws {
    let seen = try await delivered([sayValue("getpgrp()")]) { $0 != nil }
    #expect(seen.first?.track?.title == String(getpgrp()))
}

@Test("어댑터가 끝나면 곡 정보를 지우고 5초 뒤에 다시 띄운다")
func adapterRelaunches() async throws {
    // 띄울 때마다 파일에 한 줄씩 더해 몇 번째인지 알린다
    let count = #"open(my $f, '>>', "$0.count"); print $f "x\n"; close $f; open($f, '<', "$0.count"); my @n = <$f>; close $f;"#
    let seen = try await delivered([count, sayValue("scalar(@n)"), "exit 0;"]) { $0?.title == "2" }
    #expect(seen.map(\.track?.title) == ["1", nil, "2"])
    let waited = seen[1].at - seen[0].at
    #expect(waited >= .seconds(4.9) && waited < .seconds(6), "\(waited)")
}

@Test("곡을 바꾸는 사이 잠깐 재생 중인 것이 없다고 와도 넘기지 않고, 3초 동안 계속 없을 때만 넘긴다")
func nothingPlayingWaits() async throws {
    // 다음 곡으로 넘길 때 기록한 순서: 곡 A → 없음 → 0.6초 → 곡 B → 없음
    let seen = try await delivered([say("A"), say(nil), pause(0.6), say("B", duration: 200), say(nil)]) { $0 == nil }
    #expect(seen.map(\.track?.title) == ["A", "B", nil])
    let waited = seen[2].at - seen[1].at
    #expect(waited >= .seconds(2.9) && waited < .seconds(4), "\(waited)")
}

@Test("새 곡의 정보가 덜 오면 이전 곡을 두고 기다렸다가, 다 온 정보만 넘긴다")
func newTrackSettles() async throws {
    let seen = try await delivered([
        say("A", duration: 100, elapsed: 95, art: "AQID"),
        // 저절로 넘어갈 때 기록한 순서: 제목만 B 이고 나머지는 A 그대로 → 0.5초 → B 의 정보
        say("B", duration: 100, elapsed: 95, art: "AQID"), pause(0.5), say("B", duration: 200, elapsed: 0, art: "BAUG"),
        // 제목만 있고 길이·그림이 없는 정보 → 0.5초 → C 의 정보
        say("C", duration: nil, elapsed: nil, art: nil), pause(0.5), say("C", duration: 300),
        // 끝내 덜 온 채면 1초 뒤에 그대로 넘긴다
        say("D", art: nil),
    ]) { $0?.title == "D" }

    #expect(seen.map(\.track?.title) == ["A", "B", "C", "D"])
    #expect(seen[1].track?.durationMs == 200_000 && seen[1].track?.artwork == Data([4, 5, 6]))
    #expect(seen[2].track?.durationMs == 300_000)
    let waited = seen[3].at - seen[2].at
    #expect(waited >= .seconds(0.9) && waited < .seconds(1.5), "\(waited)")
}
