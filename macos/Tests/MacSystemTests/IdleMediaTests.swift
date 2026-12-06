import AVFoundation
import Foundation
import ImageIO
@testable import MacSystem
import Testing
import UniformTypeIdentifiers

/// 단색 장면들로 사진이나 GIF 를 만든다.
private func picture(_ type: UTType, width: Int, height: Int, delays: [Double] = [0]) throws -> URL {
    let url = FileManager.default.temporaryDirectory.appending(path: "tfdeck-test-\(UUID().uuidString).\(type.preferredFilenameExtension!)")
    let destination = try #require(CGImageDestinationCreateWithURL(url as CFURL, type.identifier as CFString, delays.count, nil))
    for (i, delay) in delays.enumerated() {
        let context = try #require(CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                             space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
        context.setFillColor(CGColor(red: Double(i % 3) / 2, green: 0.5, blue: 1 - Double(i % 3) / 2, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        let gif = [kCGImagePropertyGIFDictionary: [kCGImagePropertyGIFDelayTime: delay]]
        CGImageDestinationAddImage(destination, context.makeImage()!, type == .gif ? gif as CFDictionary : nil)
    }
    #expect(CGImageDestinationFinalize(destination))
    return url
}

private func save(_ data: Data, as ext: String) throws -> URL {
    let url = FileManager.default.temporaryDirectory.appending(path: "tfdeck-test-\(UUID().uuidString).\(ext)")
    try data.write(to: url)
    return url
}

/// MP4 의 영상 크기, 길이(초), 코덱, 소리 트랙 수, 첫 장면 가운데의 색(0~255 RGB)
private func movieFacts(_ data: Data) async throws -> (size: CGSize, seconds: Double, codec: FourCharCode, audio: Int, center: [Int]) {
    let url = try save(data, as: "mp4")
    defer { try? FileManager.default.removeItem(at: url) }
    let asset = AVURLAsset(url: url)
    let video = try #require(try await asset.loadTracks(withMediaType: .video).first)
    let (size, formats) = try await video.load(.naturalSize, .formatDescriptions)
    let audio = try await asset.loadTracks(withMediaType: .audio).count
    let duration = try await asset.load(.duration)
    let frame = try await AVAssetImageGenerator(asset: asset).image(at: .zero).image
    var pixel = [UInt8](repeating: 0, count: 4)
    let context = try #require(CGContext(data: &pixel, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4,
                                         space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
    context.draw(frame, in: CGRect(x: -frame.width / 2, y: -frame.height / 2, width: frame.width, height: frame.height))
    return (size, duration.seconds, CMFormatDescriptionGetMediaSubType(formats[0]), audio, pixel.prefix(3).map(Int.init))
}

/// 첫 장면의 색 (0, 0.5, 1). 색 공간 변환과 압축으로 초록이 꽤 달라지므로, 검지 않고 그 색 쪽인지만 본다.
private func isFirstColor(_ rgb: [Int]) -> Bool {
    rgb[0] < 40 && (100...200).contains(rgb[1]) && rgb[2] > 215
}

@Test("큰 사진은 긴 변 1280 의 JPEG 로 줄인다")
func bigPhoto() async throws {
    let source = try picture(.png, width: 3000, height: 2000)
    defer { try? FileManager.default.removeItem(at: source) }
    let (data, kind) = try await IdleMedia.prepare(source)
    #expect(kind == .image)
    let image = try #require(CGImageSourceCreateWithData(data as CFData, nil))
    #expect(CGImageSourceGetType(image) as String? == UTType.jpeg.identifier)
    let frame = try #require(CGImageSourceCreateImageAtIndex(image, 0, nil))
    #expect(frame.width == 1280 && frame.height == 853)
}

@Test("작은 사진은 키우지 않는다")
func smallPhoto() async throws {
    let source = try picture(.jpeg, width: 400, height: 300)
    defer { try? FileManager.default.removeItem(at: source) }
    let (data, _) = try await IdleMedia.prepare(source)
    let frame = try #require(CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithData(data as CFData, nil)!, 0, nil))
    #expect(frame.width == 400 && frame.height == 300)
}

@Test("움직이는 GIF 는 장면 시간을 지킨 H.264 MP4 로 바꾸고, 그 MP4 도 다시 바꿀 수 있다")
func gifToMovie() async throws {
    let source = try picture(.gif, width: 2000, height: 1000, delays: [0.5, 0.5, 0.25])
    defer { try? FileManager.default.removeItem(at: source) }
    let (movie, kind) = try await IdleMedia.prepare(source)
    #expect(kind == .video)
    let facts = try await movieFacts(movie)
    #expect(facts.size == CGSize(width: 1280, height: 640))
    #expect(abs(facts.seconds - 1.25) < 0.05)
    #expect(facts.codec == kCMVideoCodecType_H264)
    #expect(facts.audio == 0)
    #expect(isFirstColor(facts.center), "\(facts.center)")

    let again = try save(movie, as: "mp4")
    defer { try? FileManager.default.removeItem(at: again) }
    let (converted, againKind) = try await IdleMedia.prepare(again)
    #expect(againKind == .video)
    let second = try await movieFacts(converted)
    #expect(second.size == CGSize(width: 1280, height: 640))
    #expect(abs(second.seconds - 1.25) < 0.1, "\(second.seconds)")
    #expect(second.codec == kCMVideoCodecType_H264 && second.audio == 0)
    #expect(isFirstColor(second.center), "\(second.center)")
}

@Test("장면이 하나인 GIF 는 사진으로 본다")
func stillGif() async throws {
    let source = try picture(.gif, width: 100, height: 100)
    defer { try? FileManager.default.removeItem(at: source) }
    #expect(try await IdleMedia.prepare(source).kind == .image)
}

@Test("사진이나 동영상이 아니면 받지 않는다")
func notMedia() async throws {
    let source = try save(Data("글".utf8), as: "txt")
    defer { try? FileManager.default.removeItem(at: source) }
    await #expect(throws: IdleMedia.Failure.unsupported) { try await IdleMedia.prepare(source) }
}
