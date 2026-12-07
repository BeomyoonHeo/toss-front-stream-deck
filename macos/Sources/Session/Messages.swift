import Deck
import Foundation

public let protocolVersion = 4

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
    /// 덱 앱 버전. 이 필드를 넣기 전의 덱 앱은 보내지 않는다.
    public let appVersion: String?
}

/// 덱에 띄울 수 있는 화면 전체나 창 하나 (규격의 "화면 미러링")
public struct MirrorSource: Equatable, Sendable {
    public enum Kind: String, Sendable {
        case display, window
    }

    public let id: String
    public let kind: Kind
    public let name: String
    /// 창을 띄운 앱의 이름 (창만)
    public let app: String?
    /// 앱 아이콘의 asset 해시 (창만)
    public let icon: String?
    /// 크기(포인트). 덱은 비율만 쓴다.
    public let width: Int
    public let height: Int
    /// 미리보기 JPEG
    public let thumb: Data?

    public init(id: String, kind: Kind, name: String, app: String?, icon: String?, width: Int, height: Int, thumb: Data?) {
        self.id = id
        self.kind = kind
        self.name = name
        self.app = app
        self.icon = icon
        self.width = width
        self.height = height
        self.thumb = thumb
    }
}

/// 미러링에서 덱이 요청하는 것
public enum MirrorRequest: Equatable, Sendable {
    case sources
    case start(stream: Int, source: String, maxPx: Int)
    /// 덱이 디코더에 넣은 프레임
    case ack(stream: Int, seq: Int)
    case stop(stream: Int)
}

/// 미러링에서 덱에 보내는 것
public enum MirrorMessage: Equatable, Sendable {
    /// [allowed] 가 false 면 화면 기록 권한이 없다
    case sources(allowed: Bool, [MirrorSource])
    case playing(stream: Int, width: Int, height: Int)
    case denied(stream: Int)
    case ended(stream: Int)
    /// H.264 Annex B 접근 단위 하나
    case frame(stream: Int, seq: Int, key: Bool, data: Data)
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
    case stats([Stat])
    case chunk(hash: String, offset: Int, data: Data)
    case editResult(accepted: Bool, reason: String?)
    case mirror(MirrorMessage)
    case power(screenOn: Bool)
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
    case needChunk(hash: String, offset: Int)
    case press(id: String)
    case editing(active: Bool)
    case edit(base: String, pages: [[Placement]])
    /// 덱 메뉴에서 고른 방향. layout 의 rotation 과 같은 값이다.
    case rotate(rotation: Int)
    /// 볼륨 위젯 조절 창의 막대 값 (0...1)
    case volume(level: Double)
    case mirror(MirrorRequest)
    case pong
    case error(code: String, message: String)
}
