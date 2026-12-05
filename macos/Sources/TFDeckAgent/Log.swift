import Foundation
import os

private let logger = Logger(subsystem: "dev.tfdeck.mac", category: "agent")

/// 통합 로그(`log stream --predicate 'subsystem == "dev.tfdeck.mac"'`)와 터미널에 같이 남긴다.
func log(_ message: String) {
    logger.notice("\(message, privacy: .public)")
    FileHandle.standardError.write(Data("\(Date.now.formatted(date: .omitted, time: .standard)) \(message)\n".utf8))
}
