using System.Globalization;

namespace TFDeck.Deck;

/// <summary>시스템 위젯의 칸 하나 (규격의 <c>stats</c> 항목)</summary>
/// <param name="Id">handler 가 정하는 이름. 덱은 그리지 않는다.</param>
/// <param name="Value">앞의 숫자를 크게, 뒤의 단위를 작게 그린다. 예: <c>"2,300rpm"</c></param>
/// <param name="Level">0…1. null 이면 막대가 없다.</param>
public sealed record Stat(string Id, string Label, string Value, double? Level = null)
{
    /// <summary>
    /// 크기가 w×h 인 시스템 위젯에 보이는 칸의 열과 줄 (규격의 표).
    /// 너비 1 이면 키 한 칸 높이에 둘씩 위아래로, 너비 2 이상이면 키 한 칸 높이에 한 줄로 ⌊w×5÷3⌋ 개다.
    /// </summary>
    public static (int Columns, int Rows) Grid(int w, int h) => w <= 1 ? (1, 2 * h) : (w * 5 / 3, h);
}

/// <summary>이 PC 에서 읽은 상태. null 은 이 PC 에서 읽을 수 없다는 뜻이다.</summary>
public sealed record SystemReadings
{
    /// <summary>0…1</summary>
    public double? Cpu { get; init; }
    public double? Memory { get; init; }
    public double? Gpu { get; init; }
    /// <summary>칩 온도 (°C)</summary>
    public double? Temperature { get; init; }
    /// <summary>1초 동안 화면이 바뀐 횟수와 그 화면의 주사율</summary>
    public double? Fps { get; init; }
    public double? RefreshRate { get; init; }
    /// <summary>가장 빠른 팬과 그 팬의 최대 회전수 (rpm)</summary>
    public double? Fan { get; init; }
    public double? FanMax { get; init; }
    /// <summary>시스템 전력 (W)</summary>
    public double? Power { get; init; }
    /// <summary>초당 바이트</summary>
    public double? Download { get; init; }
    public double? Upload { get; init; }
    /// <summary>시스템 드라이브에서 쓴 비율 (0…1)</summary>
    public double? Disk { get; init; }
    /// <summary>배터리 잔량 (0…1)</summary>
    public double? Battery { get; init; }

    /// <summary>규격의 <c>stats</c> 항목. 규격의 순서로, 읽은 값만 넣는다.</summary>
    public ValueList<Stat> Stats()
    {
        var items = new List<Stat>();
        if (Cpu is { } cpu) items.Add(new Stat("cpu", "CPU", Percent(cpu), Bar(cpu)));
        if (Memory is { } memory) items.Add(new Stat("memory", "메모리", Percent(memory), Bar(memory)));
        if (Gpu is { } gpu) items.Add(new Stat("gpu", "GPU", Percent(gpu), Bar(gpu)));
        if (Temperature is { } temperature) items.Add(new Stat("temperature", "온도", $"{Round(temperature)}°C", Bar(temperature / 100)));
        if (Fps is { } fps) items.Add(new Stat("fps", "프레임", $"{Round(fps)}fps", RefreshRate is > 0 and var rate ? Bar(fps / rate) : null));
        if (Fan is { } fan)
        {
            var text = Round(fan).ToString("#,0", CultureInfo.InvariantCulture) + "rpm";
            items.Add(new Stat("fan", "팬", text, FanMax is > 0 and var max ? Bar(fan / max) : null));
        }
        if (Power is { } power) items.Add(new Stat("power", "전력", $"{Round(power)}W"));
        if (Download is { } download) items.Add(new Stat("download", "받기", Rate(download)));
        if (Upload is { } upload) items.Add(new Stat("upload", "보내기", Rate(upload)));
        if (Disk is { } disk) items.Add(new Stat("disk", "디스크", Percent(disk), Bar(disk)));
        if (Battery is { } battery) items.Add(new Stat("battery", "배터리", Percent(battery), Bar(battery)));
        return items.ToValueList();
    }

    /// <summary>
    /// 초당 바이트를 B/s, KB/s, MB/s, GB/s 로 쓴다 (1KB 는 1000바이트). 10 보다 작으면 소수 한 자리를 쓴다.
    /// 예: <c>"80KB/s"</c>, <c>"1.2MB/s"</c>
    /// </summary>
    public static string Rate(double bytesPerSecond)
    {
        var v = Math.Max(0, bytesPerSecond);
        if (Math.Round(v, MidpointRounding.AwayFromZero) < 1000) return $"{Round(v)}B/s";
        foreach (var unit in new[] { "KB/s", "MB/s", "GB/s" })
        {
            v /= 1000;
            if (v < 9.95) return v.ToString("0.0", CultureInfo.InvariantCulture) + unit;
            if (Math.Round(v, MidpointRounding.AwayFromZero) < 1000 || unit == "GB/s") return $"{Round(v)}{unit}";
        }
        return "";
    }

    private static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    private static string Percent(double fraction) => $"{Round(Math.Clamp(fraction, 0, 1) * 100)}%";

    /// <summary>막대 길이. 값이 조금씩 흔들려도 같은 목록이 되게 0.01 단위로 자른다.</summary>
    private static double Bar(double fraction) => Math.Round(Math.Clamp(fraction, 0, 1) * 100, MidpointRounding.AwayFromZero) / 100;
}
