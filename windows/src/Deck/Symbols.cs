namespace TFDeck.Deck;

/// <summary>
/// 기호 아이콘의 모양. 24×24 칸의 SVG 경로이고, 에이전트가 덱에 보낼 PNG 를 그릴 때와
/// 설정 앱이 덱 그림을 그릴 때 같은 것을 쓴다. 이름은 Mac 의 SF Symbols 이름을 그대로 쓴다.
/// 경로는 Material Design 아이콘(Apache 2.0)을 바탕으로 했다.
/// </summary>
public static class Symbols
{
    private const string Speaker = "M3 9v6h4l5 5V4L7 9H3z";

    private static readonly Dictionary<string, string> Paths = new()
    {
        ["speaker.wave.2.fill"] = Speaker + "M16.5 12c0-1.77-1.02-3.29-2.5-4.03v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z",
        ["speaker.plus.fill"] = Speaker + "M14 11h3V8h2v3h3v2h-3v3h-2v-3h-3z",
        ["speaker.minus.fill"] = Speaker + "M14 11h8v2h-8z",
        ["mic.fill"] = "M12 14c1.66 0 2.99-1.34 2.99-3L15 5c0-1.66-1.34-3-3-3S9 3.34 9 5v6c0 1.66 1.34 3 3 3zm5.3-3c0 3-2.54 5.1-5.3 5.1S6.7 14 6.7 11H5c0 3.41 2.72 6.23 6 6.72V21h2v-3.28c3.28-.48 6-3.3 6-6.72h-1.7z",
        // 램 막대: 몸통에 칩 셋(구멍)과 아래 접점
        ["memorychip"] = "M2 6h20v9H2zM5 8v4h3V8zm5.5 0v4h3V8zM16 8v4h3V8zM3 16h2v2H3zm4 0h2v2H7zm4 0h2v2h-2zm4 0h2v2h-2zm4 0h2v2h-2z",
        // 계기판: 시스템 위젯의 목록 기호 (덱에서는 아이콘이 없다)
        ["gauge.with.dots.needle.33percent"] = "M20.38 8.57l-1.23 1.85a8 8 0 0 1-.22 7.58H5.07A8 8 0 0 1 15.58 6.85l1.85-1.23A10 10 0 0 0 3.35 19a2 2 0 0 0 1.72 1h13.85a2 2 0 0 0 1.74-1 10 10 0 0 0-.27-10.44zm-9.79 6.84a2 2 0 0 0 2.83 0l5.66-8.49-8.49 5.66a2 2 0 0 0 0 2.83z",
    };

    /// <summary>기호의 SVG 경로. 모르는 이름이면 null. 짝수-홀수 규칙으로 채운다.</summary>
    public static string? Path(string name) => Paths.GetValueOrDefault(name);
}
