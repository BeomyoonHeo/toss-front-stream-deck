import Foundation

/// 시스템 위젯의 칸 하나 (규격의 `stats` 항목)
public struct Stat: Codable, Equatable, Sendable {
    /// handler 가 정하는 이름. 덱은 그리지 않는다.
    public var id: String
    public var label: String
    /// 앞의 숫자를 크게, 뒤의 단위를 작게 그린다. 예: `"2,300rpm"`
    public var value: String
    /// 0...1. nil 이면 막대가 없다.
    public var level: Double?

    public init(id: String, label: String, value: String, level: Double? = nil) {
        self.id = id
        self.label = label
        self.value = value
        self.level = level
    }

    /// 크기가 w×h 인 시스템 위젯에 보이는 칸의 열과 줄 (규격의 표).
    /// 너비 1 이면 키 한 칸 높이에 둘씩 위아래로, 너비 2 이상이면 키 한 칸 높이에 한 줄로 ⌊w×5÷3⌋ 개다.
    public static func grid(w: Int, h: Int) -> (columns: Int, rows: Int) {
        w <= 1 ? (1, 2 * h) : (w * 5 / 3, h)
    }
}

/// 이 Mac 에서 읽은 상태. nil 은 이 Mac 에서 읽을 수 없다는 뜻이다.
public struct SystemReadings: Equatable, Sendable {
    /// 0...1
    public var cpu: Double?
    public var memory: Double?
    public var gpu: Double?
    /// 칩 온도 (°C)
    public var temperature: Double?
    /// 1초 동안 화면이 바뀐 횟수와 그 화면의 주사율
    public var fps: Double?
    public var refreshRate: Double?
    /// 가장 빠른 팬과 그 팬의 최대 회전수 (rpm)
    public var fan: Double?
    public var fanMax: Double?
    /// 시스템 전력 (W)
    public var power: Double?
    /// 초당 바이트
    public var download: Double?
    public var upload: Double?
    /// 시동 디스크에서 쓴 비율 (0...1)
    public var disk: Double?
    /// 배터리 잔량 (0...1)
    public var battery: Double?

    public init() {}

    /// 칸이 [tiles] 개인 위젯에 프레임 칸이 들어가는가. 프레임 앞의 값(CPU·메모리·GPU·온도)은 읽은 것만 자리를 차지한다.
    public func framesFit(in tiles: Int) -> Bool {
        [cpu, memory, gpu, temperature].compactMap { $0 }.count < tiles
    }

    /// 규격의 `stats` 항목. 규격의 순서로, 읽은 값만 넣는다.
    public var stats: [Stat] {
        var items: [Stat] = []
        if let cpu { items.append(Stat(id: "cpu", label: "CPU", value: percent(cpu), level: bar(cpu))) }
        if let memory { items.append(Stat(id: "memory", label: "메모리", value: percent(memory), level: bar(memory))) }
        if let gpu { items.append(Stat(id: "gpu", label: "GPU", value: percent(gpu), level: bar(gpu))) }
        if let temperature { items.append(Stat(id: "temperature", label: "온도", value: "\(Int(temperature.rounded()))°C", level: bar(temperature / 100))) }
        if let fps {
            let level = refreshRate.flatMap { $0 > 0 ? bar(fps / $0) : nil }
            items.append(Stat(id: "fps", label: "프레임", value: "\(Int(fps.rounded()))fps", level: level))
        }
        if let fan {
            let level = fanMax.flatMap { $0 > 0 ? bar(fan / $0) : nil }
            items.append(Stat(id: "fan", label: "팬", value: Int(fan.rounded()).formatted(.number.locale(Locale(identifier: "en_US"))) + "rpm", level: level))
        }
        if let power { items.append(Stat(id: "power", label: "전력", value: "\(Int(power.rounded()))W")) }
        if let download { items.append(Stat(id: "download", label: "받기", value: Self.rate(download))) }
        if let upload { items.append(Stat(id: "upload", label: "보내기", value: Self.rate(upload))) }
        if let disk { items.append(Stat(id: "disk", label: "디스크", value: percent(disk), level: bar(disk))) }
        if let battery { items.append(Stat(id: "battery", label: "배터리", value: percent(battery), level: bar(battery))) }
        return items
    }

    /// 초당 바이트를 B/s, KB/s, MB/s, GB/s 로 쓴다 (1KB 는 1000바이트). 10 보다 작으면 소수 한 자리를 쓴다.
    /// 예: `"80KB/s"`, `"1.2MB/s"`
    static func rate(_ bytesPerSecond: Double) -> String {
        var v = max(0, bytesPerSecond)
        if v.rounded() < 1000 { return "\(Int(v.rounded()))B/s" }
        for unit in ["KB/s", "MB/s", "GB/s"] {
            v /= 1000
            if v < 9.95 { return String(format: "%.1f", v) + unit }
            if v.rounded() < 1000 || unit == "GB/s" { return "\(Int(v.rounded()))" + unit }
        }
        return ""
    }
}

private func percent(_ fraction: Double) -> String {
    "\(Int((min(1, max(0, fraction)) * 100).rounded()))%"
}

/// 막대 길이. 값이 조금씩 흔들려도 같은 목록이 되게 0.01 단위로 자른다.
private func bar(_ fraction: Double) -> Double {
    (min(1, max(0, fraction)) * 100).rounded() / 100
}
