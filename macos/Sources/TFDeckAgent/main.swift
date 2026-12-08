import Foundation
import Network
import Store

// 개발용 환경 변수
//   TFDECK_DECK=127.0.0.1:47801  mDNS 대신 이 주소의 덱에 접속한다 (에뮬레이터)
//   TFDECK_STORE=/tmp/…           저장 위치를 바꾼다
//   TFDECK_MEDIAREMOTE=/tmp/…     곡 정보 어댑터가 있는 폴더 (번들에서는 Resources/MediaRemoteAdapter)
// 개발용 인자
//   --pair                        터미널에서 코드 페어링을 한 뒤 그대로 이어 간다
//   --idle <파일|off>             대기 화면을 사진·GIF·동영상으로 바꾸거나 끈다
//   --idle-after <초>             대기 화면까지 기다리는 시간 (10 이상)
//   --update-deck                 연결되면 앱에 든 덱 앱을 덱에 보낸다 (설정 앱의 덱 앱 업데이트와 같다)
let environment = ProcessInfo.processInfo.environment
let fixedDeck = environment["TFDECK_DECK"].flatMap { text -> NWEndpoint? in
    let parts = text.split(separator: ":")
    guard parts.count == 2, let port = NWEndpoint.Port(String(parts[1])) else { return nil }
    return .hostPort(host: NWEndpoint.Host(String(parts[0])), port: port)
}
let mediaAdapter = environment["TFDECK_MEDIAREMOTE"].map { URL(fileURLWithPath: $0) }
    ?? Bundle.main.resourceURL?.appending(path: "MediaRemoteAdapter")
let store = environment["TFDECK_STORE"].map { Store(directory: URL(fileURLWithPath: $0)) } ?? Store()

let agent: Agent
do {
    agent = try Agent(store: store, fixedDeck: fixedDeck, mediaAdapter: mediaAdapter)
} catch {
    log("시작하지 못함: \(error)")
    exit(1)
}
agent.start()
agent.updateDeckOnConnect = CommandLine.arguments.contains("--update-deck")
/// `--이름 값` 의 값
func argument(_ name: String) -> String? {
    guard let i = CommandLine.arguments.firstIndex(of: name), i + 1 < CommandLine.arguments.count else { return nil }
    return CommandLine.arguments[i + 1]
}

Task {
    let idleSource = argument("--idle")
    let idleAfter = argument("--idle-after").flatMap(Int.init)
    if idleSource != nil || idleAfter != nil {
        do {
            try await agent.changeIdle(source: idleSource, after: idleAfter)
        } catch {
            log("대기 화면을 바꾸지 못함: \(error)")
            exit(1)
        }
    }
    if CommandLine.arguments.contains("--pair") {
        do {
            try await agent.pairFromTerminal()
        } catch {
            log("페어링 끝: \(error)")
        }
    }
    await agent.keepConnected()
}
// Timer 와 AppKit 알림이 돌도록 메인 런루프를 돌린다 (dispatchMain 으로는 Timer 가 돌지 않는다)
RunLoop.main.run()
