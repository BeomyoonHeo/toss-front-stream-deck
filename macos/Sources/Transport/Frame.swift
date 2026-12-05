import Foundation

public enum TransportError: Error, Equatable, Sendable {
    /// 규격의 한도(1 MiB)를 넘는 프레임
    case tooLarge(Int)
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
