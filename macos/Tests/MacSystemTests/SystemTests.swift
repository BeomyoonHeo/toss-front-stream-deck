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
