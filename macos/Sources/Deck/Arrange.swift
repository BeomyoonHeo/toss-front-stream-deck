/// 칸 단위 사각형 하나를 차지하는 것. 배치 규칙이 다루는 단위다.
public protocol Placed {
    var id: String { get }
    var x: Int { get set }
    var y: Int { get set }
    var w: Int { get set }
    var h: Int { get set }
}

extension Placed {
    /// 칸을 하나라도 같이 차지하면 겹친다.
    public func overlaps(_ other: some Placed) -> Bool {
        x < other.x + other.w && other.x < x + w && y < other.y + other.h && other.y < y + h
    }

    public func inside(columns: Int, rows: Int) -> Bool {
        x >= 0 && y >= 0 && w >= 1 && h >= 1 && x + w <= columns && y + h <= rows
    }

    func moved(x: Int, y: Int) -> Self {
        var copy = self
        copy.x = x
        copy.y = y
        return copy
    }

    /// 칸 수보다 크지 않게 줄인 것
    func shrunk(columns: Int, rows: Int) -> Self {
        var copy = self
        copy.w = min(w, columns)
        copy.h = min(h, rows)
        return copy
    }
}

/// 읽는 순서: y 가 작은 것 먼저, 같으면 x 가 작은 것 먼저
func readingOrder(_ a: some Placed, _ b: some Placed) -> Bool {
    (a.y, a.x) < (b.y, b.x)
}

/// 배치 규칙 (protocol/README.md 의 '배치 규칙'). 덱(app)과 같은 결과를 내야 하므로
/// protocol/fixtures/arrange.json 으로 시험한다. 쪽마다 키는 읽는 순서로 둔다.
public enum Arrange {
    /// 놓기: [key] 를 쪽 [page] 에 둔다. 겹친 키만 가장 가까운 빈자리로 비키고, 자리가 없으면 다음 쪽으로 넘긴다.
    /// [vacated] 는 같은 쪽 안에서 옮길 때 그 키가 떠난 자리다. [resize] 면 왼쪽 위를 그대로 두고 크기만 자른다.
    /// 넘긴 키 수를 돌려준다.
    @discardableResult
    public static func place<K: Placed>(_ pages: inout [[K]], columns: Int, rows: Int, page: Int, _ key: K, vacated: K? = nil, resize: Bool = false) -> Int {
        var m = key
        if resize {
            m.w = m.w.clamped(1, columns - m.x)
            m.h = m.h.clamped(1, rows - m.y)
        } else {
            m.w = m.w.clamped(1, columns)
            m.h = m.h.clamped(1, rows)
            m.x = m.x.clamped(0, columns - m.w)
            m.y = m.y.clamped(0, rows - m.h)
        }
        let others = pages[page].filter { $0.id != m.id }
        var fixed = others.filter { !$0.overlaps(m) } + [m]
        var over: [K] = []
        for d in others.filter({ $0.overlaps(m) }).sorted(by: readingOrder) {
            // 읽는 순서로 보므로, 점수가 같으면 먼저 본 자리가 남는다
            var best: (score: Int, spot: K)?
            for y in stride(from: 0, through: rows - d.h, by: 1) {
                for x in stride(from: 0, through: columns - d.w, by: 1) {
                    let spot = d.moved(x: x, y: y)
                    if fixed.contains(where: { $0.overlaps(spot) }) { continue }
                    let distance = (x - d.x) * (x - d.x) + (y - d.y) * (y - d.y)
                    let score = distance * 2 + (vacated.map { spot.overlaps($0) } == true ? 0 : 1)
                    if best == nil || score < best!.score { best = (score, spot) }
                }
            }
            if let best { fixed.append(best.spot) } else { over.append(d) }
        }
        pages[page] = fixed.sorted(by: readingOrder)
        for d in over { putFrom(&pages, columns: columns, rows: rows, page: page + 1, d) }
        return over.count
    }

    /// 쪽 [page] 부터 차례로 첫 빈자리에 넣는다. 끝까지 없으면 맨 뒤에 빈 쪽을 만들어 넣는다.
    public static func putFrom<K: Placed>(_ pages: inout [[K]], columns: Int, rows: Int, page: Int, _ key: K) {
        let k = key.shrunk(columns: columns, rows: rows)
        var p = page
        while true {
            if p == pages.count { pages.append([]) }
            if let spot = firstFree(pages[p], columns: columns, rows: rows, k) {
                pages[p] = (pages[p] + [spot]).sorted(by: readingOrder)
                return
            }
            p += 1
        }
    }

    /// 다시 놓기: 칸 수나 방향이 바뀌었을 때. [keep] 은 방향이 그대로일 때 true 다.
    /// 넘긴 키 수를 돌려준다.
    @discardableResult
    public static func refit<K: Placed>(_ pages: inout [[K]], columns: Int, rows: Int, keep: Bool) -> Int {
        var leftOver: [(page: Int, key: K)] = []
        var result: [[K]] = []
        for (p, keys) in pages.enumerated() {
            let stays = { (k: K) in keep && k.inside(columns: columns, rows: rows) }
            let kept = keys.filter(stays)
            let rest = keys.filter { !stays($0) }.map { $0.shrunk(columns: columns, rows: rows) }

            func attempt(_ order: [K]) -> (placed: [K], left: [K]) {
                var placed = kept
                var left: [K] = []
                for k in order {
                    if let spot = firstFree(placed, columns: columns, rows: rows, k) { placed.append(spot) } else { left.append(k) }
                }
                return (placed, left)
            }
            var best = attempt(rest.sorted(by: readingOrder))
            if !best.left.isEmpty {
                // 큰 키부터 넣어 본다. 넓이가 같으면 원래 읽는 순서다.
                let big = attempt(rest.sorted { ($1.w * $1.h, $0.y, $0.x) < ($0.w * $0.h, $1.y, $1.x) })
                if big.left.count < best.left.count { best = big }
            }
            result.append(best.placed.sorted(by: readingOrder))
            leftOver += best.left.map { (p, $0) }
        }
        pages = result
        for (p, k) in leftOver { putFrom(&pages, columns: columns, rows: rows, page: p + 1, k) }
        return leftOver.count
    }

    /// 첫 빈자리에 놓은 [key]. 없으면 nil.
    private static func firstFree<K: Placed>(_ keys: [K], columns: Int, rows: Int, _ key: K) -> K? {
        for y in stride(from: 0, through: rows - key.h, by: 1) {
            for x in stride(from: 0, through: columns - key.w, by: 1) {
                let spot = key.moved(x: x, y: y)
                if !keys.contains(where: { $0.overlaps(spot) }) { return spot }
            }
        }
        return nil
    }
}

private extension Int {
    func clamped(_ low: Int, _ high: Int) -> Int { Swift.max(low, Swift.min(high, self)) }
}
