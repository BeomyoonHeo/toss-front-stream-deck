import CryptoKit
import Deck
import Foundation
import Store
import Testing

private func temporaryStore() -> Store {
    Store(directory: FileManager.default.temporaryDirectory.appending(path: "tfdeck-store-\(UUID().uuidString)"))
}

@Test("host_id 는 처음에 만들고 그 뒤로는 같다")
func hostIdIsStable() throws {
    let store = temporaryStore()
    defer { try? FileManager.default.removeItem(at: store.directory) }
    let id = try store.hostId()
    #expect(UUID(uuidString: id) != nil)
    #expect(try store.hostId() == id)
    #expect(try Store(directory: store.directory).hostId() == id)
}

@Test("프로필을 저장하고 다시 읽는다")
func profileRoundTrip() throws {
    let store = temporaryStore()
    defer { try? FileManager.default.removeItem(at: store.directory) }
    #expect(try store.profile() == nil)
    try store.save(Profile.starter)
    #expect(try store.profile() == Profile.starter)
}

@Test("페어링은 나만 읽을 수 있는 파일에 두고, 지울 수 있다")
func pairingIsPrivate() throws {
    let store = temporaryStore()
    defer { try? FileManager.default.removeItem(at: store.directory) }
    let paired = PairedDeck(deviceId: "3a90", name: "tfdeck-3a90", key: Data(repeating: 7, count: 32))
    try store.save(paired)
    #expect(try store.pairing() == paired)

    let file = try FileManager.default.attributesOfItem(atPath: store.directory.appending(path: "pairing.json").path)
    let folder = try FileManager.default.attributesOfItem(atPath: store.directory.path)
    #expect(file[.posixPermissions] as? Int == 0o600)
    #expect(folder[.posixPermissions] as? Int == 0o700)

    try store.save(nil as PairedDeck?)
    #expect(try store.pairing() == nil)
}

@Test("처음 배치는 칸 안에 겹치지 않고 음악 위젯과 시스템 위젯이 하나씩이다")
func starterIsValid() {
    let keys = Profile.starter.pages[0].keys
    #expect(keys.allSatisfy { $0.inside(columns: 3, rows: 5) })
    #expect(keys.indices.allSatisfy { i in !keys[..<i].contains { $0.overlaps(keys[i]) } })
    #expect(keys.filter { $0.action == .media }.count == 1)
    #expect(keys.filter { $0.action == .system }.count == 1)
    #expect(Profile.starter.isValid)
}

@Test("대기 화면 파일은 하나만 두고, 위치부터 나눠 읽는다")
func idleFile() throws {
    let store = temporaryStore()
    defer { try? FileManager.default.removeItem(at: store.directory) }
    let old = try store.saveIdle(Data("old".utf8), kind: .image)
    let data = Data((0..<1000).map { UInt8($0 % 251) })
    let file = try store.saveIdle(data, kind: .video)

    #expect(file == IdleFile(hash: SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined(), kind: .video, size: 1000))
    #expect(store.idleChunk(hash: old.hash, offset: 0, length: 10) == nil)
    #expect(store.idleChunk(hash: file.hash, offset: 0, length: 600) == data.prefix(600))
    #expect(store.idleChunk(hash: file.hash, offset: 600, length: 600) == data.dropFirst(600))
    #expect(store.idleChunk(hash: "../profile.json", offset: 0, length: 10) == nil)

    try store.clearIdle()
    #expect(store.idleChunk(hash: file.hash, offset: 0, length: 10) == nil)
}

@Test("덱을 찾는 방법은 저장한 적이 없으면 자동이고 알림은 꺼져 있다")
func connectionSettings() throws {
    let store = temporaryStore()
    defer { try? FileManager.default.removeItem(at: store.directory) }
    #expect(try store.connectionSettings() == ConnectionSettings(address: nil, notify: false))
    let typed = ConnectionSettings(address: "192.168.0.23", notify: true)
    try store.save(typed)
    #expect(try store.connectionSettings() == typed)
}

@Test("페어링한 때가 없는 예전 pairing.json 도 읽는다")
func pairingWithoutDate() throws {
    let store = temporaryStore()
    defer { try? FileManager.default.removeItem(at: store.directory) }
    try FileManager.default.createDirectory(at: store.directory, withIntermediateDirectories: true)
    let key = Data(repeating: 7, count: 32)
    try Data(#"{"deviceId":"3a90","name":"tfdeck-3a90","key":"\#(key.base64EncodedString())"}"#.utf8)
        .write(to: store.directory.appending(path: "pairing.json"))
    #expect(try store.pairing() == PairedDeck(deviceId: "3a90", name: "tfdeck-3a90", key: key))
}
