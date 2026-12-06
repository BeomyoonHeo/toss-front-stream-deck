import Foundation

/// 덱을 찾는 방법과 끊김 알림. 설정 앱의 연결 탭에서 바꾸고 에이전트가 저장한다.
public struct ConnectionSettings: Codable, Equatable, Sendable {
    /// 직접 입력한 덱 주소. nil 이면 같은 Wi-Fi 에서 mDNS 로 찾는다.
    public var address: String?
    /// 끊긴 뒤 1분 안에 다시 이어지지 않으면 macOS 알림을 한 번 보낸다
    public var notify: Bool

    public init(address: String? = nil, notify: Bool = false) {
        self.address = address
        self.notify = notify
    }

    /// 덱 앱이 듣는 포트 (규격)
    public static let port: UInt16 = 47800

    /// `192.168.0.23` 이나 `호스트:포트`. 포트를 빼면 [port] 다. 주소 모양이 아니면 nil.
    public static func parse(_ text: String) -> (host: String, port: UInt16)? {
        let text = text.trimmingCharacters(in: .whitespaces)
        guard !text.isEmpty, !text.contains(where: \.isWhitespace) else { return nil }
        // IPv6 는 콜론이 여럿이라 포트를 붙이지 않은 것으로 본다
        let parts = text.split(separator: ":", omittingEmptySubsequences: false)
        guard parts.count == 2 else { return (text, port) }
        guard !parts[0].isEmpty, let port = UInt16(parts[1]), port > 0 else { return nil }
        return (String(parts[0]), port)
    }
}
