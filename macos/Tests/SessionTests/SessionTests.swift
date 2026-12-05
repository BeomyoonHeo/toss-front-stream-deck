import Deck
import Foundation
@testable import Session
import Testing

/// hello 와 auth 까지 하고 그 결과를 돌려준다.
private func greetAndAuthenticate(_ session: DeckSession) async throws -> Greeting {
    let greeting = try await session.greet()
    try await session.authenticate(greeting, key: exampleKey)
    return greeting
}

private func deckSaysHelloAndAuth(_ deck: FakeDeck) async throws {
    try await deck.expect("handler/hello.json")
    try await deck.send("app/hello.json")
    try await deck.expect("handler/auth.json")
    try await deck.send("app/auth.json")
}

@Suite("접속과 인증", .timeLimit(.minutes(1)))
struct Connecting {
    @Test("hello 와 auth 가 예제와 같다")
    func helloAndAuth() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task { try await greetAndAuthenticate(session) }

        try await deckSaysHelloAndAuth(deck)
        #expect(try await flow.value.device.deviceId == "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30")
    }

    @Test("덱의 auth 가 틀리면 auth_failed 를 보내고 끝낸다")
    func wrongDeck() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task { try await greetAndAuthenticate(session) }

        try await deck.expect("handler/hello.json")
        try await deck.send("app/hello.json")
        try await deck.expect("handler/auth.json")
        try await deck.send(json: ["type": "auth", "mac": Data(count: 32).base64EncodedString()])

        #expect(try await deck.receive()["code"] as? String == "auth_failed")
        await #expect(throws: SessionError.authFailed) { try await flow.value }
    }

    @Test("덱이 error 로 거절하면 그 code 로 끝난다")
    func refusedByDeck() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task { try await greetAndAuthenticate(session) }

        try await deck.expect("handler/hello.json")
        try await deck.send("app/hello.json")
        try await deck.expect("handler/auth.json")
        try await deck.send(json: ["type": "error", "code": "not_paired", "message": "먼저 페어링해야 한다"])

        await #expect(throws: SessionError.refused(code: "not_paired", message: "먼저 페어링해야 한다")) { try await flow.value }
    }

    @Test("protocol 이 다른 덱은 unsupported_protocol 로 끝낸다")
    func otherProtocol() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task { try await session.greet() }

        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["protocol"] = 2
        try await deck.send(json: hello)

        #expect(try await deck.receive()["code"] as? String == "unsupported_protocol")
        await #expect(throws: SessionError.unsupportedProtocol(2)) { try await flow.value }
    }
}

@Suite("코드 페어링", .timeLimit(.minutes(1)))
struct Pairing {
    /// 공개 키를 밝히는 데까지 덱 쪽을 진행한다.
    private func deckUntilReveal(_ deck: FakeDeck) async throws {
        try await deck.expect("handler/hello.json")
        try await deck.send("app/hello.json")
        try await deck.expect("handler/pair_begin.json")
        try await deck.send("app/pair_public.json")
        try await deck.expect("handler/pair_reveal.json")
    }

    @Test("예제와 같은 메시지를 보내고, 양쪽이 승인하면 예제의 키를 돌려준다")
    func bothApprove() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (codes, shown) = AsyncStream.makeStream(of: String.self)
        let flow = Task {
            try await session.pair(try await session.greet()) { code in
                shown.yield(code)
                return true
            }
        }

        try await deckUntilReveal(deck)
        var iterator = codes.makeAsyncIterator()
        #expect(await iterator.next() == Fixture.string("pairing.json", "code"))
        try await deck.expect("handler/pair_confirm.json")
        try await deck.send("app/pair_result.json")

        #expect(try await flow.value == Fixture.bytes("pairing.json", "key"))
    }

    @Test("사람의 답을 기다리는 동안 ping 을 보낸다")
    func pingsWhileWaiting() async throws {
        let (session, deck) = try await connect(timing: Timing(ping: .milliseconds(100), silence: .seconds(1)))
        defer { deck.close() }
        let flow = Task {
            try await session.pair(try await session.greet()) { _ in
                try? await Task.sleep(for: .milliseconds(1500))
                return true
            }
        }

        try await deckUntilReveal(deck)
        var pings = 0
        while true {
            let message = try await deck.receive()
            if message["type"] as? String == "pair_confirm" { break }
            #expect(message["type"] as? String == "ping")
            pings += 1
            try await deck.send("app/pong.json")
        }
        try await deck.send("app/pair_result.json")

        // 확인은 침묵 한도(1초)보다 오래 걸렸지만 pong 이 오가서 끊기지 않았다
        #expect(try await flow.value.count == 32)
        #expect(pings >= 10)
    }

    @Test("덱에서 거절하면 Mac 의 확인을 거두고 pairingRejected 다")
    func deckRejects() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (events, record) = AsyncStream.makeStream(of: String.self)
        let flow = Task {
            try await session.pair(try await session.greet()) { _ in
                do {
                    try await Task.sleep(for: .seconds(30))
                } catch {
                    record.yield("거둠")
                }
                return false
            }
        }

        try await deckUntilReveal(deck)
        try await deck.send(json: ["type": "pair_result", "accepted": false])

        await #expect(throws: SessionError.pairingRejected) { try await flow.value }
        var iterator = events.makeAsyncIterator()
        #expect(await iterator.next() == "거둠")
    }

    @Test("Mac 에서 거절하면 pair_rejected 를 보낸다")
    func personRejects() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task { try await session.pair(try await session.greet()) { _ in false } }

        try await deckUntilReveal(deck)
        #expect(try await deck.receive()["code"] as? String == "pair_rejected")
        await #expect(throws: SessionError.pairingCancelled) { try await flow.value }
    }

    @Test("Mac 이 승인하기 전에 온 승인은 받지 않는다")
    func earlyApproval() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task {
            try await session.pair(try await session.greet()) { _ in
                try? await Task.sleep(for: .seconds(30))
                return true
            }
        }

        try await deckUntilReveal(deck)
        try await deck.send("app/pair_result.json")

        #expect(try await deck.receive()["code"] as? String == "bad_message")
        await #expect(throws: SessionError.self) { try await flow.value }
    }

    @Test("곡선 위의 점이 아닌 공개 키는 pair_failed 로 끝낸다")
    func badPublicKey() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task { try await session.pair(try await session.greet()) { _ in true } }

        try await deck.expect("handler/hello.json")
        try await deck.send("app/hello.json")
        try await deck.expect("handler/pair_begin.json")
        var key = Fixture.bytes("app/pair_public.json", "public_key")
        key[64] ^= 1
        try await deck.send(json: ["type": "pair_public", "public_key": key.base64EncodedString()])

        #expect(try await deck.receive()["code"] as? String == "pair_failed")
        await #expect(throws: SessionError.self) { try await flow.value }
    }
}

@Suite("연결된 동안", .timeLimit(.minutes(1)))
struct Running {
    @Test("layout, update, media 를 보내고 need_assets 와 press 를 처리한다")
    func fullExchange() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let (presses, pressed) = AsyncStream.makeStream(of: String.self)
        let iconHash = Fixture.string("handler/asset.json", "hash")
        let icon = Fixture.bytes("handler/asset.json", "data")
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [exampleUpdate], media: exampleMedia),
                outbound: outbound,
                assets: { $0 == iconHash ? icon : nil },
                pressed: { pressed.yield($0) }
            )
        }

        try await deckSaysHelloAndAuth(deck)
        // app/hello.json 의 layout_hash("b7e2")는 이 layout 의 해시가 아니라서 layout 이 간다
        let layout = try await deck.receive().mutableCopy() as! NSMutableDictionary
        #expect(layout["hash"] as? String == Codec.hash(exampleLayout))
        layout["hash"] = "b7e2"
        #expect(layout == Fixture.object("handler/layout.json"))
        try await deck.expect("handler/update.json")
        try await deck.expect("handler/media.json")

        // 두 번째 해시는 가진 것이 없어서 첫 번째만 간다
        try await deck.send("app/need_assets.json")
        try await deck.expect("handler/asset.json")

        try await deck.send("app/press.json")
        var iterator = presses.makeAsyncIterator()
        #expect(await iterator.next() == "browser")

        push.yield(.update(Update(id: "volume", set: Appearance(), reset: [.value])))
        try await deck.expect("handler/update_reset.json")
        push.yield(.media(nil))
        try await deck.expect("handler/media_none.json")

        push.finish()
        try await flow.value
    }

    @Test("덱이 같은 layout 을 갖고 있으면 다시 보내지 않는다")
    func sameLayout() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [exampleUpdate], media: nil),
                outbound: outbound, assets: { _ in nil }, pressed: { _ in }
            )
        }

        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["layout_hash"] = Codec.hash(exampleLayout)
        try await deck.send(json: hello)
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")

        try await deck.expect("handler/update.json")
        push.finish()
        try await flow.value
    }

    @Test("방금 페어링했으면 해시가 같아도 layout 을 보낸다")
    func layoutAfterPairing() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: true,
                content: Content(layout: exampleLayout, updates: [], media: nil),
                outbound: outbound, assets: { _ in nil }, pressed: { _ in }
            )
        }

        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["layout_hash"] = Codec.hash(exampleLayout)
        try await deck.send(json: hello)
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")

        #expect(try await deck.receive()["type"] as? String == "layout")
        push.finish()
        try await flow.value
    }

    @Test("pong 이 오지 않으면 침묵 한도 뒤에 끊는다")
    func silentDeck() async throws {
        let (session, deck) = try await connect(timing: Timing(ping: .milliseconds(100), silence: .milliseconds(500)))
        defer { deck.close() }
        let (outbound, _) = AsyncStream.makeStream(of: Outbound.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [], media: nil),
                outbound: outbound, assets: { _ in nil }, pressed: { _ in }
            )
        }

        try await deckSaysHelloAndAuth(deck)
        let start = ContinuousClock.now
        await #expect(throws: SessionError.silent) { try await flow.value }
        #expect(ContinuousClock.now - start < .seconds(2))
    }
}
