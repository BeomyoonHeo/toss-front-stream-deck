import AppKit
import Deck

/// 키 아이콘을 PNG 로 그린다. 규격이 권장하는 256×256 이다.
@MainActor
public enum Icons {
    public static let size = 256

    /// 앱이 없거나 기호 이름이 틀리면 nil
    public static func png(_ source: IconSource) -> Data? {
        switch source {
        case .app(let path):
            guard FileManager.default.fileExists(atPath: path) else { return nil }
            return render(NSWorkspace.shared.icon(forFile: path), fill: 1)
        case .symbol(let name):
            // 단색으로 그린다. 덱은 tint 아이콘의 불투명도만 쓴다.
            guard let symbol = NSImage(systemSymbolName: name, accessibilityDescription: nil)?
                .withSymbolConfiguration(.init(pointSize: 160, weight: .regular))
            else { return nil }
            return render(symbol, fill: 0.75)
        }
    }

    /// 앨범 아트처럼 받은 이미지를 같은 크기로 줄인다. 덱의 한도(512 KiB)를 넘지 않게 한다.
    public static func png(image data: Data) -> Data? {
        NSImage(data: data).flatMap { render($0, fill: 1) }
    }

    /// 가운데에 비율을 지켜 [fill] 만큼 채운다.
    private static func render(_ image: NSImage, fill: CGFloat) -> Data? {
        guard let bitmap = NSBitmapImageRep(
            bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
            hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0
        ) else { return nil }
        let side = CGFloat(size)
        let scale = side * fill / max(image.size.width, image.size.height)
        let width = image.size.width * scale
        let height = image.size.height * scale
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: bitmap)
        image.draw(in: NSRect(x: (side - width) / 2, y: (side - height) / 2, width: width, height: height))
        NSGraphicsContext.restoreGraphicsState()
        return bitmap.representation(using: .png, properties: [:])
    }
}
