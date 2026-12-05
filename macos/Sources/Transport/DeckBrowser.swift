import Foundation
import Network

/// mDNS 로 찾은 덱
public struct FoundDeck: Hashable, Sendable {
    /// TXT 의 id (덱의 device_id)
    public let id: String
    /// 서비스 이름 (tfdeck-…)
    public let name: String
    public let endpoint: NWEndpoint
}

/// 같은 네트워크의 `_tfdeck._tcp` 를 찾는다.
/// 응답하지 않는 오래된 광고도 섞여 나온다. 접속해 보기 전에는 가릴 수 없다.
public final class DeckBrowser: @unchecked Sendable {
    public static let serviceType = "_tfdeck._tcp"

    private let browser = NWBrowser(for: .bonjourWithTXTRecord(type: serviceType, domain: nil), using: .tcp)
    private let queue = DispatchQueue(label: "dev.tfdeck.transport.browser")

    public init() {}

    /// 목록이 바뀔 때마다 [onChange] 를 부른다.
    public func start(onChange: @escaping @Sendable ([FoundDeck]) -> Void) {
        browser.browseResultsChangedHandler = { results, _ in
            onChange(results.compactMap(Self.deck).sorted { $0.name < $1.name })
        }
        browser.start(queue: queue)
    }

    public func stop() {
        browser.cancel()
    }

    private static func deck(_ result: NWBrowser.Result) -> FoundDeck? {
        guard case .service(let name, _, _, _) = result.endpoint,
              case .bonjour(let txt) = result.metadata,
              txt["v"] == "1", let id = txt["id"], !id.isEmpty
        else { return nil }
        return FoundDeck(id: id, name: name, endpoint: result.endpoint)
    }
}
