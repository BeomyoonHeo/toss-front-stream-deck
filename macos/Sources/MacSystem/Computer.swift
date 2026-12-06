import AppKit
import Deck

/// 키 동작을 이 Mac 에서 실행한다.
@MainActor
public final class Computer {
    public let audio = Audio()
    /// 어댑터가 없으면 nil 이다. 그러면 음악 띠를 보내지 않는다.
    public let nowPlaying: NowPlaying?

    public init(mediaAdapter: URL?) {
        nowPlaying = mediaAdapter.flatMap(NowPlaying.init(directory:))
    }

    /// 앱 이름. 찾지 못하면 nil
    public func appName(bundleId: String) -> String? {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleId)
            .map { FileManager.default.displayName(atPath: $0.path) }
            .map { $0.hasSuffix(".app") ? String($0.dropLast(4)) : $0 }
    }

    public func perform(_ action: Action) {
        switch action {
        case .app(let path):
            // 떠 있으면 앞으로 가져오고, 없으면 연다
            NSWorkspace.shared.openApplication(at: URL(fileURLWithPath: path), configuration: NSWorkspace.OpenConfiguration())
        case .volume: audio.toggleMute()
        case .volumeUp: audio.step(up: true)
        case .volumeDown: audio.step(up: false)
        case .mic: audio.toggleMic()
        // 음악 위젯은 버튼마다 예약된 id 로 누르므로 위젯 id 로는 오지 않는다. 시스템 위젯은 눌러도 보내지 않는다.
        case .media, .system: break
        }
    }

    public func perform(_ command: MediaCommand) {
        nowPlaying?.send(command)
    }
}
