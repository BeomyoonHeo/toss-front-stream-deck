import Foundation
import Testing
@testable import Deck

@Test("시스템 위젯의 칸 수는 규격의 표와 같다", arguments: [
    (1, 1, 1, 2), (1, 3, 1, 6), (2, 1, 3, 1), (3, 1, 5, 1), (3, 2, 5, 2), (4, 1, 6, 1), (5, 1, 8, 1), (6, 3, 10, 3),
])
func statGrid(_ w: Int, _ h: Int, _ columns: Int, _ rows: Int) {
    let grid = Stat.grid(w: w, h: h)
    #expect(grid.columns == columns && grid.rows == rows, "\(w)×\(h)")
}

@Test("읽은 값을 규격의 순서와 모양으로 쓴다")
func statsFromReadings() {
    var r = SystemReadings()
    r.cpu = 0.123
    r.memory = 0.41
    r.gpu = 0.03
    r.temperature = 51.2
    r.fps = 118.6
    r.refreshRate = 120
    r.fan = 2316.4
    r.fanMax = 7826
    r.power = 6.4
    r.download = 1_234_567
    r.upload = 80_000
    r.disk = 0.054
    r.battery = 0.8
    #expect(r.stats == [
        Stat(id: "cpu", label: "CPU", value: "12%", level: 0.12),
        Stat(id: "memory", label: "메모리", value: "41%", level: 0.41),
        Stat(id: "gpu", label: "GPU", value: "3%", level: 0.03),
        Stat(id: "temperature", label: "온도", value: "51°C", level: 0.51),
        Stat(id: "fps", label: "프레임", value: "119fps", level: 0.99),
        Stat(id: "fan", label: "팬", value: "2,316rpm", level: 0.3),
        Stat(id: "power", label: "전력", value: "6W"),
        Stat(id: "download", label: "받기", value: "1.2MB/s"),
        Stat(id: "upload", label: "보내기", value: "80KB/s"),
        Stat(id: "disk", label: "디스크", value: "5%", level: 0.05),
        Stat(id: "battery", label: "배터리", value: "80%", level: 0.8),
    ])
}

@Test("읽을 수 없는 값은 넣지 않고, 막대의 기준을 모르면 막대를 빼며, 넘치는 값은 막대 끝에서 멈춘다")
func statsOnlyWhatWasRead() {
    var r = SystemReadings()
    #expect(r.stats.isEmpty)
    r.memory = 0.5
    r.fps = 30
    r.fan = 9000
    r.fanMax = 0
    r.temperature = 130
    #expect(r.stats == [
        Stat(id: "memory", label: "메모리", value: "50%", level: 0.5),
        Stat(id: "temperature", label: "온도", value: "130°C", level: 1),
        Stat(id: "fps", label: "프레임", value: "30fps"),
        Stat(id: "fan", label: "팬", value: "9,000rpm"),
    ])
}

@Test("속도는 10 보다 작으면 소수 한 자리, 1000 이 되면 다음 단위로 쓴다", arguments: [
    (0.0, "0B/s"), (999.4, "999B/s"), (999.6, "1.0KB/s"), (9_940, "9.9KB/s"), (9_960, "10KB/s"), (80_000, "80KB/s"),
    (999_400, "999KB/s"), (999_600, "1.0MB/s"), (1_234_567, "1.2MB/s"), (12_345_678, "12MB/s"), (2_500_000_000, "2.5GB/s"),
])
func rates(_ bytes: Double, _ text: String) {
    #expect(SystemReadings.rate(bytes) == text)
}

@Test("프레임 칸은 앞의 읽은 값 뒤에 자리가 남을 때만 보인다")
func framesFit() {
    var r = SystemReadings()
    r.cpu = 0.1
    r.memory = 0.4
    r.gpu = 0.2
    r.temperature = 50
    #expect(!r.framesFit(in: 3))
    #expect(!r.framesFit(in: 4))
    #expect(r.framesFit(in: 5))
    r.gpu = nil
    r.temperature = nil
    #expect(r.framesFit(in: 3))
}
