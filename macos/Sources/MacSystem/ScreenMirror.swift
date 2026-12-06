import AppKit
import CoreMedia
import Foundation
import ImageIO
@preconcurrency import ScreenCaptureKit
import UniformTypeIdentifiers
import VideoToolbox

/// 덱에 띄울 수 있는 화면 전체와 창 (규격의 "화면 미러링")
public enum ScreenSources {
    public struct Source: Sendable {
        /// `display:<번호>` 또는 `window:<번호>`
        public let id: String
        public let display: Bool
        public let name: String
        /// 창을 띄운 앱의 이름과 위치 (창만)
        public let app: String?
        public let appPath: String?
        /// 크기(포인트)
        public let width: Int
        public let height: Int
        /// 미리보기 JPEG (화면 전체만)
        public let thumb: Data?
    }

    /// 화면 기록 권한을 macOS 에 묻는 창을 띄운다. macOS 는 처음 한 번만 띄운다.
    public static func ask() {
        CGRequestScreenCaptureAccess()
    }

    /// 화면 전체를 먼저, 그다음 앞에 있는 창부터 20개까지. [excluding] 으로 시작하는 앱의 창은 뺀다.
    /// 화면 기록 권한이 없으면 nil 이다. 권한은 CGPreflightScreenCaptureAccess 로 보지 않는다.
    /// 그 값은 시스템 설정에서 허용한 뒤에도 프로세스를 다시 띄울 때까지 바뀌지 않는다.
    public static func list(excluding: String) async -> [Source]? {
        guard let content = try? await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true) else { return nil }
        let names = await MainActor.run { screenNames() }
        var sources: [Source] = []
        for (index, display) in content.displays.enumerated() {
            sources.append(Source(
                id: "display:\(display.displayID)", display: true,
                name: names[display.displayID] ?? "화면 \(index + 1)", app: nil, appPath: nil,
                width: display.width, height: display.height,
                thumb: await thumbnail(SCContentFilter(display: display, excludingWindows: []), width: display.width, height: display.height)
            ))
        }
        // SCShareableContent 의 창 순서는 정해져 있지 않다. 앞에서부터의 순서는 CGWindowList 에서 얻는다.
        let order = frontToBack()
        let windows = content.windows
            .filter { w in
                guard let app = w.owningApplication, w.windowLayer == 0, w.isOnScreen,
                      w.frame.width >= 120, w.frame.height >= 80 else { return false }
                return !app.bundleIdentifier.hasPrefix(excluding)
            }
            .sorted { (order[$0.windowID] ?? .max) < (order[$1.windowID] ?? .max) }
            .prefix(20)
        for w in windows {
            let app = w.owningApplication!
            let title = w.title?.trimmingCharacters(in: .whitespaces) ?? ""
            sources.append(Source(
                id: "window:\(w.windowID)", display: false,
                name: title.isEmpty ? app.applicationName : title,
                app: app.applicationName,
                appPath: NSRunningApplication(processIdentifier: app.processID)?.bundleURL?.path,
                width: Int(w.frame.width), height: Int(w.frame.height), thumb: nil
            ))
        }
        return sources
    }

    @MainActor
    private static func screenNames() -> [CGDirectDisplayID: String] {
        var names: [CGDirectDisplayID: String] = [:]
        for screen in NSScreen.screens {
            if let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID {
                names[id] = screen.localizedName
            }
        }
        return names
    }

    private static func frontToBack() -> [CGWindowID: Int] {
        let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        var order: [CGWindowID: Int] = [:]
        for (index, window) in info.enumerated() {
            if let number = window[kCGWindowNumber as String] as? CGWindowID { order[number] = index }
        }
        return order
    }

    /// 긴 변 320 px 의 JPEG. 규격의 한도(64 KiB)를 넘으면 버린다.
    private static func thumbnail(_ filter: SCContentFilter, width: Int, height: Int) async -> Data? {
        let config = SCStreamConfiguration()
        let scale = 320.0 / Double(max(width, height, 1))
        config.width = max(2, Int(Double(width) * scale))
        config.height = max(2, Int(Double(height) * scale))
        config.showsCursor = false
        guard let image = try? await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config) else { return nil }
        let data = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(data, UTType.jpeg.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(destination, image, [kCGImageDestinationLossyCompressionQuality: 0.6] as CFDictionary)
        guard CGImageDestinationFinalize(destination), data.length <= 64 * 1024 else { return nil }
        return data as Data
    }
}

/**
 * 고른 화면 하나를 기록해 H.264 프레임으로 내보낸다. 한 번 쓰고 버린다.
 *
 * 흐름 조절: 덱이 받았다고 하지 않은 프레임이 셋이면 새 프레임을 만들지 않는다.
 * 그동안 들어온 화면은 가장 새 것 하나만 남겨 두었다가, 답이 오면 그것으로 다음 프레임을 만든다.
 */
public final class ScreenMirror: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    public enum Event: Sendable {
        case playing(width: Int, height: Int)
        case denied
        case ended
        /// H.264 Annex B 접근 단위 하나. 키 프레임은 앞에 SPS 와 PPS 를 붙인다.
        case frame(seq: Int, key: Bool, data: Data)
    }

    /// 덱이 받았다고 하지 않은 프레임이 이만큼이면 기다린다 (규격)
    private static let window = 3
    /// 프레임 하나의 한도 (규격)
    private static let maxFrame = 512 * 1024

    private let onEvent: @Sendable (Event) -> Void
    // 아래는 모두 queue 에서만 만진다
    private let queue = DispatchQueue(label: "dev.tfdeck.mirror")
    private var stream: SCStream?
    private var encoder: VTCompressionSession?
    private var bitRate = 6_000_000
    private var outstanding = 0
    private var lastAck = -1
    private var nextSeq = 0
    private var pending: CVPixelBuffer?
    private var forceKey = true
    private var stopped = false
    private var watchdog: DispatchSourceTimer?

    public init(onEvent: @escaping @Sendable (Event) -> Void) {
        self.onEvent = onEvent
    }

    /// [sourceId] 를 긴 변이 [maxPx] 이하인 영상으로 기록하기 시작한다.
    public func start(sourceId: String, maxPx: Int) async {
        // 목록을 읽지 못하면 화면 기록 권한이 없다 (ScreenSources.list 참고)
        guard let content = try? await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: false) else {
            return onEvent(.denied)
        }
        let parts = sourceId.split(separator: ":")
        let number = parts.count == 2 ? UInt32(parts[1]) : nil
        let filter: SCContentFilter
        let points: CGSize
        var window: CGWindowID?
        if parts.first == "display", let display = content.displays.first(where: { $0.displayID == number }) {
            filter = SCContentFilter(display: display, excludingWindows: [])
            points = CGSize(width: display.width, height: display.height)
        } else if parts.first == "window", let w = content.windows.first(where: { $0.windowID == number }) {
            filter = SCContentFilter(desktopIndependentWindow: w)
            points = w.frame.size
            window = w.windowID
        } else {
            return onEvent(.ended)
        }
        let (width, height) = Self.videoSize(points: points, scale: CGFloat(filter.pointPixelScale), maxPx: maxPx)
        guard let encoder = Self.makeEncoder(width: width, height: height, bitRate: bitRate) else { return onEvent(.ended) }

        let config = SCStreamConfiguration()
        config.width = width
        config.height = height
        config.minimumFrameInterval = CMTime(value: 1, timescale: 30)
        config.pixelFormat = kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange
        config.showsCursor = true
        config.queueDepth = 6
        let stream = SCStream(filter: filter, configuration: config, delegate: self)
        let ready: Bool = queue.sync {
            guard !stopped else { return false }
            self.encoder = encoder
            self.stream = stream
            return true
        }
        guard ready else { return VTCompressionSessionInvalidate(encoder) }
        // 덱은 playing 을 받은 뒤의 첫 프레임을 키 프레임으로 기다린다
        onEvent(.playing(width: width, height: height))
        do {
            try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
            try await stream.startCapture()
        } catch {
            finish((error as? SCStreamError)?.code == .userDeclined ? .denied : .ended)
            return
        }
        if let window { watch(window) }
    }

    /// 덱이 [seq] 까지 디코더에 넣었다.
    public func ack(_ seq: Int) {
        queue.async { [self] in
            guard seq > lastAck else { return }
            outstanding = max(0, outstanding - (seq - lastAck))
            lastAck = seq
            flush()
        }
    }

    public func stop() {
        queue.async { [self] in
            guard !stopped else { return }
            stopped = true
            release()
        }
    }

    // MARK: SCStreamOutput, SCStreamDelegate (queue)

    public func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen, !stopped, Self.isComplete(sample), let image = CMSampleBufferGetImageBuffer(sample) else { return }
        if outstanding >= Self.window {
            pending = image
        } else {
            encode(image)
        }
    }

    public func stream(_ stream: SCStream, didStopWithError error: any Error) {
        queue.async { [self] in finish(.ended) }
    }

    // MARK: queue 에서만 부른다

    private func encode(_ image: CVPixelBuffer) {
        guard let encoder else { return }
        outstanding += 1
        let options: CFDictionary? = forceKey ? [kVTEncodeFrameOptionKey_ForceKeyFrame: kCFBooleanTrue] as CFDictionary : nil
        forceKey = false
        let time = CMClockGetTime(CMClockGetHostTimeClock())
        let status = VTCompressionSessionEncodeFrame(
            encoder, imageBuffer: image, presentationTimeStamp: time, duration: .invalid, frameProperties: options, infoFlagsOut: nil
        ) { [weak self] status, flags, sample in
            guard let self else { return }
            let box = UncheckedSample(sample)
            queue.async { self.encoded(status, flags, box.sample) }
        }
        if status != noErr { outstanding -= 1 }
    }

    private func encoded(_ status: OSStatus, _ flags: VTEncodeInfoFlags, _ sample: CMSampleBuffer?) {
        guard !stopped else { return }
        guard status == noErr, !flags.contains(.frameDropped), let sample, let (data, key) = Self.annexB(sample) else {
            outstanding = max(0, outstanding - 1)
            return flush()
        }
        if data.count > Self.maxFrame {
            // 덱이 받을 수 없는 크기다. 질을 낮추고 다음을 키 프레임으로 만든다.
            outstanding = max(0, outstanding - 1)
            forceKey = true
            bitRate = max(1_000_000, bitRate / 2)
            if let encoder { VTSessionSetProperty(encoder, key: kVTCompressionPropertyKey_AverageBitRate, value: bitRate as CFNumber) }
            return flush()
        }
        let seq = nextSeq
        nextSeq += 1
        onEvent(.frame(seq: seq, key: key, data: data))
    }

    private func flush() {
        guard outstanding < Self.window, let image = pending else { return }
        pending = nil
        encode(image)
    }

    /// 창이 닫히면 기록이 멈추지 않고 빈 화면만 올 수 있어, 1초마다 창이 남아 있는지 본다.
    private func watch(_ window: CGWindowID) {
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + 1, repeating: 1)
        timer.setEventHandler { [weak self] in
            let info = CGWindowListCopyWindowInfo([.optionIncludingWindow], window) as? [[String: Any]] ?? []
            if info.isEmpty { self?.finish(.ended) }
        }
        queue.async { [self] in
            guard !stopped else { return }
            watchdog = timer
            timer.resume()
        }
    }

    private func finish(_ event: Event) {
        guard !stopped else { return }
        stopped = true
        release()
        onEvent(event)
    }

    private func release() {
        pending = nil
        watchdog?.cancel()
        watchdog = nil
        if let stream {
            Task { try? await stream.stopCapture() }
        }
        stream = nil
        if let encoder { VTCompressionSessionInvalidate(encoder) }
        encoder = nil
    }

    // MARK: -

    /// 원본 비율을 지키고 긴 변이 [maxPx] 이하인 짝수 크기
    static func videoSize(points: CGSize, scale: CGFloat, maxPx: Int) -> (Int, Int) {
        let pixels = CGSize(width: points.width * max(scale, 1), height: points.height * max(scale, 1))
        let fit = min(1, CGFloat(max(2, maxPx)) / max(pixels.width, pixels.height, 1))
        func even(_ v: CGFloat) -> Int { max(2, Int((v * fit / 2).rounded()) * 2) }
        return (even(pixels.width), even(pixels.height))
    }

    /// 바뀐 화면이 들어 있는 것만 쓴다. 바뀐 것이 없으면 ScreenCaptureKit 은 그림 없이 상태만 보낸다.
    static func isComplete(_ sample: CMSampleBuffer) -> Bool {
        guard let attachments = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]],
              let raw = attachments.first?[.status] as? Int else { return false }
        return SCFrameStatus(rawValue: raw) == .complete
    }

    /// 지연이 적은 H.264. B 프레임 없이(보낸 순서가 보여 줄 순서) 만든다.
    static func makeEncoder(width: Int, height: Int, bitRate: Int) -> VTCompressionSession? {
        func create(_ spec: CFDictionary?) -> VTCompressionSession? {
            var session: VTCompressionSession?
            let status = VTCompressionSessionCreate(
                allocator: nil, width: Int32(width), height: Int32(height), codecType: kCMVideoCodecType_H264,
                encoderSpecification: spec, imageBufferAttributes: nil, compressedDataAllocator: nil,
                outputCallback: nil, refcon: nil, compressionSessionOut: &session
            )
            return status == noErr ? session : nil
        }
        let lowLatency = [kVTVideoEncoderSpecification_EnableLowLatencyRateControl: kCFBooleanTrue] as CFDictionary
        guard let session = create(lowLatency) ?? create(nil) else { return nil }
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_RealTime, value: kCFBooleanTrue)
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_ProfileLevel, value: kVTProfileLevel_H264_ConstrainedHigh_AutoLevel)
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_AllowFrameReordering, value: kCFBooleanFalse)
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_AverageBitRate, value: bitRate as CFNumber)
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_ExpectedFrameRate, value: 30 as CFNumber)
        // 연결이 이어지는 동안에는 키 프레임이 따로 필요 없다. 덱이 새로 요청하면 처음부터 다시 만든다.
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_MaxKeyFrameInterval, value: 3600 as CFNumber)
        VTCompressionSessionPrepareToEncodeFrames(session)
        return session
    }

    /// 길이를 앞에 붙인 NAL 단위(AVCC)를 시작 코드로 바꾼다. 키 프레임은 SPS, PPS 를 앞에 붙인다.
    static func annexB(_ sample: CMSampleBuffer) -> (Data, Bool)? {
        guard let block = CMSampleBufferGetDataBuffer(sample), let format = CMSampleBufferGetFormatDescription(sample) else { return nil }
        let attachments = CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[CFString: Any]]
        let key = !(attachments?.first?[kCMSampleAttachmentKey_NotSync] as? Bool ?? false)
        let start = Data([0, 0, 0, 1])
        var out = Data()

        var sets = 0
        var header: Int32 = 4
        guard CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
            format, parameterSetIndex: 0, parameterSetPointerOut: nil, parameterSetSizeOut: nil,
            parameterSetCountOut: &sets, nalUnitHeaderLengthOut: &header
        ) == noErr else { return nil }
        if key {
            for index in 0..<sets {
                var pointer: UnsafePointer<UInt8>?
                var size = 0
                guard CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                    format, parameterSetIndex: index, parameterSetPointerOut: &pointer, parameterSetSizeOut: &size,
                    parameterSetCountOut: nil, nalUnitHeaderLengthOut: nil
                ) == noErr, let pointer else { return nil }
                out += start
                out.append(pointer, count: size)
            }
        }

        let length = CMBlockBufferGetDataLength(block)
        var bytes = Data(count: length)
        let copied = bytes.withUnsafeMutableBytes { CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: length, destination: $0.baseAddress!) }
        guard copied == noErr else { return nil }
        let width = Int(header)
        var offset = 0
        while offset + width <= bytes.count {
            let size = bytes[offset..<offset + width].reduce(0) { $0 << 8 | Int($1) }
            offset += width
            guard size > 0, offset + size <= bytes.count else { return nil }
            out += start
            out += bytes[offset..<offset + size]
            offset += size
        }
        return (out, key)
    }
}

/// 인코더 콜백의 CMSampleBuffer 를 queue 로 넘긴다. 넘긴 뒤에는 그쪽만 쓴다.
private struct UncheckedSample: @unchecked Sendable {
    let sample: CMSampleBuffer?
    init(_ sample: CMSampleBuffer?) { self.sample = sample }
}
