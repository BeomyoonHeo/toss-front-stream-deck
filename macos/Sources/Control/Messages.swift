import Deck
import Foundation

/// 설정 앱과 에이전트 사이의 메시지. 상태의 주인은 에이전트이고, 설정 앱은 요청하고 상태를 받아 그린다.
/// XPC 위로 JSON 으로 주고받는다.

/// 에이전트가 내놓는 XPC 서비스 이름 (launchd plist 의 MachServices)
public let controlServiceName = "dev.tfdeck.mac.agent"

/// 설정 앱 → 에이전트
public enum ControlRequest: Codable, Equatable, Sendable {
    /// 지금 상태를 받고, 그 뒤로 바뀔 때마다 받는다.
    case subscribe
    /// 배치·테마·방향·칸 수·대기 화면 켜기와 시간. 에이전트가 확인하고 저장해 덱에 보낸다.
    /// 대기 화면 파일은 [setIdleFile] 로만 바뀐다. 여기 들어 있는 파일 값은 무시한다.
    case setProfile(Profile)
    /// 사진·GIF·동영상을 덱에 맞게 바꿔 대기 화면 파일로 둔다. nil 이면 파일을 뺀다(검은 화면).
    case setIdleFile(path: String?)
    /// 찾은 덱과 코드 페어링을 시작한다.
    case pair(deckId: String)
    /// Mac 화면의 코드가 덱과 같은지에 대한 사람의 답
    case answerPair(Bool)
    /// 페어링을 그만둔다.
    case cancelPair
    /// 페어링한 덱을 잊는다.
    case unpair
    /// 지금 연결을 끊고 바로 다시 찾는다.
    case reconnect
    /// 페어링한 덱을 이 Mac 에서 부르는 이름
    case renameDeck(String)
    /// 덱을 찾는 방법과 알림. 주소가 바뀌면 지금 연결을 끊고 새 방법으로 찾는다.
    case setConnection(ConnectionSettings)
    /// 이 주소에 덱 앱이 있는지 인사만 해 본다. 응답한 덱은 페어링할 수 있는 덱 목록에 들어간다.
    case probe(address: String)
    /// 이 Mac 프로그램에 든 덱 앱을 연결된 덱에 보내 설치하게 한다.
    case updateDeckApp
}

public enum ControlReply: Codable, Equatable, Sendable {
    case ok
    /// 됐고, 사람에게 보여 줄 문장이 있다
    case succeeded(String)
    /// 사람에게 보여 줄 문장
    case failed(String)
}

/// 에이전트 → 설정 앱. 바뀔 때마다 전부 보낸다.
public struct ControlState: Codable, Equatable, Sendable {
    public var profile: Profile
    public var link: Link
    /// 같은 네트워크에서 찾은 덱
    public var decks: [NearbyDeck]
    public var readings: Readings
    public var media: MediaInfo?
    /// 지금 곡의 앨범 그림 (PNG)
    public var artwork: Data?
    public var pairing: PairingStep?
    /// 대기 화면 파일을 바꾸는 중
    public var preparingIdle: Bool
    /// 덱에 맞게 바꿔 둔 대기 화면 파일. 미리 보기에 쓴다.
    public var idlePath: String?
    public var settings: ConnectionSettings
    /// 지금 또는 마지막 연결. 에이전트가 켜진 뒤로 연결한 적이 없으면 nil
    public var connection: ConnectionInfo?
    /// 페어링한 때. 모르면 nil
    public var pairedAt: Date?
    /// 최근 연결 기록. 오래된 것이 앞에 있다. 에이전트가 다시 켜지면 지워진다.
    public var events: [LinkEvent]
    /// 이 Mac 의 네트워크 (`Wi-Fi · 192.168.0.10`)
    public var network: String?
    /// 로컬 네트워크 권한. 아직 모르면 nil
    public var localNetwork: Bool?
    /// 떠 있는 에이전트의 버전. 앱으로 묶지 않고 띄웠으면 nil
    public var agentVersion: String?
    /// 이 Mac 프로그램에 든 덱 앱의 버전. 넣지 않고 만들었으면 nil
    public var bundledDeckApp: String?
    /// 덱 앱 업데이트. 이 Mac 프로그램에 든 덱 앱이 연결된 덱의 것보다 새것일 때만 있다.
    public var deckUpdate: DeckUpdate?

    public init(profile: Profile, link: Link, decks: [NearbyDeck] = [], readings: Readings = Readings(), media: MediaInfo? = nil,
                artwork: Data? = nil, pairing: PairingStep? = nil, preparingIdle: Bool = false, idlePath: String? = nil,
                settings: ConnectionSettings = ConnectionSettings(), connection: ConnectionInfo? = nil, pairedAt: Date? = nil,
                events: [LinkEvent] = [], network: String? = nil, localNetwork: Bool? = nil, agentVersion: String? = nil,
                bundledDeckApp: String? = nil, deckUpdate: DeckUpdate? = nil) {
        self.profile = profile
        self.link = link
        self.decks = decks
        self.readings = readings
        self.media = media
        self.artwork = artwork
        self.pairing = pairing
        self.preparingIdle = preparingIdle
        self.idlePath = idlePath
        self.settings = settings
        self.connection = connection
        self.pairedAt = pairedAt
        self.events = events
        self.network = network
        self.localNetwork = localNetwork
        self.agentVersion = agentVersion
        self.bundledDeckApp = bundledDeckApp
        self.deckUpdate = deckUpdate
    }
}

/// 덱 앱 업데이트
public struct DeckUpdate: Codable, Equatable, Sendable {
    public enum Step: Codable, Equatable, Sendable {
        /// 보낼 수 있다. 사람이 누르기를 기다린다.
        case ready
        /// 덱이 받는 중. 받은 정도(0...1)
        case sending(Double)
        /// 덱이 설치하는 중. 설치되면 덱 앱이 다시 시작되고 저절로 다시 연결된다.
        case installing
        /// 받거나 설치하지 못했다. 사람이 읽을 까닭이다. 다시 보낼 수 있다.
        case failed(String)
    }

    /// 보낼 덱 앱의 버전
    public var version: String
    public var step: Step
    /// 덱 앱이 옛것이라 통신 규격이 다르다. 덱 앱을 올리기 전에는 덱을 쓸 수 없다.
    public var required: Bool

    public init(version: String, step: Step = .ready, required: Bool) {
        self.version = version
        self.step = step
        self.required = required
    }
}

/// 덱과의 연결 하나
public struct ConnectionInfo: Codable, Equatable, Sendable {
    /// 덱의 IP
    public var address: String
    /// 직접 입력한 주소로 접속했다
    public var manual: Bool
    public var since: Date
    /// 끊긴 때. 연결돼 있으면 nil
    public var until: Date?
    /// 마지막 ping 의 응답 시간
    public var rttMs: Int?
    public var protocolVersion: Int
    /// 덱 앱 버전. 알리지 않는 옛 덱 앱이면 nil
    public var appVersion: String?
    /// 덱 화면 (회전하지 않은 상태)
    public var screenWidth: Int
    public var screenHeight: Int

    public init(address: String, manual: Bool, since: Date, until: Date? = nil, rttMs: Int? = nil,
                protocolVersion: Int, appVersion: String? = nil, screenWidth: Int, screenHeight: Int) {
        self.address = address
        self.manual = manual
        self.since = since
        self.until = until
        self.rttMs = rttMs
        self.protocolVersion = protocolVersion
        self.appVersion = appVersion
        self.screenWidth = screenWidth
        self.screenHeight = screenHeight
    }
}

/// 연결 기록 한 줄
public struct LinkEvent: Codable, Equatable, Sendable {
    public enum Kind: String, Codable, Sendable {
        case connected, searching, dropped, note
    }

    public var time: Date
    public var kind: Kind
    public var title: String
    public var detail: String

    public init(time: Date = Date(), kind: Kind, title: String, detail: String = "") {
        self.time = time
        self.kind = kind
        self.title = title
        self.detail = detail
    }
}

public enum Link: Codable, Equatable, Sendable {
    /// 페어링한 덱이 없다
    case notPaired
    /// 페어링한 덱을 찾거나 접속하는 중
    case searching(deck: String)
    case connected(deck: String)
}

public struct NearbyDeck: Codable, Equatable, Sendable, Identifiable {
    /// 덱의 device_id
    public var id: String
    public var name: String
    /// 이 Mac 과 페어링한 덱인지
    public var paired: Bool

    public init(id: String, name: String, paired: Bool) {
        self.id = id
        self.name = name
        self.paired = paired
    }
}

public enum PairingStep: Codable, Equatable, Sendable {
    case connecting(deck: String)
    /// 덱과 Mac 에 같은 숫자가 떠 있다. Mac 의 답을 기다린다.
    case code(String)
    /// Mac 은 승인했고 덱의 승인을 기다린다.
    case waitingDeck
    case failed(String)
}
