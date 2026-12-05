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
