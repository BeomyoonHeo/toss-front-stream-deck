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
    /// 켤 때의 앱 버전. 에이전트는 TFDeck.app 안에서 돌므로 Bundle.main 이 앱이다. 앱으로 묶지 않고 띄웠으면 nil
    private static let version = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String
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
    private var settings: ConnectionSettings
    private var found: [FoundDeck] = []
    /// 설정 앱에서 주소로 확인한 덱. 같은 Wi-Fi 에서 찾지 못해도 페어링할 수 있게 목록에 넣는다.
    private var probed: FoundDeck?
    private let monitor = SystemMonitor()
    /// 화면이 바뀐 횟수를 센다. 시스템 위젯이 있고 덱이 연결된 동안만 있다.
    private var frames: FrameCounter?
    /// 이번 실행에서 화면 기록이 되는 것을 봤다 (미러링 목록을 읽었다)
    private var screenRecording = false
    private var readings = Readings()
    private var board = StatusBoard()
    private var icons: [IconSource: String] = [:]
    private var track: NowPlaying.Track?
    /// 지금 곡의 앨범 아트: 받은 이미지, 그것을 줄인 PNG 와 그 해시
    private var art: (source: Data, png: Data, hash: String)?
    private var appNames: [String: String] = [:]
    /// 해시 → PNG. 세션이 다른 스레드에서 꺼내 간다.
    private let assets = OSAllocatedUnfairLock(initialState: [String: Data]())
    /// 미러링 목록의 앱 아이콘. 해시 → PNG 와 앱 위치 → 해시. 키 아이콘을 다시 그려도 남긴다.
    private let mirrorIcons = OSAllocatedUnfairLock(initialState: [String: Data]())
    private var mirrorIconHashes: [String: String] = [:]
    /// 지금 덱에 보내는 미러링. 연결된 동안만 있다.
    private var mirror: (stream: Int, capture: ScreenMirror)?
    /// 화면 기록 권한을 이번 실행에서 이미 물었다. macOS 는 처음 한 번만 묻는 창을 띄운다.
    private var askedScreenRecording = false
    /// Mac 화면이 켜져 있다. 덱에 연결 직후와 바뀔 때 알린다.
    private var screenOn = true
    /// Mac 이 잠들거나 꺼지려 한다. 깨어날 때까지는 화면이 아직 켜져 보여도 덱 화면을 켜지 않는다.
    private var goingDown = false

    /// 연결된 동안만 있다
    private var outbound: AsyncStream<Outbound>.Continuation?
    private var connection: DeckConnection?
    private var connectedDeck: String?
    /// 지금 또는 마지막 연결
    private var info: ConnectionInfo?
    /// 이쪽에서 연결을 끊었다. 부른 쪽이 까닭을 기록했으므로 끊김을 따로 남기지 않는다.
    private var closedHere = false
    private var events: [LinkEvent] = []
    private var network: String?
    private var localNetwork: Bool?
    /// 끊긴 뒤 알림을 보내기까지 기다린다
    private var dropAlert: Task<Void, Never>?
    private let startedAt = ContinuousClock.now
    private let presses: AsyncStream<String>.Continuation
    private let pressStream: AsyncStream<String>

    // 설정 앱에서 시작한 페어링
    private var pairTask: Task<Void, Never>?
    private var pairAnswer: CheckedContinuation<Bool, Never>?
    private var pairingStep: PairingStep?
    private var preparingIdle = false

    /// 설치 파일에 든 덱 앱. 넣지 않고 만들었으면 nil
    private let deckApp = BundledDeckApp.load()
    /// 연결된 덱에 보낼 수 있는 덱 앱 업데이트. 설치하는 중이면 덱 앱이 다시 시작돼 끊긴 동안에도 남긴다.
    private var deckUpdate: DeckUpdate?
    /// 덱 앱을 보낸 뒤 덱이 받기 시작하는지 지켜본다
    private var updateWatch: Task<Void, Never>?
    /// 개발용: 연결되면 덱 앱 업데이트를 누른 것처럼 보낸다
    var updateDeckOnConnect = false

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
        settings = try store.connectionSettings()
        (pressStream, presses) = AsyncStream.makeStream(of: String.self)
    }

    func start() {
        note(.note, "백그라운드 시작")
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
        Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { _ in
            Task { @MainActor in self.statusChanged() }
        }
        Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { _ in
            Task { @MainActor in await self.sampleSystem() }
        }

        browser.start { decks in
            Task { @MainActor in
                self.found = decks
                self.publish()
                self.kick()
            }
        } onAllowed: { allowed in
            Task { @MainActor in
                if allowed != self.localNetwork, !allowed { self.note(.dropped, "로컬 네트워크 권한이 꺼져 있음", "같은 Wi-Fi에서 덱을 찾지 못함") }
                self.localNetwork = allowed
                self.publish()
            }
        }
        paths.pathUpdateHandler = { path in
            let up = path.status == .satisfied
            let network = describe(path)
            Task { @MainActor in
                self.network = network
                self.publish()
                if up { self.kick() }
            }
        }
        paths.start(queue: DispatchQueue(label: "dev.tfdeck.agent.paths"))
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in
                // 잠든 사이에 끊긴 연결은 15초를 기다리지 않고 바로 버린다
                self.note(.note, "Mac 깨어남", "이전 연결을 버리고 바로 다시 찾음")
                self.goingDown = false
                self.closeConnection()
                self.kick()
            }
        }
        // Mac 화면이 꺼지거나 잠들거나 꺼지면 덱 화면도 끈다.
        // 화면 알림(screensDidSleepNotification)은 이 프로세스에 오지 않아서 화면 상태를 1초마다 본다.
        screenOn = currentScreen()
        Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { _ in
            Task { @MainActor in self.checkScreen() }
        }
        for name in [NSWorkspace.willSleepNotification, NSWorkspace.willPowerOffNotification] {
            NSWorkspace.shared.notificationCenter.addObserver(forName: name, object: nil, queue: .main) { _ in
                Task { @MainActor in
                    self.goingDown = true
                    self.checkScreen()
                }
            }
        }
    }

    /// 페어링된 덱에 접속하고, 끊기면 다시 접속한다. 끝나지 않는다.
    func keepConnected() async {
        var delay = Duration.seconds(1)
        while true {
            // 설정 앱에서 페어링하는 동안에는 그쪽이 연결을 쓴다
            if let pairing, pairTask == nil {
                let targets = endpoints(for: pairing)
                // 켜진 직후에는 mDNS 결과가 아직 오지 않았을 뿐이다
                if targets.isEmpty, .now - startedAt > .seconds(5) { note(.searching, "다시 찾는 중", "같은 Wi-Fi에서 이 덱이 보이지 않음") }
                for endpoint in targets {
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
        let paired = PairedDeck(deviceId: greeting.device.deviceId, name: target.name, key: key, pairedAt: Date())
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
        case .reconnect:
            if connectedDeck != nil {
                note(.note, "다시 연결", "설정 앱에서 다시 연결을 누름")
                closeConnection()
            }
            kick()
            return .ok
        case .renameDeck(let name):
            return rename(name)
        case .setConnection(let next):
            return setConnection(next)
        case .probe(let address):
            return await probe(address)
        case .updateDeckApp:
            return sendDeckApp()
        }
    }

    /// 지금 상태를 설정 앱에 보낸다.
    private func publish() {
        guard let control else { return }
        var seen = Set<String>()
        let decks = (found + [probed].compactMap { $0 }).filter { seen.insert($0.id).inserted }.map {
            NearbyDeck(id: $0.id, name: $0.name, paired: $0.id == pairing?.deviceId)
        }
        let link: Link = if let pairing { connectedDeck.map { .connected(deck: $0) } ?? .searching(deck: pairing.name) } else { .notPaired }
        control.publish(ControlState(
            profile: profile, link: link, decks: decks, readings: readings, media: media(),
            artwork: track?.artwork == nil ? nil : art?.png, pairing: pairingStep, preparingIdle: preparingIdle,
            idlePath: profile.idle?.file.map { store.idleURL(hash: $0.hash).path },
            settings: settings, connection: info, pairedAt: pairing?.pairedAt, events: events, network: network, localNetwork: localNetwork,
            agentVersion: Self.version, bundledDeckApp: deckApp?.app.version, deckUpdate: deckUpdate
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
        guard let deck = (found + [probed].compactMap { $0 }).first(where: { $0.id == deckId }) else { return .failed("덱을 찾지 못했어요. 덱이 같은 Wi-Fi에 있는지 확인해 주세요") }
        pairingStep = .connecting(deck: deck.name)
        publish()
        // 지금 연결은 끊는다. 다른 덱과 페어링하면 이전 덱은 잊는다.
        note(.note, "페어링 시작", deck.name)
        closeConnection()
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
            let paired = PairedDeck(deviceId: greeting.device.deviceId, name: deck.name, key: key, pairedAt: Date())
            try store.save(paired)
            pairing = paired
            pairingStep = nil
            info = nil
            note(.note, "페어링함", deck.name)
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
        case .unsupportedProtocol: versionMismatch
        default: "덱과 연결하지 못했어요"
        }
    }

    private func unpair() -> ControlReply {
        do {
            try store.save(nil as PairedDeck?)
        } catch {
            return .failed("페어링 정보를 지우지 못했어요")
        }
        note(.note, "연결 해제", pairing?.name ?? "")
        pairing = nil
        info = nil
        closeConnection()
        publish()
        return .ok
    }

    private func rename(_ name: String) -> ControlReply {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard var next = pairing else { return .failed("페어링한 덱이 없어요") }
        guard !name.isEmpty, name.count <= 40 else { return .failed("이름은 1자에서 40자까지 쓸 수 있어요") }
        next.name = name
        do {
            try store.save(next)
        } catch {
            return .failed("이름을 저장하지 못했어요")
        }
        pairing = next
        if connectedDeck != nil { connectedDeck = name }
        publish()
        return .ok
    }

    private func setConnection(_ requested: ConnectionSettings) -> ControlReply {
        var next = requested
        next.address = next.address?.trimmingCharacters(in: .whitespaces)
        if let address = next.address, ConnectionSettings.parse(address) == nil {
            return .failed("주소 모양이 아니에요. 192.168.0.23처럼 적어 주세요")
        }
        do {
            try store.save(next)
        } catch {
            return .failed("설정을 저장하지 못했어요")
        }
        let moved = next.address != settings.address
        settings = next
        if moved {
            note(.note, "찾는 방법 바꿈", next.address.map { "입력한 주소 \($0)" } ?? "자동으로 찾기")
            closeConnection()
            kick()
        }
        publish()
        return .ok
    }

    /// 주소에 인사만 해 보고 끊는다. 응답한 덱은 페어링할 수 있게 목록에 넣는다.
    private func probe(_ address: String) async -> ControlReply {
        guard let endpoint = Self.endpoint(address) else { return .failed("주소 모양이 아니에요. 192.168.0.23처럼 적어 주세요") }
        let connection = DeckConnection(endpoint: endpoint)
        defer { connection.close() }
        do {
            try await connection.open(timeout: .seconds(3))
            let greeting = try await DeckSession(connection: connection, host: host, timing: Timing(silence: .seconds(5))).greet()
            let id = greeting.device.deviceId
            let name = "tfdeck-\(id.prefix(8))"
            probed = FoundDeck(id: id, name: name, endpoint: endpoint)
            publish()
            return .succeeded("덱이 응답했어요 · \(name) · 규격 v\(greeting.device.protocolVersion)")
        } catch SessionError.unsupportedProtocol, SessionError.refused(code: "unsupported_protocol", _) {
            return .failed(versionMismatch)
        } catch {
            log("주소 확인 실패: \(address) \(error)")
            return .failed("응답이 없어요. 주소와 Wi-Fi를 확인해 주세요")
        }
    }

    /// `192.168.0.23` 또는 `호스트:포트`
    private static func endpoint(_ address: String) -> NWEndpoint? {
        guard let target = ConnectionSettings.parse(address), let port = NWEndpoint.Port(rawValue: target.port) else { return nil }
        return .hostPort(host: NWEndpoint.Host(target.host), port: port)
    }

    // MARK: - 연결 기록과 알림

    /// 기록을 남긴다. 바로 앞 기록과 같으면 남기지 않고, 다시 찾는 기록이 이어지면 마지막 것만 둔다.
    private func note(_ kind: LinkEvent.Kind, _ title: String, _ detail: String = "") {
        if let last = events.last, last.kind == kind, last.title == title, last.detail == detail { return }
        log(detail.isEmpty ? title : "\(title): \(detail)")
        if kind == .searching, events.last?.kind == .searching { events.removeLast() }
        events.append(LinkEvent(kind: kind, title: title, detail: detail))
        if events.count > 30 { events.removeFirst(events.count - 30) }
        publish()
    }

    /// 이쪽에서 지금 연결을 끊는다. 까닭은 부른 쪽이 기록한다.
    private func closeConnection() {
        if connectedDeck != nil { closedHere = true }
        connection?.close()
    }

    /// 끊긴 뒤 1분 안에 다시 이어지지 않으면 한 번 알린다. 잠든 시간은 세지 않는다.
    private func watchForDrop() {
        dropAlert?.cancel()
        dropAlert = Task {
            try? await Task.sleep(for: .seconds(60), clock: .suspending)
            guard !Task.isCancelled, connectedDeck == nil, pairTask == nil, let pairing, settings.notify else { return }
            if let failure = await Alerts.deckDropped(pairing.name) {
                note(.dropped, "알림 못 보냄", failure)
            } else {
                note(.note, "알림 보냄", "1분 넘게 다시 연결되지 않음")
            }
        }
    }

    // MARK: - 덱

    private func endpoints(for pairing: PairedDeck) -> [NWEndpoint] {
        if let fixedDeck { return [fixedDeck] }
        if let typed = settings.address.flatMap(Self.endpoint) { return [typed] }
        return found.filter { $0.id == pairing.deviceId }.map(\.endpoint)
    }

    private func connect(_ endpoint: NWEndpoint, _ pairing: PairedDeck) async throws {
        let connection = DeckConnection(endpoint: endpoint)
        self.connection = connection
        defer { connection.close() }
        let session = DeckSession(connection: connection, host: host)
        let greeting: Greeting
        do {
            try await connection.open()
            greeting = try await session.greet(otherProtocol: true)
            guard greeting.device.deviceId == pairing.deviceId else { throw OtherDeck() }
            // 통신 규격이 다른 덱과는 덱 앱을 올릴 수 있을 때만 이어 간다
            if greeting.otherProtocol, deckApp?.newer(than: greeting.device) == nil { try await session.refuse(greeting) }
            try await session.authenticate(greeting, key: pairing.key)
        } catch {
            note(.searching, "연결하지 못함", reason(error))
            throw error
        }
        try await run(session, greeting, forceLayout: false, name: pairing.name)
    }

    private func run(_ session: DeckSession, _ greeting: Greeting, forceLayout: Bool, name: String) async throws {
        let content = freshContent()
        let (stream, continuation) = AsyncStream.makeStream(of: Outbound.self)
        outbound = continuation
        connectedDeck = name
        let address = connection?.remoteAddress ?? "주소 모름"
        let manual = if case .service = connection?.endpoint { false } else { true }
        info = ConnectionInfo(
            address: address, manual: manual, since: Date(), protocolVersion: greeting.device.protocolVersion, appVersion: greeting.device.appVersion,
            screenWidth: greeting.device.screen.widthPx, screenHeight: greeting.device.screen.heightPx
        )
        dropAlert?.cancel()
        Alerts.clearDropped()
        note(.connected, "연결됨", "\(address) · \(manual ? "입력한 주소" : "자동으로 찾음")")
        let installed = deckUpdate?.step == .installing
        deckUpdate = deckApp?.newer(than: greeting.device).map { DeckUpdate(version: $0.version, required: greeting.otherProtocol) }
        if installed, deckUpdate == nil { note(.note, "덱 앱을 업데이트함", greeting.device.appVersion ?? "") }
        if greeting.otherProtocol { note(.note, "덱 앱이 옛것", "덱 앱을 업데이트하기 전에는 덱을 쓸 수 없음") }
        if updateDeckOnConnect, deckUpdate != nil { _ = sendDeckApp() }
        defer {
            updateWatch?.cancel()
            // 설치하는 중이면 덱 앱이 다시 시작될 때까지 남긴다
            if deckUpdate?.step != .installing { deckUpdate = nil }
            outbound = nil
            connectedDeck = nil
            info?.until = Date()
            info?.rttMs = nil
            continuation.finish()
            stopMirror()
            watchForDrop()
            publish()
        }
        let assets = assets
        let mirrorIcons = mirrorIcons
        let presses = presses
        let store = store
        let deckApp = deckApp
        do {
            try await session.run(
                greeting, forceLayout: forceLayout, content: content, outbound: stream,
                handlers: Handlers(
                    asset: { hash in assets.withLock { $0[hash] } ?? mirrorIcons.withLock { $0[hash] } },
                    chunk: { hash, offset, length in store.idleChunk(hash: hash, offset: offset, length: length) },
                    pressed: { presses.yield($0) },
                    editing: { active in log(active ? "덱에서 편집을 시작함" : "덱에서 편집을 마침") },
                    edited: { pages in Task { @MainActor in self.applyEdit(pages) } },
                    rotate: { rotation in Task { @MainActor in self.applyRotation(rotation) } },
                    volume: { level in Task { @MainActor in self.setVolume(level) } },
                    pong: { rtt in Task { @MainActor in self.info?.rttMs = rtt.milliseconds } },
                    mirror: { request in Task { @MainActor in self.mirrorRequested(request) } },
                    appChunk: { offset, length in deckApp?.chunk(offset: offset, length: length) },
                    updating: { progress in Task { @MainActor in self.deckUpdated(progress) } }
                )
            )
        } catch {
            if closedHere {
                closedHere = false
            } else if deckUpdate?.step == .installing {
                note(.note, "덱 앱이 다시 시작되는 중", "설치되면 저절로 다시 연결됨")
            } else {
                note(.dropped, "끊김", reason(error))
            }
            throw error
        }
    }

    // MARK: 덱 앱 업데이트

    /// 설정 앱에서 덱 앱 업데이트를 눌렀다
    private func sendDeckApp() -> ControlReply {
        guard let outbound, let app = deckApp?.app, var update = deckUpdate else { return .failed("보낼 덱 앱이 없어요") }
        switch update.step {
        case .sending, .installing: return .ok
        case .ready, .failed: break
        }
        update.step = .sending(0)
        deckUpdate = update
        outbound.yield(.appUpdate(app))
        note(.note, "덱 앱 보내는 중", app.version)
        // 이 기능보다 옛 덱 앱은 app_update 를 모르므로 답하지 않는다
        updateWatch?.cancel()
        updateWatch = Task {
            try? await Task.sleep(for: .seconds(10))
            guard !Task.isCancelled else { return }
            self.deckUpdated(.failed("덱이 10초 동안 답하지 않았어요. 덱 앱이 이 기능보다 옛것이면 USB로 다시 설치해 주세요."))
        }
        return .ok
    }

    private func deckUpdated(_ progress: UpdateProgress) {
        guard var update = deckUpdate, let size = deckApp?.app.size else { return }
        switch progress {
        case .received(let offset):
            updateWatch?.cancel()
            update.step = .sending(Double(offset) / Double(size))
            deckUpdate = update
            publish()
        case .installing:
            update.step = .installing
            deckUpdate = update
            note(.note, "덱 앱 설치 중", update.version)
        case .failed(let message):
            updateWatch?.cancel()
            update.step = .failed(message.isEmpty ? "덱이 덱 앱을 설치하지 못했어요." : message)
            deckUpdate = update
            note(.note, "덱 앱을 업데이트하지 못함", message)
        }
    }

    /// layout 과 그 뒤에 보낼 상태 전부. 덱은 layout 을 받으면 상태를 버리므로 처음부터 다시 센다.
    private func freshContent() -> Content {
        board.reset()
        readings = currentReadings()
        return Content(
            layout: profile.layout { [icons] in icons[$0] },
            updates: board.updates(for: profile, readings: readings),
            media: media(),
            stats: profile.keys.contains { $0.action == .system } ? readings.stats ?? [] : [],
            // 여기서 새로 읽지 않는다. 읽은 값이 바뀌었으면 checkScreen 이 덱에 알려야 한다.
            screenOn: screenOn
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

    /// 덱 메뉴에서 방향을 바꿨다. 설정 앱의 방향과 같게 바꿔 저장하고 새 배치를 보낸다.
    private func applyRotation(_ rotation: Int) {
        let (next, moved) = profile.turned(rotation: rotation)
        guard next != profile else { return }
        do {
            try store.save(next)
        } catch {
            log("덱의 방향 바꾸기를 저장하지 못함: \(error)")
            return
        }
        profile = next
        outbound?.yield(.content(freshContent()))
        publish()
        log("덱에서 방향을 \(rotation)°로 바꿈" + (moved > 0 ? " · 키 \(moved)개를 다음 쪽으로" : ""))
    }

    // MARK: 화면 미러링

    private func mirrorRequested(_ request: MirrorRequest) {
        guard let outbound else { return }
        switch request {
        case .sources:
            let ask = !askedScreenRecording
            askedScreenRecording = true
            Task { await sendMirrorSources(ask: ask, to: outbound) }
        case .start(let stream, let source, let maxPx):
            stopMirror()
            let capture = ScreenMirror { event in
                switch event {
                case .playing(let width, let height): outbound.yield(.mirror(.playing(stream: stream, width: width, height: height)))
                case .denied: outbound.yield(.mirror(.denied(stream: stream)))
                case .ended: outbound.yield(.mirror(.ended(stream: stream)))
                case .frame(let seq, let key, let data): outbound.yield(.mirror(.frame(stream: stream, seq: seq, key: key, data: data)))
                }
            }
            mirror = (stream, capture)
            log("미러링 시작: \(source)")
            Task { await capture.start(sourceId: source, maxPx: maxPx) }
        case .ack(let stream, let seq):
            if mirror?.stream == stream { mirror?.capture.ack(seq) }
        case .stop(let stream):
            if mirror?.stream == stream { stopMirror() }
        }
    }

    private func stopMirror() {
        guard let current = mirror else { return }
        current.capture.stop()
        mirror = nil
        log("미러링 멈춤")
    }

    /// 권한이 없으면 빈 목록을 보내고, 처음이면 macOS 에 묻는 창을 띄운다.
    private func sendMirrorSources(ask: Bool, to outbound: AsyncStream<Outbound>.Continuation) async {
        guard let list = await ScreenSources.list(excluding: "dev.tfdeck.mac") else {
            if ask { ScreenSources.ask() }
            outbound.yield(.mirror(.sources(allowed: false, [])))
            return
        }
        screenRecording = true
        let sources = list.map { s in
            MirrorSource(
                id: s.id, kind: s.display ? .display : .window, name: s.name, app: s.app,
                icon: s.appPath.flatMap(mirrorIcon), width: s.width, height: s.height, thumb: s.thumb
            )
        }
        outbound.yield(.mirror(.sources(allowed: true, sources)))
    }

    /// 앱 아이콘을 그려 asset 으로 두고 그 해시를 돌려준다. 앱마다 한 번만 그린다.
    private func mirrorIcon(_ appPath: String) -> String? {
        if let known = mirrorIconHashes[appPath] { return known }
        guard let png = Icons.png(.app(path: appPath)) else { return nil }
        let hash = SHA256.hash(data: png).map { String(format: "%02x", $0) }.joined()
        mirrorIconHashes[appPath] = hash
        mirrorIcons.withLock { $0[hash] = png }
        return hash
    }

    /// 볼륨 위젯 막대로 정한 소리 크기. 볼륨 위젯이 있는 배치에서만 따른다.
    private func setVolume(_ level: Double) {
        guard profile.keys.contains(where: { $0.action == .volume }) else { return log("볼륨 위젯이 없는데 소리 크기가 옴") }
        computer.audio.set(volume: level)
        statusChanged()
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

    /// 시스템 위젯이 있으면 Mac 상태를 읽어, 바뀌었으면 덱과 설정 앱에 보낸다. 1초마다 불린다.
    private func sampleSystem() async {
        let widget = profile.keys.first { $0.action == .system }
        guard let widget else {
            stopFrames()
            if readings.stats != nil {
                readings.stats = nil
                publish()
            }
            return
        }
        var now = await monitor.read()
        // 프레임은 덱이 프레임 칸을 보여 줄 때만 센다. 세는 동안 메뉴 막대에 화면 기록 표시가 뜬다.
        // 화면 기록 권한은 묻지 않는다.
        let grid = Stat.grid(w: widget.w, h: widget.h)
        if outbound != nil, now.framesFit(in: grid.columns * grid.rows) {
            if frames == nil, screenRecording || FrameCounter.allowed {
                let counter = FrameCounter()
                frames = counter
                Task { await counter.start() }
            }
        } else {
            stopFrames()
        }
        if let measured = frames?.take() { (now.fps, now.refreshRate) = measured }
        let stats = now.stats
        guard stats != readings.stats else { return }
        readings.stats = stats
        outbound?.yield(.stats(stats))
        publish()
    }

    private func stopFrames() {
        frames?.stop()
        frames = nil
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

    /// 화면이 꺼진 채 잠깐 깨어 있을 때(Power Nap)는 꺼진 것으로 나온다
    private func currentScreen() -> Bool {
        !goingDown && CGDisplayIsAsleep(CGMainDisplayID()) == 0
    }

    private func checkScreen() {
        let on = currentScreen()
        guard on != screenOn else { return }
        screenOn = on
        log(on ? "Mac 화면 켜짐: 덱 화면을 켬" : "Mac 화면 꺼짐: 덱 화면을 끔")
        outbound?.yield(.power(screenOn: on))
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
        return Readings(volume: audio.volume, muted: audio.muted, micOn: audio.micOn, stats: readings.stats)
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
