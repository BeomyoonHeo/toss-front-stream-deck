import CryptoKit
import Foundation

public enum TransportError: Error, Equatable, Sendable {
    /// 규격의 한도(1 MiB)를 넘는 프레임
    case tooLarge(Int)
    /// 인증 태그가 맞지 않는 프레임이 왔다. 누군가 끼워 넣었거나 바꿨거나 다시 보냈다.
    case badTag
    /// 상대가 끊었거나 이쪽에서 닫았다
    case closed
    /// 정해진 시간 안에 연결되지 않았다
    case timeout
    case failed(String)
}

/// 4바이트 길이(BE) 다음에 본문이 오는 프레임
public enum Frame {
    public static let maxLength = 1 << 20

    public static func encode(_ body: Data) throws -> Data {
        guard body.count <= maxLength else { throw TransportError.tooLarge(body.count) }
        var length = UInt32(body.count).bigEndian
        return Data(bytes: &length, count: 4) + body
    }
}

/// 한 방향의 프레임 암호화 (규격의 "프레임 암호화", AES-256-GCM).
/// 순번이 프레임마다 1 씩 늘므로 보내는 순서대로, 받은 순서대로 쓴다.
public struct FrameCipher: Sendable {
    public static let tagLength = 16
    private let key: SymmetricKey
    private var sequence: UInt64 = 0

    public init(key: SymmetricKey) {
        self.key = key
    }

    /// 암호문 뒤에 태그를 붙인다.
    public mutating func seal(_ body: Data) -> Data {
        // 키와 IV 가 올바른 길이이므로 실패하지 않는다
        let box = try! AES.GCM.seal(body, using: key, nonce: nextNonce())
        // ciphertext 는 0 부터 시작하지 않는 조각이다. 새 Data 로 옮겨 0 부터 세게 한다.
        return Data(box.ciphertext) + box.tag
    }

    /// 태그를 확인하고 푼 본문. 틀리면 nil 이다.
    public mutating func open(_ frame: Data) -> Data? {
        let nonce = nextNonce()
        guard frame.count >= Self.tagLength,
              let box = try? AES.GCM.SealedBox(nonce: nonce, ciphertext: Data(frame.prefix(frame.count - Self.tagLength)), tag: Data(frame.suffix(Self.tagLength)))
        else { return nil }
        return try? AES.GCM.open(box, using: key)
    }

    /// IV 는 0 네 바이트 다음에 순번 8바이트(빅엔디언)다.
    private mutating func nextNonce() -> AES.GCM.Nonce {
        let iv = Data(count: 4) + withUnsafeBytes(of: sequence.bigEndian) { Data($0) }
        sequence += 1
        return try! AES.GCM.Nonce(data: iv)
    }
}

/// 받은 바이트를 모아 프레임 본문으로 자른다.
public struct FrameReader: Sendable {
    private var buffer = Data()

    public init() {}

    public mutating func push(_ data: Data) throws -> [Data] {
        buffer.append(data)
        var frames: [Data] = []
        while buffer.count >= 4 {
            let start = buffer.startIndex
            let length = buffer[start..<start + 4].reduce(0) { $0 << 8 | Int($1) }
            guard length <= Frame.maxLength else { throw TransportError.tooLarge(length) }
            guard buffer.count >= 4 + length else { break }
            frames.append(Data(buffer[start + 4..<start + 4 + length]))
            buffer = Data(buffer[(start + 4 + length)...])
        }
        return frames
    }
}
