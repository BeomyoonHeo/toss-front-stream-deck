import Deck
import Foundation

/// 지금 재생 중인 곡과 재생 조작.
/// macOS 15.4 부터 일반 프로그램은 MediaRemote 를 쓸 수 없어서 mediaremote-adapter 를 거친다.
/// 시스템의 /usr/bin/perl 은 아직 쓸 수 있다는 점을 이용한 우회다 (macOS 27.2 에서 확인).
public final class NowPlaying: @unchecked Sendable {
    public struct Track: Equatable, Sendable {
        /// 소리를 내는 앱. 도우미 프로세스가 내면 그 부모 앱이다.
        public var bundleId: String
        public var title: String
        public var artist: String?
        public var playing: Bool
        public var durationMs: Int?
        /// [at] 시각의 재생 위치
        public var elapsedMs: Int?
        public var at: Date?
        public var rate: Double
        public var artwork: Data?

        /// 지금 재생 위치. 재생 중이면 [at] 뒤로 흐른 시간만큼 더한다.
        public func positionMs(now: Date = .now) -> Int? {
            guard let elapsedMs else { return nil }
            var position = Double(elapsedMs)
            if playing, let at { position += now.timeIntervalSince(at) * 1000 * rate }
            if let durationMs { position = min(position, Double(durationMs)) }
            return max(0, Int(position))
        }
    }

    private let script: URL
    private let framework: URL
    // 아래 상태는 queue 에서만 만진다
    private let queue = DispatchQueue(label: "dev.tfdeck.system.nowplaying")
    /// 띄운 어댑터의 출력과, 어댑터가 끝나는 것을 지켜보는 것. 다음에 띄울 때까지 잡아 둔다.
    private var adapter: (output: FileHandle, exit: DispatchSourceProcess)?
    private var buffer = Data()
    private var changed: (@Sendable (Track?) -> Void)?
    /// 마지막으로 전한 곡
    private var shown: Track?
    /// 바로 전하지 않고 기다리는 소식. 시한이 되면 그대로 전한다.
    private var pending: (track: Track?, timer: DispatchWorkItem)?

    /// [directory] 에는 `mediaremote-adapter.pl` 과 `MediaRemoteAdapter.framework` 가 있다.
    public init?(directory: URL) {
        script = directory.appending(path: "mediaremote-adapter.pl")
        framework = directory.appending(path: "MediaRemoteAdapter.framework")
        guard FileManager.default.fileExists(atPath: script.path), FileManager.default.fileExists(atPath: framework.path) else { return nil }
    }

    /// 곡이 바뀌거나 재생·멈춤·탐색할 때마다 부른다. 재생 중인 것이 없으면 nil 이다. 어댑터가 죽으면 다시 띄운다.
    public func start(_ changed: @escaping @Sendable (Track?) -> Void) {
        queue.async { [self] in
            self.changed = changed
            launch()
        }
    }

    public func send(_ command: MediaCommand) {
        // MediaRemote 의 명령 번호
        let id = switch command {
        case .toggle: 2
        case .next: 4
        case .previous: 5
        }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
        process.arguments = [script.path, framework.path, "send", String(id)]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try? process.run()
    }

    /// stream 이 내보내는 한 줄. 재생 중인 것이 없으면 .some(nil), 읽을 수 없으면 nil 이다.
    static func parse(_ line: Data) -> Track?? {
        guard let object = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any],
              let payload = object["payload"] as? [String: Any]
        else { return nil }
        guard let title = payload["title"] as? String, let app = payload["bundleIdentifier"] as? String else { return .some(nil) }
        let micros = { (key: String) in (payload[key] as? NSNumber).map { $0.doubleValue } }
        return Track(
            bundleId: payload["parentApplicationBundleIdentifier"] as? String ?? app,
            title: title,
            artist: payload["artist"] as? String,
            playing: payload["playing"] as? Bool ?? false,
            durationMs: micros("durationMicros").map { Int($0 / 1000) },
            elapsedMs: micros("elapsedTimeMicros").map { Int($0 / 1000) },
            at: micros("timestampEpochMicros").map { Date(timeIntervalSince1970: $0 / 1_000_000) },
            rate: (payload["playbackRate"] as? NSNumber)?.doubleValue ?? 1,
            artwork: (payload["artworkData"] as? String).flatMap { Data(base64Encoded: $0) }
        )
    }

    // MARK: queue 에서만 부른다

    private func launch() {
        let output = Pipe()
        // 매번 전체 상태를 받는다. 짧은 사이에 여러 번 바뀌면 한 번으로 모은다.
        let pid = Self.spawn([script.path, framework.path, "stream", "--no-diff", "--micros", "--debounce=200"], output: output.fileHandleForWriting.fileDescriptor)
        // 쓰는 쪽은 어댑터만 갖고 있어야 어댑터가 끝날 때 읽는 쪽이 끝에 닿는다
        try? output.fileHandleForWriting.close()
        guard let pid else {
            show(nil)
            return
        }
        // 에이전트가 끝날 때까지 살아 있으므로 self 를 그대로 잡는다
        output.fileHandleForReading.readabilityHandler = { [self] handle in
            let data = handle.availableData
            // 끝에 닿으면 빈 값이 계속 오므로 그만 읽는다
            if data.isEmpty { handle.readabilityHandler = nil }
            queue.async { self.received(data) }
        }
        let exit = DispatchSource.makeProcessSource(identifier: pid, eventMask: .exit, queue: queue)
        exit.setEventHandler { [self] in
            adapter?.exit.cancel()
            waitpid(pid, nil, 0)
            // 어댑터가 죽으면 곡 정보를 지우고 잠시 뒤에 다시 띄운다
            queue.asyncAfter(deadline: .now() + 5) {
                self.pending?.timer.cancel()
                self.pending = nil
                self.show(nil)
                self.buffer = Data()
                self.launch()
            }
        }
        adapter = (output.fileHandleForReading, exit)
        exit.resume()
    }

    /// /usr/bin/perl 을 띄워 표준 출력을 [output] 으로 보내고 pid 를 돌려준다.
    /// Process 는 자식을 새 프로세스 그룹에 두어, 에이전트가 강제로 끝나면 어댑터가 주인 없이 남는다.
    /// 에이전트와 같은 그룹에 두면 에이전트가 어떻게 끝나든 launchd 가 그룹을 함께 끝낸다.
    private static func spawn(_ arguments: [String], output: Int32) -> pid_t? {
        var actions: posix_spawn_file_actions_t?
        posix_spawn_file_actions_init(&actions)
        defer { posix_spawn_file_actions_destroy(&actions) }
        posix_spawn_file_actions_addopen(&actions, 0, "/dev/null", O_RDONLY, 0)
        posix_spawn_file_actions_adddup2(&actions, output, 1)
        posix_spawn_file_actions_addopen(&actions, 2, "/dev/null", O_WRONLY, 0)

        var attributes: posix_spawnattr_t?
        posix_spawnattr_init(&attributes)
        defer { posix_spawnattr_destroy(&attributes) }
        // Process 처럼 위의 세 파일만 넘기고, 신호 처리와 막힌 신호는 기본으로 돌린다
        var all = sigset_t(), none = sigset_t()
        sigfillset(&all)
        sigemptyset(&none)
        posix_spawnattr_setsigdefault(&attributes, &all)
        posix_spawnattr_setsigmask(&attributes, &none)
        posix_spawnattr_setflags(&attributes, Int16(POSIX_SPAWN_CLOEXEC_DEFAULT | POSIX_SPAWN_SETSIGDEF | POSIX_SPAWN_SETSIGMASK))

        let argv = (["/usr/bin/perl"] + arguments).map { strdup($0) } + [nil]
        defer { argv.forEach { free($0) } }
        var pid: pid_t = 0
        guard posix_spawn(&pid, "/usr/bin/perl", &actions, &attributes, argv, environ) == 0 else { return nil }
        return pid
    }

    private func received(_ data: Data) {
        buffer.append(data)
        while let end = buffer.firstIndex(of: UInt8(ascii: "\n")) {
            let line = buffer[buffer.startIndex..<end]
            buffer = Data(buffer[(end + 1)...])
            if let track = Self.parse(Data(line)) { deliver(track) }
        }
    }

    /// 곡이 바뀌는 사이 macOS 가 보내는 덜 된 정보는 바로 전하지 않는다. 덱의 음악 위젯이 비거나 이전 곡의 그림을 보이지 않게 하려는 것이다.
    /// - 다음 곡으로 넘기면 새 곡을 알리기 전에 0.6초쯤 재생 중인 것이 없다고 한다. 없다는 소식은 3초 동안 다른 곡이 오지 않을 때만 전한다.
    /// - 새 곡의 첫 정보는 제목만 새 곡이고 길이·위치·앨범 그림은 이전 곡 그대로이거나, 길이·그림이 아예 없기도 하다.
    ///   0.5초쯤 뒤에 나머지가 오므로 1초까지 기다린다. 그동안 덱에는 이전 곡이 남는다.
    private func deliver(_ track: Track?) {
        if let track, !Self.unsettled(track, after: shown) {
            pending?.timer.cancel()
            pending = nil
            show(track)
            return
        }
        // 같은 것을 기다리는 중이면 시한은 그대로 두고 전할 값만 바꾼다
        if let waiting = pending, (waiting.track == nil) == (track == nil) {
            pending = (track, waiting.timer)
            return
        }
        pending?.timer.cancel()
        let timer = DispatchWorkItem { [self] in
            let track = pending?.track ?? nil
            pending = nil
            show(track)
        }
        pending = (track, timer)
        queue.asyncAfter(deadline: .now() + (track == nil ? 3 : 1), execute: timer)
    }

    /// 새 곡인데 정보가 덜 온 것: 길이나 앨범 그림이 없거나, 길이·위치·그림이 [shown] 과 같다.
    /// 그림이 없는 앱의 곡은 늘 덜 온 것으로 보여 1초 늦게 전해진다.
    static func unsettled(_ track: Track, after shown: Track?) -> Bool {
        guard track.title != shown?.title else { return false }
        if track.durationMs == nil || track.artwork == nil { return true }
        guard let shown else { return false }
        return track.durationMs == shown.durationMs && track.elapsedMs == shown.elapsedMs && track.artwork == shown.artwork
    }

    private func show(_ track: Track?) {
        shown = track
        changed?(track)
    }
}
