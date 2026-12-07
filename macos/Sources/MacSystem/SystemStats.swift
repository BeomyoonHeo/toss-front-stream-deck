import AppKit
import CoreMedia
import Darwin
import Deck
import Foundation
import IOKit
import IOKit.ps
@preconcurrency import ScreenCaptureKit

/// 시스템 위젯에 보낼 Mac 상태를 읽는다. 관리자 권한 없이 읽을 수 있는 것만 읽고, 이 Mac 에 없는 것은 nil 로 둔다.
/// 센서와 연결은 처음에 한 번 찾아 두고 다시 쓴다. 1초에 한 번쯤 [read] 를 부른다.
public actor SystemMonitor {
    private var load: Load
    private var network: NetworkCounter
    private let gpu: io_service_t
    private let temperature = Temperature()
    private let smc = SMC()
    /// 비싼 값은 가끔만 읽는다. 온도 센서를 모두 읽으면 시스템 CPU 를 5ms 쯤, 디스크는 8ms 쯤 쓴다 (M5 Pro 에서 잰 값).
    private var lastTemperature: (value: Double?, at: ContinuousClock.Instant)?
    private var lastDisk: (value: Double?, at: ContinuousClock.Instant)?

    public init() {
        // 사용률과 속도는 지난번과의 차이라 기준을 미리 잡아 둔다
        var load = Load()
        _ = load.cpu()
        var network = NetworkCounter()
        _ = network.rates()
        self.load = load
        self.network = network
        gpu = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("IOAccelerator"))
    }

    deinit {
        if gpu != 0 { IOObjectRelease(gpu) }
    }

    public func read() -> SystemReadings {
        var r = SystemReadings()
        r.cpu = load.cpu()
        r.memory = Load.memory()
        r.gpu = gpuUtilization()
        r.temperature = Self.every(.seconds(5), &lastTemperature) { temperature.read() }
        if let fan = smc?.fastestFan() { (r.fan, r.fanMax) = fan }
        r.power = smc?.power()
        if let rates = network.rates() { (r.download, r.upload) = rates }
        r.disk = Self.every(.seconds(60), &lastDisk) { Self.disk() }
        r.battery = Self.battery()
        return r
    }

    /// [last] 가 [interval] 보다 오래됐을 때만 다시 읽는다.
    private static func every(_ interval: Duration, _ last: inout (value: Double?, at: ContinuousClock.Instant)?, _ read: () -> Double?) -> Double? {
        if let last, .now - last.at < interval { return last.value }
        let value = read()
        last = (value, .now)
        return value
    }

    /// IOAccelerator 의 PerformanceStatistics 에 있는 사용률
    private func gpuUtilization() -> Double? {
        guard gpu != 0,
              let stats = IORegistryEntryCreateCFProperty(gpu, "PerformanceStatistics" as CFString, kCFAllocatorDefault, 0)?.takeRetainedValue() as? [String: Any],
              let percent = stats["Device Utilization %"] as? Int
        else { return nil }
        return Double(percent) / 100
    }

    /// 시동 디스크에서 쓴 비율. 지울 수 있는 공간은 빈 것으로 본다 (Finder 와 같다).
    private static func disk() -> Double? {
        guard let v = try? URL(fileURLWithPath: "/").resourceValues(forKeys: [.volumeTotalCapacityKey, .volumeAvailableCapacityForImportantUsageKey]),
              let total = v.volumeTotalCapacity, total > 0, let free = v.volumeAvailableCapacityForImportantUsage
        else { return nil }
        return 1 - Double(free) / Double(total)
    }

    /// 내장 배터리 잔량. 배터리가 없으면 nil
    private static func battery() -> Double? {
        guard let info = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
              let sources = IOPSCopyPowerSourcesList(info)?.takeRetainedValue() as? [CFTypeRef]
        else { return nil }
        for source in sources {
            guard let d = IOPSGetPowerSourceDescription(info, source)?.takeUnretainedValue() as? [String: Any],
                  d[kIOPSTypeKey] as? String == kIOPSInternalBatteryType,
                  let now = d[kIOPSCurrentCapacityKey] as? Int, let max = d[kIOPSMaxCapacityKey] as? Int, max > 0
            else { continue }
            return Double(now) / Double(max)
        }
        return nil
    }
}

// MARK: - 온도

// IOHIDEventSystemClient 는 비공개 API 다. 공개 API 로는 Apple 칩의 온도를 읽을 수 없다.
@_silgen_name("IOHIDEventSystemClientCreate")
private func IOHIDEventSystemClientCreate(_ allocator: CFAllocator?) -> CFTypeRef?
@_silgen_name("IOHIDEventSystemClientSetMatching")
private func IOHIDEventSystemClientSetMatching(_ client: CFTypeRef, _ matching: CFDictionary) -> Int32
@_silgen_name("IOHIDEventSystemClientCopyServices")
private func IOHIDEventSystemClientCopyServices(_ client: CFTypeRef) -> CFArray?
@_silgen_name("IOHIDServiceClientCopyProperty")
private func IOHIDServiceClientCopyProperty(_ service: CFTypeRef, _ key: CFString) -> CFTypeRef?
@_silgen_name("IOHIDServiceClientCopyEvent")
private func IOHIDServiceClientCopyEvent(_ service: CFTypeRef, _ type: Int64, _ options: Int32, _ timestamp: Int64) -> CFTypeRef?
@_silgen_name("IOHIDEventGetFloatValue")
private func IOHIDEventGetFloatValue(_ event: CFTypeRef, _ field: Int32) -> Double

/// 칩 온도. 다이 온도 센서(이름에 tdie)의 가장 높은 값이고, 그런 센서가 없으면 PMU 센서의 가장 높은 값이다.
private struct Temperature {
    /// kIOHIDEventTypeTemperature
    private static let event: Int64 = 15
    private let client: CFTypeRef?
    private let sensors: [CFTypeRef]

    init() {
        client = IOHIDEventSystemClientCreate(kCFAllocatorDefault)
        guard let client else {
            sensors = []
            return
        }
        _ = IOHIDEventSystemClientSetMatching(client, ["PrimaryUsagePage": 0xff00, "PrimaryUsage": 5] as CFDictionary)
        let all = (IOHIDEventSystemClientCopyServices(client) as? [CFTypeRef] ?? []).map {
            (service: $0, name: IOHIDServiceClientCopyProperty($0, "Product" as CFString) as? String ?? "")
        }
        let die = all.filter { $0.name.contains("tdie") }
        sensors = (die.isEmpty ? all.filter { $0.name.hasPrefix("PMU") } : die).map(\.service)
    }

    func read() -> Double? {
        sensors.compactMap { sensor -> Double? in
            guard let event = IOHIDServiceClientCopyEvent(sensor, Self.event, 0, 0) else { return nil }
            let value = IOHIDEventGetFloatValue(event, Int32(Self.event << 16))
            // 읽지 못한 센서는 0 이나 터무니없는 값을 낸다
            return value > 0 && value < 150 ? value : nil
        }.max()
    }
}

// MARK: - 팬과 전력

/// AppleSMC 와 주고받는 구조체 (SMCKeyData_t, 80바이트). C 와 같은 배치가 되도록 빈 바이트를 직접 넣는다.
struct SMCParam {
    struct Version { var major: UInt8 = 0, minor: UInt8 = 0, build: UInt8 = 0, reserved: UInt8 = 0, release: UInt16 = 0 }
    struct Limit { var version: UInt16 = 0, length: UInt16 = 0, cpu: UInt32 = 0, gpu: UInt32 = 0, memory: UInt32 = 0 }
    /// attributes 뒤의 3바이트가 없으면 Swift 는 다음 필드를 C 와 다른 자리에 놓아 모든 읽기가 실패한다
    struct KeyInfo { var size: UInt32 = 0, type: UInt32 = 0, attributes: UInt8 = 0, pad: (UInt8, UInt8, UInt8) = (0, 0, 0) }

    var key: UInt32 = 0
    var version = Version()
    var limit = Limit()
    var info = KeyInfo()
    var result: UInt8 = 0
    var status: UInt8 = 0
    var command: UInt8 = 0
    var data32: UInt32 = 0
    var bytes: (UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8,
                UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8, UInt8) =
        (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
}

/// AppleSMC 의 팬 회전수와 시스템 전력. 열지 못하면 nil 이다. 팬이 없는 Mac 은 팬 값이 없다.
private final class SMC {
    private var connection: io_connect_t = 0
    /// 키마다 크기와 형식. 한 번 물어 두면 읽을 때마다 묻지 않는다.
    private var infos: [UInt32: SMCParam.KeyInfo] = [:]
    /// 팬마다 최대 회전수
    private var fanMax: [Double] = []

    init?() {
        let service = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("AppleSMC"))
        guard service != 0 else { return nil }
        defer { IOObjectRelease(service) }
        guard IOServiceOpen(service, mach_task_self_, 0, &connection) == kIOReturnSuccess else { return nil }
        let fans = read("FNum").flatMap { $0.type == "ui8 " ? $0.bytes.first : nil } ?? 0
        fanMax = (0..<Int(fans)).map { float("F\($0)Mx") ?? 0 }
    }

    deinit {
        if connection != 0 { IOServiceClose(connection) }
    }

    /// 가장 빠른 팬의 회전수와 그 팬의 최대 회전수
    func fastestFan() -> (rpm: Double, max: Double)? {
        fanMax.indices.compactMap { i in float("F\(i)Ac").map { (rpm: $0, max: fanMax[i]) } }.max { $0.rpm < $1.rpm }
    }

    /// 시스템 전체가 쓰는 전력 (W)
    func power() -> Double? { float("PSTR") }

    private func float(_ key: String) -> Double? {
        guard let (type, b) = read(key), type == "flt ", b.count == 4 else { return nil }
        let value = Double(Float(bitPattern: UInt32(b[0]) | UInt32(b[1]) << 8 | UInt32(b[2]) << 16 | UInt32(b[3]) << 24))
        return value.isFinite && value >= 0 ? value : nil
    }

    private func read(_ key: String) -> (type: String, bytes: [UInt8])? {
        let code = key.utf8.reduce(UInt32(0)) { $0 << 8 | UInt32($1) }
        var input = SMCParam()
        input.key = code
        var output = SMCParam()
        let size = MemoryLayout<SMCParam>.stride
        var outputSize = size
        let info: SMCParam.KeyInfo
        if let known = infos[code] {
            info = known
        } else {
            input.command = 9 // 키 정보
            guard IOConnectCallStructMethod(connection, 2, &input, size, &output, &outputSize) == kIOReturnSuccess, output.result == 0 else { return nil }
            info = output.info
            infos[code] = info
        }
        input.info.size = info.size
        input.command = 5 // 읽기
        outputSize = size
        guard IOConnectCallStructMethod(connection, 2, &input, size, &output, &outputSize) == kIOReturnSuccess, output.result == 0 else { return nil }
        let bytes = withUnsafeBytes(of: output.bytes) { Array($0.prefix(Int(info.size))) }
        let type = String(bytes: [24, 16, 8, 0].map { UInt8((info.type >> $0) & 0xff) }, encoding: .ascii) ?? ""
        return (type, bytes)
    }
}

// MARK: - 네트워크

/// 켜져 있고 루프백이 아닌 인터페이스로 받고 보낸 바이트를 모두 더한다.
private struct NetworkCounter {
    private var previous: [String: (received: UInt32, sent: UInt32)] = [:]
    private var at: ContinuousClock.Instant?

    /// 지난번 호출 뒤의 초당 바이트. 처음 부르면 기준만 잡고 nil 이다.
    mutating func rates() -> (download: Double, upload: Double)? {
        var list: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&list) == 0, let first = list else { return nil }
        defer { freeifaddrs(list) }
        var counts: [String: (received: UInt32, sent: UInt32)] = [:]
        for entry in sequence(first: first, next: { $0.pointee.ifa_next }) {
            let flags = Int32(entry.pointee.ifa_flags)
            guard let address = entry.pointee.ifa_addr, address.pointee.sa_family == UInt8(AF_LINK),
                  flags & IFF_UP != 0, flags & IFF_LOOPBACK == 0,
                  let data = entry.pointee.ifa_data?.assumingMemoryBound(to: if_data.self)
            else { continue }
            counts[String(cString: entry.pointee.ifa_name)] = (data.pointee.ifi_ibytes, data.pointee.ifi_obytes)
        }
        let now = ContinuousClock.now
        defer {
            previous = counts
            at = now
        }
        guard let at else { return nil }
        let seconds = (now - at) / .seconds(1)
        guard seconds > 0 else { return nil }
        var received = 0.0
        var sent = 0.0
        for (name, count) in counts {
            guard let before = previous[name] else { continue }
            // 32비트 값이라 4GiB 마다 0 으로 돌아간다. 1초 사이에 두 번 돌지는 않는다.
            received += Double(count.received &- before.received)
            sent += Double(count.sent &- before.sent)
        }
        return (received / seconds, sent / seconds)
    }
}

// MARK: - 프레임

/**
 * 주 화면이 실제로 바뀐 횟수를 센다. 아주 작게(가로 64px) 기록하고, 바뀐 화면이 든 프레임만 센다.
 * 화면 기록 권한이 있을 때만 쓴다. 권한을 묻는 창은 띄우지 않는다. 한 번 쓰고 버린다.
 */
public final class FrameCounter: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    // 아래는 모두 queue 에서만 만진다
    private let queue = DispatchQueue(label: "dev.tfdeck.frames")
    private var stream: SCStream?
    private var count = 0
    private var since: ContinuousClock.Instant?
    private var refreshRate = 60.0
    private var stopped = false

    /// 화면 기록 권한이 있는지. 묻는 창은 띄우지 않는다.
    /// 시스템 설정에서 허용한 뒤에도 프로세스를 다시 띄울 때까지 false 일 수 있다 (ScreenSources.list 참고).
    public static var allowed: Bool { CGPreflightScreenCaptureAccess() }

    /// 세기 시작한다. 기록하지 못하면 세지 않고, [take] 가 nil 이다.
    public func start() async {
        guard let content = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true),
              let display = content.displays.first(where: { $0.displayID == CGMainDisplayID() }) ?? content.displays.first
        else { return }
        let rate = await MainActor.run {
            NSScreen.screens.first { $0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID == display.displayID }?
                .maximumFramesPerSecond ?? 60
        }
        let config = SCStreamConfiguration()
        config.width = 64
        config.height = max(2, 64 * display.height / max(display.width, 1))
        // 120Hz 화면에서도 바뀐 프레임을 빠짐없이 받는다
        config.minimumFrameInterval = CMTime(value: 1, timescale: CMTimeScale(max(rate, 60)))
        config.showsCursor = false
        config.queueDepth = 3
        let stream = SCStream(filter: SCContentFilter(display: display, excludingWindows: []), configuration: config, delegate: self)
        let ready: Bool = queue.sync {
            guard !stopped else { return false }
            self.stream = stream
            refreshRate = Double(max(rate, 1))
            return true
        }
        guard ready else { return }
        do {
            try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
            try await stream.startCapture()
        } catch {
            queue.sync { self.stream = nil }
            return
        }
        let counting: Bool = queue.sync {
            guard !stopped else { return false }
            count = 0
            since = .now
            return true
        }
        // 시작하는 사이에 멈췄다
        if !counting { try? await stream.stopCapture() }
    }

    /// 지난번 뒤로 초당 바뀐 횟수와 화면 주사율. 세고 있지 않거나 잰 시간이 짧으면 nil 이다.
    public func take() -> (fps: Double, refreshRate: Double)? {
        queue.sync {
            guard stream != nil, let since else { return nil }
            let now = ContinuousClock.now
            let seconds = (now - since) / .seconds(1)
            guard seconds >= 0.5 else { return nil }
            defer {
                count = 0
                self.since = now
            }
            return (Double(count) / seconds, refreshRate)
        }
    }

    public func stop() {
        queue.async { [self] in
            stopped = true
            if let stream { Task { try? await stream.stopCapture() } }
            stream = nil
        }
    }

    // MARK: SCStreamOutput, SCStreamDelegate (queue)

    public func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        if type == .screen, ScreenMirror.isComplete(sample) { count += 1 }
    }

    public func stream(_ stream: SCStream, didStopWithError error: any Error) {
        queue.async { [self] in self.stream = nil }
    }
}
