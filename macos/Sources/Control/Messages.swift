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
}

public enum ControlReply: Codable, Equatable, Sendable {
    case ok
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

    public init(profile: Profile, link: Link, decks: [NearbyDeck] = [], readings: Readings = Readings(), media: MediaInfo? = nil,
                artwork: Data? = nil, pairing: PairingStep? = nil, preparingIdle: Bool = false, idlePath: String? = nil) {
        self.profile = profile
        self.link = link
        self.decks = decks
        self.readings = readings
        self.media = media
        self.artwork = artwork
        self.pairing = pairing
        self.preparingIdle = preparingIdle
        self.idlePath = idlePath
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
