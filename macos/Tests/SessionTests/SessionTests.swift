import Deck
import Foundation
@testable import Session
import Testing
import Transport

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
    deck.encrypt()
}

/// 연결 직후 맨 먼저 오는 화면 상태. 시험의 Content 는 화면이 켜져 있다.
private func expectScreenOn(_ deck: FakeDeck) async throws {
    #expect(try await deck.receive() == ["type": "power", "screen_on": true] as NSDictionary)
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

    @Test("auth 뒤에 암호화하지 않았거나 틀린 프레임이 오면 badTag 로 끊는다", arguments: [false, true])
    func plainAfterAuth(forged: Bool) async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [], media: nil),
                outbound: AsyncStream { _ in }, handlers: Handlers(pressed: { _ in Issue.record("암호화하지 않은 누름을 처리했다") })
            )
        }

        try await deck.expect("handler/hello.json")
        try await deck.send("app/hello.json")
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")
        // 덱 쪽은 암호화를 켜지 않았다
        let press = Fixture.data("app/press.json")
        try await deck.connection.send(forged ? press + Data(count: 16) : press)

        await #expect(throws: TransportError.badTag) { try await flow.value }
    }
}

/// 페어링이 끝난 뒤 새 키로 auth 를 주고받고 암호화를 켠다. 그 전에 보낸 ping 은 건너뛴다.
private func deckAuthAfterPairing(_ deck: FakeDeck) async throws {
    let key = Fixture.bytes("pairing.json", "key")
    let handlerNonce = Fixture.bytes("handler/hello.json", "nonce")
    let appNonce = Fixture.bytes("app/hello.json", "nonce")
    var message = try await deck.receive()
    while message["type"] as? String == "ping" { message = try await deck.receive() }
    #expect(message["type"] as? String == "auth")
    #expect(message["mac"] as? String == PairingMath.mac(key: key, role: "handler", appNonce, handlerNonce).base64EncodedString())
    try await deck.send(json: ["type": "auth", "mac": PairingMath.mac(key: key, role: "app", handlerNonce, appNonce).base64EncodedString()])
    deck.encrypt(key: key)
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
        try await deckAuthAfterPairing(deck)

        #expect(try await flow.value == Fixture.bytes("pairing.json", "key"))
        // 새 키로 암호화를 켰으니 암호화한 프레임이 오간다
        try await deck.send("app/pong.json")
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
        // 승인 전에 온 ping 의 답이 auth 보다 먼저 간다
        try await deck.send("app/pong.json")
        try await deckAuthAfterPairing(deck)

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
                handlers: Handlers(asset: { $0 == iconHash ? icon : nil }, pressed: { pressed.yield($0) })
            )
        }

        try await deckSaysHelloAndAuth(deck)
        try await expectScreenOn(deck)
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

    @Test("시스템 위젯의 값은 layout 다음에 다시 보내고, 바뀌면 또 보낸다")
    func statsAfterLayout() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: systemLayout, updates: [], media: nil, stats: exampleStats),
                outbound: outbound, handlers: Handlers()
            )
        }

        try await deckSaysHelloAndAuth(deck)
        try await expectScreenOn(deck)
        let layout = try await deck.receive().mutableCopy() as! NSMutableDictionary
        layout["hash"] = "c3d9"
        #expect(layout == Fixture.object("handler/layout_system.json"))
        try await deck.expect("handler/media_none.json")
        try await deck.expect("handler/stats.json")

        push.yield(.stats(exampleStats))
        try await deck.expect("handler/stats.json")
        push.finish()
        try await flow.value
    }

    @Test("화면 상태는 연결 직후 layout 보다 먼저 보내고, 바뀌면 또 보낸다")
    func powerFirst() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [], media: nil, screenOn: false),
                outbound: outbound, handlers: Handlers()
            )
        }

        try await deckSaysHelloAndAuth(deck)
        try await deck.expect("handler/power.json")
        #expect(try await deck.receive()["type"] as? String == "layout")
        try await deck.expect("handler/media_none.json")

        push.yield(.power(screenOn: true))
        try await expectScreenOn(deck)
        push.yield(.power(screenOn: false))
        try await deck.expect("handler/power.json")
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
                outbound: outbound, handlers: Handlers()
            )
        }

        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["layout_hash"] = Codec.hash(exampleLayout)
        try await deck.send(json: hello)
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")
        deck.encrypt()

        try await expectScreenOn(deck)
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
                outbound: outbound, handlers: Handlers()
            )
        }

        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["layout_hash"] = Codec.hash(exampleLayout)
        try await deck.send(json: hello)
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")
        deck.encrypt()

        try await expectScreenOn(deck)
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
                outbound: outbound, handlers: Handlers()
            )
        }

        try await deckSaysHelloAndAuth(deck)
        let start = ContinuousClock.now
        await #expect(throws: SessionError.silent) { try await flow.value }
        #expect(ContinuousClock.now - start < .seconds(2))
    }

    @Test("ping 을 보내고 pong 을 받기까지 걸린 시간을 알린다")
    func roundTrip() async throws {
        let (session, deck) = try await connect(timing: Timing(ping: .milliseconds(100), silence: .seconds(5)))
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let (times, measured) = AsyncStream.makeStream(of: Duration.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [], media: nil),
                outbound: outbound, handlers: Handlers(pong: { measured.yield($0) })
            )
        }

        try await deckSaysHelloAndAuth(deck)
        while try await deck.receive()["type"] as? String != "ping" {}
        try await Task.sleep(for: .milliseconds(80))
        try await deck.send("app/pong.json")
        var iterator = times.makeAsyncIterator()
        let rtt = try #require(await iterator.next())
        #expect(rtt >= .milliseconds(80) && rtt < .seconds(1))
        push.finish()
        _ = try? await flow.value
    }

    @Test("앨범 그림은 곡 정보보다 먼저 보내고, 한 연결에서 같은 그림은 다시 보내지 않는다")
    func artBeforeMedia() async throws {
        let art = try #require(exampleMedia.art)
        let picture = Data([1, 2, 3])
        let (deck, push, flow) = try await connected(handlers: Handlers(asset: { $0 == art ? picture : nil }))
        defer { deck.close() }

        push.yield(.media(exampleMedia))
        let asset = try await deck.receive()
        #expect(asset["type"] as? String == "asset" && asset["hash"] as? String == art)
        #expect(asset["data"] as? String == picture.base64EncodedString())
        try await deck.expect("handler/media.json")

        // 같은 곡의 재생 위치만 바뀌어도 media 는 다시 가지만 그림은 다시 가지 않는다
        push.yield(.media(exampleMedia))
        try await deck.expect("handler/media.json")

        push.finish()
        try await flow.value
    }
}

/// hello·auth 를 마치고 layout, update, media 를 받은 상태의 세션
private func connected(
    handlers: Handlers, deckHasLayout: Bool = true
) async throws -> (deck: FakeDeck, push: AsyncStream<Outbound>.Continuation, flow: Task<Void, any Error>) {
    let (session, deck) = try await connect()
    let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
    let flow = Task {
        let greeting = try await greetAndAuthenticate(session)
        try await session.run(
            greeting, forceLayout: false,
            content: Content(layout: exampleLayout, updates: [exampleUpdate], media: nil),
            outbound: outbound, handlers: handlers
        )
    }
    try await deck.expect("handler/hello.json")
    let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
    hello["layout_hash"] = deckHasLayout ? Codec.hash(exampleLayout) : NSNull()
    try await deck.send(json: hello)
    try await deck.expect("handler/auth.json")
    try await deck.send("app/auth.json")
    deck.encrypt()
    try await expectScreenOn(deck)
    if !deckHasLayout { #expect(try await deck.receive()["type"] as? String == "layout") }
    try await deck.expect("handler/update.json")
    try await deck.expect("handler/media_none.json")
    return (deck, push, flow)
}

@Suite("대기 화면 파일", .timeLimit(.minutes(1)))
struct IdleChunks {
    private let handlers = Handlers(chunk: { hash, offset, length in
        hash == exampleLayout.idle?.file?.hash ? exampleIdleFile.dropFirst(offset).prefix(length) : nil
    })

    @Test("need_chunk 하나에 그 위치부터의 chunk 하나로 답한다")
    func servesChunks() async throws {
        let (deck, push, flow) = try await connected(handlers: handlers)
        defer { deck.close() }

        try await deck.send("app/need_chunk_rest.json")
        try await deck.expect("handler/chunk_rest.json")
        try await deck.send("app/need_chunk.json")
        let whole = try await deck.receive()
        #expect(whole["offset"] as? Int == 0)
        #expect(Data(base64Encoded: whole["data"] as! String) == exampleIdleFile)

        push.finish()
        try await flow.value
    }

    @Test("지금 layout 의 파일이 아니거나 파일 끝 이후를 달라면 답하지 않는다")
    func ignoresWrongRequests() async throws {
        let (presses, pressed) = AsyncStream.makeStream(of: String.self)
        var withPresses = handlers
        withPresses.pressed = { pressed.yield($0) }
        let (deck, push, flow) = try await connected(handlers: withPresses)
        defer { deck.close() }
        var pressIterator = presses.makeAsyncIterator()
        /// 덱의 메시지는 순서대로 처리되므로, 누름이 전해졌으면 그 앞의 요청에 답했을 것은 이미 보냈다.
        /// 그 뒤에 보낸 media 가 바로 오면 아무 답도 없었던 것이다.
        func expectNoAnswer(sourceLocation: SourceLocation = #_sourceLocation) async throws {
            try await deck.send("app/press.json")
            _ = await pressIterator.next()
            push.yield(.media(nil))
            #expect(try await deck.receive() == Fixture.object("handler/media_none.json"), sourceLocation: sourceLocation)
        }
        let file = exampleLayout.idle!.file!

        try await deck.send(json: ["type": "need_chunk", "hash": String(repeating: "0", count: 64), "offset": 0])
        try await deck.send(json: ["type": "need_chunk", "hash": file.hash, "offset": file.size])
        try await deck.send(json: ["type": "need_chunk", "hash": file.hash, "offset": -1])
        try await expectNoAnswer()

        // 대기 화면 파일이 없는 layout 으로 바꾸면 이전 파일도 주지 않는다
        var plain = exampleLayout
        plain.idle = nil
        push.yield(.content(Content(layout: plain, updates: [], media: nil)))
        #expect(try await deck.receive()["type"] as? String == "layout")
        try await deck.expect("handler/media_none.json")
        try await deck.send("app/need_chunk.json")
        try await expectNoAnswer()

        push.finish()
        try await flow.value
    }
}

@Suite("덱에서 편집", .timeLimit(.minutes(1)))
struct DeckEditing {
    @Test("기준 해시가 맞으면 넘기고, 받아들이면 edit_result 다음에 새 layout 과 상태를 보낸다")
    func accepted() async throws {
        let (edits, edited) = AsyncStream.makeStream(of: [[Placement]].self)
        let (modes, editing) = AsyncStream.makeStream(of: Bool.self)
        let (deck, push, flow) = try await connected(handlers: Handlers(editing: { editing.yield($0) }, edited: { edited.yield($0) }))
        defer { deck.close() }

        try await deck.send("app/editing.json")
        var modeIterator = modes.makeAsyncIterator()
        #expect(await modeIterator.next() == true)

        let edit = Fixture.object("app/edit.json").mutableCopy() as! NSMutableDictionary
        edit["base"] = Codec.hash(exampleLayout)
        try await deck.send(json: edit)
        var editIterator = edits.makeAsyncIterator()
        let pages = try #require(await editIterator.next())
        #expect(pages.map { $0.map(\.id) } == [["volume", "cpu", "browser", "music"], ["memory"]])

        var next = exampleLayout
        next.pages[0].remove(at: 2)
        push.yield(.edited(Content(layout: next, updates: [exampleUpdate], media: exampleMedia)))
        try await deck.expect("handler/edit_result.json")
        let layout = try await deck.receive()
        #expect(layout["hash"] as? String == Codec.hash(next))
        try await deck.expect("handler/update.json")
        try await deck.expect("handler/media.json")

        // 이제 새 layout 이 기준이라 이전 기준의 edit 는 늦은 것이다
        try await deck.send(json: edit)
        try await deck.expect("handler/edit_result_stale.json")

        push.finish()
        try await flow.value
    }

    @Test("기준 해시가 다르면 stale 로, 배치가 틀리면 invalid 로 거절한다")
    func rejected() async throws {
        let (edits, edited) = AsyncStream.makeStream(of: [[Placement]].self)
        let (deck, push, flow) = try await connected(handlers: Handlers(edited: { edited.yield($0) }))
        defer { deck.close() }

        try await deck.send("app/edit.json")
        try await deck.expect("handler/edit_result_stale.json")

        let edit = Fixture.object("app/edit.json").mutableCopy() as! NSMutableDictionary
        edit["base"] = Codec.hash(exampleLayout)
        try await deck.send(json: edit)
        var iterator = edits.makeAsyncIterator()
        _ = await iterator.next()
        push.yield(.edited(nil))
        #expect(try await deck.receive() == ["type": "edit_result", "accepted": false, "reason": "invalid"])

        push.finish()
        try await flow.value
    }
}

@Suite("화면 미러링", .timeLimit(.minutes(1)))
struct Mirroring {
    @Test("덱의 미러링 요청을 넘기고, 목록과 상태와 프레임을 예제대로 보낸다")
    func requestsAndReplies() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let (requests, request) = AsyncStream.makeStream(of: MirrorRequest.self)
        let flow = Task {
            let greeting = try await greetAndAuthenticate(session)
            try await session.run(
                greeting, forceLayout: false,
                content: Content(layout: exampleLayout, updates: [], media: nil),
                outbound: outbound, handlers: Handlers(mirror: { request.yield($0) })
            )
        }
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["layout_hash"] = Codec.hash(exampleLayout)
        try await deck.expect("handler/hello.json")
        try await deck.send(json: hello)
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")
        deck.encrypt()
        // 연결 직후의 상태
        try await expectScreenOn(deck)
        try await deck.expect("handler/media_none.json")

        var asked = requests.makeAsyncIterator()
        for name in ["app/mirror_sources.json", "app/mirror_start.json", "app/mirror_ack.json", "app/mirror_stop.json"] {
            try await deck.send(name)
        }
        #expect(await asked.next() == .sources)
        #expect(await asked.next() == .start(stream: 1, source: "display:1", maxPx: 1280))
        #expect(await asked.next() == .ack(stream: 1, seq: 0))
        #expect(await asked.next() == .stop(stream: 1))

        push.yield(.mirror(.sources(allowed: false, [])))
        push.yield(.mirror(.playing(stream: 1, width: 1280, height: 832)))
        push.yield(.mirror(.frame(stream: 1, seq: 0, key: true, data: Fixture.bytes("handler/mirror_frame.json", "data"))))
        try await deck.expect("handler/mirror_sources_denied.json")
        try await deck.expect("handler/mirror_state.json")
        try await deck.expect("handler/mirror_frame.json")
        push.finish()
        try await flow.value
    }
}

@Suite("덱 앱 업데이트", .timeLimit(.minutes(1)))
struct AppUpdates {
    /// 덱 앱 조각을 꺼내 주고, 덱이 알려 온 것을 모은다
    private static func handlers() -> (Handlers, AsyncStream<UpdateProgress>) {
        let (progress, report) = AsyncStream.makeStream(of: UpdateProgress.self)
        return (Handlers(
            appChunk: { offset, length in exampleAppFile.dropFirst(offset).prefix(length) },
            updating: { report.yield($0) }
        ), progress)
    }

    private static func needApp(_ offset: Int) -> NSDictionary {
        ["type": "need_chunk", "hash": exampleApp.hash, "offset": offset]
    }

    @Test("덱 앱을 보내고 need_chunk 에 조각으로 답하며, 덱이 알려 온 것을 넘긴다")
    func sendsApp() async throws {
        let (handlers, progress) = Self.handlers()
        let (deck, push, flow) = try await connected(handlers: handlers)
        defer { deck.close() }
        var reported = progress.makeAsyncIterator()

        push.yield(.appUpdate(exampleApp))
        try await deck.expect("handler/app_update.json")
        try await deck.send(json: Self.needApp(0))
        let whole = try await deck.receive()
        #expect(whole["hash"] as? String == exampleApp.hash && whole["offset"] as? Int == 0)
        #expect(Data(base64Encoded: whole["data"] as! String) == exampleAppFile)
        #expect(await reported.next() == .received(0))

        try await deck.send("app/app_update_failed.json")
        #expect(await reported.next() == .failed("덱 앱을 설치하지 못했어요"))
        try await deck.send("app/app_update_status.json")
        #expect(await reported.next() == .installing)

        push.finish()
        try await flow.value
    }

    @Test("통신 규격이 다른 덱은 greet 에서 거절하지 않고, 부른 쪽이 refuse 하면 unsupported_protocol 이다")
    func refuseOther() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let flow = Task {
            let greeting = try await session.greet(otherProtocol: true)
            #expect(greeting.otherProtocol)
            try await session.refuse(greeting)
        }
        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["protocol"] = 5
        try await deck.send(json: hello)
        #expect(try await deck.receive()["code"] as? String == "unsupported_protocol")
        await #expect(throws: SessionError.unsupportedProtocol(5)) { try await flow.value }
    }

    @Test("통신 규격이 다른 덱과는 화면을 보내지 않고 덱 앱을 올리는 메시지만 주고받는다")
    func updateOnly() async throws {
        let (session, deck) = try await connect()
        defer { deck.close() }
        let (handlers, progress) = Self.handlers()
        let (presses, pressed) = AsyncStream.makeStream(of: String.self)
        var withPresses = handlers
        withPresses.pressed = { pressed.yield($0) }
        let (outbound, push) = AsyncStream.makeStream(of: Outbound.self)
        let flow = Task {
            let greeting = try await session.greet(otherProtocol: true)
            try await session.authenticate(greeting, key: exampleKey)
            try await session.run(
                greeting, forceLayout: true, content: Content(layout: exampleLayout, updates: [exampleUpdate], media: nil),
                outbound: outbound, handlers: withPresses
            )
        }
        try await deck.expect("handler/hello.json")
        let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
        hello["protocol"] = 3
        hello.removeObject(forKey: "screen")
        try await deck.send(json: hello)
        try await deck.expect("handler/auth.json")
        try await deck.send("app/auth.json")
        deck.encrypt()

        // 화면 상태와 layout 은 보내지 않고, 다른 메시지도 보내지 않는다
        push.yield(.media(nil))
        push.yield(.power(screenOn: false))
        push.yield(.appUpdate(exampleApp))
        try await deck.expect("handler/app_update.json")

        // 누름과 읽을 수 없는 메시지는 무시한다
        try await deck.send("app/press.json")
        try await deck.send(json: ["type": "press"])
        try await deck.send(json: ["type": "need_chunk", "hash": exampleLayout.idle!.file!.hash, "offset": 0])
        try await deck.send(json: Self.needApp(8))
        let rest = try await deck.receive()
        #expect(rest["offset"] as? Int == 8 && Data(base64Encoded: rest["data"] as! String) == exampleAppFile.dropFirst(8))
        var reported = progress.makeAsyncIterator()
        #expect(await reported.next() == .received(8))

        try await deck.send("app/app_update_status.json")
        #expect(await reported.next() == .installing)
        pressed.finish()
        var pressIterator = presses.makeAsyncIterator()
        #expect(await pressIterator.next() == nil)

        push.finish()
        try await flow.value
    }
}
