import AppKit
import Control
import CryptoKit
import Deck
import MacSystem
import Network
import os
import Session
import Store
import Transport

/// 항상 떠 있는 쪽. 덱과 연결을 유지하고, 누른 키를 실행하고, 상태를 보낸다.
/// 설정 앱의 요청도 여기서 처리한다. 상태의 주인은 이쪽이다.
@MainActor
final class Agent {
    private let store: Store
    private let host: HostIdentity
    private let computer: Computer
    private let browser = DeckBrowser()
    private let paths = NWPathMonitor()
    /// 개발용: mDNS 대신 이 주소로 접속한다 (TFDECK_DECK=127.0.0.1:47801)
    private let fixedDeck: NWEndpoint?
    private var control: ControlServer?

    private var profile: Profile
    private var pairing: PairedDeck?
    private var found: [FoundDeck] = []
    private var load = Load()
    private var readings = Readings()
    private var board = StatusBoard()
    private var icons: [IconSource: String] = [:]
    private var track: NowPlaying.Track?
    /// 지금 곡의 앨범 아트: 받은 이미지, 그것을 줄인 PNG 와 그 해시
    private var art: (source: Data, png: Data, hash: String)?
    private var appNames: [String: String] = [:]
    /// 해시 → PNG. 세션이 다른 스레드에서 꺼내 간다.
    private let assets = OSAllocatedUnfairLock(initialState: [String: Data]())

    /// 연결된 동안만 있다
    private var outbound: AsyncStream<Outbound>.Continuation?
    private var connection: DeckConnection?
    private var connectedDeck: String?
    private let presses: AsyncStream<String>.Continuation
    private let pressStream: AsyncStream<String>

    // 설정 앱에서 시작한 페어링
    private var pairTask: Task<Void, Never>?
    private var pairAnswer: CheckedContinuation<Bool, Never>?
    private var pairingStep: PairingStep?
    private var preparingIdle = false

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

        // launchd 가 띄웠을 때만 설정 앱이 이 이름으로 찾아온다. 같은 팀으로 서명한 설정 앱만 받는다.
        let control = ControlServer(
            listener: NSXPCListener(machServiceName: controlServiceName),
            requirement: sameTeamRequirement(identifier: "dev.tfdeck.mac")
        ) { request in await self.handle(request) }
        control.start()
        self.control = control

        // 에이전트는 프로세스가 끝날 때까지 살아 있으므로 self 를 그대로 잡는다
        computer.audio.watch { Task { @MainActor in self.statusChanged() } }
        if let nowPlaying = computer.nowPlaying {
            nowPlaying.start { track in Task { @MainActor in self.mediaChanged(track) } }
        } else {
            log("곡 정보 어댑터가 없어 음악 위젯에 곡 정보를 보내지 않는다")
        }
        _ = load.cpu()
        Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { _ in
            Task { @MainActor in self.sampleLoad() }
        }

        browser.start { decks in
            Task { @MainActor in
                self.found = decks
                self.publish()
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
            // 설정 앱에서 페어링하는 동안에는 그쪽이 연결을 쓴다
            if let pairing, pairTask == nil {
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

    /// 개발용: 터미널에서 대기 화면을 바꾼다. [source] 가 "off" 면 끈다. 설정 앱에서는 [handle] 로 같은 일을 한다.
    func changeIdle(source: String?, after: Int?) async throws {
        if source == "off" {
            profile.idle = nil
            try store.clearIdle()
        } else {
            var idle = profile.idle ?? IdleSetting(afterS: 300, file: nil)
            if let after { idle.afterS = max(10, after) }
            if let source {
                log("대기 화면 파일을 바꾸는 중: \(source)")
                let (data, kind) = try await IdleMedia.prepare(URL(fileURLWithPath: (source as NSString).expandingTildeInPath))
                idle.file = try store.saveIdle(data, kind: kind)
                log("대기 화면 파일: \(kind.rawValue), \(data.count) 바이트")
            }
            profile.idle = idle
            profile.idleOn = true
        }
        try store.save(profile)
        log(profile.idle.map { "대기 화면: \($0.afterS)초 뒤, \($0.file == nil ? "검은 화면" : "파일")" } ?? "대기 화면: 끔")
    }

    // MARK: - 설정 앱

    private func handle(_ request: ControlRequest) async -> ControlReply {
        switch request {
        case .subscribe:
            publish()
            return .ok
        case .setProfile(let next):
            return setProfile(next)
        case .setIdleFile(let path):
            return await setIdleFile(path)
        case .pair(let deckId):
            return startPairing(deckId)
        case .answerPair(let yes):
            pairAnswer?.resume(returning: yes)
            pairAnswer = nil
            return .ok
        case .cancelPair:
            cancelPairing()
            return .ok
        case .unpair:
            return unpair()
        }
    }

    /// 지금 상태를 설정 앱에 보낸다.
    private func publish() {
        guard let control else { return }
        var seen = Set<String>()
        let decks = found.filter { seen.insert($0.id).inserted }.map {
            NearbyDeck(id: $0.id, name: $0.name, paired: $0.id == pairing?.deviceId)
        }
        let link: Link = if let pairing { connectedDeck.map { .connected(deck: $0) } ?? .searching(deck: pairing.name) } else { .notPaired }
        control.publish(ControlState(
            profile: profile, link: link, decks: decks, readings: readings, media: media(),
            artwork: track?.artwork == nil ? nil : art?.png, pairing: pairingStep, preparingIdle: preparingIdle,
            idlePath: profile.idle?.file.map { store.idleURL(hash: $0.hash).path }
        ))
    }

    /// 설정 앱에서 바꾼 배치를 확인해 저장하고 덱에 보낸다. 대기 화면 파일은 [setIdleFile] 로만 바꾼다.
    private func setProfile(_ requested: Profile) -> ControlReply {
        var next = requested
        if next.idle != nil { next.idle?.file = profile.idle?.file }
        guard next.isValid else { return .failed("배치가 맞지 않아 저장하지 않았어요") }
        do {
            try store.save(next)
            if next.idle?.file == nil, profile.idle?.file != nil { try store.clearIdle() }
        } catch {
            log("설정을 저장하지 못함: \(error)")
            return .failed("설정을 저장하지 못했어요")
        }
        let iconsChanged = next.iconSources != profile.iconSources
        profile = next
        if iconsChanged { drawIcons() }
        outbound?.yield(.content(freshContent()))
        publish()
        return .ok
    }

    /// 사진·GIF·동영상을 덱에 맞게 바꿔 대기 화면 파일로 두고 대기 화면을 켠다. nil 이면 파일을 뺀다.
    private func setIdleFile(_ path: String?) async -> ControlReply {
        guard !preparingIdle else { return .failed("앞의 파일을 바꾸는 중이에요") }
        preparingIdle = true
        publish()
        defer {
            preparingIdle = false
            publish()
        }
        var idle = profile.idle ?? IdleSetting(afterS: 300, file: nil)
        do {
            if let path {
                log("대기 화면 파일을 바꾸는 중")
                let (data, kind) = try await IdleMedia.prepare(URL(fileURLWithPath: path))
                idle.file = try store.saveIdle(data, kind: kind)
                log("대기 화면 파일: \(kind.rawValue), \(data.count) 바이트")
            } else {
                idle.file = nil
                try store.clearIdle()
            }
            var next = profile
            next.idle = idle
            next.idleOn = true
            try store.save(next)
            profile = next
        } catch let failure as IdleMedia.Failure {
            let message = switch failure {
            case .unsupported: "사진, GIF, 동영상만 쓸 수 있어요"
            case .unreadable: "파일을 읽지 못했어요"
            case .tooLarge: "덱에 맞게 바꿔도 64MB가 넘어요. 더 짧은 동영상을 골라 주세요"
            }
            return .failed(message)
        } catch {
            log("대기 화면 파일을 저장하지 못함: \(error)")
            return .failed("파일을 저장하지 못했어요")
        }
        outbound?.yield(.content(freshContent()))
        return .ok
    }

    private func startPairing(_ deckId: String) -> ControlReply {
        guard pairTask == nil else { return .failed("이미 페어링하는 중이에요") }
        guard let deck = found.first(where: { $0.id == deckId }) else { return .failed("덱을 찾지 못했어요. 덱이 같은 Wi-Fi에 있는지 확인해 주세요") }
        pairingStep = .connecting(deck: deck.name)
        publish()
        // 지금 연결은 끊는다. 다른 덱과 페어링하면 이전 덱은 잊는다.
        connection?.close()
        pairTask = Task { await pair(with: deck) }
        return .ok
    }

    private func pair(with deck: FoundDeck) async {
        let connection = DeckConnection(endpoint: deck.endpoint)
        defer {
            connection.close()
            pairTask = nil
            kick()
        }
        do {
            try await connection.open()
            let session = DeckSession(connection: connection, host: host)
            let greeting = try await session.greet()
            let key = try await session.pair(greeting) { code in await self.ask(code) }
            let paired = PairedDeck(deviceId: greeting.device.deviceId, name: deck.name, key: key)
            try store.save(paired)
            pairing = paired
            pairingStep = nil
            log("페어링됨: \(deck.name)")
            self.connection = connection
            try await run(session, greeting, forceLayout: true, name: deck.name)
        } catch is CancellationError {
            pairingStep = nil
        } catch {
            if pairingStep != nil { pairingStep = .failed(pairingMessage(error)) }
            log("페어링 끝: \(error)")
        }
        publish()
    }

    /// 코드를 설정 앱에 보여 주고 사람의 답을 기다린다. 덱에서 먼저 거절하면 취소된다.
    private func ask(_ code: String) async -> Bool {
        pairingStep = .code(code)
        publish()
        let yes = await withTaskCancellationHandler {
            await withCheckedContinuation { pairAnswer = $0 }
        } onCancel: {
            Task { @MainActor in
                self.pairAnswer?.resume(returning: false)
                self.pairAnswer = nil
            }
        }
        if yes {
            pairingStep = .waitingDeck
            publish()
        }
        return yes
    }

    private func cancelPairing() {
        pairAnswer?.resume(returning: false)
        pairAnswer = nil
        pairingStep = nil
        pairTask?.cancel()
        publish()
    }

    private func pairingMessage(_ error: any Error) -> String {
        switch error as? SessionError {
        case .pairingRejected: "덱에서 거절했거나 시간이 지났어요"
        case .pairingCancelled: "숫자가 다르다고 해서 그만뒀어요"
        case .unsupportedProtocol: "덱 앱과 Mac 프로그램의 버전이 달라요. 둘 다 새로 설치해 주세요"
        default: "덱과 연결하지 못했어요"
        }
    }

    private func unpair() -> ControlReply {
        do {
            try store.save(nil as PairedDeck?)
        } catch {
            return .failed("페어링 정보를 지우지 못했어요")
        }
        pairing = nil
        connection?.close()
        publish()
        log("페어링을 지움")
        return .ok
    }

    // MARK: - 덱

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
        let content = freshContent()
        let (stream, continuation) = AsyncStream.makeStream(of: Outbound.self)
        outbound = continuation
        connectedDeck = name
        publish()
        defer {
            outbound = nil
            connectedDeck = nil
            continuation.finish()
            publish()
        }
        log("연결됨: \(name)")
        let assets = assets
        let presses = presses
        let store = store
        try await session.run(
            greeting, forceLayout: forceLayout, content: content, outbound: stream,
            handlers: Handlers(
                asset: { hash in assets.withLock { $0[hash] } },
                chunk: { hash, offset, length in store.idleChunk(hash: hash, offset: offset, length: length) },
                pressed: { presses.yield($0) },
                editing: { active in log(active ? "덱에서 편집을 시작함" : "덱에서 편집을 마침") },
                edited: { pages in Task { @MainActor in self.applyEdit(pages) } }
            )
        )
    }

    /// layout 과 그 뒤에 보낼 상태 전부. 덱은 layout 을 받으면 상태를 버리므로 처음부터 다시 센다.
    private func freshContent() -> Content {
        board.reset()
        readings = currentReadings()
        return Content(
            layout: profile.layout { [icons] in icons[$0] },
            updates: board.updates(for: profile, readings: readings),
            media: media()
        )
    }

    /// 덱에서 편집한 배치를 확인해 저장하고, 새 layout 과 상태로 답한다.
    private func applyEdit(_ pages: [[Placement]]) {
        guard let next = profile.applying(pages) else {
            log("덱의 편집을 받지 않음: 배치가 규격에 맞지 않다")
            outbound?.yield(.edited(nil))
            return
        }
        do {
            try store.save(next)
        } catch {
            log("덱의 편집을 저장하지 못함: \(error)")
            outbound?.yield(.edited(nil))
            return
        }
        profile = next
        outbound?.yield(.edited(freshContent()))
        publish()
        log("덱의 편집을 저장함")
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

    /// 지금 값을 읽어 설정 앱에 알리고, 덱에는 바뀐 상태만 보낸다.
    private func statusChanged() {
        let audio = computer.audio.read()
        readings.volume = audio.volume
        readings.muted = audio.muted
        readings.micOn = audio.micOn
        if let outbound {
            for update in board.updates(for: profile, readings: readings) { outbound.yield(.update(update)) }
        }
        publish()
    }

    private func mediaChanged(_ track: NowPlaying.Track?) {
        self.track = track
        if let artwork = track?.artwork, artwork != art?.source {
            drawArt(artwork)
        }
        outbound?.yield(.media(media()))
        publish()
    }

    /// 덱의 음악 위젯에 보낼 곡 정보. 위치는 보내는 순간의 값이다.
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
        art = (artwork, png, hash)
        assets.withLock {
            if let previous, !iconHashes.contains(previous) { $0[previous] = nil }
            $0[hash] = png
        }
    }

    private func currentReadings() -> Readings {
        let audio = computer.audio.read()
        return Readings(volume: audio.volume, muted: audio.muted, micOn: audio.micOn, cpu: readings.cpu, memory: Load.memory())
    }

    /// 키 아이콘을 모두 다시 그린다. 앨범 아트는 남긴다.
    private func drawIcons() {
        icons = [:]
        var drawn: [String: Data] = [:]
        for source in profile.iconSources {
            guard let png = Icons.png(source) else { continue }
            let hash = SHA256.hash(data: png).map { String(format: "%02x", $0) }.joined()
            icons[source] = hash
            drawn[hash] = png
        }
        if let art { drawn[art.hash] = art.png }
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
