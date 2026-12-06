import AVFoundation
import CoreGraphics
import Deck
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// 대기 화면 파일을 덱에 맞게 만든다 (규격의 '대기 화면').
/// 긴 변을 1280 px 이하로 줄이고, 사진은 JPEG, 동영상과 움직이는 GIF 는 소리 없는 H.264 MP4 로 바꾼다.
public enum IdleMedia {
    public static let longSide = 1280
    /// 덱이 받는 최대 크기 (64 MiB)
    public static let maxSize = 64 << 20

    public enum Failure: Error, Equatable {
        /// 사진이나 동영상이 아니다
        case unsupported
        /// 읽거나 바꾸지 못했다
        case unreadable(String)
        /// 바꾼 뒤에도 64 MiB 를 넘는다
        case tooLarge(Int)
    }

    public static func prepare(_ source: URL) async throws -> (data: Data, kind: IdleKind) {
        guard let type = try? source.resourceValues(forKeys: [.contentTypeKey]).contentType else { throw Failure.unsupported }
        let result: (Data, IdleKind)
        if type.conforms(to: .image) {
            guard let image = CGImageSourceCreateWithURL(source as CFURL, nil) else { throw Failure.unreadable("사진을 열지 못했다") }
            result = CGImageSourceGetCount(image) > 1 && type.conforms(to: .gif)
                ? (try await gifMovie(image), .video)
                : (try jpeg(image), .image)
        } else if type.conforms(to: .movie) {
            result = (try await movie(AVURLAsset(url: source)), .video)
        } else {
            throw Failure.unsupported
        }
        guard result.0.count <= maxSize else { throw Failure.tooLarge(result.0.count) }
        return result
    }

    // MARK: - 사진

    private static func jpeg(_ source: CGImageSource) throws -> Data {
        // 사진의 방향 정보를 반영하고, 작은 사진은 키우지 않는다
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: longSide,
        ]
        guard let image = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) else {
            throw Failure.unreadable("사진을 읽지 못했다")
        }
        let out = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(out, UTType.jpeg.identifier as CFString, 1, nil) else {
            throw Failure.unreadable("JPEG 를 만들지 못했다")
        }
        CGImageDestinationAddImage(destination, image, [kCGImageDestinationLossyCompressionQuality: 0.85] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { throw Failure.unreadable("JPEG 를 만들지 못했다") }
        return out as Data
    }

    // MARK: - 동영상

    /// 소리 트랙은 읽지 않으므로 결과에 소리가 없다.
    private static func movie(_ asset: AVURLAsset) async throws -> Data {
        guard let track = try await asset.loadTracks(withMediaType: .video).first else { throw Failure.unreadable("영상 트랙이 없다") }
        let (natural, transform, shortest) = try await track.load(.naturalSize, .preferredTransform, .minFrameDuration)
        let duration = try await asset.load(.duration)
        // 돌려 찍은 영상은 보이는 방향으로 돌린다. 이동 값이 없는 회전 정보도 있어서, 돌린 사각형을 원점으로 옮긴다.
        let shown = CGRect(origin: .zero, size: natural).applying(transform)
        let upright = transform.concatenating(CGAffineTransform(translationX: -shown.minX, y: -shown.minY))
        let shownSize = shown.size
        let size = fitted(shownSize)
        // 장면 간격이 고르지 않은 영상(GIF 에서 만든 것 등)도 있어 가장 짧은 간격으로 센다. 30 을 넘으면 30 이다.
        let fps = min(30, shortest.seconds > 0 ? 1 / shortest.seconds : 30)

        let composition = AVMutableVideoComposition()
        composition.renderSize = size
        composition.frameDuration = CMTime(seconds: 1 / fps, preferredTimescale: 600)
        let instruction = AVMutableVideoCompositionInstruction()
        instruction.timeRange = CMTimeRange(start: .zero, duration: duration)
        let layer = AVMutableVideoCompositionLayerInstruction(assetTrack: track)
        layer.setTransform(upright.concatenating(CGAffineTransform(scaleX: size.width / shownSize.width, y: size.height / shownSize.height)), at: .zero)
        instruction.layerInstructions = [layer]
        composition.instructions = [instruction]

        let reader = try AVAssetReader(asset: asset)
        let output = AVAssetReaderVideoCompositionOutput(videoTracks: [track], videoSettings: [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA])
        output.videoComposition = composition
        reader.add(output)
        guard reader.startReading() else { throw Failure.unreadable("영상을 읽지 못했다: \(String(describing: reader.error))") }

        return try await write(size: size, fps: fps) { input, _ in
            while let sample = output.copyNextSampleBuffer() {
                while !input.isReadyForMoreMediaData { try await Task.sleep(for: .milliseconds(5)) }
                input.append(sample)
            }
            guard reader.status == .completed else { throw Failure.unreadable("영상을 끝까지 읽지 못했다: \(String(describing: reader.error))") }
            return duration
        }
    }

    // MARK: - GIF

    private static func gifMovie(_ source: CGImageSource) async throws -> Data {
        let count = CGImageSourceGetCount(source)
        guard let first = CGImageSourceCreateImageAtIndex(source, 0, nil) else { throw Failure.unreadable("GIF 를 읽지 못했다") }
        let size = fitted(CGSize(width: first.width, height: first.height))
        let delays = (0..<count).map { delay(source, $0) }
        return try await write(size: size, fps: min(30, Double(count) / delays.reduce(0, +))) { input, adaptor in
            var time = CMTime.zero
            for (i, seconds) in delays.enumerated() {
                guard let frame = CGImageSourceCreateImageAtIndex(source, i, nil),
                      let pool = adaptor.pixelBufferPool,
                      let buffer = draw(frame, size: size, pool: pool)
                else { throw Failure.unreadable("GIF 의 \(i + 1)번째 장면을 읽지 못했다") }
                while !input.isReadyForMoreMediaData { try await Task.sleep(for: .milliseconds(5)) }
                adaptor.append(buffer, withPresentationTime: time)
                time = time + CMTime(seconds: seconds, preferredTimescale: 600)
            }
            // 마지막 장면도 제 시간만큼 보이게 끝을 정한다
            return time
        }
    }

    /// 장면 하나의 시간. 너무 짧게 적힌 GIF 는 브라우저처럼 0.1초로 본다.
    private static func delay(_ source: CGImageSource, _ index: Int) -> Double {
        let properties = CGImageSourceCopyPropertiesAtIndex(source, index, nil) as? [CFString: Any]
        let gif = properties?[kCGImagePropertyGIFDictionary] as? [CFString: Any]
        let seconds = (gif?[kCGImagePropertyGIFUnclampedDelayTime] as? Double) ?? (gif?[kCGImagePropertyGIFDelayTime] as? Double) ?? 0
        return seconds < 0.011 ? 0.1 : seconds
    }

    private static func draw(_ image: CGImage, size: CGSize, pool: CVPixelBufferPool) -> CVPixelBuffer? {
        var made: CVPixelBuffer?
        guard CVPixelBufferPoolCreatePixelBuffer(nil, pool, &made) == kCVReturnSuccess, let buffer = made else { return nil }
        CVPixelBufferLockBaseAddress(buffer, [])
        defer { CVPixelBufferUnlockBaseAddress(buffer, []) }
        guard let context = CGContext(
            data: CVPixelBufferGetBaseAddress(buffer), width: Int(size.width), height: Int(size.height), bitsPerComponent: 8,
            bytesPerRow: CVPixelBufferGetBytesPerRow(buffer), space: CGColorSpace(name: CGColorSpace.sRGB)!,
            bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue
        ) else { return nil }
        // 투명한 곳은 덱의 대기 화면 바탕처럼 검게 둔다
        context.setFillColor(CGColor(gray: 0, alpha: 1))
        context.fill(CGRect(origin: .zero, size: size))
        context.interpolationQuality = .high
        context.draw(image, in: CGRect(origin: .zero, size: size))
        return buffer
    }

    // MARK: - 공통

    /// 긴 변이 [longSide] 이하이고, H.264 가 받는 짝수 크기
    private static func fitted(_ size: CGSize) -> CGSize {
        let scale = min(1, Double(longSide) / max(size.width, size.height))
        func even(_ v: Double) -> Double { max(2, (v * scale / 2).rounded(.down) * 2) }
        return CGSize(width: even(size.width), height: even(size.height))
    }

    /// 소리 없는 H.264 MP4 를 쓴다. [frames] 가 장면을 넣고 끝 시각을 돌려준다. [fps] 는 비트레이트를 정하는 데만 쓴다.
    private static func write(
        size: CGSize, fps: Double,
        frames: (AVAssetWriterInput, AVAssetWriterInputPixelBufferAdaptor) async throws -> CMTime
    ) async throws -> Data {
        let url = FileManager.default.temporaryDirectory.appending(path: "tfdeck-idle-\(UUID().uuidString).mp4")
        defer { try? FileManager.default.removeItem(at: url) }
        let writer = try AVAssetWriter(outputURL: url, fileType: .mp4)
        writer.shouldOptimizeForNetworkUse = true
        let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
            AVVideoCodecKey: AVVideoCodecType.h264,
            AVVideoWidthKey: Int(size.width),
            AVVideoHeightKey: Int(size.height),
            AVVideoCompressionPropertiesKey: [
                // 화소 수에 맞춘 비트레이트. 1280×720·30fps 에서 약 3.3 Mbps
                AVVideoAverageBitRateKey: Int(size.width * size.height * fps * 0.12),
                AVVideoProfileLevelKey: AVVideoProfileLevelH264MainAutoLevel,
            ],
        ])
        input.expectsMediaDataInRealTime = false
        let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA,
            kCVPixelBufferWidthKey as String: Int(size.width),
            kCVPixelBufferHeightKey as String: Int(size.height),
        ])
        writer.add(input)
        guard writer.startWriting() else { throw Failure.unreadable("MP4 를 쓰지 못했다: \(String(describing: writer.error))") }
        writer.startSession(atSourceTime: .zero)
        let end = try await frames(input, adaptor)
        input.markAsFinished()
        writer.endSession(atSourceTime: end)
        await writer.finishWriting()
        guard writer.status == .completed else { throw Failure.unreadable("MP4 를 쓰지 못했다: \(String(describing: writer.error))") }
        return try Data(contentsOf: url)
    }
}
