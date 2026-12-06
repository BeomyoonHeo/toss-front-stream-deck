import CryptoKit
import Foundation
import Network
import os

/// 프레임을 주고받는 연결. session 은 이것만 안다.
public protocol FrameConnection: Sendable {
    func send(_ body: Data) async throws
    /// 다음 프레임 본문. 받는 쪽은 한 번에 하나만 기다린다.
    /// 기다리다 취소되면 CancellationError 를 던지고, 그 뒤에 온 프레임은 다음 호출이 받는다.
    func receive() async throws -> Data
    /// 이 뒤로 보내는 프레임에 서명을 붙이고, 이 뒤로 꺼내는 프레임의 서명을 확인한다.
    /// 서명이 틀린 프레임을 꺼내면 연결을 끊고 [TransportError.badSignature] 를 던진다.
    func startSigning(send: SymmetricKey, receive: SymmetricKey)
    func close()
}

/// NWConnection 위의 프레임 연결. 받은 프레임은 꺼내 갈 때까지 쌓아 둔다.
public final class DeckConnection: FrameConnection, @unchecked Sendable {
    private let connection: NWConnection
    // 아래 상태는 모두 queue 에서만 만진다
    private let queue = DispatchQueue(label: "dev.tfdeck.transport.connection")
    private var reader = FrameReader()
    private var frames: [Data] = []
    private var failure: Error?
    private var opening: CheckedContinuation<Void, Error>?
    private var waiter: (id: UUID, continuation: CheckedContinuation<Data, Error>)?
    private var cancelled: Set<UUID> = []
    /// 서명한 순서대로 나가야 하므로 서명과 보내기를 이 잠금 안에서 한 번에 한다
    private let signer = OSAllocatedUnfairLock<FrameSigner?>(initialState: nil)
    /// 꺼내는 쪽(queue)에서 쓴다
    private let verifier = OSAllocatedUnfairLock<FrameSigner?>(initialState: nil)

    public init(_ connection: NWConnection) {
        self.connection = connection
    }

    public convenience init(endpoint: NWEndpoint) {
        let parameters = NWParameters.tcp
        // mDNS 로 찾은 덱은 IPv6 링크 로컬 주소가 먼저 잡힌다. 덱 메뉴에 보이는 주소와 같도록 IPv4 로 접속한다.
        if case .service = endpoint, let ip = parameters.defaultProtocolStack.internetProtocol as? NWProtocolIP.Options {
            ip.version = .v4
        }
        self.init(NWConnection(to: endpoint, using: parameters))
    }

    public convenience init(host: String, port: UInt16) {
        self.init(endpoint: .hostPort(host: NWEndpoint.Host(host), port: NWEndpoint.Port(rawValue: port)!))
    }

    /// 연결될 때까지 기다린다. 상대가 없으면 다시 시도하지 않고 바로 실패한다.
    public func open(timeout: Duration = .seconds(5)) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            queue.async { [self] in
                opening = continuation
                connection.stateUpdateHandler = { [weak self] state in self?.changed(state) }
                connection.start(queue: queue)
                queue.asyncAfter(deadline: .now() + timeout.seconds) { [weak self] in
                    guard let self, opening != nil else { return }
                    finishOpening(.failure(TransportError.timeout))
                    connection.cancel()
                }
            }
        }
    }

    public func send(_ body: Data) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            signer.withLock { signer in
                let frame: Data
                do {
                    frame = try Frame.encode(signer?.seal(body) ?? body)
                } catch {
                    continuation.resume(throwing: error)
                    return
                }
                connection.send(content: frame, completion: .contentProcessed { error in
                    if let error { continuation.resume(throwing: TransportError.failed("\(error)")) } else { continuation.resume() }
                })
            }
        }
    }

    public func startSigning(send: SymmetricKey, receive: SymmetricKey) {
        signer.withLock { $0 = FrameSigner(key: send) }
        verifier.withLock { $0 = FrameSigner(key: receive) }
    }

    public func receive() async throws -> Data {
        let id = UUID()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Data, Error>) in
                queue.async { [self] in
                    if cancelled.remove(id) != nil {
                        continuation.resume(throwing: CancellationError())
                    } else if !frames.isEmpty {
                        continuation.resume(with: take())
                    } else if let failure {
                        continuation.resume(throwing: failure)
                    } else {
                        waiter = (id, continuation)
                    }
                }
            }
        } onCancel: {
            queue.async { [self] in
                if let waiting = waiter, waiting.id == id {
                    waiter = nil
                    waiting.continuation.resume(throwing: CancellationError())
                } else {
                    // 아직 기다리기 전이다. 기다리려 할 때 바로 끝낸다.
                    cancelled.insert(id)
                }
            }
        }
    }

    public func close() {
        connection.cancel()
    }

    /// 접속하려는 곳. mDNS 로 찾았으면 `.service`, 주소로 접속하면 `.hostPort` 다.
    public var endpoint: NWEndpoint { connection.endpoint }

    /// 연결된 상대의 주소. 연결되기 전이면 nil
    public var remoteAddress: String? {
        guard case .hostPort(let host, _) = connection.currentPath?.remoteEndpoint else { return nil }
        // 뒤에 붙는 인터페이스 이름(…%en0)은 사람이 쓸 일이 없다
        return "\(host)".split(separator: "%").first.map(String.init)
    }

    // MARK: queue 에서만 부른다

    private func changed(_ state: NWConnection.State) {
        switch state {
        case .ready:
            finishOpening(.success(()))
            readMore()
        case .waiting(let error):
            // 상대가 없거나 막혔다. 기다리며 다시 시도하는 대신 실패로 본다.
            finishOpening(.failure(TransportError.failed("\(error)")))
            connection.cancel()
        case .failed(let error):
            finishOpening(.failure(TransportError.failed("\(error)")))
            fail(TransportError.failed("\(error)"))
        case .cancelled:
            finishOpening(.failure(TransportError.closed))
            fail(TransportError.closed)
        default:
            break
        }
    }

    private func finishOpening(_ result: Result<Void, Error>) {
        guard let continuation = opening else { return }
        opening = nil
        continuation.resume(with: result)
    }

    private func readMore() {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 64 * 1024) { [weak self] data, _, isComplete, error in
            guard let self else { return }
            if let data, !data.isEmpty {
                do {
                    frames += try reader.push(data)
                } catch {
                    fail(error)
                    connection.cancel()
                    return
                }
                deliver()
            }
            if let error {
                fail(TransportError.failed("\(error)"))
            } else if isComplete {
                fail(TransportError.closed)
            } else {
                readMore()
            }
        }
    }

    private func deliver() {
        guard let waiting = waiter, !frames.isEmpty else { return }
        waiter = nil
        waiting.continuation.resume(with: take())
    }

    /// 쌓인 프레임 하나를 꺼낸다. 서명을 확인하는 중이면 서명을 떼고, 틀리면 끊는다.
    private func take() -> Result<Data, Error> {
        let frame = frames.removeFirst()
        let body = verifier.withLock { verifier in verifier == nil ? frame : verifier!.open(frame) }
        guard let body else {
            frames.removeAll()
            fail(TransportError.badSignature)
            connection.cancel()
            return .failure(TransportError.badSignature)
        }
        return .success(body)
    }

    private func fail(_ error: Error) {
        if failure == nil { failure = error }
        guard let waiting = waiter else { return }
        waiter = nil
        waiting.continuation.resume(throwing: failure!)
    }
}

extension Duration {
    var seconds: Double {
        let (s, attoseconds) = components
        return Double(s) + Double(attoseconds) / 1e18
    }
}
