import Foundation
import Network
import Session
import Transport

/// 주소로 접속한 덱이 페어링한 덱이 아니다
struct OtherDeck: Error {}

/// 덱 앱과 통신 규격이 달라 연결하지 못했을 때 보이는 문장. 버전 앞자리가 규격 번호와 같다.
let versionMismatch = "덱 앱과 Mac 프로그램의 앞자리 버전이 달라요. 덱 메뉴에 나온 덱 앱 버전을 보고 앞자리가 같게(이 Mac은 \(protocolVersion).x) 새로 설치해 주세요"

/// 연결 기록에 남기는 실패·끊김의 까닭
func reason(_ error: any Error) -> String {
    switch error {
    case SessionError.silent: "덱이 15초 동안 응답하지 않음"
    case SessionError.authFailed: "덱의 확인 값이 맞지 않음 · 다시 페어링해야 함"
    case SessionError.refused(code: "not_paired", _), SessionError.refused(code: "auth_failed", _):
        "덱이 이 Mac과의 페어링을 모름 · 다시 페어링해야 함"
    case SessionError.unsupportedProtocol(let version) where version > protocolVersion:
        "덱 앱이 이 Mac 프로그램보다 새것 · Mac 프로그램을 새로 설치해야 함"
    case SessionError.refused(code: "unsupported_protocol", _), SessionError.unsupportedProtocol:
        "덱 앱과 앞자리 버전이 다름 · 덱 앱을 USB로 다시 설치해야 함"
    case SessionError.refused(let code, _): "덱이 거절함 (\(code))"
    case SessionError.badMessage: "덱이 규격에 맞지 않는 메시지를 보냄"
    case TransportError.closed: "덱이 연결을 끊음"
    case TransportError.timeout: "5초 안에 연결되지 않음"
    case TransportError.badTag: "풀 수 없는 메시지가 옴"
    case TransportError.failed: "네트워크 오류"
    case is OtherDeck: "이 주소의 덱은 페어링한 덱이 아님"
    default: "\(error)"
    }
}

/// 이 Mac 의 네트워크: `Wi-Fi · 192.168.0.10`
func describe(_ path: NWPath) -> String {
    guard path.status == .satisfied, let interface = path.availableInterfaces.first else { return "연결 안 됨" }
    let kind = switch interface.type {
    case .wifi: "Wi-Fi"
    case .wiredEthernet: "유선"
    default: interface.name
    }
    return ipv4(of: interface.name).map { "\(kind) · \($0)" } ?? kind
}

private func ipv4(of interface: String) -> String? {
    var list: UnsafeMutablePointer<ifaddrs>?
    guard getifaddrs(&list) == 0, let first = list else { return nil }
    defer { freeifaddrs(list) }
    for entry in sequence(first: first, next: { $0.pointee.ifa_next }) {
        guard let address = entry.pointee.ifa_addr, address.pointee.sa_family == UInt8(AF_INET),
              String(cString: entry.pointee.ifa_name) == interface else { continue }
        var host = [CChar](repeating: 0, count: Int(NI_MAXHOST))
        guard getnameinfo(address, socklen_t(address.pointee.sa_len), &host, socklen_t(host.count), nil, 0, NI_NUMERICHOST) == 0 else { continue }
        return host.withUnsafeBufferPointer { String(cString: $0.baseAddress!) }
    }
    return nil
}

extension Duration {
    var milliseconds: Int {
        let (seconds, attoseconds) = components
        return Int(seconds) * 1000 + Int(attoseconds / 1_000_000_000_000_000)
    }
}
