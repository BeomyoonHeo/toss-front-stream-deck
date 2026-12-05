import CryptoKit
import Deck
import Foundation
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
}

/// 연결된 동안 덱에 보낼 것
public enum Outbound: Sendable {
    case layout(Layout)
    case update(Update)
    case media(MediaInfo?)
}

/// 연결 직후 덱에 보내는 전부. 덱은 끊길 때 상태를 버리므로 매번 다시 보낸다.
public struct Content: Sendable {
    public var layout: Layout
    /// 상태가 있는 키의 지금 모양
    public var updates: [Update]
    public var media: MediaInfo?

    public init(layout: Layout, updates: [Update], media: MediaInfo?) {
        self.layout = layout
        self.updates = updates
        self.media = media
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

    public func greet() async throws -> Greeting {
        let nonce = newNonce()
        try await send(.hello(hostId: host.id, hostName: host.name, nonce: nonce))
        switch try await next() {
        case .hello(let device):
            guard device.protocolVersion == protocolVersion else {
                try await fail("unsupported_protocol", "이 handler 는 protocol \(protocolVersion) 만 안다", .unsupportedProtocol(device.protocolVersion))
            }
            return Greeting(device: device, nonce: nonce)
        case let other:
            try await unexpected(other, waiting: "hello")
        }
    }

    /// 페어링해 둔 키로 서로를 확인한다.
    public func authenticate(_ greeting: Greeting, key: Data) async throws {
        try await send(.auth(mac: PairingMath.mac(key: key, role: "handler", greeting.device.nonce, greeting.nonce)))
        switch try await next() {
        case .auth(let mac):
            let expected = PairingMath.mac(key: key, role: "app", greeting.nonce, greeting.device.nonce)
            guard constantTimeEqual(mac, expected) else {
                try await fail("auth_failed", "페어링한 덱이 아니다", .authFailed)
            }
        case let other:
            try await unexpected(other, waiting: "auth")
        }
    }

    /// 코드 페어링. 만든 키를 돌려준다. 부른 쪽이 덱 id 와 함께 저장한다.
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
        return try await withThrowingTaskGroup(of: Answer.self) { group in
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
                    return key
                case .deck(false):
                    throw SessionError.pairingRejected
                }
            }
            throw SessionError.badMessage("페어링이 끝나지 않았다")
        }
    }

    /// 연결된 동안 주고받는다. [outbound] 가 끝나면 돌아오고, 끊기면 던진다.
    /// [pressed] 는 받는 순서대로 바로 불린다. 오래 걸리는 일은 부른 쪽이 따로 돌린다.
    public func run(
        _ greeting: Greeting,
        forceLayout: Bool,
        content: Content,
        outbound: AsyncStream<Outbound>,
        assets: @escaping @Sendable (String) -> Data?,
        pressed: @escaping @Sendable (String) -> Void
    ) async throws {
        if forceLayout || greeting.device.layoutHash != Codec.hash(content.layout) {
            try await sendLayout(content.layout)
        }
        for update in content.updates { try await send(.update(update)) }
        try await send(.media(content.media))

        try await withThrowingTaskGroup(of: Void.self) { group in
            group.addTask { try await pingForever() }
            group.addTask {
                while true {
                    switch try await next() {
                    case .needAssets(let hashes):
                        // 보낸 적 없는 해시는 줄 것이 없다
                        for hash in hashes {
                            if let data = assets(hash) { try await send(.asset(hash: hash, data: data)) }
                        }
                    case .press(let id):
                        pressed(id)
                    case .pong:
                        break
                    case let other:
                        try await unexpected(other, waiting: "연결 중 메시지")
                    }
                }
            }
            group.addTask {
                for await item in outbound {
                    switch item {
                    case .layout(let layout): try await sendLayout(layout)
                    case .update(let update): try await send(.update(update))
                    case .media(let media): try await send(.media(media))
                    }
                }
            }
            defer { group.cancelAll() }
            try await group.next()
        }
    }

    // MARK: -

    private func sendLayout(_ layout: Layout) async throws {
        try await send(.layout(layout, hash: Codec.hash(layout)))
    }

    private func send(_ message: Outgoing) async throws {
        try await connection.send(Codec.encode(message))
    }

    /// 다음 메시지. 모르는 type 은 건너뛰고, [Timing.silence] 동안 아무것도 오지 않으면 던진다.
    private func next() async throws -> Incoming {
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
                try await fail("bad_message", "\(error)", error)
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

    private func pingForever() async throws -> Never {
        while true {
            try await Task.sleep(for: timing.ping)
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
