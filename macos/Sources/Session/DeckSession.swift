import CryptoKit
import Deck
import Foundation
import os
import Transport

/// 이 Mac. host_id 는 처음 실행할 때 만들어 저장한다.
public struct HostIdentity: Sendable {
    public let id: String
    public let name: String

    public init(id: String, name: String) {
        self.id = id
        self.name = name
    }
}

public enum SessionError: Error, Equatable, Sendable {
    case badMessage(String)
    case unsupportedProtocol(Int)
    /// 덱이 error 를 보내고 끊었다
    case refused(code: String, message: String)
    /// 덱의 auth 값이 틀렸다. 페어링한 덱이 아니다.
    case authFailed
    /// 덱에서 페어링을 거절했거나 덱이 기다리다 그만뒀다
    case pairingRejected
    /// Mac 에서 사람이 코드가 다르다고 했다
    case pairingCancelled
    /// 정해진 시간 동안 아무것도 받지 못했다
    case silent
}

/// hello 를 주고받은 결과
public struct Greeting: Sendable {
    public let device: DeviceHello
    /// 이쪽 nonce
    let nonce: Data

    /// 덱의 통신 규격이 이쪽과 다르다. 이 연결로는 덱 앱만 올릴 수 있다.
    public var otherProtocol: Bool { device.protocolVersion != protocolVersion }
}

/// 연결된 동안 덱에 보낼 것
public enum Outbound: Sendable {
    /// Mac 에서 바꾼 배치. 새 layout 다음에 상태를 보낸다.
    case content(Content)
    case update(Update)
    case media(MediaInfo?)
    /// 시스템 위젯의 칸 전부. 바뀔 때만, 1초에 한 번을 넘지 않게 보낸다.
    case stats([Stat])
    /// 덱의 `edit` 에 대한 답. 받아들였으면 새 내용이고, 확인을 통과하지 못했으면 nil 이다.
    case edited(Content?)
    case mirror(MirrorMessage)
    /// 컴퓨터 화면이 켜졌는지. 화면이 꺼지거나 켜질 때, 잠들거나 꺼지기 직전에 보낸다.
    case power(screenOn: Bool)
    /// 덱 앱을 보내 설치하게 한다. 덱이 조각을 달라고 하면 [Handlers.appChunk] 로 꺼내 보낸다.
    case appUpdate(DeckApp)
}

/// 덱이 요청하거나 알려 오는 것을 처리한다. 받는 순서대로 바로 불리므로, 오래 걸리는 일은 부른 쪽이 따로 돌린다.
public struct Handlers: Sendable {
    /// 해시의 이미지. 없으면 nil
    public var asset: @Sendable (String) -> Data?
    /// 대기 화면 파일의 [offset] 부터 [length] 바이트. 지금 layout 의 파일일 때만 불린다.
    public var chunk: @Sendable (_ hash: String, _ offset: Int, _ length: Int) -> Data?
    public var pressed: @Sendable (String) -> Void
    /// 덱이 편집 모드에 들어가거나 나왔다
    public var editing: @Sendable (Bool) -> Void
    /// 덱에서 편집한 배치. `base` 는 이미 확인했다. 답은 outbound 의 [Outbound.edited] 로 한다.
    public var edited: @Sendable ([[Placement]]) -> Void
    /// 덱 메뉴에서 방향(layout 의 rotation)을 골랐다. 바꿨으면 outbound 의 [Outbound.content] 로 새 배치를 보낸다.
    public var rotate: @Sendable (_ rotation: Int) -> Void
    /// 볼륨 위젯 조절 창의 막대로 정한 소리 크기 (0...1). 끄는 동안 여러 번 온다.
    public var volume: @Sendable (Double) -> Void
    /// ping 을 보내고 pong 을 받기까지 걸린 시간
    public var pong: @Sendable (Duration) -> Void
    /// 미러링 요청. 답은 outbound 의 [Outbound.mirror] 로 한다.
    public var mirror: @Sendable (MirrorRequest) -> Void
    /// 보낸 덱 앱의 [offset] 부터 [length] 바이트. 마지막으로 보낸 [Outbound.appUpdate] 의 파일일 때만 불린다.
    public var appChunk: @Sendable (_ offset: Int, _ length: Int) -> Data?
    /// 덱 앱 업데이트에서 덱이 알려 온 것
    public var updating: @Sendable (UpdateProgress) -> Void

    public init(
        asset: @escaping @Sendable (String) -> Data? = { _ in nil },
        chunk: @escaping @Sendable (String, Int, Int) -> Data? = { _, _, _ in nil },
        pressed: @escaping @Sendable (String) -> Void = { _ in },
        editing: @escaping @Sendable (Bool) -> Void = { _ in },
        edited: @escaping @Sendable ([[Placement]]) -> Void = { _ in },
        rotate: @escaping @Sendable (Int) -> Void = { _ in },
        volume: @escaping @Sendable (Double) -> Void = { _ in },
        pong: @escaping @Sendable (Duration) -> Void = { _ in },
        mirror: @escaping @Sendable (MirrorRequest) -> Void = { _ in },
        appChunk: @escaping @Sendable (Int, Int) -> Data? = { _, _ in nil },
        updating: @escaping @Sendable (UpdateProgress) -> Void = { _ in }
    ) {
        self.asset = asset
        self.chunk = chunk
        self.pressed = pressed
        self.editing = editing
        self.edited = edited
        self.rotate = rotate
        self.volume = volume
        self.pong = pong
        self.mirror = mirror
        self.appChunk = appChunk
        self.updating = updating
    }
}

/// `chunk` 하나에 담는 최대 바이트 (규격)
let maxChunk = 512 * 1024

/// 연결 직후 덱에 보내는 전부. 덱은 끊길 때 상태를 버리므로 매번 다시 보낸다.
public struct Content: Sendable {
    public var layout: Layout
    /// 상태가 있는 키의 지금 모양
    public var updates: [Update]
    public var media: MediaInfo?
    /// 시스템 위젯의 칸. 비어 있으면 보내지 않는다.
    public var stats: [Stat]
    /// 컴퓨터 화면이 켜졌는지. 연결 직후에만 보낸다. layout 을 다시 보낼 때는 쓰지 않는다.
    public var screenOn: Bool

    public init(layout: Layout, updates: [Update], media: MediaInfo?, stats: [Stat] = [], screenOn: Bool = true) {
        self.layout = layout
        self.updates = updates
        self.media = media
        self.stats = stats
        self.screenOn = screenOn
    }
}

public struct Timing: Sendable {
    public var ping: Duration
    /// 이 시간 동안 아무것도 받지 못하면 끊긴 것으로 본다
    public var silence: Duration

    public init(ping: Duration = .seconds(5), silence: Duration = .seconds(15)) {
        self.ping = ping
        self.silence = silence
    }
}

/// 덱과의 연결 하나. 규격의 접속 순서를 지킨다.
/// 순서: [greet] 다음에 [authenticate](페어링된 덱) 또는 [pair](처음), 그다음 [run].
/// 실패하면 던지기만 한다. 연결을 닫는 일은 부른 쪽이 한다.
public struct DeckSession: Sendable {
    private let connection: any FrameConnection
    private let host: HostIdentity
    private let timing: Timing
    private let newNonce: @Sendable () -> Data
    private let newPairing: @Sendable () -> (key: P256.KeyAgreement.PrivateKey, nonce: Data)

    public init(connection: any FrameConnection, host: HostIdentity, timing: Timing = Timing()) {
        self.init(
            connection: connection, host: host, timing: timing,
            newNonce: { randomBytes(16) },
            newPairing: { (P256.KeyAgreement.PrivateKey(), randomBytes(16)) }
        )
    }

    init(
        connection: any FrameConnection, host: HostIdentity, timing: Timing,
        newNonce: @escaping @Sendable () -> Data,
        newPairing: @escaping @Sendable () -> (key: P256.KeyAgreement.PrivateKey, nonce: Data)
    ) {
        self.connection = connection
        self.host = host
        self.timing = timing
        self.newNonce = newNonce
        self.newPairing = newPairing
    }

    /// [otherProtocol] 이 false 면 통신 규격이 다른 덱을 바로 거절한다.
    /// true 면 그런 덱도 돌려준다. 부른 쪽이 덱 앱을 올릴지 정해 [authenticate] 하거나 [refuse] 한다.
    public func greet(otherProtocol: Bool = false) async throws -> Greeting {
        let nonce = newNonce()
        try await send(.hello(hostId: host.id, hostName: host.name, nonce: nonce))
        switch try await next() {
        case .hello(let device):
            let greeting = Greeting(device: device, nonce: nonce)
            if greeting.otherProtocol, !otherProtocol { try await refuse(greeting) }
            return greeting
        case let other:
            try await unexpected(other, waiting: "hello")
        }
    }

    /// 통신 규격이 다른 덱에 unsupported_protocol 을 보내고 끝낸다.
    public func refuse(_ greeting: Greeting) async throws -> Never {
        try await fail("unsupported_protocol", "이 handler 는 protocol \(protocolVersion) 만 안다", .unsupportedProtocol(greeting.device.protocolVersion))
    }

    /// 페어링해 둔 키로 서로를 확인한다. 이 뒤로 오가는 프레임은 암호화한다.
    public func authenticate(_ greeting: Greeting, key: Data) async throws {
        try await send(.auth(mac: PairingMath.mac(key: key, role: "handler", greeting.device.nonce, greeting.nonce)))
        while true {
            switch try await next() {
            // 코드 페어링 중에 보낸 ping 의 답이 늦게 올 수 있다
            case .pong:
                continue
            case .auth(let mac):
                let expected = PairingMath.mac(key: key, role: "app", greeting.nonce, greeting.device.nonce)
                guard constantTimeEqual(mac, expected) else {
                    try await fail("auth_failed", "페어링한 덱이 아니다", .authFailed)
                }
                let keys = PairingMath.frameKeys(key: key, handlerNonce: greeting.nonce, appNonce: greeting.device.nonce)
                connection.startEncrypting(send: keys.handler, receive: keys.app)
                return
            case let other:
                try await unexpected(other, waiting: "auth")
            }
        }
    }

    /// 코드 페어링. 양쪽이 승인하면 새 키로 auth 까지 하고 그 키를 돌려준다. 부른 쪽이 덱 id 와 함께 저장한다.
    ///
    /// [confirm] 은 코드를 Mac 화면에 보여 주고 사람의 답을 돌려준다.
    /// 덱에서 먼저 거절하면 취소되므로, 취소되면 화면을 닫고 바로 돌아와야 한다.
    /// 답을 기다리는 동안에도 ping 을 보내고 덱의 답을 받는다.
    public func pair(_ greeting: Greeting, confirm: @escaping @Sendable (String) async -> Bool) async throws -> Data {
        let (mine, nonce) = newPairing()
        let myPublic = mine.publicKey.x963Representation
        try await send(.pairBegin(commitment: PairingMath.commitment(handlerPublic: myPublic, nonce: nonce)))

        let theirPublic: Data
        switch try await next() {
        case .pairPublic(let key): theirPublic = key
        case let other: try await unexpected(other, waiting: "pair_public")
        }
        guard let theirs = try? P256.KeyAgreement.PublicKey(x963Representation: theirPublic) else {
            try await fail("pair_failed", "공개 키가 잘못됐다", .badMessage("pair_public 의 공개 키가 잘못됐다"))
        }
        try await send(.pairReveal(publicKey: myPublic, nonce: nonce))

        let code = PairingMath.code(handlerPublic: myPublic, appPublic: theirPublic, nonce: nonce)
        let key = PairingMath.key(
            shared: try mine.sharedSecretFromKeyAgreement(with: theirs),
            nonce: nonce, handlerPublic: myPublic, appPublic: theirPublic
        )

        enum Answer: Sendable {
            case person(Bool)
            case deck(Bool)
        }
        try await withThrowingTaskGroup(of: Answer.self) { group in
            group.addTask { .person(await confirm(code)) }
            group.addTask { .deck(try await pairResult()) }
            group.addTask { try await pingForever() }
            defer { group.cancelAll() }
            var confirmed = false
            while let answer = try await group.next() {
                switch answer {
                case .person(true):
                    confirmed = true
                    try await send(.pairConfirm)
                case .person(false):
                    try await fail("pair_rejected", "Mac 에서 코드가 다르다고 했다", .pairingCancelled)
                case .deck(true):
                    // 덱은 이쪽 승인을 받은 뒤에만 승인할 수 있다
                    guard confirmed else { try await fail("bad_message", "pair_confirm 전에 pair_result 가 왔다", .badMessage("이른 pair_result")) }
                    return
                case .deck(false):
                    throw SessionError.pairingRejected
                }
            }
            throw SessionError.badMessage("페어링이 끝나지 않았다")
        }
        try await authenticate(greeting, key: key)
        return key
    }

    /// 연결된 동안 주고받는다. [outbound] 가 끝나면 돌아오고, 끊기면 던진다.
    /// 통신 규격이 다른 덱이면 덱 앱을 올리는 메시지만 주고받는다. [content] 는 보내지 않고, 다른 메시지는 무시한다.
    public func run(
        _ greeting: Greeting,
        forceLayout: Bool,
        content: Content,
        outbound: AsyncStream<Outbound>,
        handlers: Handlers
    ) async throws {
        // 덱이 지금 가진 layout. 보내는 쪽(outbound)이 바꾸고 받는 쪽이 읽는다.
        let current = OSAllocatedUnfairLock(initialState: content.layout)
        @Sendable func sendLayout(_ layout: Layout) async throws {
            current.withLock { $0 = layout }
            try await send(.layout(layout, hash: Codec.hash(layout)))
        }
        // 이 연결에서 마지막으로 먼저 보낸 앨범 그림
        let sentArt = OSAllocatedUnfairLock<String?>(initialState: nil)
        /// 앨범 그림은 곡 정보보다 먼저 보낸다. 덱이 곡 정보를 받은 뒤에 달라고 하면 그사이 그림 자리가 빈다.
        @Sendable func sendMedia(_ media: MediaInfo?) async throws {
            if let art = media?.art, sentArt.withLock({ $0 }) != art, let data = handlers.asset(art) {
                try await send(.asset(hash: art, data: data))
                sentArt.withLock { $0 = art }
            }
            try await send(.media(media))
        }
        /// layout 을 받으면 덱이 상태를 모두 버리므로 그 뒤에 상태를 다시 보낸다
        @Sendable func sendState(_ content: Content) async throws {
            for update in content.updates { try await send(.update(update)) }
            try await sendMedia(content.media)
            if !content.stats.isEmpty { try await send(.stats(content.stats)) }
        }

        let updateOnly = greeting.otherProtocol
        // 마지막으로 보낸 덱 앱
        let offered = OSAllocatedUnfairLock<DeckApp?>(initialState: nil)

        if !updateOnly {
            // 덱은 끊겨도 꺼진 화면을 그대로 두므로 연결마다 먼저 알린다
            try await send(.power(screenOn: content.screenOn))
            if forceLayout || greeting.device.layoutHash != Codec.hash(content.layout) {
                try await sendLayout(content.layout)
            }
            try await sendState(content)
        }

        // 답을 기다리는 ping 을 보낸 때
        let pinged = OSAllocatedUnfairLock<ContinuousClock.Instant?>(initialState: nil)
        try await withThrowingTaskGroup(of: Void.self) { group in
            group.addTask { try await pingForever { pinged.withLock { $0 = .now } } }
            group.addTask {
                while true {
                    let message = try await next(lenient: updateOnly)
                    if updateOnly, !message.keptAcrossVersions { continue }
                    switch message {
                    case .needAssets(let hashes):
                        // 보낸 적 없는 해시는 줄 것이 없다
                        for hash in hashes {
                            if let data = handlers.asset(hash) { try await send(.asset(hash: hash, data: data)) }
                        }
                    case .needChunk(let hash, let offset) where offered.withLock({ $0?.hash == hash }):
                        guard let app = offered.withLock({ $0 }), (0..<app.size).contains(offset),
                              let data = handlers.appChunk(offset, min(maxChunk, app.size - offset)), !data.isEmpty
                        else { break }
                        handlers.updating(.received(offset))
                        try await send(.chunk(hash: hash, offset: offset, data: data))
                    case .needChunk(let hash, let offset):
                        // 지금 layout 의 파일이 아니거나 파일 끝 이후를 달라는 요청에는 답하지 않는다
                        guard !updateOnly, let file = current.withLock({ $0.idle?.file }), file.hash == hash, (0..<file.size).contains(offset),
                              let data = handlers.chunk(hash, offset, min(maxChunk, file.size - offset)), !data.isEmpty
                        else { break }
                        try await send(.chunk(hash: hash, offset: offset, data: data))
                    case .press(let id):
                        handlers.pressed(id)
                    case .editing(let active):
                        handlers.editing(active)
                    case .edit(let base, let pages):
                        guard base == Codec.hash(current.withLock { $0 }) else {
                            try await send(.editResult(accepted: false, reason: "stale"))
                            break
                        }
                        handlers.edited(pages)
                    case .rotate(let rotation):
                        handlers.rotate(rotation)
                    case .volume(let level):
                        handlers.volume(level)
                    case .mirror(let request):
                        handlers.mirror(request)
                    case .appUpdate(let progress):
                        if offered.withLock({ $0 }) != nil { handlers.updating(progress) }
                    case .pong:
                        if let sent = pinged.withLock({ sent in defer { sent = nil }; return sent }) { handlers.pong(.now - sent) }
                    case let other:
                        try await unexpected(other, waiting: "연결 중 메시지")
                    }
                }
            }
            group.addTask {
                for await item in outbound {
                    if case .appUpdate(let app) = item {
                        offered.withLock { $0 = app }
                        try await send(.appUpdate(app))
                        continue
                    }
                    if updateOnly { continue }
                    switch item {
                    case .content(let content):
                        try await sendLayout(content.layout)
                        try await sendState(content)
                    case .update(let update): try await send(.update(update))
                    case .media(let media): try await sendMedia(media)
                    case .stats(let items): try await send(.stats(items))
                    case .edited(nil):
                        try await send(.editResult(accepted: false, reason: "invalid"))
                    case .edited(let content?):
                        try await send(.editResult(accepted: true, reason: nil))
                        try await sendLayout(content.layout)
                        try await sendState(content)
                    case .mirror(let message):
                        try await send(.mirror(message))
                    case .power(let screenOn):
                        try await send(.power(screenOn: screenOn))
                    case .appUpdate:
                        break
                    }
                }
            }
            defer { group.cancelAll() }
            try await group.next()
        }
    }

    // MARK: -

    private func send(_ message: Outgoing) async throws {
        try await connection.send(Codec.encode(message))
    }

    /// 다음 메시지. 모르는 type 은 건너뛰고, [Timing.silence] 동안 아무것도 오지 않으면 던진다.
    /// [lenient] 면 읽을 수 없는 메시지도 건너뛴다. 통신 규격이 다른 덱의 메시지는 모양이 다를 수 있다.
    private func next(lenient: Bool = false) async throws -> Incoming {
        while true {
            let frame = try await withThrowingTaskGroup(of: Data.self) { group in
                group.addTask { try await connection.receive() }
                group.addTask {
                    try await Task.sleep(for: timing.silence)
                    throw SessionError.silent
                }
                defer { group.cancelAll() }
                return try await group.next()!
            }
            do {
                if let message = try Codec.decode(frame) { return message }
            } catch let error as SessionError {
                if !lenient { try await fail("bad_message", "\(error)", error) }
            }
        }
    }

    private func pairResult() async throws -> Bool {
        while true {
            switch try await next() {
            case .pong: continue
            case .pairResult(let accepted): return accepted
            case let other: try await unexpected(other, waiting: "pair_result")
            }
        }
    }

    /// [sent] 는 ping 을 보내기 바로 전에 불린다.
    private func pingForever(sent: @Sendable () -> Void = {}) async throws -> Never {
        while true {
            try await Task.sleep(for: timing.ping)
            sent()
            try await send(.ping)
        }
    }

    /// 덱이 보낸 error 는 그대로 전하고, 순서에 맞지 않는 메시지는 bad_message 로 끝낸다.
    private func unexpected(_ message: Incoming, waiting: String) async throws -> Never {
        if case .error(let code, let text) = message { throw SessionError.refused(code: code, message: text) }
        try await fail("bad_message", "\(waiting) 를 기다리는 중이다", .badMessage("\(waiting) 대신 \(message)"))
    }

    /// error 를 보낸 쪽이 끊는다. 보내지 못해도 같은 오류로 끝낸다.
    private func fail(_ code: String, _ message: String, _ error: SessionError) async throws -> Never {
        try? await send(.error(code: code, message: message))
        throw error
    }
}

private func randomBytes(_ count: Int) -> Data {
    var generator = SystemRandomNumberGenerator()
    return Data((0..<count).map { _ in UInt8.random(in: .min ... .max, using: &generator) })
}

private func constantTimeEqual(_ a: Data, _ b: Data) -> Bool {
    guard a.count == b.count else { return false }
    return zip(a, b).reduce(UInt8(0)) { $0 | ($1.0 ^ $1.1) } == 0
}
