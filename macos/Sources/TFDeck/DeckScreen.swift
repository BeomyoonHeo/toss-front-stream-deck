import Deck
import SwiftUI

// 덱 화면 (kiosk/…/ui/DeckScreen.kt, Grid.kt, Media.kt). 크기와 배치는 모든 테마에서 같다.

/// 덱 화면의 크기 (dp). 800×1280 px 에 밀도 1.75 다.
enum DeckSize {
    static func base(landscape: Bool) -> CGSize { landscape ? CGSize(width: 731, height: 457) : CGSize(width: 457, height: 731) }
    static let padding: CGFloat = 12
    static let legend: CGFloat = 26
    static let gap: CGFloat = 10
    /// 화면 왼쪽 위에서 칸의 왼쪽 위까지
    static func gridOrigin(legend: Bool) -> CGPoint { CGPoint(x: padding, y: padding + (legend ? self.legend + gap : 0)) }
}

/// 칸 크기와 위치
struct DeckGeometry {
    let columns: Int
    let rows: Int
    let cell: CGSize

    init(columns: Int, rows: Int, area: CGSize) {
        self.columns = columns
        self.rows = rows
        cell = CGSize(width: (area.width - DeckSize.gap * CGFloat(columns - 1)) / CGFloat(columns),
                      height: (area.height - DeckSize.gap * CGFloat(rows - 1)) / CGFloat(rows))
    }

    var compact: Bool { cell.height < 100 }

    func rect(x: Int, y: Int, w: Int = 1, h: Int = 1) -> CGRect {
        CGRect(x: CGFloat(x) * (cell.width + DeckSize.gap), y: CGFloat(y) * (cell.height + DeckSize.gap),
               width: CGFloat(w) * cell.width + CGFloat(w - 1) * DeckSize.gap, height: CGFloat(h) * cell.height + CGFloat(h - 1) * DeckSize.gap)
    }

    func rect(_ k: Key) -> CGRect { rect(x: k.x, y: k.y, w: k.w, h: k.h) }

    /// 점 아래의 칸. 칸 사이 틈은 가까운 쪽으로 친다.
    func cell(at p: CGPoint) -> Cell {
        Cell(x: Int(((p.x + DeckSize.gap / 2) / (cell.width + DeckSize.gap)).rounded(.down)),
             y: Int(((p.y + DeckSize.gap / 2) / (cell.height + DeckSize.gap)).rounded(.down)))
    }

    /// 그리드 둘레를 조금 벗어나도 그리드 위로 본다.
    func over(_ p: CGPoint, margin: CGFloat = 24) -> Bool {
        let size = rect(x: 0, y: 0, w: columns, h: rows).size
        return p.x > -margin && p.y > -margin && p.x < size.width + margin && p.y < size.height + margin
    }
}

/// 미리 보기에 그릴 키 하나
struct ShownKey: Identifiable {
    let key: Key
    var look: Appearance
    var icon: KeyIcon?
    /// 테마의 키 색을 고르는 번호. 끄는 동안 색이 바뀌지 않게 키마다 정해 둔다.
    var index: Int
    var faded = false
    var id: String { key.id }
}

/// 음악 위젯에 그릴 것
struct MediaShown {
    let info: MediaInfo
    let artwork: Data?
    /// [info] 를 받은 때
    let at: Date
}

/// 덱 화면 전체: 판, 맨 윗줄, 빈칸과 키
struct DeckScreenView: View {
    let theme: DeckTheme
    let columns: Int
    let rows: Int
    let keys: [ShownKey]
    var media: MediaShown?
    /// nil 이면 맨 윗줄을 그리지 않는다 (테마 견본)
    var legend: LegendInfo?

    var body: some View {
        let type = DeckType(theme: theme)
        VStack(spacing: DeckSize.gap) {
            if let legend {
                if let bars = theme.colors.legendBar {
                    LegendBar(theme: theme, type: type, info: legend, bars: bars)
                } else {
                    LegendView(theme: theme, type: type, info: legend)
                }
            }
            GeometryReader { area in
                let g = DeckGeometry(columns: columns, rows: rows, area: area.size)
                ZStack(alignment: .topLeading) {
                    let taken = Set(keys.flatMap { k in (k.key.y..<k.key.y + k.key.h).flatMap { y in (k.key.x..<k.key.x + k.key.w).map { y * 100 + $0 } } })
                    ForEach(0..<rows * columns, id: \.self) { i in
                        let (x, y) = (i % columns, i / columns)
                        if !taken.contains(y * 100 + x) {
                            let r = g.rect(x: x, y: y)
                            WellFace(theme: theme).frame(width: r.width, height: r.height - 2).offset(x: r.minX, y: r.minY)
                        }
                    }
                    ForEach(keys) { k in
                        let r = g.rect(k.key)
                        KeyContent(theme: theme, type: type, shown: k, media: media, geometry: g)
                            .frame(width: r.width, height: r.height - 2)
                            .opacity(k.faded ? 0.28 : 1)
                            .offset(x: r.minX, y: r.minY)
                            .animation(.snappy(duration: 0.2), value: r)
                    }
                }
            }
        }
        .padding(DeckSize.padding)
        .background(Plate(theme: theme))
        .overlay(ScreenTexture(theme: theme).allowsHitTesting(false))
    }
}

/// 키 하나의 그림. 음악 위젯이면 위젯을 그린다.
struct KeyContent: View {
    let theme: DeckTheme
    let type: DeckType
    let shown: ShownKey
    let media: MediaShown?
    let geometry: DeckGeometry

    var body: some View {
        if shown.key.action == .media {
            MediaWidget(theme: theme, type: type, media: media, w: shown.key.w, h: shown.key.h, cell: geometry.cell)
        } else {
            DeckKeyView(theme: theme, type: type, look: shown.look, icon: shown.icon, index: shown.index,
                        compact: geometry.compact, w: shown.key.w, h: shown.key.h)
        }
    }
}

struct LegendInfo {
    let text: String
    let online: Bool
    let pages: Int
    let page: Int
}

/// 맨 윗줄: 연결 상태와 쪽 점
private struct LegendView: View {
    let theme: DeckTheme
    let type: DeckType
    let info: LegendInfo

    var body: some View {
        let color = theme.colors.legend.color
        let glow = theme.style.glow == .all ? theme.glowColor : nil
        HStack(spacing: 12) {
            HStack(spacing: 7) {
                if info.online {
                    Circle().fill(color).frame(width: 7, height: 7)
                } else {
                    Circle().strokeBorder(color, lineWidth: 1.5).frame(width: 7, height: 7)
                }
                Text(info.text).font(type.small.font).foregroundStyle(color).lineLimit(1).glow(glow, radius: theme.glowRadius)
            }
            Spacer(minLength: 0)
            if info.pages > 1 {
                HStack(spacing: 6) {
                    ForEach(0..<info.pages, id: \.self) { i in
                        Circle().fill(color).frame(width: 6, height: 6).opacity(i == info.page ? 1 : 0.3)
                    }
                }
            }
        }
        .padding(.horizontal, 4)
        .frame(height: DeckSize.legend)
    }
}

/// 색 막대로 그린 맨 윗줄 (colors.legendBar). 막대 셋: 연결 상태, 빈 칸, 쪽 표시.
private struct LegendBar: View {
    let theme: DeckTheme
    let type: DeckType
    let info: LegendInfo
    let bars: [ThemeColor]

    var body: some View {
        let ink = theme.colors.ink.color
        let round: CGFloat = 13
        HStack(spacing: 6) {
            HStack(spacing: 7) {
                if info.online {
                    Circle().fill(ink).frame(width: 7, height: 7)
                } else {
                    Circle().strokeBorder(ink, lineWidth: 1.5).frame(width: 7, height: 7)
                }
                Text(info.text).font(type.small.font).foregroundStyle(ink).lineLimit(1)
            }
            .padding(.horizontal, 12)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
            .background(UnevenRoundedRectangle(topLeadingRadius: round, bottomLeadingRadius: round).fill(bars[0].color))
            bars[1 % bars.count].color.frame(width: 44)
            HStack(spacing: 6) {
                if info.pages > 1 {
                    ForEach(0..<info.pages, id: \.self) { i in
                        Circle().fill(ink).frame(width: 6, height: 6).opacity(i == info.page ? 1 : 0.35)
                    }
                }
            }
            .frame(width: 70)
            .frame(maxHeight: .infinity)
            .background(UnevenRoundedRectangle(bottomTrailingRadius: round, topTrailingRadius: round).fill(bars[2 % bars.count].color))
        }
        .frame(height: DeckSize.legend)
    }
}

// MARK: - 음악 위젯

/// 크기에 따라 보이는 것이 다르다 (규격의 '음악 위젯').
/// 1×1 은 재생/정지 키, 한 줄이면 표시창 옆에 재생 키(너비 5 이상이면 이전·다음도),
/// 두 줄 이상이면 표시창 아래에 재생 키 줄(너비 2 이상이면 이전·다음도)이다.
private struct MediaWidget: View {
    let theme: DeckTheme
    let type: DeckType
    let media: MediaShown?
    let w: Int
    let h: Int
    let cell: CGSize

    var body: some View {
        if w == 1 && h == 1 {
            transport(.toggle)
        } else if h >= 2 {
            VStack(spacing: 12) {
                MediaWindow(theme: theme, type: type, media: media)
                HStack(spacing: DeckSize.gap) { keys(all: w >= 2) }.frame(height: min(56, cell.height * 0.55))
            }
        } else {
            HStack(spacing: DeckSize.gap) {
                MediaWindow(theme: theme, type: type, media: media)
                keys(all: w >= 5).frame(width: cell.width)
            }
        }
    }

    @ViewBuilder
    private func keys(all: Bool) -> some View {
        if all { transport(.previous) }
        transport(.toggle)
        if all { transport(.next) }
    }

    private enum Button { case previous, toggle, next }

    private func transport(_ button: Button) -> some View {
        let glyph: TransportGlyph = switch button {
        case .previous: .previous
        case .next: .next
        case .toggle: media?.info.playing == true ? .pause : .play
        }
        // 재생 중인 음악이 없으면 흐리게 그린다
        return KeyFrame(theme: theme) { TransportIcon(glyph: glyph, ink: $0) }.opacity(media == nil ? 0.4 : 1)
    }
}

/// 곡 정보 창. 앨범 그림은 창 크기에 맞춰 키우고, 넓으면 오른쪽에 앱 이름과 시간을 쓴다.
private struct MediaWindow: View {
    let theme: DeckTheme
    let type: DeckType
    let media: MediaShown?

    var body: some View {
        let c = theme.colors
        let glow = theme.style.glow == .all ? theme.glowColor : nil
        DeckWindow(theme: theme) {
            TimelineView(.periodic(from: .now, by: 0.5)) { time in
                let position = position(at: time.date)
                ZStack(alignment: .bottomLeading) {
                    GeometryReader { box in
                        let art = min(max(min(box.size.height - 20, box.size.width * 0.42), 30), 132)
                        let showMeta = box.size.width - art > 250
                        HStack(spacing: 12) {
                            if let media {
                                if let artwork = media.artwork {
                                    IconView(theme: theme, icon: .image(artwork), size: art, ink: Ink(color: c.glassInk.color, glow: nil))
                                        .clipShape(RoundedRectangle(cornerRadius: min(6, theme.shape.windowRadius)))
                                }
                                MediaText(theme: theme, type: type, info: media.info, position: position, showMeta: showMeta, big: art > 80, glow: glow)
                            } else {
                                NoteIcon(color: c.glassInk2.color).frame(width: art * 0.6, height: art * 0.6)
                                Text("재생 중인 음악이 없어요").font(type.small.font).foregroundStyle(c.glassInk2.color)
                                    .glow(glow, radius: theme.glowRadius)
                                Spacer(minLength: 0)
                            }
                        }
                        .padding(.leading, 10)
                        .padding(.trailing, 14)
                        .frame(maxHeight: .infinity)
                    }
                    if let position, let duration = media?.info.durationMs, duration > 0 {
                        progress(Double(position) / Double(duration))
                    }
                }
            }
        }
    }

    /// 재생 중에는 받은 위치에서 스스로 늘려 그린다
    private func position(at now: Date) -> Int? {
        guard let media, let start = media.info.positionMs else { return nil }
        let elapsed = media.info.playing ? Int(now.timeIntervalSince(media.at) * 1000) : 0
        return min(start + max(0, elapsed), media.info.durationMs ?? .max)
    }

    @ViewBuilder
    private func progress(_ fraction: Double) -> some View {
        let c = theme.colors
        GeometryReader { g in
            VStack(spacing: 0) {
                Spacer(minLength: 0)
                if theme.style.depth == .offset {
                    ZStack(alignment: .topLeading) {
                        Rectangle().fill(c.glass.color)
                        Rectangle().fill(c.progress.color).frame(width: g.size.width * fraction)
                        Rectangle().fill(c.edge.color).frame(height: 2)
                    }
                    .frame(height: 8)
                } else {
                    ZStack(alignment: .leading) {
                        Rectangle().fill(c.glassInk.color.opacity(0.16))
                        Rectangle().fill(c.progress.color).frame(width: g.size.width * fraction)
                    }
                    .frame(height: 3)
                }
            }
        }
    }
}

private struct MediaText: View {
    let theme: DeckTheme
    let type: DeckType
    let info: MediaInfo
    let position: Int?
    let showMeta: Bool
    let big: Bool
    let glow: Color?

    var body: some View {
        let c = theme.colors
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                if let title = info.title ?? info.app {
                    let look = type.title
                    Text(title).font(big ? DeckFonts.font(theme.fonts.title, size: look.size * 1.2, weight: theme.fonts.title.weight ?? theme.fonts.label.weight ?? 400) : look.font)
                        .foregroundStyle(c.glassInk.color).lineLimit(1).glow(glow, radius: theme.glowRadius)
                }
                if let artist = info.artist {
                    Text(artist).font(type.small.font).foregroundStyle(c.glassInk2.color).lineLimit(1).glow(glow, radius: theme.glowRadius)
                }
            }
            Spacer(minLength: 0)
            if showMeta {
                VStack(alignment: .trailing, spacing: 2) {
                    if let app = info.app, info.title != nil {
                        Text(app).font(type.small.font).foregroundStyle(c.glassInk2.color).lineLimit(1)
                    }
                    if let position {
                        Text(clock(position) + (info.durationMs.map { " / " + clock($0) } ?? ""))
                            .font(type.small.font).monospacedDigit().foregroundStyle(c.glassInk.color).lineLimit(1)
                    }
                }
                .glow(glow, radius: theme.glowRadius)
            }
        }
    }

    private func clock(_ ms: Int) -> String { String(format: "%d:%02d", ms / 60_000, ms / 1000 % 60) }
}
