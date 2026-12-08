import CryptoKit
import Deck
import Foundation
import Network
@testable import Session
import Testing
import Transport

/// 저장소의 `protocol/fixtures`. 세 구현이 같은 파일로 테스트한다.
enum Fixture {
    static let root = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent() // SessionTests
        .deletingLastPathComponent() // Tests
        .deletingLastPathComponent() // macos
        .deletingLastPathComponent()
        .appending(path: "protocol/fixtures")

    static func data(_ name: String) -> Data { try! Data(contentsOf: root.appending(path: name)) }
    static func object(_ name: String) -> NSDictionary { parse(data(name)) }
    static func string(_ name: String, _ field: String) -> String { object(name)[field] as! String }
    static func bytes(_ name: String, _ field: String) -> Data { Data(base64Encoded: string(name, field))! }
}

func parse(_ data: Data) -> NSDictionary {
    try! JSONSerialization.jsonObject(with: data) as! NSDictionary
}

/// handler/layout.json 과 같은 layout
let exampleLayout: Layout = {
    let layout = Fixture.object("handler/layout.json")
    let keys = (layout["pages"] as! [NSDictionary])[0]["keys"] as! [Any]
    let icon = { (i: Int) in (keys[i] as! NSDictionary)["icon"] as? String }
    let file = layout.value(forKeyPath: "idle.file") as! NSDictionary
    return Layout(rotation: 0, columns: 3, rows: 5, theme: "vfd", pages: [
        [
            LayoutKey(id: "browser", x: 0, y: 0, appearance: Appearance(icon: icon(0), label: "브라우저")),
            LayoutKey(id: "volume", x: 1, y: 0, w: 2, appearance: Appearance(icon: icon(1), tint: true, label: "볼륨", value: "--", level: 0)),
            LayoutKey(id: "mute", x: 0, y: 1, appearance: Appearance(label: "음소거", on: false)),
            LayoutKey(id: "cpu", x: 1, y: 1, appearance: Appearance(label: "CPU")),
            LayoutKey(id: "music", media: true, x: 0, y: 3, w: 3, h: 2, buttons: .small),
        ],
        [LayoutKey(id: "memory", x: 0, y: 0, appearance: Appearance(label: "메모리"))],
    ], idle: IdleSetting(afterS: 300, file: IdleFile(hash: file["hash"] as! String, kind: .image, size: file["size"] as! Int)))
}()

/// handler/layout.json 의 대기 화면 파일. handler/chunk.json 과 handler/chunk_rest.json 의 data 를 이은 것이다.
let exampleIdleFile = Fixture.bytes("handler/chunk.json", "data") + Fixture.bytes("handler/chunk_rest.json", "data")

/// handler/app_update.json 의 덱 앱. 내용은 이 문자열의 바이트다.
let exampleAppFile = Data("TF Deck 덱 앱 예제".utf8)
let exampleApp = DeckApp(version: "4.1.0", hash: Fixture.string("handler/app_update.json", "hash"), size: exampleAppFile.count)

/// handler/update.json, handler/media.json 과 같은 값
let exampleUpdate = Update(id: "volume", set: Appearance(value: "45%", on: false, level: 0.45))
let exampleMedia = MediaInfo(
    app: "Spotify", title: "곡 제목", artist: "아티스트", art: Fixture.object("handler/media.json").value(forKeyPath: "session.art") as? String,
    playing: true, positionMs: 63000, durationMs: 215000
)

/// handler/layout_volume.json 과 같은 값
let volumeLayout = Layout(rotation: 0, columns: 3, rows: 5, theme: "vfd", pages: [[
    LayoutKey(id: "volume", volume: true, x: 1, y: 1, appearance: Appearance(label: "볼륨", value: "--", on: false, level: 0)),
]])

/// handler/layout_system.json, handler/stats.json 과 같은 값
let systemLayout = Layout(rotation: 0, columns: 3, rows: 5, theme: "vfd", pages: [[LayoutKey(id: "system", system: true, x: 0, y: 0, w: 3, h: 2)]])
let exampleStats = [
    Stat(id: "cpu", label: "CPU", value: "12%", level: 0.12),
    Stat(id: "temperature", label: "온도", value: "51°C", level: 0.51),
    Stat(id: "power", label: "전력", value: "6W"),
]

/// handler/pair.json 의 키. 예제의 auth 값이 이 키로 계산돼 있다.
let exampleKey = Fixture.bytes("handler/pair.json", "key")

/// 루프백에서 handler 의 접속을 받는 가짜 덱. 규격의 덱 쪽을 테스트가 한 줄씩 말한다.
final class FakeDeck: @unchecked Sendable {
    private let listener: NWListener
    private let queue = DispatchQueue(label: "test.fake-deck")
    private var waiting: CheckedContinuation<NWConnection, Never>?
    private var incoming: [NWConnection] = []
    private(set) var connection: DeckConnection!

    init() throws {
        let parameters = NWParameters.tcp
        parameters.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: .any)
        listener = try NWListener(using: parameters)
    }

    var port: UInt16 { listener.port!.rawValue }

    func start() async {
        await withCheckedContinuation { (ready: CheckedContinuation<Void, Never>) in
            listener.stateUpdateHandler = { if case .ready = $0 { ready.resume() } }
            listener.newConnectionHandler = { [self] c in
                if let waiting { self.waiting = nil; waiting.resume(returning: c) } else { incoming.append(c) }
            }
            listener.start(queue: queue)
        }
        listener.stateUpdateHandler = nil
    }

    func accept() async throws {
        let raw = await withCheckedContinuation { continuation in
            queue.async { [self] in
                if incoming.isEmpty { waiting = continuation } else { continuation.resume(returning: incoming.removeFirst()) }
            }
        }
        connection = DeckConnection(raw)
        try await connection.open()
    }

    /// auth 를 주고받은 뒤처럼 암호화를 켠다. [key] 는 페어링 키다.
    func encrypt(key: Data = exampleKey) {
        let keys = PairingMath.frameKeys(
            key: key, handlerNonce: Fixture.bytes("handler/hello.json", "nonce"), appNonce: Fixture.bytes("app/hello.json", "nonce")
        )
        connection.startEncrypting(send: keys.app, receive: keys.handler)
    }

    func send(_ fixture: String) async throws { try await connection.send(Fixture.data(fixture)) }
    func send(json: NSDictionary) async throws { try await connection.send(JSONSerialization.data(withJSONObject: json)) }
    func receive() async throws -> NSDictionary { parse(try await connection.receive()) }

    /// 다음 메시지가 예제 파일과 같은지 본다.
    func expect(_ fixture: String, sourceLocation: SourceLocation = #_sourceLocation) async throws {
        #expect(try await receive() == Fixture.object(fixture), sourceLocation: sourceLocation)
    }

    func close() {
        connection?.close()
        listener.cancel()
    }
}

/// 예제의 nonce 와 비밀 키를 쓰는 세션과, 그 세션이 접속한 가짜 덱
func connect(timing: Timing = Timing(ping: .seconds(60), silence: .seconds(60))) async throws -> (DeckSession, FakeDeck) {
    let deck = try FakeDeck()
    await deck.start()
    let client = DeckConnection(host: "127.0.0.1", port: deck.port)
    try await client.open()
    try await deck.accept()
    let hello = Fixture.object("handler/hello.json")
    let session = DeckSession(
        connection: client,
        host: HostIdentity(id: hello["host_id"] as! String, name: hello["host_name"] as! String),
        timing: timing,
        newNonce: { Fixture.bytes("handler/hello.json", "nonce") },
        newPairing: {
            let key = try! P256.KeyAgreement.PrivateKey(rawRepresentation: Fixture.bytes("pairing.json", "handler_private_key"))
            return (key, Fixture.bytes("handler/pair_reveal.json", "nonce"))
        }
    )
    return (session, deck)
}

