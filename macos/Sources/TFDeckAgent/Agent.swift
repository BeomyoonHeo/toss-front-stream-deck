import AppKit
import CryptoKit
import Deck
import MacSystem
import Network
import os
import Session
import Store
import Transport

/// 항상 떠 있는 쪽. 덱과 연결을 유지하고, 누른 키를 실행하고, 상태를 보낸다.
@MainActor
final class Agent {
    private let store: Store
    private let host: HostIdentity
    private let computer: Computer
    private let browser = DeckBrowser()
    private let paths = NWPathMonitor()
    /// 개발용: mDNS 대신 이 주소로 접속한다 (TFDECK_DECK=127.0.0.1:47801)
    private let fixedDeck: NWEndpoint?

    private var profile: Profile
    private var pairing: PairedDeck?
    private var found: [FoundDeck] = []
    private var load = Load()
    private var readings = Readings()
    private var board = StatusBoard()
    private var icons: [IconSource: String] = [:]
    private var track: NowPlaying.Track?
    /// 지금 곡의 앨범 아트: 받은 이미지와 그것을 줄인 PNG 의 해시
    private var art: (source: Data, hash: String)?
    private var appNames: [String: String] = [:]
    /// 해시 → PNG. 세션이 다른 스레드에서 꺼내 간다.
    private let assets = OSAllocatedUnfairLock(initialState: [String: Data]())

    /// 연결된 동안만 있다
    private var outbound: AsyncStream<Outbound>.Continuation?
    private var connection: DeckConnection?
    private let presses: AsyncStream<String>.Continuation
    private let pressStream: AsyncStream<String>

    // 다시 접속하기까지 기다리는 것을 깨운다
    private var waiter: (id: Int, continuation: CheckedContinuation<Void, Never>)?
    private var waits = 0
    private var kicked = false

    init(store: Store, fixedDeck: NWEndpoint?, mediaAdapter: URL?) throws {
        self.store = store
        self.fixedDeck = fixedDeck
        computer = Computer(mediaAdapter: mediaAdapter)
        host = HostIdentity(id: try store.hostId(), name: Host.current().localizedName ?? "Mac")
        if let saved = try store.profile() {
            profile = saved
        } else {
            profile = .starter
            try store.save(profile)
        }
        pairing = try store.pairing()
        (pressStream, presses) = AsyncStream.makeStream(of: String.self)
    }

    func start() {
        drawIcons()
        Task { for await id in pressStream { press(id) } }

        // 에이전트는 프로세스가 끝날 때까지 살아 있으므로 self 를 그대로 잡는다
        computer.audio.watch { Task { @MainActor in self.statusChanged() } }
        if let nowPlaying = computer.nowPlaying {
            nowPlaying.start { track in Task { @MainActor in self.mediaChanged(track) } }
        } else {
            log("곡 정보 어댑터가 없어 음악 띠를 보내지 않는다")
        }
        _ = load.cpu()
        Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { _ in
            Task { @MainActor in self.sampleLoad() }
        }

        browser.start { decks in
            Task { @MainActor in
                self.found = decks
                self.kick()
            }
        }
        paths.pathUpdateHandler = { path in
            guard path.status == .satisfied else { return }
            Task { @MainActor in self.kick() }
        }
        paths.start(queue: DispatchQueue(label: "dev.tfdeck.agent.paths"))
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in
                // 잠든 사이에 끊긴 연결은 15초를 기다리지 않고 바로 버린다
                log("깨어남")
                self.connection?.close()
                self.kick()
            }
        }
    }

    /// 페어링된 덱에 접속하고, 끊기면 다시 접속한다. 끝나지 않는다.
    func keepConnected() async {
        var delay = Duration.seconds(1)
        while true {
            if let pairing {
                for endpoint in endpoints(for: pairing) {
                    do {
                        try await connect(endpoint, pairing)
                        delay = .seconds(1)
                    } catch {
                        log("연결 끝: \(endpoint) \(error)")
                    }
                }
            }
            await pause(delay)
            delay = min(delay * 2, .seconds(10))
        }
    }

    /// 개발용: 터미널에서 코드 페어링을 하고 그 연결로 이어 간다.
    func pairFromTerminal() async throws {
        log("덱을 찾는 중")
        var candidates: [(name: String, endpoint: NWEndpoint)] = []
        while candidates.isEmpty {
            candidates = fixedDeck.map { [("지정한 주소", $0)] } ?? found.map { ($0.name, $0.endpoint) }
            if candidates.isEmpty { await pause(.seconds(1)) }
        }
        for (i, deck) in candidates.enumerated() { print("[\(i)] \(deck.name)") }
        let choice = candidates.count == 1 ? 0 : (await readLine(prompt: "번호: ")).flatMap(Int.init) ?? 0
        let target = candidates[choice]

        let connection = DeckConnection(endpoint: target.endpoint)
        defer { connection.close() }
        try await connection.open()
        let session = DeckSession(connection: connection, host: host)
        let greeting = try await session.greet()
        let key = try await session.pair(greeting) { code in
            let answer = await readLine(prompt: "덱 화면의 숫자가 \(code) 이면 y: ")
            return answer?.lowercased() == "y"
        }
        let paired = PairedDeck(deviceId: greeting.device.deviceId, name: target.name, key: key)
        try store.save(paired)
        pairing = paired
        log("페어링됨: \(target.name)")
        self.connection = connection
        try await run(session, greeting, forceLayout: true, name: target.name)
    }

    // MARK: -

    private func endpoints(for pairing: PairedDeck) -> [NWEndpoint] {
        if let fixedDeck { return [fixedDeck] }
        return found.filter { $0.id == pairing.deviceId }.map(\.endpoint)
    }

    private func connect(_ endpoint: NWEndpoint, _ pairing: PairedDeck) async throws {
        let connection = DeckConnection(endpoint: endpoint)
        self.connection = connection
        defer { connection.close() }
        try await connection.open()
        let session = DeckSession(connection: connection, host: host)
        let greeting = try await session.greet()
        guard greeting.device.deviceId == pairing.deviceId else {
            throw SessionError.badMessage("다른 덱이다: \(greeting.device.deviceId)")
        }
        try await session.authenticate(greeting, key: pairing.key)
        try await run(session, greeting, forceLayout: false, name: pairing.name)
    }

    private func run(_ session: DeckSession, _ greeting: Greeting, forceLayout: Bool, name: String) async throws {
        board.reset()
        readings = currentReadings()
        let content = Content(
            layout: profile.layout { [icons] in icons[$0] },
            updates: board.updates(for: profile, readings: readings),
            media: media()
        )
        let (stream, continuation) = AsyncStream.makeStream(of: Outbound.self)
        outbound = continuation
        defer {
            outbound = nil
            continuation.finish()
        }
        log("연결됨: \(name)")
        let assets = assets
        let presses = presses
        try await session.run(
            greeting, forceLayout: forceLayout, content: content, outbound: stream,
            assets: { hash in assets.withLock { $0[hash] } },
            pressed: { presses.yield($0) }
        )
    }

    private func press(_ id: String) {
        switch profile.command(for: id) {
        case .action(let action):
            computer.perform(action)
            statusChanged()
        case .media(let command):
            computer.perform(command)
        case nil:
            log("모르는 키: \(id)")
        }
    }

    private func sampleLoad() {
        readings.cpu = load.cpu()
        readings.memory = Load.memory()
        statusChanged()
    }

    /// 바뀐 상태만 덱에 보낸다. 연결되지 않았으면 기억하지도 않는다.
    private func statusChanged() {
        guard let outbound else { return }
        let audio = computer.audio.read()
        readings.volume = audio.volume
        readings.muted = audio.muted
        readings.micOn = audio.micOn
        for update in board.updates(for: profile, readings: readings) { outbound.yield(.update(update)) }
    }

    private func mediaChanged(_ track: NowPlaying.Track?) {
        self.track = track
        if let artwork = track?.artwork, artwork != art?.source {
            drawArt(artwork)
        }
        outbound?.yield(.media(media()))
    }

    /// 덱에 보낼 음악 띠. 위치는 보내는 순간의 값이다.
    private func media() -> MediaInfo? {
        guard let track else { return nil }
        return MediaInfo(
            app: appName(track.bundleId),
            title: track.title,
            artist: track.artist,
            art: track.artwork == nil ? nil : art?.hash,
            playing: track.playing,
            positionMs: track.positionMs(),
            durationMs: track.durationMs
        )
    }

    private func appName(_ bundleId: String) -> String? {
        if let known = appNames[bundleId] { return known }
        let name = computer.appName(bundleId: bundleId)
        appNames[bundleId] = name
        return name
    }

    /// 앨범 아트를 줄여 asset 으로 둔다. 이전 곡의 것은 지운다.
    private func drawArt(_ artwork: Data) {
        guard let png = Icons.png(image: artwork) else { return }
        let hash = SHA256.hash(data: png).map { String(format: "%02x", $0) }.joined()
        let previous = art?.hash
        let iconHashes = Set(icons.values)
        art = (artwork, hash)
        assets.withLock {
            if let previous, !iconHashes.contains(previous) { $0[previous] = nil }
            $0[hash] = png
        }
    }

    private func currentReadings() -> Readings {
        let audio = computer.audio.read()
        return Readings(volume: audio.volume, muted: audio.muted, micOn: audio.micOn, cpu: readings.cpu, memory: Load.memory())
    }

    private func drawIcons() {
        icons = [:]
        var drawn: [String: Data] = [:]
        for source in profile.iconSources {
            guard let png = Icons.png(source) else { continue }
            let hash = SHA256.hash(data: png).map { String(format: "%02x", $0) }.joined()
            icons[source] = hash
            drawn[hash] = png
        }
        let finished = drawn
        assets.withLock { $0 = finished }
    }

    private func kick() {
        kicked = true
        if let waiting = waiter {
            waiter = nil
            waiting.continuation.resume()
        }
    }

    /// [duration] 동안, 또는 덱 목록·네트워크가 바뀌거나 깨어날 때까지 기다린다.
    private func pause(_ duration: Duration) async {
        if kicked {
            kicked = false
            return
        }
        waits += 1
        let id = waits
        await withCheckedContinuation { continuation in
            waiter = (id, continuation)
            Task {
                try? await Task.sleep(for: duration)
                guard let waiting = waiter, waiting.id == id else { return }
                waiter = nil
                waiting.continuation.resume()
            }
        }
        kicked = false
    }
}

/// 표준 입력 한 줄. 기다리는 동안 메인 스레드를 막지 않는다.
private func readLine(prompt: String) async -> String? {
    print(prompt, terminator: "")
    fflush(stdout)
    return await Task.detached { Swift.readLine() }.value
}
