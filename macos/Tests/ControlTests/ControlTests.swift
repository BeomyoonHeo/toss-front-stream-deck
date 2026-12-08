import Deck
import Foundation
import Testing
@testable import Control

private let profile = Profile(pages: [Page(keys: [Key(id: "system", action: .system, x: 0, y: 0, w: 2)])])

/// 같은 프로세스 안에서 이름 없는 XPC 리스너로 서버와 클라이언트를 잇는다.
private func connected(
    handle: @escaping ControlServer.Handler
) -> (server: ControlServer, client: ControlClient, states: AsyncStream<ControlState>) {
    let listener = NSXPCListener.anonymous()
    let server = ControlServer(listener: listener, requirement: nil, handle: handle)
    server.start()
    let (states, continuation) = AsyncStream.makeStream(of: ControlState.self)
    let client = ControlClient(connection: NSXPCConnection(listenerEndpoint: listener.endpoint), requirement: nil) { continuation.yield($0) }
    return (server, client, states)
}

@Suite("설정 앱과 에이전트 사이", .timeLimit(.minutes(1)))
struct ControlLink {
    @Test("요청을 넘기고 답을 돌려준다")
    func requestAndReply() async {
        let (requests, received) = AsyncStream.makeStream(of: ControlRequest.self)
        // 리스너의 delegate 는 약한 참조라 서버를 끝까지 잡아 둔다
        let (server, client, _) = connected { request in
            received.yield(request)
            return request == .unpair ? .failed("안 돼요") : .ok
        }
        defer {
            client.close()
            withExtendedLifetime(server) {}
        }

        var next = profile
        next.columns = 4
        #expect(await client.send(.setProfile(next)) == .ok)
        #expect(await client.send(.unpair) == .failed("안 돼요"))
        #expect(await client.send(.updateDeckApp) == .ok)
        var iterator = requests.makeAsyncIterator()
        #expect(await iterator.next() == .setProfile(next))
        #expect(await iterator.next() == .unpair)
        #expect(await iterator.next() == .updateDeckApp)
    }

    @Test("구독한 뒤로 에이전트가 보내는 상태를 받는다")
    func publishesToSubscribers() async {
        let box = ServerBox()
        let (server, client, states) = connected { request in
            // 구독 요청을 처리하는 동안 보내는 상태도 그 연결에 간다
            if request == .subscribe { box.server?.publish(ControlState(profile: profile, link: .notPaired)) }
            return .ok
        }
        box.server = server
        defer { client.close() }

        #expect(await client.send(.subscribe) == .ok)
        var iterator = states.makeAsyncIterator()
        #expect(await iterator.next() == ControlState(profile: profile, link: .notPaired))

        let stats = [Stat(id: "cpu", label: "CPU", value: "50%", level: 0.5)]
        let update = DeckUpdate(version: "4.1.0", step: .sending(0.5), required: true)
        server.publish(ControlState(profile: profile, link: .connected(deck: "tfdeck-1"), readings: Readings(stats: stats), deckUpdate: update))
        let state = await iterator.next()
        #expect(state?.link == .connected(deck: "tfdeck-1") && state?.readings.stats == stats && state?.deckUpdate == update)
    }

    @Test("시스템 위젯 값이 없던 예전 에이전트의 readings 도 읽는다")
    func oldReadings() throws {
        let old = try JSONDecoder().decode(Readings.self, from: Data(#"{"volume":0.5,"muted":false,"cpu":0.2,"memory":0.4}"#.utf8))
        #expect(old == Readings(volume: 0.5))
    }

    @Test("서명되지 않은 개발 빌드에는 서명 조건을 걸지 않는다")
    func unsignedHasNoRequirement() {
        #expect(sameTeamRequirement(identifier: "dev.tfdeck.mac") == nil)
    }
}

private final class ServerBox: @unchecked Sendable {
    var server: ControlServer?
}
