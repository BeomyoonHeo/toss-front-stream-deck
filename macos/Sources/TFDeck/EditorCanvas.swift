import AVFoundation
import AppKit
import Control
import Deck
import SwiftUI
import UniformTypeIdentifiers

private let accent = Color(red: 10 / 255, green: 132 / 255, blue: 1)

/// 가운데: 덱 미리 보기와 쪽. 여기서 바꾼 것은 바로 덱에 보인다.
struct EditorCanvas: View {
    @Environment(Editor.self) private var editor
    @State private var drag: GridDrag?
    @State private var pillFrames: [Int: CGRect] = [:]

    var body: some View {
        VStack(spacing: 14) {
            caption
            if let theme = editor.theme {
                DeckZone(theme: theme, drag: $drag, pillFrames: pillFrames)
            } else {
                Spacer()
                Text("테마 파일이 없어요. 앱을 다시 설치해 주세요.").foregroundStyle(.secondary)
                Spacer()
            }
            PageBar(drag: drag, frames: $pillFrames)
        }
        .padding(.vertical, 16)
        .padding(.horizontal, 20)
        .coordinateSpace(.named("canvas"))
        .overlay(alignment: .bottom) { ToastView().animation(.tfAppear, value: editor.toast) }
    }

    private var caption: some View {
        let text: String? = if editor.tab == .idle {
            !editor.idleOn ? "대기 화면이 꺼져 있어요"
                : editor.profile.idle?.file == nil ? "대기 화면 미리 보기 · 고른 것이 없어 화면을 검게 둬요"
                : "대기 화면 미리 보기 · 덱을 \(IdleTimes.label(editor.profile.idle?.afterS ?? 300)) 동안 만지지 않으면 이렇게 보여요"
        } else if let hover = editor.hoverTheme, hover != editor.profile.theme, let theme = DeckTheme.named(hover) {
            "미리 보는 중: \(theme.name) · 누르면 덱에 적용돼요"
        } else if case .connected = editor.state?.link {
            nil
        } else {
            "덱이 연결되지 않았어요 · 바꾼 내용은 연결되면 보내요"
        }
        return Text(text ?? " ")
            .font(.callout)
            .foregroundStyle(.secondary)
            .contentTransition(.opacity)
            .animation(.tfFade, value: text)
            .frame(height: 18)
    }
}

/// 끄는 키. [grab] 은 키 왼쪽 위에서 잡은 곳까지(dp)다.
struct GridDrag {
    let key: Key
    let resize: Bool
    let grab: CGPoint
    /// canvas 좌표
    var finger: CGPoint
    /// 지금 놓으면 갈 자리. 그리드 밖이면 nil.
    var target: Key?
    /// 쪽 단추 위에 있으면 그 쪽
    var overPage: Int?
}

/// 누르기 시작한 것
private enum Press {
    case key(Key, start: CGPoint)
    case handle(Key, start: CGPoint)
    case cell(Cell)
    case outside
}

/// 덱 화면을 창에 맞게 줄여 보여 주고, 그 위에서 고르고 끌고 놓는다.
/// 덱 그림은 dp 로 그려 한꺼번에 줄이고, 손잡이와 테두리는 Mac 의 크기로 그 위에 따로 그린다.
private struct DeckZone: View {
    @Environment(Editor.self) private var editor
    let theme: DeckTheme
    @Binding var drag: GridDrag?
    let pillFrames: [Int: CGRect]
    @State private var press: Press?
    /// canvas 좌표에서 화면의 왼쪽 위
    @State private var origin: CGPoint = .zero
    @FocusState private var focused: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let base = DeckSize.base(landscape: editor.landscape)
        GeometryReader { zone in
            let scale = min((zone.size.width - 28) / base.width, (zone.size.height - 28) / base.height, 1.3)
            let screen = CGSize(width: base.width * scale, height: base.height * scale)
            let area = CGSize(width: base.width - DeckSize.padding * 2,
                              height: base.height - DeckSize.padding * 2 - DeckSize.legend - DeckSize.gap)
            let g = DeckGeometry(columns: editor.profile.columns, rows: editor.profile.rows, area: area)
            let grid = DeckSize.gridOrigin(legend: true)
            // 덱 dp → 이 화면의 pt
            let toScreen = { (r: CGRect) in
                CGRect(x: (r.minX + grid.x) * scale, y: (r.minY + grid.y) * scale, width: r.width * scale, height: r.height * scale)
            }
            ZStack(alignment: .topLeading) {
                // 테마에 마우스를 올리거나 테마를 바꾸면 덱 그림을 바꿔 보인다
                screenContent(base: base, g: g)
                    .animation(.tfFade, value: theme.id)
                    .frame(width: base.width, height: base.height)
                    .clipShape(RoundedRectangle(cornerRadius: 3))
                    .scaleEffect(scale, anchor: .topLeading)
                    .frame(width: screen.width, height: screen.height, alignment: .topLeading)
                if editor.tab == .look {
                    chrome(g: g, toScreen: toScreen, scale: scale)
                    popoverAnchors(g: g, toScreen: toScreen)
                }
            }
            .frame(width: screen.width, height: screen.height)
            .padding(14)
            .background(RoundedRectangle(cornerRadius: 26).fill(Color(white: 0.1)).shadow(color: .black.opacity(0.35), radius: 16, y: 8))
            // 세로·가로를 바꾸면 화면이 새 모양으로 바뀌고 키는 새 자리로 간다
            .animation(reduceMotion ? nil : .tfSlide, value: editor.landscape)
            .onGeometryChange(for: CGPoint.self) { $0.frame(in: .named("canvas")).origin } action: {
                origin = CGPoint(x: $0.x + 14, y: $0.y + 14)
            }
            .contentShape(Rectangle())
            .gesture(editor.tab == .look ? gesture(g: g, scale: scale, grid: grid) : nil)
            .onDrop(of: [.utf8PlainText, .fileURL], delegate: GridDrop(editor: editor, geometry: g, toGrid: { p in
                CGPoint(x: (p.x - 14) / scale - grid.x, y: (p.y - 14) / scale - grid.y)
            }))
            .focusable()
            .focusEffectDisabled()
            .focused($focused)
            .onDeleteCommand {
                if let id = editor.selected { editor.remove(id) }
            }
            .onKeyPress(.escape) {
                editor.selected = nil
                return .handled
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    // MARK: 그림

    private func screenContent(base: CGSize, g: DeckGeometry) -> some View {
        let idle = editor.tab == .idle && editor.idleOn
        // 대기 화면과 덱 화면을 바꿔 보일 때 둘이 겹쳐 흐려지도록 ZStack 에 둔다
        return ZStack {
            if idle {
                IdlePreview(path: editor.profile.idle?.file == nil ? nil : editor.state?.idlePath, kind: editor.profile.idle?.file?.kind)
            } else {
                let link = editor.state?.link
                let online = if case .connected = link { true } else { false }
                DeckScreenView(
                    theme: theme, columns: editor.profile.columns, rows: editor.profile.rows, keys: shownKeys(),
                    media: editor.state?.media.map { MediaShown(info: $0, artwork: editor.state?.artwork, at: editor.receivedAt) },
                    stats: editor.state?.readings.stats,
                    legend: LegendInfo(text: online ? "\(Host.current().localizedName ?? "Mac")에 Wi-Fi로 연결됨" : "연결 끊김",
                                       online: online, pages: editor.profile.pages.count, page: editor.page)
                )
            }
        }
        .animation(.tfFade, value: idle)
    }

    /// 지금 쪽의 키. 끄는 동안에는 놓으면 어떻게 될지 [Arrange] 로 미리 놓는다.
    private func shownKeys() -> [ShownKey] {
        let p = editor.profile
        var pages = p.pages.map(\.keys)
        let page = editor.page
        guard pages.indices.contains(page) else { return [] }
        var faded: String?
        if let d = drag, let t = d.target, d.overPage == nil {
            Arrange.place(&pages, columns: p.columns, rows: p.rows, page: page, t, vacated: d.resize ? nil : d.key, resize: d.resize)
            if !d.resize { faded = d.key.id }
        } else if let drop = editor.dropTarget {
            Arrange.place(&pages, columns: p.columns, rows: p.rows, page: page, drop)
            faded = drop.id
        }
        let order = Dictionary(p.keys.enumerated().map { ($1.id, $0) }, uniquingKeysWith: { a, _ in a })
        let readings = editor.state?.readings ?? Readings()
        // 끌기 시작하면 누름은 끝난 것으로 본다
        let pressed: String? = if drag == nil, case .key(let key, _) = press { key.id } else { nil }
        return pages[page].map { key in
            ShownKey(key: key, look: key.action.look(label: key.label, readings: readings), icon: KeyIcon(key.action.icon),
                     index: order[key.id] ?? p.keys.count, faded: key.id == faded, pressed: key.id == pressed, fresh: key.id == editor.flash)
        }
    }

    /// 고른 키의 테두리와 손잡이, 옮길 자리, 손가락을 따라오는 키
    @ViewBuilder
    private func chrome(g: DeckGeometry, toScreen: @escaping (CGRect) -> CGRect, scale: CGFloat) -> some View {
        let keys = editor.profile.pages.indices.contains(editor.page) ? editor.profile.pages[editor.page].keys : []
        let glide: Animation? = reduceMotion ? nil : .tfSlide
        ZStack(alignment: .topLeading) {
            if let d = drag {
                if let t = d.target, d.overPage == nil {
                    let r = toScreen(g.rect(t)).insetBy(dx: -4, dy: -4)
                    RoundedRectangle(cornerRadius: 10)
                        .strokeBorder(accent, style: StrokeStyle(lineWidth: 2, dash: d.resize ? [] : [6, 4]))
                        .background(RoundedRectangle(cornerRadius: 10).fill(accent.opacity(d.resize ? 0 : 0.12)))
                        .frame(width: r.width, height: r.height)
                        .offset(x: r.minX, y: r.minY)
                        .animation(glide, value: r)
                    if d.resize { handle.position(x: r.maxX - 4, y: r.maxY - 6).animation(glide, value: r) }
                }
                if !d.resize {
                    let r = g.rect(d.key)
                    KeyContent(theme: theme, type: DeckType(theme: theme),
                               shown: ShownKey(key: d.key, look: d.key.action.look(label: d.key.label, readings: editor.state?.readings ?? Readings()),
                                               icon: KeyIcon(d.key.action.icon), index: 0),
                               media: editor.state?.media.map { MediaShown(info: $0, artwork: editor.state?.artwork, at: editor.receivedAt) },
                               stats: editor.state?.readings.stats, geometry: g)
                        .frame(width: r.width, height: r.height - 2)
                        // 제자리 크기에서 들어 올리듯 커진다
                        .arrive(scale: 1 / 1.04)
                        .scaleEffect(scale * 1.04, anchor: .topLeading)
                        .opacity(0.95)
                        .shadow(color: .black.opacity(0.4), radius: 10, y: 6)
                        .offset(x: d.finger.x - origin.x - d.grab.x * scale, y: d.finger.y - origin.y - d.grab.y * scale)
                        .allowsHitTesting(false)
                        .transition(.tfLeave)
                }
            } else if let drop = editor.dropTarget {
                let r = toScreen(g.rect(drop)).insetBy(dx: -4, dy: -4)
                RoundedRectangle(cornerRadius: 10)
                    .strokeBorder(accent, style: StrokeStyle(lineWidth: 2, dash: [6, 4]))
                    .frame(width: r.width, height: r.height)
                    .offset(x: r.minX, y: r.minY)
                    .animation(glide, value: r)
            } else {
                ForEach(keys.filter { $0.id == editor.selected || $0.id == editor.flash }, id: \.id) { key in
                    let r = toScreen(g.rect(key)).insetBy(dx: -4, dy: -4)
                    // 테두리는 살짝 크게 나타나 키에 맞춰 줄어든다
                    RoundedRectangle(cornerRadius: 10)
                        .strokeBorder(accent, lineWidth: key.id == editor.selected ? 2.5 : 2)
                        .arrive(scale: 1.06)
                        .frame(width: r.width, height: r.height)
                        .offset(x: r.minX, y: r.minY)
                        .animation(glide, value: r)
                        .transition(.tfLeave)
                    if key.id == editor.selected {
                        handle.arrive(scale: 0.5).position(x: r.maxX - 4, y: r.maxY - 6).animation(glide, value: r).transition(.tfLeave)
                    }
                }
            }
        }
        .allowsHitTesting(false)
        .animation(.tfFade, value: editor.flash)
        .animation(.tfFade, value: editor.selected)
        .animation(.tfFade, value: drag == nil)
    }

    private var handle: some View {
        Circle().fill(.white).frame(width: 12, height: 12).overlay(Circle().strokeBorder(accent, lineWidth: 3)).frame(width: 18, height: 18)
            .background(Circle().fill(accent))
            .clipShape(Circle())
    }

    /// 키 정보 창과 넣을 것을 고르는 창이 가리키는 자리
    @ViewBuilder
    private func popoverAnchors(g: DeckGeometry, toScreen: (CGRect) -> CGRect) -> some View {
        if let id = editor.popover, let (p, key) = editor.find(id), p == editor.page {
            let r = toScreen(g.rect(key))
            Color.clear
                .frame(width: r.width, height: r.height)
                .popover(isPresented: Binding(get: { editor.popover == id }, set: { if !$0 { editor.popover = nil } }), arrowEdge: .trailing) {
                    KeyPopover(id: id)
                }
                // 창이 가리키는 자리는 레이아웃의 자리다. offset 은 그리는 자리만 옮기므로 position 을 쓴다.
                .position(x: r.midX, y: r.midY)
                .allowsHitTesting(false)
        }
        if let cell = editor.picker {
            let r = toScreen(g.rect(x: cell.x, y: cell.y))
            Color.clear
                .frame(width: r.width, height: r.height)
                .popover(isPresented: Binding(get: { editor.picker == cell }, set: { if !$0 { editor.picker = nil } }), arrowEdge: .trailing) {
                    PickerPopover(cell: cell)
                }
                .position(x: r.midX, y: r.midY)
                .allowsHitTesting(false)
        }
    }

    // MARK: 손

    /// 누르면 고르고 정보 창을 열며, 끌면 옮기고, 손잡이를 끌면 크기를 바꾼다. 빈칸을 누르면 넣을 것을 고른다.
    private func gesture(g: DeckGeometry, scale: CGFloat, grid: CGPoint) -> some Gesture {
        // canvas 좌표 → 칸 좌표 (dp)
        let toGrid = { (p: CGPoint) in CGPoint(x: (p.x - origin.x) / scale - grid.x, y: (p.y - origin.y) / scale - grid.y) }
        return DragGesture(minimumDistance: 0, coordinateSpace: .named("canvas"))
            .onChanged { value in
                if press == nil {
                    focused = true
                    press = pressAt(toGrid(value.startLocation), g: g, scale: scale)
                }
                let moved = hypot(value.translation.width, value.translation.height) > 3
                if drag == nil, moved {
                    switch press {
                    case .key(let key, let start), .handle(let key, let start):
                        let resize = if case .handle = press { true } else { false }
                        let r = g.rect(key)
                        drag = GridDrag(key: key, resize: resize, grab: CGPoint(x: start.x - r.minX, y: start.y - r.minY), finger: value.location)
                        editor.popover = nil
                        editor.picker = nil
                    default: break
                    }
                }
                guard var d = drag else { return }
                d.finger = value.location
                d.overPage = d.resize ? nil : pillFrames.first { $0.value.contains(value.location) }?.key
                d.target = target(of: d, at: toGrid(value.location), g: g)
                drag = d
            }
            .onEnded { _ in
                defer {
                    press = nil
                    drag = nil
                }
                if let d = drag {
                    if let page = d.overPage {
                        if page != editor.page { editor.move(d.key.id, toPage: page) }
                    } else if let t = d.target {
                        if d.resize { editor.resize(d.key.id, w: t.w, h: t.h) } else { editor.move(d.key.id, x: t.x, y: t.y) }
                    }
                    editor.selected = d.key.id
                    return
                }
                switch press {
                case .key(let key, _), .handle(let key, _):
                    editor.picker = nil
                    editor.selected = key.id
                    editor.popover = editor.popover == key.id ? nil : key.id
                case .cell(let cell):
                    editor.selected = nil
                    editor.popover = nil
                    editor.picker = cell
                case .outside, nil:
                    editor.selected = nil
                    editor.popover = nil
                }
            }
    }

    private func pressAt(_ p: CGPoint, g: DeckGeometry, scale: CGFloat) -> Press {
        let keys = editor.profile.pages.indices.contains(editor.page) ? editor.profile.pages[editor.page].keys : []
        // 손잡이는 작게 그리지만 넓게 받는다
        if let selected = keys.first(where: { $0.id == editor.selected }) {
            let r = g.rect(selected)
            if hypot(p.x - r.maxX, p.y - r.maxY) < 14 / scale { return .handle(selected, start: p) }
        }
        if let key = keys.last(where: { g.rect($0).contains(p) }) { return .key(key, start: p) }
        let cell = g.cell(at: p)
        if cell.x >= 0, cell.y >= 0, cell.x < editor.profile.columns, cell.y < editor.profile.rows { return .cell(cell) }
        return .outside
    }

    /// 놓을 자리. 옮기기는 잡은 칸을 기준으로, 크기 바꾸기는 손가락이 있는 칸까지다.
    private func target(of d: GridDrag, at p: CGPoint, g: DeckGeometry) -> Key? {
        let cell = g.cell(at: p)
        var key = d.key
        if d.resize {
            key.w = max(1, min(cell.x - key.x + 1, g.columns - key.x))
            key.h = max(1, min(cell.y - key.y + 1, g.rows - key.y))
            return key
        }
        guard g.over(p) else { return nil }
        let grabbed = g.cell(at: d.grab)
        key.x = cell.x - grabbed.x
        key.y = cell.y - grabbed.y
        return key
    }
}

/// 왼쪽 목록이나 Finder 에서 끌어 온 것을 놓는다.
private struct GridDrop: DropDelegate {
    let editor: Editor
    let geometry: DeckGeometry
    let toGrid: (CGPoint) -> CGPoint

    func validateDrop(info: DropInfo) -> Bool {
        editor.tab == .look && info.hasItemsConforming(to: [.utf8PlainText, .fileURL])
    }

    func dropUpdated(info: DropInfo) -> DropProposal? {
        let p = toGrid(info.location)
        guard geometry.over(p) else {
            editor.dropTarget = nil
            return DropProposal(operation: .copy)
        }
        let cell = geometry.cell(at: p)
        let item = fromLibrary(info) ? editor.libraryDrag : nil
        let size = WidgetInfo.size(item?.action ?? .app(path: ""))
        editor.dropTarget = Key(id: "drop", action: item?.action ?? .app(path: ""), x: cell.x, y: cell.y,
                                w: min(size.w, geometry.columns), h: min(size.h, geometry.rows))
        return DropProposal(operation: .copy)
    }

    func dropExited(info: DropInfo) {
        editor.dropTarget = nil
    }

    func performDrop(info: DropInfo) -> Bool {
        defer {
            editor.dropTarget = nil
            editor.libraryDrag = nil
        }
        let p = toGrid(info.location)
        guard geometry.over(p) else { return false }
        let found = geometry.cell(at: p)
        let cell = Cell(x: max(0, min(found.x, geometry.columns - 1)), y: max(0, min(found.y, geometry.rows - 1)))
        if fromLibrary(info), let item = editor.libraryDrag {
            editor.place(item, at: cell)
            return true
        }
        for provider in info.itemProviders(for: [.fileURL]) {
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                guard let url, url.pathExtension == "app" else { return }
                Task { @MainActor in editor.place(.app(path: url.path), at: cell) }
            }
        }
        return true
    }

    private func fromLibrary(_ info: DropInfo) -> Bool {
        info.hasItemsConforming(to: [.utf8PlainText]) && !info.hasItemsConforming(to: [.fileURL])
    }
}

/// 덱 아래의 쪽 단추. 키를 끌어 쪽 단추에 놓으면 그 쪽으로 옮긴다.
private struct PageBar: View {
    @Environment(Editor.self) private var editor
    let drag: GridDrag?
    @Binding var frames: [Int: CGRect]
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 6) {
            ForEach(editor.profile.pages.indices, id: \.self) { i in
                let on = i == editor.page
                let hot = drag?.overPage == i
                HStack(spacing: 4) {
                    Text("\(i + 1)쪽")
                    if editor.profile.pages.count > 1 && on {
                        Button {
                            editor.deletePage(i)
                        } label: {
                            Image(systemName: "xmark").font(.system(size: 8, weight: .bold))
                        }
                        .buttonStyle(.plain)
                        .help("쪽 지우기")
                    }
                }
                .font(.callout.weight(on ? .semibold : .regular))
                .padding(.horizontal, 12)
                .frame(height: 26)
                .background(Capsule().fill(hot ? accent.opacity(0.35) : on ? Color.primary.opacity(0.14) : Color.primary.opacity(0.05)))
                .overlay(Capsule().strokeBorder(hot ? accent : .clear, lineWidth: 1.5))
                .contentShape(Capsule())
                .onTapGesture {
                    editor.page = i
                    editor.selected = nil
                    editor.popover = nil
                }
                .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("canvas")) } action: { frames[i] = $0 }
                .onDrop(of: [.utf8PlainText], isTargeted: nil) { _ in
                    guard let item = editor.libraryDrag else { return false }
                    editor.libraryDrag = nil
                    editor.quickAdd(item, from: i)
                    return true
                }
                .transition(.tfPop(scale: 0.8, reduceMotion: reduceMotion))
            }
            Button {
                editor.addPage()
            } label: {
                Label("쪽 추가", systemImage: "plus").font(.callout)
            }
            .buttonStyle(.borderless)
            .padding(.leading, 4)
        }
        .animation(.tfFade, value: editor.page)
        .animation(.tfFade, value: drag?.overPage)
        .animation(reduceMotion ? .tfFade : .tfAppear, value: editor.profile.pages.count)
        .onChange(of: editor.profile.pages.count) { _, count in frames = frames.filter { $0.key < count } }
    }
}

/// 잠깐 띄우는 알림. 되돌릴 수 있으면 되돌리기 단추를 붙인다.
private struct ToastView: View {
    @Environment(Editor.self) private var editor
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        if let toast = editor.toast {
            HStack(spacing: 12) {
                Text(toast.text).font(.callout)
                if toast.undoable {
                    Button("되돌리기") { editor.undo() }.buttonStyle(.borderless).font(.callout.weight(.semibold))
                }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 10)
            .background(.regularMaterial, in: Capsule())
            .shadow(color: .black.opacity(0.2), radius: 8, y: 3)
            .padding(.bottom, 56)
            // 아래에서 조금만 떠오른다
            .transition(.tfPop(offset: CGSize(width: 0, height: 12), reduceMotion: reduceMotion))
            .id(toast.id)
        }
    }
}

/// 대기 화면 미리 보기: 화면을 꽉 채우고 넘치는 가장자리는 자른다.
/// 덱의 대기 화면과 같은 규칙으로 그린다: 화면과 비율이 비슷하면 꽉 채우고, 많이 다르면 전체를 보여 주고
/// 남는 자리는 같은 그림(동영상은 첫 장면)을 흐리고 어둡게 깐다 (규격의 '대기 화면').
private struct IdlePreview: View {
    let path: String?
    let kind: IdleKind?
    @State private var poster: NSImage?

    var body: some View {
        GeometryReader { g in
            let screen = g.size.width / max(g.size.height, 1)
            ZStack {
                Color.black
                if let path {
                    switch kind {
                    case .image:
                        if let image = NSImage(contentsOfFile: path) {
                            let fill = fills(image.size, screen)
                            if !fill { IdleBackdrop(image: image) }
                            Image(nsImage: image).resizable().aspectRatio(contentMode: fill ? .fill : .fit)
                                .frame(width: g.size.width, height: g.size.height)
                        }
                    case .video:
                        let fill = poster.map { fills($0.size, screen) } ?? true
                        if !fill, let poster { IdleBackdrop(image: poster) }
                        LoopingVideo(url: URL(fileURLWithPath: path), fill: fill)
                    case nil:
                        EmptyView()
                    }
                }
            }
            .frame(width: g.size.width, height: g.size.height)
        }
        .clipped()
        .task(id: path) { poster = kind == .video ? await firstFrame(path) : nil }
    }

    /// 자르고도 80% 넘게 보이면 꽉 채운다. 덱 앱의 `fills` 와 같다.
    private func fills(_ size: CGSize, _ screen: CGFloat) -> Bool {
        guard size.width > 0, size.height > 0, screen > 0 else { return true }
        let media = size.width / size.height
        return min(media / screen, screen / media) >= 0.8
    }

    private func firstFrame(_ path: String?) async -> NSImage? {
        guard let path else { return nil }
        let generator = AVAssetImageGenerator(asset: AVURLAsset(url: URL(fileURLWithPath: path)))
        generator.appliesPreferredTrackTransform = true
        guard let frame = try? await generator.image(at: .zero).image else { return nil }
        return NSImage(cgImage: frame, size: CGSize(width: frame.width, height: frame.height))
    }
}

/// 대기 화면의 남는 자리를 채우는 흐리고 어두운 그림
private struct IdleBackdrop: View {
    let image: NSImage

    var body: some View {
        Image(nsImage: image).resizable().scaledToFill()
            .frame(minWidth: 0, maxWidth: .infinity, minHeight: 0, maxHeight: .infinity)
            .clipped()
            .blur(radius: 18, opaque: true)
            .overlay(Color.black.opacity(0.45))
    }
}

/// 소리 없이 되풀이하는 동영상. [fill] 이 아니면 전체가 들어오게 그리고 바깥은 비워 둔다.
private struct LoopingVideo: NSViewRepresentable {
    let url: URL
    var fill = true

    func makeNSView(context: Context) -> PlayerView { PlayerView(url: url) }

    func updateNSView(_ view: PlayerView, context: Context) {
        if view.url != url { view.play(url) }
        (view.layer as? AVPlayerLayer)?.videoGravity = fill ? .resizeAspectFill : .resizeAspect
    }

    final class PlayerView: NSView {
        private(set) var url: URL
        private let player = AVQueuePlayer()
        private var looper: AVPlayerLooper?

        init(url: URL) {
            self.url = url
            super.init(frame: .zero)
            wantsLayer = true
            let layer = AVPlayerLayer(player: player)
            layer.videoGravity = .resizeAspectFill
            self.layer = layer
            player.isMuted = true
            play(url)
        }

        required init?(coder: NSCoder) { nil }

        func play(_ url: URL) {
            self.url = url
            looper = AVPlayerLooper(player: player, templateItem: AVPlayerItem(url: url))
            player.play()
        }
    }
}
