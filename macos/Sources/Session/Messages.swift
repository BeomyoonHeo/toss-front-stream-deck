import Deck
import Foundation

public let protocolVersion = 1

public struct Screen: Equatable, Sendable {
    public let widthPx: Int
    public let heightPx: Int
    public let density: Double
}

/// 덱이 그릴 수 있는 테마. 목록의 첫 번째가 기본 테마다.
public struct Theme: Equatable, Codable, Sendable {
    public let id: String
    public let name: String
}

/// 덱이 hello 로 알려 주는 것
public struct DeviceHello: Equatable, Sendable {
    public let protocolVersion: Int
    public let deviceId: String
    public let nonce: Data
    public let screen: Screen
    public let themes: [Theme]
    public let pairedHostId: String?
    public let layoutHash: String?
}

/// handler 가 보내는 메시지
enum Outgoing: Sendable {
    case hello(hostId: String, hostName: String, nonce: Data)
    case auth(mac: Data)
    case pairBegin(commitment: Data)
    case pairReveal(publicKey: Data, nonce: Data)
    case pairConfirm
    case layout(Layout, hash: String)
    case asset(hash: String, data: Data)
    case update(Update)
    case media(MediaInfo?)
    case ping
    case error(code: String, message: String)
}

/// 덱이 보내는 메시지
enum Incoming: Equatable, Sendable {
    case hello(DeviceHello)
    case auth(mac: Data)
    case pairPublic(publicKey: Data)
    case pairResult(accepted: Bool)
    case needAssets([String])
    case press(id: String)
    case pong
    case error(code: String, message: String)
}
