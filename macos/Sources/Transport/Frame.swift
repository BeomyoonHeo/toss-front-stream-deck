import CryptoKit
import Foundation

public enum TransportError: Error, Equatable, Sendable {
    /// 규격의 한도(1 MiB)를 넘는 프레임
    case tooLarge(Int)
    /// 서명이 맞지 않는 프레임이 왔다. 누군가 끼워 넣었거나 바꿨다.
    case badSignature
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

/// 한 방향의 프레임 서명 (규격의 "프레임 서명"). 순번이 프레임마다 1 씩 늘므로 보내는 순서대로, 받은 순서대로 쓴다.
public struct FrameSigner: Sendable {
    public static let signatureLength = 32
    private let key: SymmetricKey
    private var sequence: UInt64 = 0

    public init(key: SymmetricKey) {
        self.key = key
    }

    /// 본문 뒤에 서명을 붙인다.
    public mutating func seal(_ body: Data) -> Data {
        body + Data(signature(body))
    }

    /// 서명을 확인하고 떼어 낸 본문. 틀리면 nil 이다.
    public mutating func open(_ frame: Data) -> Data? {
        guard frame.count >= Self.signatureLength else { return nil }
        let body = frame.prefix(frame.count - Self.signatureLength)
        return signature(body) == frame.suffix(Self.signatureLength) ? Data(body) : nil
    }

    private mutating func signature(_ body: Data) -> HashedAuthenticationCode<SHA256> {
        var mac = HMAC<SHA256>(key: key)
        mac.update(data: withUnsafeBytes(of: sequence.bigEndian) { Data($0) })
        mac.update(data: body)
        sequence += 1
        return mac.finalize()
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
