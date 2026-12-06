import AppKit
import Deck
import SwiftUI

// 덱 앱의 그리기(kiosk/…/ui/Surfaces.kt, Keys.kt, Icons.kt)를 옮긴 것. 미리 보기가 덱과 같아 보이게 한다.
// 길이는 덱의 dp 를 pt 로 그대로 쓰고, 화면 전체를 한꺼번에 줄여 보여 준다.

private let bevelLight = Color(white: 0xDF / 255)
private let hairline: CGFloat = 1

/// 키 안의 글자와 그림이 쓰는 색
struct Ink {
    let color: Color
    /// 글자에 두르는 빛
    let glow: Color?
}

extension EnvironmentValues {
    /// 미리 보기에서 누르고 있는 키. 덱처럼 내려앉게 그린다.
    @Entry var keyPressed = false
}

/// 키의 면. 입체 방식과 켜짐 방식에 따라 그린다 (keyFace).
struct KeyFace: View {
    let theme: DeckTheme
    let face: Color
    let on: Bool
    /// 눌리면 아래 그림자가 없어지고 베벨이 뒤집힌다. 키를 옮기는 것은 [KeyFrame] 이 한다.
    @Environment(\.keyPressed) private var pressed

    var body: some View {
        let c = theme.colors
        let s = theme.style
        let radius = theme.shape.keyRadius
        let border = theme.shape.border
        let litFill = on && s.lit == .fill
        let shape = RoundedRectangle(cornerRadius: radius)
        ZStack {
            if on, s.glow == .all, let glow = c.glow {
                shape.fill(glow.color).blur(radius: 5)
            }
            switch s.depth {
            case .raised:
                shape.fill((litFill ? c.litEdge ?? c.edge : c.edge).color).offset(y: 2).opacity(pressed ? 0 : 1)
                shape.fill(face)
            case .flat:
                shape.fill(face)
                Frame(color: (litFill ? c.lit : c.edge).color, width: border, radius: radius)
            case .offset:
                shape.fill(c.edge.color).offset(x: 4, y: 4).opacity(pressed ? 0 : 1)
                shape.fill(face)
                Frame(color: c.edge.color, width: border, radius: radius)
            case .bevel:
                if on { Checker(color: c.key.color) } else { Rectangle().fill(face) }
                if on || pressed {
                    Bevel(outerTopLeft: .black, outerBottomRight: .white, innerTopLeft: c.edge.color, innerBottomRight: bevelLight, topLeftOnTop: true)
                } else {
                    Bevel(outerTopLeft: .white, outerBottomRight: .black, innerTopLeft: bevelLight, innerBottomRight: c.edge.color, topLeftOnTop: false)
                }
            }
            if on, s.lit == .caption {
                // 키는 그대로 두고 안쪽 테두리에 불이 들어온다
                let inner = max(0, radius - border)
                RoundedRectangle(cornerRadius: inner)
                    .stroke(c.lit.color.opacity(0.35), lineWidth: 5)
                    .blur(radius: 3.5)
                    .padding(border)
                    .clipShape(RoundedRectangle(cornerRadius: inner).inset(by: border))
                Frame(color: c.lit.color, width: 2, radius: inner).padding(border)
            }
        }
    }
}

/// 빈칸 (wellFace)
struct WellFace: View {
    let theme: DeckTheme

    var body: some View {
        let c = theme.colors
        let radius = theme.shape.keyRadius
        let shape = RoundedRectangle(cornerRadius: radius)
        ZStack {
            shape.fill(c.well.color)
            if theme.style.dither { Dots(color: c.ink.color).clipShape(shape) }
            switch theme.style.depth {
            case .raised:
                SunkenTop(color: Color(.sRGB, red: 29 / 255, green: 33 / 255, blue: 37 / 255, opacity: 46 / 255), depth: 4).clipShape(shape)
            case .offset:
                let border = theme.shape.border
                Frame(color: c.edge.color, width: border, radius: radius, dash: [border * 3, border * 2])
            case .bevel:
                InsetLines(color: .black.opacity(0.45), topLeft: true, width: hairline)
                InsetLines(color: .white.opacity(0.35), topLeft: false, width: hairline)
            case .flat:
                EmptyView()
            }
        }
    }
}

/// 미디어 표시창과 안내문의 면 (windowFace). 테두리 안쪽을 잘라 [content] 를 넣는다.
struct DeckWindow<Content: View>: View {
    let theme: DeckTheme
    @ViewBuilder let content: () -> Content

    var body: some View {
        let c = theme.colors
        let radius = theme.shape.windowRadius
        let border = theme.shape.border
        let framed = theme.style.depth == .flat || theme.style.depth == .offset
        let shape = RoundedRectangle(cornerRadius: radius)
        ZStack {
            if theme.style.depth == .offset { shape.fill(c.edge.color).offset(x: 4, y: 4) }
            shape.fill(c.glass.color)
            switch theme.style.depth {
            case .raised: SunkenTop(color: .black.opacity(0.5), depth: 5).clipShape(shape)
            case .flat, .offset: Frame(color: c.edge.color, width: border, radius: radius)
            case .bevel: Bevel(outerTopLeft: c.edge.color, outerBottomRight: .white, innerTopLeft: .black, innerBottomRight: bevelLight, topLeftOnTop: true)
            }
            content()
                .padding(framed ? border : 0)
                .clipShape(RoundedRectangle(cornerRadius: max(0, radius - (framed ? border : 0))))
        }
    }
}

/// 키 하나의 틀. 면을 그리고 안쪽 색을 정해 [content] 에 넘긴다 (KeyFrame).
struct KeyFrame<Content: View>: View {
    let theme: DeckTheme
    var on = false
    var index = 0
    @ViewBuilder let content: (Ink) -> Content
    @Environment(\.keyPressed) private var pressed

    var body: some View {
        let c = theme.colors
        let s = theme.style
        let litFill = on && s.lit == .fill
        let face = litFill ? c.lit.color : c.keyPalette.map { $0[index % $0.count].color } ?? c.key.color
        let color = !on ? c.ink.color : s.lit == .fill ? c.litInk.color : c.lit.color
        let glowing = switch s.glow {
        case .all: !on
        case .lit: on
        case .none: false
        }
        // 눌리면 덱처럼 그림자 자리로 내려앉고, 평면 테마는 흐려진다
        let sink = switch s.depth {
        case .raised: CGSize(width: 0, height: 2)
        case .offset: CGSize(width: 4, height: 4)
        case .flat, .bevel: CGSize.zero
        }
        content(Ink(color: color, glow: glowing ? c.glow?.color : nil))
            .padding(theme.shape.border)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(KeyFace(theme: theme, face: face, on: on))
            .offset(pressed ? sink : .zero)
            .opacity(pressed && s.depth == .flat ? 0.7 : 1)
    }
}

/// 레이아웃의 키 (DeckKey). 값이나 막대가 있으면 계기처럼, 없으면 아이콘과 이름만 그린다.
struct DeckKeyView: View {
    let theme: DeckTheme
    let type: DeckType
    let look: Appearance
    let icon: KeyIcon?
    let index: Int
    let compact: Bool
    let w: Int
    let h: Int
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let on = look.on == true
        let big = w >= 2 && h >= 2
        let scale: CGFloat = big ? 1.6 : h >= 2 ? 1.25 : 1
        KeyFrame(theme: theme, on: on, index: index) { ink in
            if look.value == nil && look.level == nil {
                let tint = icon?.tinted == true
                let size = (tint ? (compact ? 28 : 34) : (compact ? 40 : 48)) * scale
                if w >= 2 && h == 1 {
                    HStack(spacing: 14) {
                        if let icon { IconView(theme: theme, icon: icon, size: size, ink: ink) }
                        if let label = look.label { LabelText(text: label, look: type.label(1.1), ink: ink, theme: theme) }
                    }
                    .padding(.horizontal, 16)
                } else {
                    VStack(spacing: (compact ? 6 : 8) * scale) {
                        if let icon { IconView(theme: theme, icon: icon, size: size, ink: ink) }
                        if let label = look.label { LabelText(text: label, look: type.label(big ? 1.2 : 1), ink: ink, theme: theme) }
                    }
                    .padding(.horizontal, 10)
                    .padding(.vertical, compact ? 8 : 10)
                }
            } else {
                let grow: CGFloat = big ? 1.4 : 1
                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 6) {
                        if let icon { IconView(theme: theme, icon: icon, size: 16 * (big ? 1.3 : 1), ink: ink) }
                        if let label = look.label { LabelText(text: label, look: type.label(big ? 1.2 : 1), ink: ink, theme: theme) }
                    }
                    // 숫자는 이름과 막대 사이에 남는 자리를 쓴다
                    ZStack(alignment: look.level == nil ? .bottomLeading : .leading) {
                        Color.clear
                        if let value = look.value {
                            NumberText(value: value, theme: theme, type: type, ink: ink, compact: compact,
                                       ghost: !(on && theme.style.lit == .fill), scale: scale)
                        }
                    }
                    if let level = look.level {
                        LevelBar(theme: theme, level: level, ink: ink.color, on: on, tall: big)
                            .animation(reduceMotion ? nil : .tfValue, value: level)
                    }
                }
                .padding(.leading, (compact ? 11 : 12) * grow)
                .padding(.trailing, (compact ? 11 : 12) * grow)
                .padding(.top, (compact ? 8 : 11) * grow)
                .padding(.bottom, (compact ? 10 : 12) * grow)
            }
        }
        .animation(.tfFade, value: on)
    }
}

/// 시스템 위젯의 칸 하나. 계기 키처럼 이름, 숫자, 막대(`level` 이 있을 때)를 그린다.
/// 낮은 칸은 이름과 숫자를 한 줄에 놓는다. 좁은 칸에서는 숫자를 줄여 넣는다.
struct StatTile: View {
    let theme: DeckTheme
    let type: DeckType
    let stat: Stat
    let index: Int
    let low: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        KeyFrame(theme: theme, index: index) { ink in
            VStack(alignment: .leading, spacing: 0) {
                if low {
                    HStack(alignment: .firstTextBaseline, spacing: 6) {
                        LabelText(text: stat.label, look: type.label(), ink: ink, theme: theme)
                        Spacer(minLength: 0)
                        number(ink).layoutPriority(1)
                    }
                    Spacer(minLength: 0)
                } else {
                    LabelText(text: stat.label, look: type.label(), ink: ink, theme: theme)
                    ZStack(alignment: stat.level == nil ? .bottomLeading : .leading) {
                        Color.clear
                        number(ink)
                    }
                }
                if let level = stat.level {
                    LevelBar(theme: theme, level: level, ink: ink.color, on: false, tall: false)
                        .animation(reduceMotion ? nil : .tfValue, value: level)
                }
            }
            .padding(.horizontal, 10)
            .padding(.top, low ? 7 : 10)
            .padding(.bottom, low ? 8 : 11)
        }
    }

    private func number(_ ink: Ink) -> some View {
        let base: CGFloat = low ? 0.85 : 1
        return ViewThatFits(in: .horizontal) {
            ForEach([1, 0.8, 0.64, 0.5] as [CGFloat], id: \.self) { step in
                NumberText(value: stat.value, theme: theme, type: type, ink: ink, compact: low, ghost: true, scale: base * step)
            }
        }
    }
}

struct LabelText: View {
    let text: String
    let look: TextLook
    let ink: Ink
    let theme: DeckTheme

    var body: some View {
        Text(text)
            .font(look.font)
            .tracking(look.tracking)
            .foregroundStyle(ink.color)
            .lineLimit(1)
            .truncationMode(.tail)
            .glow(ink.glow, radius: theme.glowRadius)
    }
}

/// 값 텍스트. 앞의 숫자는 크게, 뒤의 단위는 작게 쓴다.
private struct NumberText: View {
    let value: String
    let theme: DeckTheme
    let type: DeckType
    let ink: Ink
    let compact: Bool
    let ghost: Bool
    let scale: CGFloat

    var body: some View {
        let match = value.wholeMatch(of: #/([\d.,]+)(.*)/#)
        let number = match.map { String($0.1) } ?? value
        let unit = match.map { String($0.2) } ?? ""
        let style = type.number(compact: compact, scale: scale)
        HStack(alignment: .firstTextBaseline, spacing: 3) {
            ZStack(alignment: .leading) {
                // 꺼진 칸이 희미하게 비치는 표시관처럼 모든 자리에 8 을 깔아 둔다
                if theme.style.ghostDigits && ghost {
                    Text(number.replacing(#/\d/#, with: "8")).foregroundStyle(theme.colors.track.color)
                }
                Text(number).foregroundStyle(ink.color).glow(ink.glow, radius: theme.glowRadius)
                    .rollingNumber(Double(number.replacing(",", with: "")) ?? 0)
            }
            .font(style.font)
            .monospacedDigit()
            .lineLimit(1)
            .fixedSize()
            if !unit.isEmpty {
                let u = type.unit(compact: compact, scale: scale)
                Text(unit).font(u.font).foregroundStyle(ink.color).glow(ink.glow, radius: theme.glowRadius).lineLimit(1)
            }
        }
    }
}

/// 막대. 칸 막대는 12칸이고 끝 세 칸은 다른 색이다.
private struct LevelBar: View {
    let theme: DeckTheme
    let level: Double
    let ink: Color
    let on: Bool
    let tall: Bool

    var body: some View {
        let c = theme.colors
        let s = theme.style
        let litFill = on && s.lit == .fill
        if s.level == .segments {
            let bevel = s.depth == .bevel
            let recolor = litFill && !bevel
            let filled = Int((level * 12).rounded())
            ZStack {
                if bevel {
                    Rectangle().fill(c.track.color)
                    Bevel(outerTopLeft: c.edge.color, outerBottomRight: .white, innerTopLeft: .black, innerBottomRight: bevelLight, topLeftOnTop: true)
                }
                HStack(spacing: 2) {
                    ForEach(0..<12, id: \.self) { i in
                        let color: Color = if i >= filled {
                            bevel ? .clear : recolor ? ink.opacity(0.2) : c.track.color
                        } else if recolor {
                            ink
                        } else if i >= 9 {
                            (c.peak ?? c.levelFill).color
                        } else {
                            c.levelFill.color
                        }
                        Rectangle().fill(color)
                            .shadow(color: i < filled && !on && s.glow == .all ? c.glow?.color ?? .clear : .clear, radius: 2)
                    }
                }
                .padding(bevel ? 3 : 0)
            }
            .frame(height: bevel ? (tall ? 22 : 15) : (tall ? 14 : 8))
        } else if s.depth == .flat || s.depth == .offset {
            // 평면과 그림자 방식의 막대는 테두리를 두른다
            let border: CGFloat = 2
            ZStack(alignment: .leading) {
                Rectangle().fill(c.track.color)
                GeometryReader { g in
                    ZStack(alignment: .leading) {
                        if s.dither { Dots(color: (litFill ? c.litInk : c.ink).color).frame(height: 4) }
                        Rectangle().fill(litFill ? ink : c.levelFill.color).frame(width: g.size.width * level)
                    }
                    .frame(maxHeight: .infinity)
                }
                .padding(border)
                Rectangle().strokeBorder(ink, lineWidth: border)
            }
            .frame(height: tall ? 16 : 10)
        } else {
            GeometryReader { g in
                ZStack(alignment: .leading) {
                    Capsule().fill(c.track.color)
                    Capsule().fill(litFill ? ink : c.levelFill.color).frame(width: g.size.width * level)
                }
            }
            .frame(height: tall ? 10 : 6)
        }
    }
}

// MARK: - 아이콘

/// 키에 그릴 그림. 기호 아이콘은 글자색 한 가지로 칠한다.
enum KeyIcon: Hashable {
    case symbol(String)
    case app(path: String)
    /// 앨범 그림 (PNG)
    case image(Data)

    var tinted: Bool { if case .symbol = self { true } else { false } }

    init?(_ source: IconSource?) {
        switch source {
        case .symbol(let name): self = .symbol(name)
        case .app(let path): self = .app(path: path)
        case nil: return nil
        }
    }
}

struct IconView: View {
    let theme: DeckTheme
    let icon: KeyIcon
    let size: CGFloat
    let ink: Ink

    var body: some View {
        Group {
            switch icon {
            case .symbol(let name):
                // 덱에는 정사각형의 75% 를 채운 그림이 간다 (MacSystem.Icons)
                Image(systemName: name)
                    .resizable()
                    .scaledToFit()
                    .frame(width: size * 0.75, height: size * 0.75)
                    .foregroundStyle(ink.color)
                    .glow(ink.glow, radius: 1.5)
            case .app, .image:
                if let image = ThemedImages.image(icon, theme: theme) {
                    Image(nsImage: image)
                        .resizable()
                        .interpolation(theme.style.pixelFont ? .none : .medium)
                        .scaledToFit()
                }
            }
        }
        .frame(width: size, height: size)
    }
}

/// 앱 아이콘과 앨범 그림을 테마의 아이콘 처리대로 바꿔 둔다 (IconStore).
@MainActor
enum ThemedImages {
    private static var cache: [String: NSImage] = [:]
    private static let side = 128

    static func image(_ icon: KeyIcon, theme: DeckTheme) -> NSImage? {
        let id: String
        let source: () -> NSImage?
        switch icon {
        case .symbol: return nil
        case .app(let path):
            id = path
            source = { FileManager.default.fileExists(atPath: path) ? NSWorkspace.shared.icon(forFile: path) : nil }
        case .image(let data):
            id = "art:\(data.hashValue)"
            source = { NSImage(data: data) }
        }
        let key = theme.icons.mode == .original ? id : "\(id)@\(theme.id)"
        if let cached = cache[key] { return cached }
        guard let original = source(), let made = render(original, theme.icons) else { return nil }
        if cache.count > 200 { cache.removeAll() }
        cache[key] = made
        return made
    }

    /// 밝기만 남겨 테마 색으로 칠한다. 원래 색을 쓰는 테마는 그대로 둔다.
    private static func render(_ image: NSImage, _ style: DeckTheme.IconStyle) -> NSImage? {
        guard let bitmap = NSBitmapImageRep(
            bitmapDataPlanes: nil, pixelsWide: side, pixelsHigh: side, bitsPerSample: 8, samplesPerPixel: 4,
            hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: side * 4, bitsPerPixel: 32
        ) else { return nil }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
        let scale = CGFloat(side) / max(image.size.width, image.size.height)
        let (w, h) = (image.size.width * scale, image.size.height * scale)
        image.draw(in: NSRect(x: (CGFloat(side) - w) / 2, y: (CGFloat(side) - h) / 2, width: w, height: h))
        NSGraphicsContext.restoreGraphicsState()
        if style.mode != .original, let pixels = bitmap.bitmapData {
            let table = (0..<256).map { style.rgb(luma: Double($0) / 255) }
            for i in stride(from: 0, to: side * side * 4, by: 4) {
                let a = Double(pixels[i + 3])
                guard a > 0 else { continue }
                // 미리 곱한 알파를 풀어 밝기를 구하고, 새 색에 다시 곱한다
                let r = Double(pixels[i]) / a, g = Double(pixels[i + 1]) / a, b = Double(pixels[i + 2]) / a
                let luma = min(255, Int((0.299 * r + 0.587 * g + 0.114 * b) * 255))
                let (nr, ng, nb) = table[luma]
                pixels[i] = UInt8(nr * a)
                pixels[i + 1] = UInt8(ng * a)
                pixels[i + 2] = UInt8(nb * a)
            }
        }
        let result = NSImage(size: NSSize(width: side, height: side))
        result.addRepresentation(bitmap)
        return result
    }
}

/// 재생 키의 그림. 24×24 칸에 그린 것이다.
enum TransportGlyph {
    case previous, play, pause, next

    func path(in side: CGFloat) -> Path {
        var p = Path()
        switch self {
        case .previous:
            p.addRoundedRect(in: CGRect(x: 5, y: 6, width: 2.4, height: 12), cornerSize: CGSize(width: 1, height: 1))
            p.addLines([CGPoint(x: 19, y: 6.6), CGPoint(x: 19, y: 17.4), CGPoint(x: 9.6, y: 12)])
        case .play:
            p.addLines([CGPoint(x: 8.4, y: 5.4), CGPoint(x: 8.4, y: 18.6), CGPoint(x: 18.6, y: 12)])
        case .pause:
            p.addRoundedRect(in: CGRect(x: 6.5, y: 5.5, width: 4, height: 13), cornerSize: CGSize(width: 1.2, height: 1.2))
            p.addRoundedRect(in: CGRect(x: 13.5, y: 5.5, width: 4, height: 13), cornerSize: CGSize(width: 1.2, height: 1.2))
        case .next:
            p.addRoundedRect(in: CGRect(x: 16.6, y: 6, width: 2.4, height: 12), cornerSize: CGSize(width: 1, height: 1))
            p.addLines([CGPoint(x: 5, y: 6.6), CGPoint(x: 5, y: 17.4), CGPoint(x: 14.4, y: 12)])
        }
        p.closeSubpath()
        return p.applying(CGAffineTransform(scaleX: side / 24, y: side / 24))
    }
}

struct TransportIcon: View {
    let glyph: TransportGlyph
    let ink: Ink
    var size: CGFloat = 26

    var body: some View {
        let path = glyph.path(in: size)
        ZStack {
            path.fill(ink.color)
            // 세모의 모서리를 둥글게
            path.stroke(ink.color, style: StrokeStyle(lineWidth: size / 24 * 1.4, lineJoin: .round))
        }
        .frame(width: size, height: size)
        .glow(ink.glow, radius: 1.4)
    }
}

/// 음표. 24×24 칸에 그린 것이다.
struct NoteIcon: View {
    let color: Color

    var body: some View {
        Canvas { context, size in
            var p = Path()
            p.addEllipse(in: CGRect(x: 4.9, y: 14.9, width: 5.2, height: 5.2))
            p.addEllipse(in: CGRect(x: 13.9, y: 12.9, width: 5.2, height: 5.2))
            p.addRect(CGRect(x: 8.9, y: 5.5, width: 1.4, height: 12))
            p.addRect(CGRect(x: 17.9, y: 3.5, width: 1.4, height: 12))
            p.addLines([CGPoint(x: 8.9, y: 5.5), CGPoint(x: 19.3, y: 3.5), CGPoint(x: 19.3, y: 6.5), CGPoint(x: 8.9, y: 8.5)])
            p.closeSubpath()
            context.fill(p.applying(CGAffineTransform(scaleX: size.width / 24, y: size.width / 24)), with: .color(color))
        }
    }
}

// MARK: - 선과 무늬

/// 상자 안쪽에 두르는 테두리
struct Frame: View {
    let color: Color
    let width: CGFloat
    let radius: CGFloat
    var dash: [CGFloat] = []

    var body: some View {
        if width > 0 {
            RoundedRectangle(cornerRadius: max(0, radius - width / 2))
                .inset(by: width / 2)
                .stroke(color, style: StrokeStyle(lineWidth: width, dash: dash))
        }
    }
}

/// 베벨: 위·왼쪽과 아래·오른쪽에 두 줄씩. 모서리에서 어느 쪽이 위에 오는지도 정한다.
private struct Bevel: View {
    let outerTopLeft: Color
    let outerBottomRight: Color
    let innerTopLeft: Color
    let innerBottomRight: Color
    let topLeftOnTop: Bool

    var body: some View {
        ZStack {
            if topLeftOnTop {
                InsetLines(color: innerBottomRight, topLeft: false, width: hairline * 2)
                InsetLines(color: innerTopLeft, topLeft: true, width: hairline * 2)
                InsetLines(color: outerBottomRight, topLeft: false, width: hairline)
                InsetLines(color: outerTopLeft, topLeft: true, width: hairline)
            } else {
                InsetLines(color: innerTopLeft, topLeft: true, width: hairline * 2)
                InsetLines(color: innerBottomRight, topLeft: false, width: hairline * 2)
                InsetLines(color: outerTopLeft, topLeft: true, width: hairline)
                InsetLines(color: outerBottomRight, topLeft: false, width: hairline)
            }
        }
    }
}

private struct InsetLines: View {
    let color: Color
    let topLeft: Bool
    let width: CGFloat

    var body: some View {
        Canvas { context, size in
            if topLeft {
                context.fill(Path(CGRect(x: 0, y: 0, width: size.width, height: width)), with: .color(color))
                context.fill(Path(CGRect(x: 0, y: 0, width: width, height: size.height)), with: .color(color))
            } else {
                context.fill(Path(CGRect(x: 0, y: size.height - width, width: size.width, height: width)), with: .color(color))
                context.fill(Path(CGRect(x: size.width - width, y: 0, width: width, height: size.height)), with: .color(color))
            }
        }
    }
}

/// 위쪽 안에 드리운 그림자
private struct SunkenTop: View {
    let color: Color
    let depth: CGFloat

    var body: some View {
        VStack(spacing: 0) {
            LinearGradient(colors: [color, .clear], startPoint: .top, endPoint: .bottom).frame(height: depth)
            Spacer(minLength: 0)
        }
    }
}

/// 회색 대신 쓰는 점 무늬 (전자잉크 테마)
private struct Dots: View {
    let color: Color

    var body: some View {
        Canvas { context, size in
            var p = Path()
            for y in stride(from: CGFloat(2), to: size.height, by: 4) {
                for x in stride(from: CGFloat(2), to: size.width, by: 4) {
                    p.addEllipse(in: CGRect(x: x - 0.45, y: y - 0.45, width: 0.9, height: 0.9))
                }
            }
            context.fill(p, with: .color(color))
        }
    }
}

/// 베벨 키가 켜졌을 때의 바둑판 면
private struct Checker: View {
    let color: Color

    var body: some View {
        Canvas { context, size in
            context.fill(Path(CGRect(origin: .zero, size: size)), with: .color(color))
            var p = Path()
            for y in stride(from: CGFloat(0), to: size.height, by: 1) {
                for x in stride(from: (Int(y) % 2 == 0 ? CGFloat(1) : 0), to: size.width, by: 2) {
                    p.addRect(CGRect(x: x, y: y, width: 0.5, height: 0.5))
                }
            }
            context.fill(p, with: .color(.white))
        }
    }
}

/// 화면 전체를 덮는 질감
struct Texture: View {
    let theme: DeckTheme

    var body: some View {
        switch theme.style.texture {
        case .none: EmptyView()
        case .mesh:
            Canvas { context, size in
                var p = Path()
                for y in stride(from: CGFloat(1.5), to: size.height, by: 3) {
                    for x in stride(from: CGFloat(1.5), to: size.width, by: 3) {
                        p.addEllipse(in: CGRect(x: x - 0.32, y: y - 0.32, width: 0.64, height: 0.64))
                    }
                }
                context.fill(p, with: .color(.black.opacity(0.6)))
            }
        case .pixels:
            Canvas { context, size in
                var p = Path()
                for y in stride(from: CGFloat(0), to: size.height, by: 3) { p.addRect(CGRect(x: 0, y: y, width: size.width, height: 0.6)) }
                for x in stride(from: CGFloat(0), to: size.width, by: 3) { p.addRect(CGRect(x: x, y: 0, width: 0.6, height: size.height)) }
                context.fill(p, with: .color(Color(.sRGB, red: 15 / 255, green: 56 / 255, blue: 15 / 255, opacity: 33 / 255)))
            }
        }
    }
}

extension View {
    /// 글자와 그림에 두르는 빛 번짐
    @ViewBuilder
    func glow(_ color: Color?, radius: CGFloat) -> some View {
        if let color { shadow(color: color, radius: radius) } else { self }
    }
}
