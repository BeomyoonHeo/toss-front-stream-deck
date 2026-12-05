import Deck
import Foundation

/// 페어링된 덱. 키는 이 파일에만 있다.
public struct PairedDeck: Codable, Equatable, Sendable {
    public var deviceId: String
    public var name: String
    public var key: Data

    public init(deviceId: String, name: String, key: Data) {
        self.deviceId = deviceId
        self.name = name
        self.key = key
    }
}

/// 에이전트가 저장하는 것. 설정 앱은 이 파일들을 직접 읽지 않고 에이전트에 묻는다.
public struct Store: Sendable {
    public static var defaultDirectory: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appending(path: "dev.tfdeck.mac")
    }

    public let directory: URL

    public init(directory: URL = Store.defaultDirectory) {
        self.directory = directory
    }

    /// 이 Mac 의 host_id. 처음 부를 때 만든다.
    public func hostId() throws -> String {
        struct Host: Codable { var id: String }
        if let host = try read(Host.self, "host.json") { return host.id }
        let host = Host(id: UUID().uuidString.lowercased())
        try write(host, "host.json")
        return host.id
    }

    public func profile() throws -> Profile? { try read(Profile.self, "profile.json") }
    public func save(_ profile: Profile) throws { try write(profile, "profile.json") }

    public func pairing() throws -> PairedDeck? { try read(PairedDeck.self, "pairing.json") }

    /// nil 이면 페어링을 지운다.
    public func save(_ pairing: PairedDeck?) throws {
        guard let pairing else {
            try? FileManager.default.removeItem(at: directory.appending(path: "pairing.json"))
            return
        }
        try write(pairing, "pairing.json")
    }

    private func read<T: Decodable>(_ type: T.Type, _ name: String) throws -> T? {
        let url = directory.appending(path: name)
        guard FileManager.default.fileExists(atPath: url.path) else { return nil }
        return try JSONDecoder().decode(type, from: Data(contentsOf: url))
    }

    /// 폴더는 나만 열 수 있게(0700), 파일은 나만 읽게(0600) 만든다.
    private func write<T: Encodable>(_ value: T, _ name: String) throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        let url = directory.appending(path: name)
        try encoder.encode(value).write(to: url, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}

extension Profile {
    /// 처음 실행했을 때의 배치. 내가 정한 기본값이다.
    public static let starter = Profile(pages: [Page(keys: [
        Key(id: "volume-down", action: .volumeDown),
        Key(id: "volume", action: .volume),
        Key(id: "volume-up", action: .volumeUp),
        Key(id: "mic", action: .mic),
        Key(id: "cpu", action: .cpu),
        Key(id: "memory", action: .memory),
        Key(id: "safari", action: .app(path: "/Applications/Safari.app")),
        Key(id: "finder", action: .app(path: "/System/Library/CoreServices/Finder.app")),
        Key(id: "settings", label: "설정", action: .app(path: "/System/Applications/System Settings.app")),
    ])])
}
