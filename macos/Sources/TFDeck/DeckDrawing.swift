import AppKit
import Deck
import SwiftUI

// 덱 앱의 그리기(kiosk/…/ui/Surfaces.kt, Keys.kt, Icons.kt)를 옮긴 것. 미리 보기가 덱과 같아 보이게 한다.
// 길이는 덱의 dp 를 pt 로 그대로 쓰고, 화면 전체를 한꺼번에 줄여 보여 준다.

private let bevelLight = Color(white: 0xDF / 255)
private let hairline: CGFloat = 1
/// 표시창 왼쪽 끝 막대의 너비 (colors.windowBar)
private let windowBar: CGFloat = 24

/// 키 안의 글자와 그림이 쓰는 색. [accent] 는 이 키의 장식 색(accentPalette)이다.
struct Ink {
    let color: Color
    /// 글자에 두르는 빛
    let glow: Color?
    var accent: Color? = nil
}

extension EnvironmentValues {
    /// 미리 보기에서 누르고 있는 키. 덱처럼 내려앉게 그린다.
    @Entry var keyPressed = false
}

/// 키의 면. 입체 방식과 켜짐 방식에 따라 그린다 (keyFace).
/// [index] 는 키마다 돌려 쓰는 색(edgePalette, accentPalette)을 고르는 데 쓰고, [decorated] 인 키에만 장식을 그린다.
struct KeyFace: View {
    let theme: DeckTheme
    let face: Color
    let on: Bool
    var index = 0
    var decorated = false
    /// 눌리면 아래 그림자가 없어지고 베벨이 뒤집힌다. 키를 옮기는 것은 [KeyFrame] 이 한다.
    @Environment(\.keyPressed) private var pressed

    var body: some View {
        let c = theme.colors
        let s = theme.style
        let radius = theme.shape.keyRadius
        let border = theme.shape.border
        let left = theme.shape.corners == .left
        let litFill = on && s.lit == .fill
        let edge = c.edgePalette.map { $0[index % $0.count] } ?? c.edge
        let shape = keyShape(radius, left: left)
        ZStack {
            if on, s.glow == .all, let glow = c.glow {
                RoundedRectangle(cornerRadius: radius).fill(glow.color).blur(radius: 5)
            }
            switch s.depth {
            case .raised:
                shape.fill((litFill ? c.litEdge ?? edge : edge).color).offset(y: 2).opacity(pressed ? 0 : 1)
                shape.fill(face)
            case .flat:
                let line = litFill ? face : edge.color
                if s.frame == .neon { RoundedRectangle(cornerRadius: radius).stroke(line, lineWidth: 3).blur(radius: 4) }
                shape.fill(face)
                Frame(color: line, width: border, radius: radius, dash: s.frame == .ticks && !litFill ? [4, 3] : [], left: left)
            case .offset:
                shape.fill(edge.color).offset(x: 4, y: 4).opacity(pressed ? 0 : 1)
                shape.fill(face)
                Frame(color: edge.color, width: border, radius: radius, left: left)
            case .bevel:
                if on { Checker(color: c.key.color) } else { Rectangle().fill(face) }
                if on || pressed {
                    Bevel(outerTopLeft: .black, outerBottomRight: .white, innerTopLeft: edge.color, innerBottomRight: bevelLight, topLeftOnTop: true)
                } else {
                    Bevel(outerTopLeft: .white, outerBottomRight: .black, innerTopLeft: bevelLight, innerBottomRight: edge.color, topLeftOnTop: false)
                }
            case .gloss:
                Gloss(top: face, bottom: (litFill ? c.litBottom : c.keyBottom)?.color ?? face,
                      edge: (litFill ? c.litEdge ?? edge : edge).color, border: border, radius: radius, lit: litFill, pressed: pressed)
            }
            switch s.frame {
            case .ticks: Ticks().fill(c.ink.color)
            case .double:
                Frame(color: (litFill ? c.litInk : c.ink).color, width: 1.5, radius: max(0, radius - border - 1.5), inset: border + 1.5, left: left)
            case .none, .neon: EmptyView()
            }
            if decorated { KeyAccent(theme: theme, index: index) }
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

/// 젤 키: 위아래로 칠하고, 아래에서 올라오는 반사광과 위쪽 광택을 얹는다
private struct Gloss: View {
    let top: Color
    let bottom: Color
    let edge: Color
    let border: CGFloat
    let radius: CGFloat
    let lit: Bool
    let pressed: Bool

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: radius)
        ZStack {
            shape.fill(.black.opacity(0.22)).offset(y: 1.5).opacity(pressed ? 0 : 1)
            shape.fill(LinearGradient(colors: [top, bottom], startPoint: .top, endPoint: .bottom))
            shape.fill(LinearGradient(stops: [.init(color: .clear, location: 0.55), .init(color: .white.opacity(0.45), location: 1)],
                                      startPoint: .top, endPoint: .bottom))
            Frame(color: edge, width: border, radius: radius)
            Canvas { context, size in
                let from: CGFloat = 3
                let to = size.height * 0.48
                let side = size.width * 0.07
                let shine = ovalCorners(CGRect(x: side, y: from, width: size.width - side * 2, height: to - from),
                                        top: max(0, radius - from), bottom: CGSize(width: size.width * 0.4, height: 14))
                context.fill(shine, with: .linearGradient(Gradient(colors: [.white.opacity(0.95), .white.opacity(lit ? 0.12 : 0.25)]),
                                                          startPoint: CGPoint(x: 0, y: from), endPoint: CGPoint(x: 0, y: to)))
            }
        }
    }

    /// 위 모서리는 둥글고 아래 모서리는 납작한 타원인 사각형. 반지름이 넘치면 Compose 처럼 함께 줄인다.
    private func ovalCorners(_ r: CGRect, top: CGFloat, bottom: CGSize) -> Path {
        let k = min(1, r.width / max(top * 2, bottom.width * 2, 1), r.height / max(top + bottom.height, 1))
        let (t, b) = (CGSize(width: top * k, height: top * k), CGSize(width: bottom.width * k, height: bottom.height * k))
        var p = Path()
        // 중심이 (x, y) 이고 반지름이 size 인 타원의 90도 호
        func corner(_ x: CGFloat, _ y: CGFloat, _ size: CGSize, from: Double) {
            p.addRelativeArc(center: .zero, radius: 1, startAngle: .degrees(from), delta: .degrees(90),
                             transform: CGAffineTransform(translationX: x, y: y).scaledBy(x: max(size.width, 0.01), y: max(size.height, 0.01)))
        }
        corner(r.maxX - t.width, r.minY + t.height, t, from: -90)
        corner(r.maxX - b.width, r.maxY - b.height, b, from: 0)
        corner(r.minX + b.width, r.maxY - b.height, b, from: 90)
        corner(r.minX + t.width, r.minY + t.height, t, from: 180)
        p.closeSubpath()
        return p
    }
}

/// 상자 바깥 네 모서리의 재단 표시
private struct Ticks: Shape {
    func path(in rect: CGRect) -> Path {
        let (out, length, width): (CGFloat, CGFloat, CGFloat) = (5, 11, 1.5)
        let r = rect.insetBy(dx: -out, dy: -out)
        var p = Path()
        for (x, y, dx, dy) in [(r.minX, r.minY, 1.0, 1.0), (r.maxX, r.minY, -1, 1), (r.minX, r.maxY, 1, -1), (r.maxX, r.maxY, -1, -1)] {
            p.addRect(CGRect(x: x, y: y, width: length * dx, height: width * dy).standardized)
            p.addRect(CGRect(x: x, y: y, width: width * dx, height: length * dy).standardized)
        }
        return p
    }
}

/// 키 장식: 색 점이나 머리 띠. 배지는 아이콘과 함께 KeyIconView 에서 그린다.
private struct KeyAccent: View {
    let theme: DeckTheme
    let index: Int

    var body: some View {
        let c = theme.colors
        switch theme.style.accent {
        case .dot:
            if let palette = c.accentPalette {
                let color = palette[index % palette.count]
                // 오른쪽 위에서 15 들어간 곳이 가운데다
                Circle().fill(color.color)
                    // 흰 점은 테두리를 둘러야 보인다
                    .overlay { if color.luminance > 0.9 { Circle().strokeBorder(c.edge.color, lineWidth: hairline) } }
                    .frame(width: 10, height: 10)
                    .padding([.top, .trailing], 10)
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
            }
        case .band:
            if let stripes = c.band {
                // 덱처럼 줄 높이를 기기 픽셀(1.75배)로 반올림한다
                let line = max(1, (9 * 1.75 / CGFloat(stripes.count)).rounded()) / 1.75
                VStack(spacing: 0) {
                    ForEach(stripes.indices, id: \.self) { Rectangle().fill(stripes[$0].color) }
                }
                .frame(height: line * CGFloat(stripes.count))
                .padding(6)
                .frame(maxHeight: .infinity, alignment: .top)
            }
        case .none, .badge: EmptyView()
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
            keyShape(radius, left: theme.shape.corners == .left).fill(c.well.color)
            if theme.style.dither { Dots(color: c.ink.color).clipShape(shape) }
            switch theme.style.depth {
            case .raised, .gloss:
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
/// 테두리 색을 키마다 돌려 쓰는 테마는 마지막 색을 쓴다.
struct DeckWindow<Content: View>: View {
    let theme: DeckTheme
    @ViewBuilder let content: () -> Content

    var body: some View {
        let c = theme.colors
        let s = theme.style
        let radius = theme.shape.windowRadius
        let border = theme.shape.border
        let edge = (c.edgePalette?.last ?? c.edge).color
        let framed = s.depth == .flat || s.depth == .offset || s.depth == .gloss
        let shape = RoundedRectangle(cornerRadius: radius)
        ZStack {
            if s.depth == .offset { shape.fill(c.edge.color).offset(x: 4, y: 4) }
            if s.frame == .neon { shape.stroke(edge, lineWidth: 3).blur(radius: 4) }
            shape.fill(c.glass.color)
            switch s.depth {
            case .raised: SunkenTop(color: .black.opacity(0.5), depth: 5).clipShape(shape)
            case .flat, .offset: Frame(color: edge, width: border, radius: radius)
            case .bevel: Bevel(outerTopLeft: c.edge.color, outerBottomRight: .white, innerTopLeft: .black, innerBottomRight: bevelLight, topLeftOnTop: true)
            case .gloss:
                SunkenTop(color: .black.opacity(0.25), depth: 4).clipShape(shape)
                Frame(color: c.edge.color, width: border, radius: radius)
            }
            switch s.frame {
            case .ticks: Ticks().fill(c.ink.color)
            case .double: Frame(color: c.glassInk.color, width: 1.5, radius: max(0, radius - border - 1.5), inset: border + 1.5)
            case .none, .neon: EmptyView()
            }
            if let bar = c.windowBar {
                UnevenRoundedRectangle(topLeadingRadius: windowBar, bottomLeadingRadius: windowBar).fill(bar.color)
                    .frame(width: windowBar)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            content()
                .padding(.leading, c.windowBar == nil ? 0 : windowBar)
                .padding(framed ? border : 0)
                .clipShape(RoundedRectangle(cornerRadius: max(0, radius - (framed ? border : 0))))
        }
    }
}

/// 키 하나의 틀. 면을 그리고 안쪽 색을 정해 [content] 에 넘긴다 (KeyFrame).
/// [decorated] 인 키(레이아웃의 키)에만 장식을 그린다.
struct KeyFrame<Content: View>: View {
    let theme: DeckTheme
    var on = false
    var index = 0
    var decorated = false
    @ViewBuilder let content: (Ink) -> Content
    @Environment(\.keyPressed) private var pressed

    var body: some View {
        let c = theme.colors
        let s = theme.style
        let litFill = on && s.lit == .fill
        let accent = c.accentPalette.map { $0[index % $0.count].color }
        let face = litFill ? (s.litPalette ? accent : nil) ?? c.lit.color : c.keyPalette.map { $0[index % $0.count].color } ?? c.key.color
        let color = !on ? c.ink.color : s.lit == .fill ? c.litInk.color : c.lit.color
        let glowing = switch s.glow {
        case .all: !on
        case .lit: on
        case .none: false
        }
        // 눌리면 덱처럼 그림자 자리로 내려앉고, 평면·젤 테마는 흐려진다
        let sink = switch s.depth {
        case .raised: CGSize(width: 0, height: 2)
        case .offset: CGSize(width: 4, height: 4)
        case .flat, .bevel, .gloss: CGSize.zero
        }
        content(Ink(color: color, glow: glowing ? c.glow?.color : nil, accent: accent))
            .padding(theme.shape.border)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(KeyFace(theme: theme, face: face, on: on, index: index, decorated: decorated))
            .offset(pressed ? sink : .zero)
            .opacity(pressed && (s.depth == .flat || s.depth == .gloss) ? 0.7 : 1)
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
        let s = theme.style
        // 머리 띠가 있으면 그만큼 내려 쓴다
        let band: CGFloat = s.accent == .band ? 10 : 0
        KeyFrame(theme: theme, on: on, index: index, decorated: true) { ink in
            if look.value == nil && look.level == nil {
                let tint = icon?.tinted == true
                let size = (tint ? (compact ? 28 : 34) : (compact ? 40 : 48)) * scale
                if s.labelAlign == .end {
                    // 아이콘은 왼쪽 위, 이름은 오른쪽 아래
                    ZStack {
                        if let icon {
                            KeyIconView(theme: theme, icon: icon, size: (tint ? 26 : 30) * scale, ink: ink, on: on)
                                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                        }
                        if let label = look.label {
                            LabelText(text: label, look: type.label(w >= 2 || big ? 1.2 : 1), ink: ink, theme: theme)
                                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomTrailing)
                        }
                    }
                    .padding(EdgeInsets(top: 12 + band, leading: 14, bottom: 10, trailing: 16))
                } else if w >= 2 && h == 1 {
                    HStack(spacing: 14) {
                        if let icon { KeyIconView(theme: theme, icon: icon, size: size, ink: ink, on: on) }
                        if let label = look.label { LabelText(text: label, look: type.label(1.1), ink: ink, theme: theme) }
                    }
                    .padding(.horizontal, 16)
                    .padding(.top, band)
                } else {
                    VStack(spacing: (compact ? 6 : 8) * scale) {
                        if let icon { KeyIconView(theme: theme, icon: icon, size: size, ink: ink, on: on) }
                        if let label = look.label { LabelText(text: label, look: type.label(big ? 1.2 : 1), ink: ink, theme: theme) }
                    }
                    .padding(.horizontal, 10)
                    .padding(.top, (compact ? 8 : 10) + band)
                    .padding(.bottom, compact ? 8 : 10)
                }
            } else {
                let grow: CGFloat = big ? 1.4 : 1
                let end = s.labelAlign == .end
                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 6) {
                        if let icon { KeyIconView(theme: theme, icon: icon, size: 16 * (big ? 1.3 : 1), ink: ink, on: on) }
                        if end, icon != nil { Spacer(minLength: 0) }
                        if let label = look.label { LabelText(text: label, look: type.label(big ? 1.2 : 1), ink: ink, theme: theme) }
                    }
                    // 색 점 자리는 비워 둔다
                    .padding(.trailing, s.accent == .dot ? 14 : 0)
                    // 숫자는 이름과 막대 사이에 남는 자리를 쓴다
                    ZStack(alignment: look.level == nil ? (end ? .bottomTrailing : .bottomLeading) : (end ? .trailing : .leading)) {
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
                .padding(.top, (compact ? 8 : 11) * grow + band)
                .padding(.bottom, (compact ? 10 : 12) * grow)
            }
        }
        .animation(.tfFade, value: on)
    }
}

/// 볼륨 위젯 (규격의 '볼륨 위젯'). 1×1 은 값 키처럼 이름·소리 크기·막대를 그리고,
/// 크면 −·+ 단추(넓으면 음소거도)를 함께 그린다. 음소거면 켜진 키에 꺼진 스피커다. 스피커는 배지 없이 그린다(덱과 같다).
struct VolumeWidget: View {
    let theme: DeckTheme
    let type: DeckType
    let look: Appearance
    let index: Int
    let compact: Bool
    let w: Int
    let h: Int

    var body: some View {
        let muted = look.on == true
        let band: CGFloat = theme.style.accent == .band ? 10 : 0
        // 한 줄짜리는 오른쪽 + 단추가 색 점 자리를 덮으므로 점을 그리지 않는다
        KeyFrame(theme: theme, on: muted, index: index, decorated: w == 1 || h > 1 || theme.style.accent != .dot) { ink in
            if w == 1 && h == 1 {
                value(ink, big: false)
                    .padding(EdgeInsets(top: (compact ? 8 : 11) + band, leading: compact ? 11 : 12, bottom: compact ? 10 : 12, trailing: compact ? 11 : 12))
            } else if h == 1 {
                HStack(spacing: 8) {
                    if w >= 3 { button("speaker.slash.fill", ink, on: muted).frame(width: 56) }
                    button("minus", ink).frame(width: 56)
                    value(ink, big: false).padding(EdgeInsets(top: 3, leading: 4, bottom: 4, trailing: 4))
                    button("plus", ink).frame(width: 56)
                }
                .padding(EdgeInsets(top: 8 + band, leading: 8, bottom: 8, trailing: 8))
            } else {
                let big = w >= 2
                VStack(spacing: 8) {
                    value(ink, big: big).padding(EdgeInsets(top: 3, leading: 4, bottom: 2, trailing: 4))
                    HStack(spacing: 8) {
                        if big { button("speaker.slash.fill", ink, on: muted) }
                        button("minus", ink)
                        button("plus", ink)
                    }
                    .frame(height: big ? 60 : 52)
                }
                .padding(EdgeInsets(top: 8 + band, leading: 8, bottom: 8, trailing: 8))
            }
        }
        .animation(.tfFade, value: muted)
    }

    /// 이름 줄(스피커와 이름), 소리 크기, 막대
    private func value(_ ink: Ink, big: Bool) -> some View {
        let end = theme.style.labelAlign == .end
        let muted = look.on == true
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                IconView(theme: theme, icon: .symbol(muted ? "speaker.slash.fill" : "speaker.wave.2.fill"), size: 16 * (big ? 1.3 : 1) / 0.75, ink: ink)
                    .frame(width: 16 * (big ? 1.3 : 1), height: 16 * (big ? 1.3 : 1))
                if end { Spacer(minLength: 0) }
                LabelText(text: look.label ?? "볼륨", look: type.label(big ? 1.2 : 1), ink: ink, theme: theme)
            }
            .padding(.trailing, theme.style.accent == .dot ? 14 : 0)
            ZStack(alignment: end ? .trailing : .leading) {
                Color.clear
                NumberText(value: look.value ?? "--", theme: theme, type: type, ink: ink, compact: compact,
                           ghost: !(muted && theme.style.lit == .fill), scale: big ? 1.6 : 1)
            }
            LevelBar(theme: theme, level: look.level ?? 0, ink: ink.color, on: muted, tall: big)
        }
    }

    /// 위젯 안의 단추. 음소거 중인 음소거 단추는 켜진 색으로 칠하고, 키 면이 이미 켜진 색이면 색을 서로 바꾼다.
    /// 켜짐을 테두리로 나타내는 테마는 칠하지 않고 테두리와 그림만 켠다.
    private func button(_ symbol: String, _ ink: Ink, on: Bool = false) -> some View {
        let c = theme.colors
        let s = theme.style
        let outlined = s.depth == .flat || s.depth == .offset || s.depth == .bevel
        let litFace = look.on == true && s.lit == .fill
        let (fill, color): (Color, Color) = switch (on, litFace, s.lit) {
        case (true, true, _): (c.litInk.color, c.lit.color)
        case (true, false, .caption): (c.lit.color.opacity(0.14), c.lit.color)
        case (true, false, _): (c.lit.color, c.litInk.color)
        default: (ink.color.opacity(outlined ? 0.05 : 0.08), ink.color)
        }
        let edge: Color? = on && s.lit == .caption ? c.lit.color : (outlined && !on ? ink.color.opacity(0.35) : nil)
        let shape = RoundedRectangle(cornerRadius: max(4, theme.shape.keyRadius - 4))
        return Image(systemName: symbol)
            .font(.system(size: 15, weight: .bold))
            .foregroundStyle(color)
            .glow(on && s.lit != .caption ? nil : ink.glow, radius: theme.glowRadius)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(shape.fill(fill))
            .overlay { if let edge { shape.strokeBorder(edge, lineWidth: on ? 1.5 : 1) } }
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

/// 키의 아이콘. 배지를 쓰는 테마는 단색 아이콘을 이 키의 색 동그라미에 넣는다.
/// 켜지면 동그라미와 아이콘의 색이 서로 바뀐다(동그라미 litInk, 아이콘 키 색).
private struct KeyIconView: View {
    let theme: DeckTheme
    let icon: KeyIcon
    let size: CGFloat
    let ink: Ink
    let on: Bool

    var body: some View {
        if theme.style.accent == .badge, icon.tinted, let accent = ink.accent {
            let litInk = theme.colors.litInk.color
            IconView(theme: theme, icon: icon, size: size * 0.7, ink: Ink(color: on ? accent : litInk, glow: nil))
                .frame(width: size * 1.1, height: size * 1.1)
                .background(Circle().fill(on ? litInk : accent))
        } else {
            IconView(theme: theme, icon: icon, size: size, ink: ink)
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
        } else if s.level == .bar && (s.depth == .flat || s.depth == .offset) {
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
        } else if s.depth == .gloss {
            // 젤 막대: 위아래로 칠하고 위쪽에 광택
            let height: CGFloat = tall ? 12 : 8
            GeometryReader { g in
                let filled = g.size.width * level
                ZStack(alignment: .topLeading) {
                    Capsule().fill(c.track.color)
                    Capsule().fill(LinearGradient(colors: [c.levelFill.color, (c.litBottom ?? c.levelFill).color], startPoint: .top, endPoint: .bottom))
                        .frame(width: filled)
                    RoundedRectangle(cornerRadius: height * 0.2).fill(.white.opacity(0.4))
                        .frame(width: max(0, filled - height / 2), height: height * 0.35)
                        .offset(x: height / 4, y: 1)
                }
            }
            .frame(height: height)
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

/// 상자 안쪽에 두르는 테두리. [inset] 만큼 더 들여 그린다.
struct Frame: View {
    let color: Color
    let width: CGFloat
    let radius: CGFloat
    var dash: [CGFloat] = []
    var inset: CGFloat = 0
    var left = false

    var body: some View {
        if width > 0 {
            keyShape(max(0, radius - width / 2), left: left)
                .inset(by: width / 2)
                .stroke(color, style: StrokeStyle(lineWidth: width, dash: dash))
                .padding(inset)
        }
    }
}

/// [left] 면 왼쪽만 [radius] 로 둥글고 오른쪽은 거의 각지다 (Corners.LEFT)
func keyShape(_ radius: CGFloat, left: Bool = false) -> UnevenRoundedRectangle {
    let right = left ? min(radius, 4) : radius
    return UnevenRoundedRectangle(topLeadingRadius: radius, bottomLeadingRadius: radius, bottomTrailingRadius: right, topTrailingRadius: right)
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

/// 판: 바탕색(또는 그라데이션)과 판에 까는 질감 (plate)
struct Plate: View {
    let theme: DeckTheme

    var body: some View {
        let c = theme.colors
        ZStack {
            if let gradient = c.plateGradient {
                LinearGradient(colors: gradient.map(\.color), startPoint: .top, endPoint: .bottom)
            } else {
                c.plate.color
            }
            if theme.style.texture.underKeys {
                Texture(theme: theme)
                if theme.style.texture == .horizon { Horizon(colors: c) }
            }
        }
    }
}

/// 화면 전체를 덮는 질감 (screenTexture)
struct ScreenTexture: View {
    let theme: DeckTheme

    var body: some View {
        if !theme.style.texture.underKeys {
            ZStack {
                Texture(theme: theme)
                if theme.style.texture == .crt {
                    // 둥근 화면처럼 가장자리를 어둡게. 화면 비율대로 늘린 원이다.
                    EllipticalGradient(stops: [.init(color: .clear, location: 0), .init(color: .clear, location: 0.65), .init(color: .black.opacity(0.6), location: 1)],
                                       endRadiusFraction: 0.65)
                }
            }
        }
    }
}

/// 지는 해와 지평선 격자. 해는 progress 에서 lit 으로, 격자는 edge 로 칠한다.
private struct Horizon: View {
    let colors: DeckTheme.Colors

    var body: some View {
        let c = colors
        Canvas { context, size in
            let line = size.height * 0.74
            let r = size.width * 0.24
            let sun = CGPoint(x: size.width / 2, y: line - r * 0.7)
            let disc = Path(ellipseIn: CGRect(x: sun.x - r, y: sun.y - r, width: r * 2, height: r * 2))
            context.drawLayer { glow in
                glow.addFilter(.blur(radius: 18))
                glow.fill(disc, with: .color(c.lit.color.opacity(0.45)))
            }
            context.drawLayer { layer in
                layer.clip(to: Path(CGRect(x: 0, y: 0, width: size.width, height: line)))
                layer.fill(disc, with: .linearGradient(Gradient(colors: [c.progress.color, c.lit.color]),
                                                       startPoint: CGPoint(x: 0, y: sun.y - r), endPoint: CGPoint(x: 0, y: sun.y + r)))
                // 아래로 갈수록 굵어지는 틈
                layer.blendMode = .destinationOut
                for i in 0..<3 {
                    let top = sun.y + r * (0.04 + CGFloat(i) * 0.24)
                    layer.fill(Path(CGRect(x: sun.x - r, y: top, width: r * 2, height: r * (0.08 + CGFloat(i) * 0.02))), with: .color(.black))
                }
            }
            let depth = size.height - line
            context.fill(Path(CGRect(x: 0, y: line, width: size.width, height: depth)), with: .color(c.plate.color))
            var grid = Path()
            for i in 1...8 {
                let y = line + depth * pow(CGFloat(i) / 8, 2)
                grid.move(to: CGPoint(x: 0, y: y))
                grid.addLine(to: CGPoint(x: size.width, y: y))
            }
            let spacing = size.width / 6
            for k in -6...6 {
                grid.move(to: CGPoint(x: sun.x + CGFloat(k) * spacing * 0.12, y: line))
                grid.addLine(to: CGPoint(x: sun.x + CGFloat(k) * spacing * 1.4, y: size.height))
            }
            context.stroke(grid, with: .color(c.edge.color.opacity(0.85)), lineWidth: 1.5)
            context.fill(Path(CGRect(x: 0, y: line, width: size.width, height: depth * 0.3)),
                         with: .linearGradient(Gradient(colors: [c.lit.color.opacity(0.45), .clear]),
                                               startPoint: CGPoint(x: 0, y: line), endPoint: CGPoint(x: 0, y: line + depth * 0.3)))
        }
    }
}

/// 되풀이하는 질감 (Patterns.texture). 판에 까는지 화면을 덮는지는 Texture.underKeys 가 정한다.
struct Texture: View {
    let theme: DeckTheme

    var body: some View {
        switch theme.style.texture {
        case .none, .horizon: EmptyView()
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
        case .crt:
            Canvas { context, size in
                var p = Path()
                for y in stride(from: CGFloat(0), to: size.height, by: 3) { p.addRect(CGRect(x: 0, y: y, width: size.width, height: 1)) }
                context.fill(p, with: .color(.black.opacity(0.32)))
            }
        case .grain: Noise.grain.resizable(resizingMode: .tile)
        case .brushed: Noise.brushed.resizable(resizingMode: .tile)
        case .grid:
            // 10 마다 가는 줄, 다섯 칸마다 굵은 줄
            Canvas { context, size in
                for (i, x) in stride(from: CGFloat(0), to: size.width, by: 10).enumerated() {
                    context.fill(Path(CGRect(x: x, y: 0, width: 1, height: size.height)), with: .color(.white.opacity(i % 5 == 0 ? 0.2 : 0.07)))
                }
                for (i, y) in stride(from: CGFloat(0), to: size.height, by: 10).enumerated() {
                    context.fill(Path(CGRect(x: 0, y: y, width: size.width, height: 1)), with: .color(.white.opacity(i % 5 == 0 ? 0.2 : 0.07)))
                }
            }
        case .pinstripe:
            Canvas { context, size in
                var p = Path()
                for y in stride(from: CGFloat(0), to: size.height, by: 4) { p.addRect(CGRect(x: 0, y: y, width: size.width, height: 2)) }
                context.fill(p, with: .color(.white.opacity(0.55)))
            }
        }
    }
}

/// 질감에 까는 무늬 그림. 덱처럼 기기 픽셀(1.75배) 하나에 점 하나다.
@MainActor
private enum Noise {
    /// 종이 결
    static let grain = image(width: 128, height: 128) { context in
        for y in 0..<128 {
            for x in 0..<128 {
                context.setFillColor(gray: 0, alpha: .random(in: 0..<0.2))
                context.fill(CGRect(x: x, y: y, width: 1, height: 1))
            }
        }
    }

    /// 헤어라인 금속. 가로로 긴 결이고, 줄마다 밝기와 길이를 조금씩 다르게 한다.
    static let brushed = image(width: 512, height: 128) { context in
        for y in 0..<128 {
            let light = Bool.random()
            var x = 0
            while x < 512 {
                let length = 30 + Int.random(in: 0..<160)
                let strength = CGFloat.random(in: 0..<1)
                context.setFillColor(gray: light ? 1 : 0, alpha: strength * (light ? 0.3 : 0.07))
                context.fill(CGRect(x: x, y: y, width: length, height: 1))
                x += length
            }
        }
    }

    private static func image(width: Int, height: Int, draw: (CGContext) -> Void) -> Image {
        // 크기와 형식이 정해져 있어 만들기에 실패하지 않는다
        let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        draw(context)
        return Image(decorative: context.makeImage()!, scale: 1.75)
    }
}

extension View {
    /// 글자와 그림에 두르는 빛 번짐
    @ViewBuilder
    func glow(_ color: Color?, radius: CGFloat) -> some View {
        if let color { shadow(color: color, radius: radius) } else { self }
    }
}
