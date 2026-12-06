import CryptoKit
import Deck
import Foundation

/// 페어링된 덱. 키는 이 파일에만 있다.
public struct PairedDeck: Codable, Equatable, Sendable {
    public var deviceId: String
    public var name: String
    public var key: Data
    /// 페어링한 때. 이 값을 넣기 전에 페어링했으면 nil
    public var pairedAt: Date?

    public init(deviceId: String, name: String, key: Data, pairedAt: Date? = nil) {
        self.deviceId = deviceId
        self.name = name
        self.key = key
        self.pairedAt = pairedAt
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

    /// 덱을 찾는 방법과 알림. 저장한 적이 없으면 기본값이다.
    public func connectionSettings() throws -> ConnectionSettings {
        try read(ConnectionSettings.self, "connection.json") ?? ConnectionSettings()
    }

    public func save(_ settings: ConnectionSettings) throws { try write(settings, "connection.json") }

    /// 덱에 맞게 바꾼 대기 화면 파일을 저장한다. 이전 파일은 지운다.
    public func saveIdle(_ data: Data, kind: IdleKind) throws -> IdleFile {
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        try clearIdle()
        try FileManager.default.createDirectory(at: idleDirectory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        try data.write(to: idleDirectory.appending(path: hash), options: .atomic)
        return IdleFile(hash: hash, kind: kind, size: data.count)
    }

    /// 대기 화면 파일을 모두 지운다.
    public func clearIdle() throws {
        guard FileManager.default.fileExists(atPath: idleDirectory.path) else { return }
        try FileManager.default.removeItem(at: idleDirectory)
    }

    /// 저장한 대기 화면 파일의 [offset] 부터 [length] 바이트까지. 없으면 nil.
    public func idleChunk(hash: String, offset: Int, length: Int) -> Data? {
        // 덱이 보낸 값이 경로가 되므로 해시 모양만 받는다
        guard hash.count == 64, hash.allSatisfy({ $0.isHexDigit && !$0.isUppercase }),
              let file = try? FileHandle(forReadingFrom: idleDirectory.appending(path: hash))
        else { return nil }
        defer { try? file.close() }
        guard (try? file.seek(toOffset: UInt64(offset))) != nil else { return nil }
        return try? file.read(upToCount: length)
    }

    /// 저장한 대기 화면 파일의 자리
    public func idleURL(hash: String) -> URL { idleDirectory.appending(path: hash) }

    private var idleDirectory: URL { directory.appending(path: "idle") }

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
        Key(id: "volume-down", action: .volumeDown, x: 0, y: 0),
        Key(id: "volume", action: .volume, x: 1, y: 0),
        Key(id: "volume-up", action: .volumeUp, x: 2, y: 0),
        Key(id: "mic", action: .mic, x: 0, y: 1),
        Key(id: "cpu", action: .cpu, x: 1, y: 1),
        Key(id: "memory", action: .memory, x: 2, y: 1),
        Key(id: "safari", action: .app(path: "/Applications/Safari.app"), x: 0, y: 2),
        Key(id: "finder", action: .app(path: "/System/Library/CoreServices/Finder.app"), x: 1, y: 2),
        Key(id: "settings", label: "설정", action: .app(path: "/System/Applications/System Settings.app"), x: 2, y: 2),
        Key(id: "music", action: .media, x: 0, y: 3, w: 3, h: 2),
    ])])
}
