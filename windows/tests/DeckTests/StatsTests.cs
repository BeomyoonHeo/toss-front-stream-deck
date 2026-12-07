using TFDeck.Deck;
using Xunit;

namespace TFDeck.Tests;

/// <summary>macos/Tests/DeckTests/StatsTests.swift 와 같은 경우. 프레임 칸 자리(framesFit)는 Windows 가 프레임을 세지 않아 옮기지 않았다.</summary>
public class StatsTests
{
    [Theory(DisplayName = "시스템 위젯의 칸 수는 규격의 표와 같다")]
    [InlineData(1, 1, 1, 2)]
    [InlineData(1, 3, 1, 6)]
    [InlineData(2, 1, 3, 1)]
    [InlineData(3, 1, 5, 1)]
    [InlineData(3, 2, 5, 2)]
    [InlineData(4, 1, 6, 1)]
    [InlineData(5, 1, 8, 1)]
    [InlineData(6, 3, 10, 3)]
    public void Grid(int w, int h, int columns, int rows)
    {
        Assert.Equal((columns, rows), Stat.Grid(w, h));
    }

    [Fact(DisplayName = "읽은 값을 규격의 순서와 모양으로 쓴다")]
    public void StatsFromReadings()
    {
        var r = new SystemReadings
        {
            Cpu = 0.123,
            Memory = 0.41,
            Gpu = 0.03,
            Temperature = 51.2,
            Fps = 118.6,
            RefreshRate = 120,
            Fan = 2316.4,
            FanMax = 7826,
            Power = 6.4,
            Download = 1_234_567,
            Upload = 80_000,
            Disk = 0.054,
            Battery = 0.8,
        };
        Assert.Equal(new[]
        {
            new Stat("cpu", "CPU", "12%", 0.12),
            new Stat("memory", "메모리", "41%", 0.41),
            new Stat("gpu", "GPU", "3%", 0.03),
            new Stat("temperature", "온도", "51°C", 0.51),
            new Stat("fps", "프레임", "119fps", 0.99),
            new Stat("fan", "팬", "2,316rpm", 0.3),
            new Stat("power", "전력", "6W"),
            new Stat("download", "받기", "1.2MB/s"),
            new Stat("upload", "보내기", "80KB/s"),
            new Stat("disk", "디스크", "5%", 0.05),
            new Stat("battery", "배터리", "80%", 0.8),
        }, r.Stats());
    }

    [Fact(DisplayName = "읽을 수 없는 값은 넣지 않고, 막대의 기준을 모르면 막대를 빼며, 넘치는 값은 막대 끝에서 멈춘다")]
    public void OnlyWhatWasRead()
    {
        Assert.Empty(new SystemReadings().Stats());
        var r = new SystemReadings { Memory = 0.5, Fps = 30, Fan = 9000, FanMax = 0, Temperature = 130 };
        Assert.Equal(new[]
        {
            new Stat("memory", "메모리", "50%", 0.5),
            new Stat("temperature", "온도", "130°C", 1),
            new Stat("fps", "프레임", "30fps"),
            new Stat("fan", "팬", "9,000rpm"),
        }, r.Stats());
    }

    [Theory(DisplayName = "속도는 10 보다 작으면 소수 한 자리, 1000 이 되면 다음 단위로 쓴다")]
    [InlineData(0.0, "0B/s")]
    [InlineData(999.4, "999B/s")]
    [InlineData(999.6, "1.0KB/s")]
    [InlineData(9_940, "9.9KB/s")]
    [InlineData(9_960, "10KB/s")]
    [InlineData(80_000, "80KB/s")]
    [InlineData(999_400, "999KB/s")]
    [InlineData(999_600, "1.0MB/s")]
    [InlineData(1_234_567, "1.2MB/s")]
    [InlineData(12_345_678, "12MB/s")]
    [InlineData(2_500_000_000, "2.5GB/s")]
    public void Rates(double bytes, string text)
    {
        Assert.Equal(text, SystemReadings.Rate(bytes));
    }
}
