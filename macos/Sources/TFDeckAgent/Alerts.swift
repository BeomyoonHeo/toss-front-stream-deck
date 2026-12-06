import Foundation
import UserNotifications

/// macOS 알림. 에이전트는 TFDeck.app 안에 있어 TF Deck 의 알림으로 나간다. 허용은 설정 앱이 묻는다.
enum Alerts {
    private static let dropped = "deck-dropped"

    /// 번들 밖(터미널에서 띄운 개발용 에이전트)에서 알림 센터를 부르면 프로세스가 죽는다
    private static var available: Bool { Bundle.main.bundleURL.pathExtension == "app" }

    /// 보냈으면 nil, 보내지 못했으면 그 까닭
    static func deckDropped(_ name: String) async -> String? {
        guard available else { return "앱 번들 밖에서 실행 중" }
        let content = UNMutableNotificationContent()
        content.title = "덱 연결이 끊겼어요"
        content.body = "1분 넘게 \(name)에 다시 연결하지 못했어요. 덱이 켜져 있고 이 Mac과 같은 Wi-Fi에 있는지 확인해 주세요."
        do {
            try await UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: dropped, content: content, trigger: nil))
            return nil
        } catch UNError.notificationsNotAllowed {
            return "macOS 알림 설정에서 TF Deck 알림이 꺼져 있음"
        } catch {
            return "\(error.localizedDescription)"
        }
    }

    /// 다시 연결되면 남아 있는 끊김 알림을 거둔다.
    static func clearDropped() {
        guard available else { return }
        UNUserNotificationCenter.current().removeDeliveredNotifications(withIdentifiers: [dropped])
    }
}
