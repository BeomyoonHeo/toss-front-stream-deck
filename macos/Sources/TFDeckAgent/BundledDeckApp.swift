import CryptoKit
import Foundation
import Session

/// 설치 파일에 함께 든 덱 앱. scripts/bundle.sh 가 TFDeck.app/Contents/Resources/DeckApp 에 APK 와 VERSION 을 넣는다.
struct BundledDeckApp: Sendable {
    let url: URL
    let app: DeckApp

    /// 넣지 않고 만들었거나 읽지 못하면 nil
    static func load(from bundle: Bundle = .main) -> BundledDeckApp? {
        guard let folder = bundle.resourceURL?.appending(path: "DeckApp"),
              let version = try? String(contentsOf: folder.appending(path: "VERSION"), encoding: .utf8)
                  .trimmingCharacters(in: .whitespacesAndNewlines),
              !version.isEmpty
        else { return nil }
        let url = folder.appending(path: "TFDeck.apk")
        guard let data = try? Data(contentsOf: url, options: .mappedIfSafe), !data.isEmpty else { return nil }
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        return BundledDeckApp(url: url, app: DeckApp(version: version, hash: hash, size: data.count))
    }

    /// [offset] 부터 [length] 바이트
    func chunk(offset: Int, length: Int) -> Data? {
        guard let file = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? file.close() }
        guard (try? file.seek(toOffset: UInt64(offset))) != nil else { return nil }
        return try? file.read(upToCount: length)
    }

    /// 덱에 보낼 수 있으면 보낼 덱 앱. 덱의 것보다 새것이고, 앞자리가 이 Mac 프로그램의 통신 규격과 같아야 한다.
    func newer(than device: DeviceHello) -> DeckApp? {
        guard major(app.version) == protocolVersion, isNewer(app.version, than: device.appVersion) else { return nil }
        return app
    }
}
