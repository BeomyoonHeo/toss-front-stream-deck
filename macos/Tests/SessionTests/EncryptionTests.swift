import CryptoKit
import Foundation
@testable import Session
import Testing
import Transport

/// 예제 값은 protocol/tools/encryption.py 로 따로 계산한 것이다.
@Suite("프레임 암호화", .timeLimit(.minutes(1)))
struct Encryption {
    private let keys = PairingMath.frameKeys(
        key: exampleKey, handlerNonce: Fixture.bytes("handler/hello.json", "nonce"), appNonce: Fixture.bytes("app/hello.json", "nonce")
    )

    /// 한 방향의 예제 프레임을 순번대로
    private func frames(from role: String) -> [(body: Data, sealed: Data)] {
        (Fixture.object("encryption.json")["frames"] as! [NSDictionary])
            .filter { $0["from"] as? String == role }
            .sorted { ($0["sequence"] as! Int) < ($1["sequence"] as! Int) }
            .map { (Data(($0["body"] as! String).utf8), Data(base64Encoded: $0["frame"] as! String)!) }
    }

    private func bytes(_ key: SymmetricKey) -> Data { key.withUnsafeBytes { Data($0) } }

    @Test("방향마다의 키가 예제와 같다")
    func frameKeys() {
        #expect(bytes(keys.handler) == Fixture.bytes("encryption.json", "handler_frame_key"))
        #expect(bytes(keys.app) == Fixture.bytes("encryption.json", "app_frame_key"))
    }

    @Test("순번대로 암호화한 프레임이 예제와 같고, 풀면 본문이 나온다")
    func sealAndOpen() {
        for (role, key) in [("handler", keys.handler), ("app", keys.app)] {
            var sealer = FrameCipher(key: key)
            var opener = FrameCipher(key: key)
            for frame in frames(from: role) {
                let sealed = sealer.seal(frame.body)
                #expect(sealed == frame.sealed)
                #expect(opener.open(sealed) == frame.body)
            }
        }
    }

    @Test("태그가 틀리거나 짧으면 풀지 않는다")
    func rejects() {
        var sealer = FrameCipher(key: keys.handler)
        let sealed = sealer.seal(Data(#"{"type":"ping"}"#.utf8))
        var other = FrameCipher(key: keys.app)
        #expect(other.open(sealed) == nil)
        var changed = sealed
        changed[0] ^= 1
        var same = FrameCipher(key: keys.handler)
        #expect(same.open(changed) == nil)
        var short = FrameCipher(key: keys.handler)
        #expect(short.open(Data(count: 15)) == nil)
    }

    @Test("암호화를 켠 연결은 예제와 같은 프레임을 주고받는다")
    func wire() async throws {
        let deck = try FakeDeck()
        await deck.start()
        defer { deck.close() }
        let client = DeckConnection(host: "127.0.0.1", port: deck.port)
        try await client.open()
        defer { client.close() }
        try await deck.accept()
        client.startEncrypting(send: keys.handler, receive: keys.app)

        for (handler, app) in zip(frames(from: "handler"), frames(from: "app")) {
            try await client.send(handler.body)
            #expect(try await deck.connection.receive() == handler.sealed)
            try await deck.connection.send(app.sealed)
            #expect(try await client.receive() == app.body)
        }
    }

    @Test("같은 프레임을 다시 보내면 badTag 로 끊긴다")
    func replay() async throws {
        let deck = try FakeDeck()
        await deck.start()
        defer { deck.close() }
        let client = DeckConnection(host: "127.0.0.1", port: deck.port)
        try await client.open()
        defer { client.close() }
        try await deck.accept()
        client.startEncrypting(send: keys.handler, receive: keys.app)

        let first = try #require(frames(from: "app").first)
        try await deck.connection.send(first.sealed)
        try await deck.connection.send(first.sealed)
        #expect(try await client.receive() == first.body)
        await #expect(throws: TransportError.badTag) { try await client.receive() }
    }
}
