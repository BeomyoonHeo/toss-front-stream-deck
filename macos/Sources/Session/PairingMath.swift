import CryptoKit
import Foundation

/// 코드 페어링과 auth 의 계산. 규격(protocol/README.md)의 식을 그대로 따른다.
enum PairingMath {
    static func commitment(handlerPublic: Data, nonce: Data) -> Data {
        Data(SHA256.hash(data: handlerPublic + nonce))
    }

    /// 0 을 채운 6자리
    static func code(handlerPublic: Data, appPublic: Data, nonce: Data) -> String {
        let digest = Data(SHA256.hash(data: Data("tfdeck pair code".utf8) + handlerPublic + appPublic + nonce))
        let n = digest.prefix(4).reduce(UInt32(0)) { $0 << 8 | UInt32($1) }
        return String(format: "%06u", n % 1_000_000)
    }

    static func key(shared: SharedSecret, nonce: Data, handlerPublic: Data, appPublic: Data) -> Data {
        let key = shared.hkdfDerivedSymmetricKey(
            using: SHA256.self,
            salt: nonce,
            sharedInfo: Data("tfdeck pair key".utf8) + handlerPublic + appPublic,
            outputByteCount: 32
        )
        return key.withUnsafeBytes { Data($0) }
    }

    /// auth 의 mac. handler 는 role "handler" 에 (app nonce, handler nonce), app 은 "app" 에 (handler nonce, app nonce).
    static func mac(key: Data, role: String, _ first: Data, _ second: Data) -> Data {
        Data(HMAC<SHA256>.authenticationCode(for: Data(role.utf8) + first + second, using: SymmetricKey(data: key)))
    }

    /// 연결 하나의 프레임 암호화 키. 방향마다 하나다.
    static func frameKeys(key: Data, handlerNonce: Data, appNonce: Data) -> (handler: SymmetricKey, app: SymmetricKey) {
        func derive(_ role: String) -> SymmetricKey {
            SymmetricKey(data: mac(key: key, role: "tfdeck frame \(role)", handlerNonce, appNonce))
        }
        return (derive("handler"), derive("app"))
    }
}
