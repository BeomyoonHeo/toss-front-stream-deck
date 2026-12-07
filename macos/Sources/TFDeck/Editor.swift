import AppKit
import Control
import Deck
import SwiftUI

/// 왼쪽 목록에서 덱에 넣을 수 있는 것
enum LibraryItem: Equatable {
    case app(path: String)
    case widget(Action)

    var action: Action {
        switch self {
        case .app(let path): .app(path: path)
        case .widget(let action): action
        }
    }
}

/// 위젯 목록. 이름은 덱의 기본 이름과 같다.
struct WidgetInfo: Identifiable {
    let action: Action
    let does: String
    let short: String
    /// 목록에 보이는지. 볼륨 작게·크게는 볼륨 위젯에 합쳐져 새로 놓지 않지만, 이미 놓인 키의 설명은 보여 준다.
    var listed = true
    var id: String { action.defaultLabel }

    static let all: [WidgetInfo] = [
        WidgetInfo(action: .volume, does: "Mac 소리 크기를 보여 주고 바꿔요. 1×1 은 누르면 옆에 조절 창이 떠서 막대와 −·+ 로 바꿔요. 크게 놓으면 위젯 안에 −·+ 단추가 생기고, 넓으면 음소거 단추도 생겨요. 소리가 꺼져 있으면 불이 들어와요.",
                   short: "소리 크기를 보여 주고, 막대와 −·+ 로 바꿔요"),
        WidgetInfo(action: .volumeDown, does: "누를 때마다 볼륨이 한 칸씩 작아져요. 새로 놓을 수 없는 예전 키예요. 볼륨 위젯의 − 단추가 같은 일을 해요.", short: "누를 때마다 한 칸씩", listed: false),
        WidgetInfo(action: .volumeUp, does: "누를 때마다 볼륨이 한 칸씩 커져요. 새로 놓을 수 없는 예전 키예요. 볼륨 위젯의 + 단추가 같은 일을 해요.", short: "누를 때마다 한 칸씩", listed: false),
        WidgetInfo(action: .mic, does: "누르면 마이크를 끄고 켜요. 켜져 있으면 불이 들어와요.", short: "누르면 마이크를 끄고 켜요"),
        WidgetInfo(action: .system, does: "CPU·메모리·GPU·온도·프레임·팬·전력·네트워크·디스크·배터리 가운데 이 Mac에서 읽을 수 있는 것을 1초마다 작은 칸으로 보여 줘요. 클수록 많이 보여요. 눌러도 아무 일도 없어요. 하나만 놓을 수 있어요.",
                   short: "CPU·메모리·온도 같은 Mac 상태를 칸으로 보여 줘요"),
        WidgetInfo(action: .media, does: "곡 정보와 재생 버튼이에요. 크기에 따라 모양이 바뀌어요. 하나만 놓을 수 있어요.", short: "곡 정보와 재생 버튼. 크기에 따라 모양이 바뀌어요"),
    ]

    static func of(_ action: Action) -> WidgetInfo? { all.first { $0.action == action } }

    /// 왼쪽 목록과 빈칸 고르기에 보이는 위젯
    static var listed: [WidgetInfo] { all.filter(\.listed) }

    /// 목록과 키 정보에 쓰는 기호. 음악 위젯과 시스템 위젯은 덱에서 아이콘이 없어 따로 정한다.
    var symbol: String {
        if case .symbol(let name) = action.icon { return name }
        return action == .system ? "gauge.with.dots.needle.33percent" : "music.note"
    }

    /// 프로필에 하나만 놓는 위젯
    var single: Bool { action == .media || action == .system }

    /// 새로 놓을 때의 크기 (칸). 음악 위젯은 2×2, 시스템 위젯은 3×1 이고 나머지는 1×1 이다.
    static func size(_ action: Action) -> (w: Int, h: Int) {
        switch action {
        case .media: (2, 2)
        case .system: (3, 1)
        default: (1, 1)
        }
    }
}

/// 잠깐 띄우는 알림
struct Toast: Equatable {
    let id = UUID()
    let text: String
    let undoable: Bool
}

/// 오른쪽 칸의 탭
enum InspectorTab: Hashable {
    case look, idle
}

/// 대기 시간 고르기. 버튼은 자주 쓰는 값이고, 막대는 10초부터 60분까지 칸을 나눠 고른다.
enum IdleTimes {
    static let presets = [30, 60, 300, 600, 1800]

    /// 막대의 칸. 짧은 쪽을 촘촘하게 나눈다.
    static let stops = [10, 15, 20, 25, 30, 35, 40, 45, 50, 55,
                        60, 90, 120, 150, 180, 210, 240, 270,
                        300, 360, 420, 480, 540,
                        600, 900, 1200, 1500,
                        1800, 2400, 3000, 3600]

    /// 초에 가장 가까운 막대 칸
    static func stop(_ seconds: Int) -> Int {
        stops.indices.min { abs(stops[$0] - seconds) < abs(stops[$1] - seconds) } ?? 0
    }

    static func label(_ seconds: Int) -> String {
        let (m, s) = (seconds / 60, seconds % 60)
        return m == 0 ? "\(s)초" : s == 0 ? "\(m)분" : "\(m)분 \(s)초"
    }
}

/// 덱에서 고른 빈칸
struct Cell: Equatable {
    let x: Int
    let y: Int
}

/// 설정 앱의 상태. 상태의 주인은 에이전트이고, 여기서는 바꾼 것을 바로 보여 주고 에이전트에 보낸다.
@MainActor
@Observable
final class Editor {
    /// 에이전트가 마지막으로 알려 준 것
    private(set) var state: ControlState?
    /// 에이전트에 연결할 수 없다 (백그라운드가 꺼졌거나 아직 뜨지 않았다)
    private(set) var unreachable: String?
    /// 에이전트가 끝나서 다시 붙는 중이다. 그동안 [state] 는 마지막 것이다.
    private(set) var reconnecting = false
    /// [state] 를 받은 때. 재생 위치를 늘려 그리는 데 쓴다.
    private(set) var receivedAt = Date()

    /// 편집 중인 프로필. 바꾸면 바로 보이고, 잠시 뒤 에이전트에 보낸다.
    private(set) var profile = Profile(pages: [Page(keys: [])])
    var page = 0
    var selected: String?
    /// 키 정보 창이 열린 키
    var popover: String?
    /// 넣을 것을 고르는 창이 열린 빈칸
    var picker: Cell?
    var hoverTheme: String?
    var tab = InspectorTab.look
    /// 방금 넣거나 바꾼 키
    private(set) var flash: String?
    private(set) var toast: Toast?
    /// 왼쪽 목록에서 끌고 있는 것
    var libraryDrag: LibraryItem?
    /// 덱 위로 끌어 온 것을 놓으면 갈 자리
    var dropTarget: Key?

    private(set) var canUndo = false
    private(set) var canRedo = false
    private var undoStack: [Profile] = []
    private var redoStack: [Profile] = []

    private var client: ControlClient?
    /// 아직 에이전트가 받지 않은 편집이 있다. 그동안 받은 상태의 프로필로 덮지 않는다.
    private var edits = 0
    private var sentEdits = 0
    private var sending: Task<Void, Never>?

    var theme: DeckTheme? { DeckTheme.named(hoverTheme ?? profile.theme) }
    var keys: [Key] { profile.keys }
    var hasMedia: Bool { keys.contains { $0.action == .media } }

    // MARK: - 에이전트

    func connect() {
        let connection = NSXPCConnection(machServiceName: controlServiceName)
        client = ControlClient(connection: connection, requirement: sameTeamRequirement(identifier: "dev.tfdeck.mac.agent"), onInterrupted: {
            Task { @MainActor in
                log.notice("에이전트가 끝나 다시 구독함")
                self.reconnecting = true
            }
        }) { state in
            Task { @MainActor in self.received(state) }
        }
        subscribe()
    }

    /// 상태를 받기 시작한다. 실패하면 조금 뒤 다시 한다.
    func subscribe() {
        Task {
            guard let client else { return }
            switch await client.send(.subscribe) {
            case .ok, .succeeded:
                unreachable = nil
            case .failed(let message):
                log.error("에이전트에 연결하지 못함: \(message, privacy: .public)")
                unreachable = message
                try? await Task.sleep(for: .seconds(2))
                subscribe()
            }
        }
    }

    private func received(_ next: ControlState) {
        let first = state == nil
        state = next
        receivedAt = Date()
        unreachable = nil
        if reconnecting {
            reconnecting = false
            log.notice("에이전트에 다시 붙음")
        }
        if edits == sentEdits && (first || next.profile != profile) {
            profile = next.profile
            page = min(page, profile.pages.count - 1)
            if let selected, !keys.contains(where: { $0.id == selected }) { self.selected = nil }
        }
        if first { openForSnapshot() }
    }

    /// 개발용: TFDECK_SNAPSHOT_OPEN=popover|picker|idle 이면 그 창을 열어 둔다 (TFDECK_SNAPSHOT 과 함께 쓴다)
    private func openForSnapshot() {
        switch ProcessInfo.processInfo.environment["TFDECK_SNAPSHOT_OPEN"] {
        case "popover":
            selected = profile.pages.first?.keys.first { $0.action != .media }?.id
            popover = selected
        case "picker":
            let taken = Set(profile.pages.first?.keys.flatMap { k in (k.y..<k.y + k.h).flatMap { y in (k.x..<k.x + k.w).map { y * 100 + $0 } } } ?? [])
            picker = (0..<profile.rows * profile.columns).map { Cell(x: $0 % profile.columns, y: $0 / profile.columns) }
                .first { !taken.contains($0.y * 100 + $0.x) }
        case "idle":
            tab = .idle
        default:
            break
        }
    }

    func send(_ request: ControlRequest) async -> ControlReply {
        guard let client else { return .failed("백그라운드 프로그램에 연결하지 못했어요") }
        return await client.send(request)
    }

    // MARK: - 바꾸기

    /// 되돌릴 수 있게 바꾸고 에이전트에 보낸다.
    func commit(_ toast: String? = nil, _ change: (inout Profile) -> Void) {
        var next = profile
        change(&next)
        guard next != profile else { return }
        undoStack.append(profile)
        if undoStack.count > 100 { undoStack.removeFirst() }
        redoStack = []
        apply(next)
        if let toast { show(toast) }
    }

    func undo() {
        guard let previous = undoStack.popLast() else { return }
        redoStack.append(profile)
        selected = nil
        popover = nil
        apply(previous)
        toast = nil
    }

    func redo() {
        guard let next = redoStack.popLast() else { return }
        undoStack.append(profile)
        selected = nil
        popover = nil
        apply(next)
    }

    private func apply(_ next: Profile) {
        profile = next
        page = max(0, min(page, profile.pages.count - 1))
        canUndo = !undoStack.isEmpty
        canRedo = !redoStack.isEmpty
        edits += 1
        // 이름을 치는 동안처럼 잇달아 바뀌면 마지막 것만 보낸다
        sending?.cancel()
        sending = Task {
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
            let sent = edits
            let reply = await send(.setProfile(profile))
            sentEdits = max(sentEdits, sent)
            if case .failed(let message) = reply {
                show(message, undoable: false)
                // 에이전트가 가진 것으로 되돌린다
                if let state, edits == sent { profile = state.profile }
            }
        }
    }

    func show(_ text: String, undoable: Bool = true) {
        let next = Toast(text: text, undoable: undoable && canUndo)
        toast = next
        Task {
            try? await Task.sleep(for: .seconds(4))
            if toast == next { toast = nil }
        }
    }

    func hideToast() { toast = nil }

    private func highlight(_ id: String) {
        flash = id
        Task {
            try? await Task.sleep(for: .seconds(1))
            if flash == id { flash = nil }
        }
    }

    // MARK: - 키

    /// 새 키. 앱은 Finder 에 보이는 이름이 파일 이름과 다르면 그 이름을 붙인다.
    func newKey(_ item: LibraryItem, x: Int = 0, y: Int = 0) -> Key {
        var id = ""
        repeat { id = "k" + UUID().uuidString.prefix(8).lowercased() } while keys.contains { $0.id == id }
        let action = item.action
        var label: String?
        if case .app(let path) = item {
            let shown = FileManager.default.displayName(atPath: path).replacing(#/\.app$/#, with: "")
            if shown != action.defaultLabel { label = shown }
        }
        let size = WidgetInfo.size(action)
        return Key(id: id, label: label, action: action, x: x, y: y, w: min(size.w, profile.columns), h: min(size.h, profile.rows))
    }

    /// 음악 위젯과 시스템 위젯은 하나만 놓는다. 이미 있으면 그것을 보여 주고 true.
    private func singleBlocked(_ item: LibraryItem) -> Bool {
        let action = item.action
        guard WidgetInfo.of(action)?.single == true,
              let at = profile.pages.firstIndex(where: { $0.keys.contains { $0.action == action } }) else { return false }
        page = at
        selected = profile.pages[at].keys.first { $0.action == action }?.id
        show("\(action.defaultLabel) 위젯은 하나만 놓을 수 있어요. 지금 있는 것을 표시했어요", undoable: false)
        return true
    }

    /// 빈칸이나 끌어 놓은 자리에 넣는다. 겹친 키는 옆으로 비킨다.
    func place(_ item: LibraryItem, at cell: Cell) {
        guard !singleBlocked(item) else { return }
        let key = newKey(item, x: cell.x, y: cell.y)
        let target = page
        var moved = 0
        commit {
            var pages = $0.pages.map(\.keys)
            moved = Arrange.place(&pages, columns: $0.columns, rows: $0.rows, page: target, key)
            $0.pages = pages.map(Page.init(keys:))
        }
        if moved > 0 { show(overflowNote(moved)) }
        highlight(key.id)
    }

    /// 지금 쪽부터 첫 빈칸에 넣는다. 자리가 없으면 다음 쪽이나 새 쪽에 넣는다.
    func quickAdd(_ item: LibraryItem, from start: Int? = nil) {
        guard !singleBlocked(item) else { return }
        let key = newKey(item)
        let from = start ?? page
        let before = profile.pages.count
        commit {
            var pages = $0.pages.map(\.keys)
            Arrange.putFrom(&pages, columns: $0.columns, rows: $0.rows, page: from, key)
            $0.pages = pages.map(Page.init(keys:))
        }
        let landed = profile.pages.firstIndex { $0.keys.contains { $0.id == key.id } } ?? from
        if landed >= before {
            show("\(from + 1)쪽에 자리가 없어서 새 쪽에 넣었어요")
        } else if landed != from {
            show("\(from + 1)쪽에 자리가 없어서 \(landed + 1)쪽에 넣었어요")
        }
        page = landed
        highlight(key.id)
    }

    /// 같은 쪽 안에서 옮긴다. 겹친 키만 비킨다.
    func move(_ id: String, x: Int, y: Int) {
        guard let (p, key) = find(id), key.x != x || key.y != y else { return }
        var moved = 0
        commit {
            var pages = $0.pages.map(\.keys)
            var target = key
            (target.x, target.y) = (x, y)
            moved = Arrange.place(&pages, columns: $0.columns, rows: $0.rows, page: p, target, vacated: key)
            $0.pages = pages.map(Page.init(keys:))
        }
        if moved > 0 { show(overflowNote(moved)) }
    }

    /// 다른 쪽의 첫 빈칸으로 보낸다.
    func move(_ id: String, toPage target: Int) {
        guard let (p, key) = find(id), p != target else { return }
        commit {
            var pages = $0.pages.map(\.keys)
            pages[p].removeAll { $0.id == id }
            Arrange.putFrom(&pages, columns: $0.columns, rows: $0.rows, page: target, key)
            $0.pages = pages.map(Page.init(keys:))
        }
        page = profile.pages.firstIndex { $0.keys.contains { $0.id == id } } ?? target
        show("\(page + 1)쪽으로 옮겼어요")
        highlight(id)
    }

    func resize(_ id: String, w: Int, h: Int) {
        guard let (p, key) = find(id), key.w != w || key.h != h else { return }
        var moved = 0
        commit {
            var pages = $0.pages.map(\.keys)
            var target = key
            (target.w, target.h) = (w, h)
            moved = Arrange.place(&pages, columns: $0.columns, rows: $0.rows, page: p, target, resize: true)
            $0.pages = pages.map(Page.init(keys:))
        }
        if moved > 0 { show(overflowNote(moved)) }
    }

    func remove(_ id: String) {
        guard let (_, key) = find(id) else { return }
        commit("\(name(of: key)) 키를 뺐어요") { p in
            for i in p.pages.indices { p.pages[i].keys.removeAll { $0.id == id } }
        }
        selected = nil
        popover = nil
    }

    /// 덱에 보이는 이름. 빈 글자면 기본 이름으로 돌아간다. 이름을 치는 동안은 한 번만 되돌리게 [first] 에만 기록한다.
    func rename(_ id: String, _ label: String, first: Bool) {
        let trimmed = label.trimmingCharacters(in: .whitespaces)
        let change: (inout Profile) -> Void = { p in
            for i in p.pages.indices {
                for j in p.pages[i].keys.indices where p.pages[i].keys[j].id == id {
                    p.pages[i].keys[j].label = trimmed.isEmpty ? nil : trimmed
                }
            }
        }
        if first {
            commit(nil, change)
        } else {
            var next = profile
            change(&next)
            apply(next)
        }
    }

    /// 음악 위젯의 재생 버튼 크기. 크게는 저장하지 않는다(기본값).
    func setButtons(_ id: String, _ buttons: MediaButtons) {
        commit { p in
            for i in p.pages.indices {
                for j in p.pages[i].keys.indices where p.pages[i].keys[j].id == id {
                    p.pages[i].keys[j].buttons = buttons == .large ? nil : buttons
                }
            }
        }
    }

    func replaceApp(_ id: String, with path: String) {
        commit("다른 앱으로 바꿨어요") { p in
            for i in p.pages.indices {
                for j in p.pages[i].keys.indices where p.pages[i].keys[j].id == id {
                    p.pages[i].keys[j].action = .app(path: path)
                    p.pages[i].keys[j].label = nil
                }
            }
        }
        highlight(id)
    }

    func find(_ id: String) -> (page: Int, key: Key)? {
        for (p, page) in profile.pages.enumerated() {
            if let key = page.keys.first(where: { $0.id == id }) { return (p, key) }
        }
        return nil
    }

    func name(of key: Key) -> String { key.label ?? key.action.defaultLabel }

    private func overflowNote(_ n: Int) -> String { "자리가 없는 키 \(n)개를 다음 쪽으로 옮겼어요" }

    // MARK: - 쪽

    func addPage() {
        commit { $0.pages.append(Page(keys: [])) }
        page = profile.pages.count - 1
    }

    func deletePage(_ index: Int) {
        guard profile.pages.count > 1 else { return }
        let count = profile.pages[index].keys.count
        commit(count > 0 ? "\(index + 1)쪽과 키 \(count)개를 지웠어요" : "\(index + 1)쪽을 지웠어요") { $0.pages.remove(at: index) }
    }

    // MARK: - 꾸미기

    func setTheme(_ id: String) {
        commit { $0.theme = id }
    }

    static let limits = (portrait: (columns: 2...4, rows: 3...6), landscape: (columns: 3...6, rows: 2...4))

    var landscape: Bool { profile.rotation % 180 != 0 }
    var columnRange: ClosedRange<Int> { landscape ? Self.limits.landscape.columns : Self.limits.portrait.columns }
    var rowRange: ClosedRange<Int> { landscape ? Self.limits.landscape.rows : Self.limits.portrait.rows }

    /// 방향(0 세로, 90 왼쪽으로 눕힌 가로, 270 오른쪽으로 눕힌 가로). 세로와 가로가 바뀌면 칸 수를 맞바꾸고 키를 읽는 순서대로 다시 놓는다.
    func setRotation(_ rotation: Int) {
        guard rotation != profile.rotation else { return }
        var moved = 0
        commit {
            let turned = $0.turned(rotation: rotation)
            $0 = turned.profile
            moved = turned.moved
        }
        if moved > 0 { show(overflowNote(moved)) }
    }

    /// 칸 수. 칸을 줄여도 키는 지우지 않고, 넘치는 키는 다음 쪽으로 옮긴다.
    func setGrid(columns: Int, rows: Int) {
        guard columnRange.contains(columns), rowRange.contains(rows) else { return }
        var moved = 0
        commit {
            ($0.columns, $0.rows) = (columns, rows)
            var pages = $0.pages.map(\.keys)
            moved = Arrange.refit(&pages, columns: columns, rows: rows, keep: true)
            $0.pages = pages.map(Page.init(keys:))
        }
        if moved > 0 { show(overflowNote(moved)) }
    }

    // MARK: - 대기 화면

    var idleOn: Bool { profile.idleOn && profile.idle != nil }

    func setIdleOn(_ on: Bool) {
        commit {
            if $0.idle == nil { $0.idle = IdleSetting(afterS: 300, file: nil) }
            $0.idleOn = on
        }
    }

    func setIdleAfter(_ seconds: Int) {
        commit {
            $0.idle = IdleSetting(afterS: seconds, file: $0.idle?.file)
            $0.idleOn = true
        }
    }

    /// 파일을 덱에 맞게 바꿔 대기 화면으로 둔다. nil 이면 파일을 뺀다.
    func setIdleFile(_ url: URL?) {
        Task {
            if case .failed(let message) = await send(.setIdleFile(path: url?.path)) {
                show(message, undoable: false)
            }
        }
    }
}
