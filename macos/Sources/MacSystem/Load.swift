import Darwin
import Foundation

/// CPU 와 메모리 사용률
public struct Load: Sendable {
    private var previous: [UInt32]?

    public init() {}

    /// 지난번 호출 뒤의 CPU 사용률(0...1). 처음 부르면 기준만 잡고 nil 이다.
    public mutating func cpu() -> Double? {
        var info = host_cpu_load_info()
        var count = mach_msg_type_number_t(MemoryLayout<host_cpu_load_info>.size / MemoryLayout<integer_t>.size)
        let result = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { host_statistics(mach_host_self(), HOST_CPU_LOAD_INFO, $0, &count) }
        }
        guard result == KERN_SUCCESS else { return nil }
        // CPU_STATE_USER, SYSTEM, IDLE, NICE 순서
        let ticks = [info.cpu_ticks.0, info.cpu_ticks.1, info.cpu_ticks.2, info.cpu_ticks.3]
        defer { previous = ticks }
        guard let previous else { return nil }
        let spent = zip(ticks, previous).map { Double($0 &- $1) }
        let total = spent.reduce(0, +)
        guard total > 0 else { return nil }
        return (total - spent[2]) / total
    }

    /// 활성 상태 보기의 "사용된 메모리"(앱 메모리 + 와이어드 + 압축)를 전체 메모리로 나눈 값
    public static func memory() -> Double? {
        var stats = vm_statistics64()
        var count = mach_msg_type_number_t(MemoryLayout<vm_statistics64>.size / MemoryLayout<integer_t>.size)
        let result = withUnsafeMutablePointer(to: &stats) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { host_statistics64(mach_host_self(), HOST_VM_INFO64, $0, &count) }
        }
        guard result == KERN_SUCCESS else { return nil }
        let pages = Double(stats.internal_page_count) - Double(stats.purgeable_count) + Double(stats.wire_count) + Double(stats.compressor_page_count)
        let used = pages * Double(getpagesize())
        return min(1, max(0, used / Double(ProcessInfo.processInfo.physicalMemory)))
    }
}
