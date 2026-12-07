import Foundation
import Session
import Testing

@Test("Mac 프로그램 버전의 앞자리는 통신 규격 번호와 같다")
func versionMatchesProtocol() throws {
    let file = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent() // SessionTests
        .deletingLastPathComponent() // Tests
        .deletingLastPathComponent() // macos
        .appending(path: "VERSION")
    let version = try String(contentsOf: file, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines)
    #expect(Int(version.prefix { $0 != "." }) == protocolVersion, "macos/VERSION(\(version))의 앞자리를 규격 번호에 맞추세요")
}
