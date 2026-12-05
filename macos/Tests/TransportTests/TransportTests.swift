import Foundation
import Network
import Testing
@testable import Transport

@Test("프레임은 4바이트 길이와 본문이다")
func encodeFrame() throws {
    #expect(try Frame.encode(Data("{}".utf8)) == Data([0, 0, 0, 2]) + Data("{}".utf8))
    #expect(throws: TransportError.tooLarge(Frame.maxLength + 1)) { try Frame.encode(Data(count: Frame.maxLength + 1)) }
}

@Test("나뉘어 오거나 붙어 와도 프레임으로 자른다")
func readFrames() throws {
    var reader = FrameReader()
    let bytes = try Frame.encode(Data("first".utf8)) + Frame.encode(Data("second".utf8))
    #expect(try reader.push(bytes.prefix(3)).isEmpty)
    #expect(try reader.push(bytes[3..<12]) == [Data("first".utf8)])
    #expect(try reader.push(bytes[12...]) == [Data("second".utf8)])
}

@Test("1 MiB 를 넘는다고 적힌 프레임은 받지 않는다")
func rejectHugeFrame() {
    var reader = FrameReader()
    #expect(throws: TransportError.tooLarge(Frame.maxLength + 1)) {
        try reader.push(Data([0, 0x10, 0, 1]))
    }
}

/// 루프백에서 접속을 하나 받는 상대
final class Peer: @unchecked Sendable {
    private let listener: NWListener
    private let queue = DispatchQueue(label: "test.peer")
    private var incoming: [NWConnection] = []
    private var waiting: CheckedContinuation<NWConnection, Never>?

    init() throws {
        let parameters = NWParameters.tcp
        parameters.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: .any)
        listener = try NWListener(using: parameters)
    }

    var port: UInt16 { listener.port!.rawValue }

    func start() async {
        await withCheckedContinuation { (ready: CheckedContinuation<Void, Never>) in
            listener.stateUpdateHandler = { if case .ready = $0 { ready.resume() } }
            listener.newConnectionHandler = { [self] connection in
                if let waiting { self.waiting = nil; waiting.resume(returning: connection) } else { incoming.append(connection) }
            }
            listener.start(queue: queue)
        }
        listener.stateUpdateHandler = nil
    }

    func accept() async throws -> DeckConnection {
        let raw = await withCheckedContinuation { continuation in
            queue.async { [self] in
                if incoming.isEmpty { waiting = continuation } else { continuation.resume(returning: incoming.removeFirst()) }
            }
        }
        let connection = DeckConnection(raw)
        try await connection.open()
        return connection
    }

    func stop() {
        listener.cancel()
    }
}

/// 연결된 한 쌍
func connectedPair() async throws -> (client: DeckConnection, server: DeckConnection, peer: Peer) {
    let peer = try Peer()
    await peer.start()
    let client = DeckConnection(host: "127.0.0.1", port: peer.port)
    try await client.open()
    return (client, try await peer.accept(), peer)
}

@Test("루프백에서 프레임을 주고받는다")
func roundTrip() async throws {
    let (client, server, peer) = try await connectedPair()
    defer { client.close(); server.close(); peer.stop() }

    try await client.send(Data("하나".utf8))
    try await client.send(Data("둘".utf8))
    #expect(try await server.receive() == Data("하나".utf8))
    #expect(try await server.receive() == Data("둘".utf8))

    try await server.send(Data(count: 200_000))
    #expect(try await client.receive().count == 200_000)
}

@Test("기다리다 취소해도 그 뒤에 온 프레임을 잃지 않는다")
func cancelledReceiveKeepsFrame() async throws {
    let (client, server, peer) = try await connectedPair()
    defer { client.close(); server.close(); peer.stop() }

    let waiting = Task { try await server.receive() }
    try await Task.sleep(for: .milliseconds(50))
    waiting.cancel()
    await #expect(throws: CancellationError.self) { try await waiting.value }

    try await client.send(Data("나중".utf8))
    #expect(try await server.receive() == Data("나중".utf8))
}

@Test("상대가 끊으면 받던 쪽이 closed 로 끝난다")
func closedByPeer() async throws {
    let (client, server, peer) = try await connectedPair()
    defer { server.close(); peer.stop() }

    let waiting = Task { try await server.receive() }
    client.close()
    await #expect(throws: TransportError.closed) { try await waiting.value }
}

@Test("아무도 듣지 않는 포트에는 기다리지 않고 실패한다")
func nobodyListening() async throws {
    let peer = try Peer()
    await peer.start()
    let port = peer.port
    peer.stop()
    try await Task.sleep(for: .milliseconds(100))

    let start = ContinuousClock.now
    await #expect(throws: TransportError.self) { try await DeckConnection(host: "127.0.0.1", port: port).open(timeout: .seconds(5)) }
    #expect(ContinuousClock.now - start < .seconds(2))
}
