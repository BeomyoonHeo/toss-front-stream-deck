import Foundation
import Testing
@testable import Deck

/// protocol/fixtures/arrange.json. 덱(app)도 같은 파일로 시험한다.
private func fixtureCases() -> [[String: Any]] {
    let url = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent() // DeckTests
        .deletingLastPathComponent() // Tests
        .deletingLastPathComponent() // macos
        .deletingLastPathComponent()
        .appending(path: "protocol/fixtures/arrange.json")
    let root = try! JSONSerialization.jsonObject(with: Data(contentsOf: url)) as! [String: Any]
    return root["cases"] as! [[String: Any]]
}

private func placement(_ o: Any) -> Placement {
    let o = o as! [String: Any]
    return Placement(id: o["id"] as! String, x: o["x"] as? Int ?? 0, y: o["y"] as? Int ?? 0, w: o["w"] as! Int, h: o["h"] as! Int)
}

private func pages(_ o: Any?) -> [[Placement]] {
    (o as! [[Any]]).map { $0.map(placement) }
}

@Test("배치 규칙의 예제와 같은 결과를 낸다", arguments: fixtureCases().indices)
func arrangeMatchesFixture(_ index: Int) throws {
    let c = fixtureCases()[index]
    let name = c["name"] as! String
    var columns = c["columns"] as! Int
    var rows = c["rows"] as! Int
    var result = pages(c["pages"])
    let (op, a) = (c["op"] as! [String: [String: Any]]).first!
    func find(_ id: String) -> (page: Int, key: Placement) {
        let p = result.firstIndex { $0.contains { $0.id == id } }!
        return (p, result[p].first { $0.id == id }!)
    }
    func remove(_ id: String, from page: Int) { result[page].removeAll { $0.id == id } }

    var overflow = 0
    switch op {
    case "move":
        let (from, key) = find(a["id"] as! String)
        let to = a["page"] as! Int
        let moved = key.moved(x: a["x"] as! Int, y: a["y"] as! Int)
        if from == to {
            overflow = Arrange.place(&result, columns: columns, rows: rows, page: to, moved, vacated: key)
        } else {
            remove(key.id, from: from)
            overflow = Arrange.place(&result, columns: columns, rows: rows, page: to, moved)
        }
    case "resize":
        let (p, key) = find(a["id"] as! String)
        var bigger = key
        (bigger.w, bigger.h) = (a["w"] as! Int, a["h"] as! Int)
        overflow = Arrange.place(&result, columns: columns, rows: rows, page: p, bigger, resize: true)
    case "add":
        overflow = Arrange.place(&result, columns: columns, rows: rows, page: a["page"] as! Int, placement(a["key"]!))
    case "add_first":
        Arrange.putFrom(&result, columns: columns, rows: rows, page: a["page"] as! Int, placement(a["key"]!))
    case "send":
        let (from, key) = find(a["id"] as! String)
        remove(key.id, from: from)
        Arrange.putFrom(&result, columns: columns, rows: rows, page: a["page"] as! Int, key)
    case "refit":
        (columns, rows) = (a["columns"] as! Int, a["rows"] as! Int)
        overflow = Arrange.refit(&result, columns: columns, rows: rows, keep: a["keep"] as! Bool)
    default:
        Issue.record("모르는 경우: \(op)")
    }

    let expect = c["expect"] as! [String: Any]
    #expect(columns == expect["columns"] as! Int && rows == expect["rows"] as! Int, "\(name)")
    #expect(result == pages(expect["pages"]), "\(name)")
    #expect(overflow == expect["overflow"] as! Int, "\(name)")
}

@Test("예제는 21경우다")
func allCases() {
    #expect(fixtureCases().count == 21)
}
