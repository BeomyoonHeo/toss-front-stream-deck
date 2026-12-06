import AppKit
import CoreText
import SwiftUI

/// 덱 앱의 테마 (kiosk/app/src/main/assets/themes.json, 번들의 Resources/themes.json).
/// 미리 보기를 덱과 같게 그리려고 덱 앱의 Theme.kt 를 그대로 옮겼다. 길이의 단위는 dp 이고 여기서는 pt 로 쓴다.
struct DeckTheme: Decodable, Identifiable {
    let id: String
    let name: String
    let colors: Colors
    let shape: Shape
    let style: Style
    let icons: IconStyle
    let fonts: Fonts

    struct Colors: Decodable {
        let plate, legend, key: ThemeColor
        let keyPalette: [ThemeColor]?
        let edge, ink, well, lit, litInk: ThemeColor
        let litEdge: ThemeColor?
        let levelFill, track: ThemeColor
        let peak: ThemeColor?
        let glass, glassInk, glassInk2, progress: ThemeColor
        let glow: ThemeColor?
    }

    struct Shape: Decodable {
        let keyRadius: CGFloat
        let windowRadius: CGFloat
        let border: CGFloat
    }

    struct Style: Decodable {
        let depth: Depth
        let lit: Lit
        let level: Level
        let glow: Glow
        let glowRadius: CGFloat?
        let texture: Texture
        let ghostDigits: Bool
        let dither: Bool
        let pixelFont: Bool
    }

    enum Depth: String, Decodable { case raised, flat, offset, bevel }
    enum Lit: String, Decodable { case fill, caption }
    enum Level: String, Decodable { case bar, segments }
    enum Glow: String, Decodable { case none, lit, all }
    enum Texture: String, Decodable { case none, mesh, pixels }

    struct IconStyle: Decodable {
        enum Mode: String, Decodable { case original, ramp, threshold, steps }
        let mode: Mode
        let dark: ThemeColor?
        let light: ThemeColor?
        let gamma: Double?
        let threshold: Double?
        let colors: [ThemeColor]?

        /// 밝기(0~1)만 남겨 테마 색으로 바꾼다
        func rgb(luma: Double) -> (Double, Double, Double) {
            let t = threshold.map { luma > $0 ? 1 : 0 } ?? pow(luma, gamma ?? 1)
            if mode == .steps, let colors {
                return colors[min(colors.count - 1, Int(t * Double(colors.count)))].rgb
            }
            let (d, l) = (dark?.rgb ?? (0, 0, 0), light?.rgb ?? (1, 1, 1))
            return (d.0 + (l.0 - d.0) * t, d.1 + (l.1 - d.1) * t, d.2 + (l.2 - d.2) * t)
        }
    }

    struct Fonts: Decodable {
        let label, number, title, small: FontSpec
    }

    struct FontSpec: Decodable {
        /// 앞 글꼴에 없는 글자는 뒤 글꼴로 그린다
        let families: [String]
        let weight: Int?
        let size: CGFloat
        /// em
        let tracking: CGFloat?
        let sizeCompact: CGFloat?
        let unitSize: CGFloat?
        let unitScale: CGFloat?
    }
}

/// themes.json 의 색 글자 ("#RRGGBB", "rgba(r,g,b,a)", "transparent")
struct ThemeColor: Decodable {
    let rgb: (Double, Double, Double)
    let alpha: Double

    var color: Color { Color(.sRGB, red: rgb.0, green: rgb.1, blue: rgb.2, opacity: alpha) }

    init(from decoder: any Decoder) throws {
        let text = try decoder.singleValueContainer().decode(String.self)
        if text == "transparent" {
            (rgb, alpha) = ((0, 0, 0), 0)
        } else if text.count == 7, text.first == "#", let value = Int(text.dropFirst(), radix: 16) {
            rgb = (Double(value >> 16 & 0xFF) / 255, Double(value >> 8 & 0xFF) / 255, Double(value & 0xFF) / 255)
            alpha = 1
        } else if let match = text.wholeMatch(of: #/rgba\((\d+),\s*(\d+),\s*(\d+),\s*([\d.]+)\)/#),
                  let r = Double(match.1), let g = Double(match.2), let b = Double(match.3), let a = Double(match.4) {
            (rgb, alpha) = ((r / 255, g / 255, b / 255), a)
        } else {
            throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "색을 읽을 수 없다: \(text)"))
        }
    }
}

extension DeckTheme {
    /// 번들의 themes.json. 첫 번째가 기본 테마다.
    static let all: [DeckTheme] = {
        struct File: Decodable { let themes: [DeckTheme] }
        guard let url = Bundle.main.url(forResource: "themes", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let file = try? JSONDecoder().decode(File.self, from: data)
        else {
            log.error("themes.json 을 읽지 못함")
            return []
        }
        return file.themes
    }()

    static func named(_ id: String?) -> DeckTheme? {
        all.first { $0.id == id } ?? all.first
    }

    var glowColor: Color? { style.glow == .none ? nil : colors.glow?.color }
    /// 글자에 두르는 빛 번짐의 반지름
    var glowRadius: CGFloat { (style.glowRadius ?? 0) * 0.75 / 2 }
}

/// 덱 앱의 글꼴 파일 (kiosk/app/src/main/res/font). 이름과 굵기로 찾는다. Type.kt 의 fontFiles 와 같다.
@MainActor
enum DeckFonts {
    private static let files: [String: (family: String, weight: Int)] = [
        "orbit_regular": ("Orbit", 400),
        "dseg7_classic_bold": ("DSEG7-Classic", 700),
        "b612_bold": ("B612", 700),
        "b612_mono_bold": ("B612 Mono", 700),
        "gothic_a1_bold": ("Gothic A1", 700),
        "gothic_a1_extrabold": ("Gothic A1", 800),
        "gowun_batang_bold": ("Gowun Batang", 700),
        "archivo_black_regular": ("Archivo Black", 400),
        "galmuri14": ("Galmuri14", 400),
        "galmuri11": ("Galmuri11", 400),
        "galmuri11_bold": ("Galmuri11", 700),
        "ibm_plex_sans_kr_medium": ("IBM Plex Sans KR", 500),
        "ibm_plex_sans_kr_semibold": ("IBM Plex Sans KR", 600),
        "ibm_plex_sans_condensed_semibold": ("IBM Plex Sans Condensed", 600),
    ]
    /// "이름|굵기" → PostScript 이름
    private static var names: [String: String] = [:]

    /// 번들의 Resources/Fonts 를 이 프로세스에 등록한다.
    static func register() {
        guard let folder = Bundle.main.resourceURL?.appending(path: "Fonts") else { return }
        for (file, face) in files {
            let url = folder.appending(path: file + ".ttf")
            guard FileManager.default.fileExists(atPath: url.path) else { continue }
            CTFontManagerRegisterFontsForURL(url as CFURL, .process, nil)
            if let descriptors = CTFontManagerCreateFontDescriptorsFromURL(url as CFURL) as? [CTFontDescriptor],
               let first = descriptors.first,
               let name = CTFontDescriptorCopyAttribute(first, kCTFontNameAttribute) as? String {
                names["\(face.family)|\(face.weight)"] = name
            }
        }
    }

    static func font(_ spec: DeckTheme.FontSpec, size: CGFloat, weight: Int) -> Font {
        let found = spec.families.compactMap { names["\($0)|\(weight)"] }
        guard let first = found.first else { return .system(size: size, weight: Font.Weight(css: weight)) }
        var descriptor = NSFontDescriptor(name: first, size: size)
        if found.count > 1 {
            descriptor = descriptor.addingAttributes([.cascadeList: found.dropFirst().map { NSFontDescriptor(name: $0, size: size) }])
        }
        return Font(NSFont(descriptor: descriptor, size: size) ?? .systemFont(ofSize: size))
    }
}

private extension Font.Weight {
    init(css: Int) {
        self = switch css {
        case ..<450: .regular
        case ..<550: .medium
        case ..<650: .semibold
        case ..<750: .bold
        default: .heavy
        }
    }
}

/// 테마의 글자 모양. Type.kt 와 같다.
@MainActor
struct DeckType {
    let theme: DeckTheme
    private var labelWeight: Int { theme.fonts.label.weight ?? 400 }

    func label(_ scale: CGFloat = 1) -> TextLook { look(theme.fonts.label, theme.fonts.label.size * scale) }
    var small: TextLook { look(theme.fonts.small, theme.fonts.small.size) }
    var title: TextLook { look(theme.fonts.title, theme.fonts.title.size) }

    func number(compact: Bool, scale: CGFloat = 1) -> TextLook {
        look(theme.fonts.number, numberSize(compact) * scale)
    }

    /// 단위 크기가 정해진 테마는 키가 커져도 덜 키운다.
    func unit(compact: Bool, scale: CGFloat = 1) -> TextLook {
        let n = theme.fonts.number
        return look(theme.fonts.small, n.unitSize.map { $0 * scale.squareRoot() } ?? numberSize(compact) * scale * (n.unitScale ?? 0.45))
    }

    private func numberSize(_ compact: Bool) -> CGFloat {
        compact ? theme.fonts.number.sizeCompact ?? theme.fonts.number.size : theme.fonts.number.size
    }

    private func look(_ spec: DeckTheme.FontSpec, _ size: CGFloat) -> TextLook {
        TextLook(font: DeckFonts.font(spec, size: size, weight: spec.weight ?? labelWeight), tracking: (spec.tracking ?? 0) * size, size: size)
    }
}

struct TextLook {
    let font: Font
    let tracking: CGFloat
    let size: CGFloat
}
