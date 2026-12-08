import CryptoKit
import Deck
import Foundation
@testable import Session
import Testing

@Test("handler 가 보내는 메시지는 예제와 같다")
func encodeMatchesFixtures() {
    func same(_ message: Outgoing, _ fixture: String, sourceLocation: SourceLocation = #_sourceLocation) {
        #expect(parse(Codec.encode(message)) == Fixture.object(fixture), sourceLocation: sourceLocation)
    }
    let hello = Fixture.object("handler/hello.json")
    same(.hello(hostId: hello["host_id"] as! String, hostName: hello["host_name"] as! String, nonce: Fixture.bytes("handler/hello.json", "nonce")), "handler/hello.json")
    same(.auth(mac: Fixture.bytes("handler/auth.json", "mac")), "handler/auth.json")
    same(.pairBegin(commitment: Fixture.bytes("handler/pair_begin.json", "commitment")), "handler/pair_begin.json")
    same(.pairReveal(publicKey: Fixture.bytes("handler/pair_reveal.json", "public_key"), nonce: Fixture.bytes("handler/pair_reveal.json", "nonce")), "handler/pair_reveal.json")
    same(.pairConfirm, "handler/pair_confirm.json")
    same(.layout(exampleLayout, hash: "b7e2"), "handler/layout.json")
    same(.asset(hash: Fixture.string("handler/asset.json", "hash"), data: Fixture.bytes("handler/asset.json", "data")), "handler/asset.json")
    same(.update(exampleUpdate), "handler/update.json")
    same(.update(Update(id: "volume", set: Appearance(), reset: [.value])), "handler/update_reset.json")
    same(.media(exampleMedia), "handler/media.json")
    same(.media(nil), "handler/media_none.json")
    same(.layout(systemLayout, hash: "c3d9"), "handler/layout_system.json")
    same(.layout(volumeLayout, hash: "e5a1"), "handler/layout_volume.json")
    same(.stats(exampleStats), "handler/stats.json")
    same(.appUpdate(exampleApp), "handler/app_update.json")
    same(.chunk(hash: Fixture.string("handler/chunk.json", "hash"), offset: 0, data: Fixture.bytes("handler/chunk.json", "data")), "handler/chunk.json")
    same(.chunk(hash: Fixture.string("handler/chunk_rest.json", "hash"), offset: 64, data: Fixture.bytes("handler/chunk_rest.json", "data")), "handler/chunk_rest.json")
    same(.editResult(accepted: true, reason: nil), "handler/edit_result.json")
    same(.editResult(accepted: false, reason: "stale"), "handler/edit_result_stale.json")
    same(.power(screenOn: false), "handler/power.json")
    same(.ping, "handler/ping.json")
    same(.error(code: "auth_failed", message: "페어링된 컴퓨터가 아니다"), "error.json")

    same(.mirror(.sources(allowed: true, [
        MirrorSource(
            id: "display:1", kind: .display, name: "내장 디스플레이", app: nil, icon: nil, width: 1512, height: 982,
            thumb: Data(base64Encoded: (Fixture.object("handler/mirror_sources.json")["sources"] as! [NSDictionary])[0]["thumb"] as! String)
        ),
        MirrorSource(id: "window:4021", kind: .window, name: "회의록", app: "메모", icon: Fixture.string("handler/asset.json", "hash"), width: 1100, height: 820, thumb: nil),
    ])), "handler/mirror_sources.json")
    same(.mirror(.sources(allowed: false, [])), "handler/mirror_sources_denied.json")
    same(.mirror(.playing(stream: 1, width: 1280, height: 832)), "handler/mirror_state.json")
    same(.mirror(.ended(stream: 1)), "handler/mirror_state_ended.json")
    same(.mirror(.frame(stream: 1, seq: 0, key: true, data: Fixture.bytes("handler/mirror_frame.json", "data"))), "handler/mirror_frame.json")
}

@Test("덱이 보내는 메시지를 읽는다")
func decodeFixtures() throws {
    func read(_ fixture: String) throws -> Incoming? { try Codec.decode(Fixture.data(fixture)) }

    #expect(try read("app/hello.json") == .hello(DeviceHello(
        protocolVersion: 4,
        deviceId: "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30",
        nonce: Fixture.bytes("app/hello.json", "nonce"),
        screen: Screen(widthPx: 800, heightPx: 1280, density: 1.75),
        themes: [Theme(id: "vfd", name: "형광 표시창"), Theme(id: "cockpit", name: "조종석")],
        pairedHostId: "8f1c2d3e-4a5b-4c6d-8e7f-90a1b2c3d4e5",
        layoutHash: "b7e2",
        appVersion: "4.0.0"
    )))
    #expect(try read("app/auth.json") == .auth(mac: Fixture.bytes("app/auth.json", "mac")))
    #expect(try read("app/pair_public.json") == .pairPublic(publicKey: Fixture.bytes("app/pair_public.json", "public_key")))
    #expect(try read("app/pair_result.json") == .pairResult(accepted: true))
    #expect(try read("app/need_assets.json") == .needAssets(Fixture.object("app/need_assets.json")["hashes"] as! [String]))
    #expect(try read("app/press.json") == .press(id: "browser"))
    #expect(try read("app/rotate.json") == .rotate(rotation: 270))
    #expect(try read("app/volume.json") == .volume(level: 0.52))
    let file = exampleLayout.idle!.file!.hash
    #expect(try read("app/need_chunk.json") == .needChunk(hash: file, offset: 0))
    #expect(try read("app/need_chunk_rest.json") == .needChunk(hash: file, offset: 64))
    #expect(try read("app/editing.json") == .editing(active: true))
    #expect(try read("app/edit.json") == .edit(base: "b7e2", pages: [
        [Placement(id: "volume", x: 1, y: 0, w: 2), Placement(id: "cpu", x: 0, y: 1), Placement(id: "browser", x: 1, y: 1), Placement(id: "music", x: 0, y: 3, w: 3, h: 2)],
        [Placement(id: "memory", x: 0, y: 0)],
    ]))
    #expect(try read("app/mirror_sources.json") == .mirror(.sources))
    #expect(try read("app/mirror_start.json") == .mirror(.start(stream: 1, source: "display:1", maxPx: 1280)))
    #expect(try read("app/mirror_ack.json") == .mirror(.ack(stream: 1, seq: 0)))
    #expect(try read("app/mirror_stop.json") == .mirror(.stop(stream: 1)))
    #expect(try read("app/app_update_status.json") == .appUpdate(.installing))
    #expect(try read("app/app_update_failed.json") == .appUpdate(.failed("덱 앱을 설치하지 못했어요")))
    #expect(try read("app/pong.json") == .pong)
    #expect(try read("error.json") == .error(code: "auth_failed", message: "페어링된 컴퓨터가 아니다"))
}

@Test("페어링 전의 hello 는 빈 값이 null 이다")
func helloBeforePairing() throws {
    let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
    hello["paired_host_id"] = NSNull()
    hello["layout_hash"] = NSNull()
    guard case .hello(let device) = try Codec.decode(JSONSerialization.data(withJSONObject: hello)) else {
        Issue.record("hello 가 아니다")
        return
    }
    #expect(device.pairedHostId == nil && device.layoutHash == nil)
}

@Test("통신 규격이 다른 hello 는 바꾸지 않기로 한 필드만 읽는다")
func helloFromOtherProtocol() throws {
    let hello = Fixture.object("app/hello.json").mutableCopy() as! NSMutableDictionary
    hello["protocol"] = 5
    hello.removeObject(forKey: "screen")
    hello["themes"] = "모양이 바뀐 값"
    guard case .hello(let device) = try Codec.decode(JSONSerialization.data(withJSONObject: hello)) else {
        Issue.record("hello 가 아니다")
        return
    }
    #expect(device.protocolVersion == 5 && device.appVersion == "4.0.0" && device.deviceId == "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30")
}

@Test("모르는 type 은 무시하고, 해석할 수 없으면 badMessage 다")
func unknownAndBroken() throws {
    #expect(try Codec.decode(Data(#"{"type":"from_the_future","x":1}"#.utf8)) == nil)
    #expect(try Codec.decode(Data(#"{"type":"app_update_status","state":"from_the_future"}"#.utf8)) == nil)
    #expect(throws: SessionError.self) { try Codec.decode(Data("not json".utf8)) }
    #expect(throws: SessionError.self) { try Codec.decode(Data(#"{"type":"press"}"#.utf8)) }
    #expect(throws: SessionError.self) { try Codec.decode(Data(#"{"type":"pair_result","accepted":1}"#.utf8)) }
    #expect(throws: SessionError.self) { try Codec.decode(Data(#"{"type":"edit","base":"b","pages":[{"keys":[{"id":"a","x":0,"y":0,"w":1}]}]}"#.utf8)) }
}

@Test("layout 해시는 내용이 같으면 같고 다르면 다르다")
func layoutHash() {
    var other = exampleLayout
    other.rotation = 90
    var wider = exampleLayout
    wider.pages[0][3].w = 2
    var slower = exampleLayout
    slower.idle?.afterS = 600
    #expect(Codec.hash(exampleLayout) == Codec.hash(exampleLayout))
    #expect(Codec.hash(exampleLayout) != Codec.hash(other))
    #expect(Codec.hash(exampleLayout) != Codec.hash(wider))
    #expect(Codec.hash(exampleLayout) != Codec.hash(slower))
    #expect(Codec.hash(exampleLayout).count == 16)
}

@Test("코드 페어링 값이 예제와 같다")
func pairingMatchesFixture() throws {
    let mine = try P256.KeyAgreement.PrivateKey(rawRepresentation: Fixture.bytes("pairing.json", "handler_private_key"))
    let myPublic = mine.publicKey.x963Representation
    let nonce = Fixture.bytes("handler/pair_reveal.json", "nonce")
    let theirPublic = Fixture.bytes("app/pair_public.json", "public_key")
    #expect(myPublic == Fixture.bytes("handler/pair_reveal.json", "public_key"))
    #expect(PairingMath.commitment(handlerPublic: myPublic, nonce: nonce) == Fixture.bytes("handler/pair_begin.json", "commitment"))
    #expect(PairingMath.code(handlerPublic: myPublic, appPublic: theirPublic, nonce: nonce) == Fixture.string("pairing.json", "code"))

    let shared = try mine.sharedSecretFromKeyAgreement(with: P256.KeyAgreement.PublicKey(x963Representation: theirPublic))
    #expect(shared.withUnsafeBytes { Data($0) } == Fixture.bytes("pairing.json", "shared_secret"))
    #expect(PairingMath.key(shared: shared, nonce: nonce, handlerPublic: myPublic, appPublic: theirPublic) == Fixture.bytes("pairing.json", "key"))
}

@Test("auth 값이 예제와 같다")
func authMatchesFixture() {
    let handlerNonce = Fixture.bytes("handler/hello.json", "nonce")
    let appNonce = Fixture.bytes("app/hello.json", "nonce")
    #expect(PairingMath.mac(key: exampleKey, role: "handler", appNonce, handlerNonce) == Fixture.bytes("handler/auth.json", "mac"))
    #expect(PairingMath.mac(key: exampleKey, role: "app", handlerNonce, appNonce) == Fixture.bytes("app/auth.json", "mac"))
}

@Test("덱 앱 버전은 점으로 나눈 숫자를 앞에서부터 비교하고, 없으면 4.0.0 이다")
func versionOrder() {
    #expect(isNewer("4.1.0", than: "4.0.9"))
    #expect(isNewer("4.0.10", than: "4.0.9"))
    #expect(isNewer("5.0.0", than: "4.12.3"))
    #expect(isNewer("4.0.1", than: nil))
    #expect(!isNewer("4.0.0", than: nil))
    #expect(!isNewer("4.0.0", than: "4.0.0"))
    #expect(!isNewer("4.0", than: "4.0.0"))
    #expect(!isNewer("3.9.9", than: "4.0.0"))
    #expect(major("4.1.0") == 4 && major("x") == nil)
}
