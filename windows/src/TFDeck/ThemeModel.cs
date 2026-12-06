using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TFDeck.App;

/// <summary>
/// 덱 앱의 테마 (kiosk/app/src/main/assets/themes.json, 이 앱의 리소스 themes.json).
/// 미리 보기를 덱과 같게 그리려고 덱 앱의 Theme.kt 를 그대로 옮겼다. 길이의 단위는 dp 이고 여기서는 DIP 로 쓴다.
/// </summary>
public sealed record DeckTheme(
    string Id,
    string Name,
    DeckTheme.ColorSet Colors,
    DeckTheme.ShapeSpec Shape,
    DeckTheme.StyleSpec Style,
    DeckTheme.IconStyle Icons,
    DeckTheme.FontSet Fonts)
{
    public sealed record ColorSet(
        ThemeColor Plate, ThemeColor Legend, ThemeColor Key,
        ThemeColor[]? KeyPalette,
        ThemeColor Edge, ThemeColor Ink, ThemeColor Well, ThemeColor Lit, ThemeColor LitInk,
        ThemeColor? LitEdge,
        ThemeColor LevelFill, ThemeColor Track,
        ThemeColor? Peak,
        ThemeColor Glass, ThemeColor GlassInk, ThemeColor GlassInk2, ThemeColor Progress,
        ThemeColor? Glow,
        // 아래는 없으면 쓰지 않는다. 판 그라데이션, 광택 키의 아래쪽 색, 키마다 돌려 쓰는 테두리·장식 색,
        // 키 머리 띠의 줄 색, 맨 윗줄 막대 색, 표시창 왼쪽 막대 색이다.
        ThemeColor[]? PlateGradient = null,
        ThemeColor? KeyBottom = null, ThemeColor? LitBottom = null,
        ThemeColor[]? EdgePalette = null, ThemeColor[]? AccentPalette = null,
        ThemeColor[]? Band = null, ThemeColor[]? LegendBar = null, ThemeColor? WindowBar = null);

    public sealed record ShapeSpec(double KeyRadius, double WindowRadius, double Border, Corners Corners = Corners.All);

    /// <param name="LitPalette">켜지면 lit 대신 그 키의 accentPalette 색으로 채운다</param>
    public sealed record StyleSpec(
        Depth Depth, Lit Lit, Level Level, Glow Glow, double? GlowRadius,
        Texture Texture, bool GhostDigits, bool Dither, bool PixelFont,
        Frame Frame = Frame.None, Accent Accent = Accent.None, bool LitPalette = false, LabelAlign LabelAlign = LabelAlign.Center);

    /// <summary>입체 방식. gloss 는 위쪽이 반짝이는 젤 키로, keyBottom·litBottom 까지 위아래로 칠한다.</summary>
    public enum Depth { Raised, Flat, Offset, Bevel, Gloss }
    public enum Lit { Fill, Caption }
    /// <summary>막대 방식. bar 는 평면·그림자 방식에서 테두리를 두르고, round 는 늘 양끝이 둥근 막대다.</summary>
    public enum Level { Bar, Segments, Round }
    public enum Glow { None, Lit, All }
    /// <summary>질감. UnderKeys 인 것은 판에만 깔리고, 나머지는 화면 전체를 덮는다.</summary>
    public enum Texture { None, Mesh, Pixels, Crt, Grain, Brushed, Grid, Pinstripe, Horizon }
    /// <summary>키 모서리. left 는 왼쪽만 keyRadius 로 둥글고 오른쪽은 거의 각지다.</summary>
    public enum Corners { All, Left }
    /// <summary>테두리에 더하는 것. ticks 는 점선 테두리와 바깥 모서리 재단 표시, double 은 안쪽에 글자색 선 하나 더, neon 은 테두리 색이 번진 빛이다.</summary>
    public enum Frame { None, Ticks, Double, Neon }
    /// <summary>키 장식. dot 은 오른쪽 위 색 점, badge 는 단색 아이콘을 감싼 색 동그라미, band 는 키 머리의 색 띠다.</summary>
    public enum Accent { None, Dot, Badge, Band }
    /// <summary>아이콘과 이름만 있는 키의 배치. end 는 아이콘을 왼쪽 위, 이름을 오른쪽 아래에 둔다.</summary>
    public enum LabelAlign { Center, End }
    public enum IconMode { Original, Ramp, Threshold, Steps }

    /// <summary>판에만 까는 질감인지 (Texture.underKeys)</summary>
    public static bool UnderKeys(Texture texture) => texture is Texture.Brushed or Texture.Grid or Texture.Pinstripe or Texture.Horizon;

    public sealed record IconStyle(IconMode Mode, ThemeColor? Dark, ThemeColor? Light, double? Gamma, double? Threshold, ThemeColor[]? Colors)
    {
        /// <summary>밝기(0~1)만 남겨 테마 색으로 바꾼다</summary>
        public (double R, double G, double B) Rgb(double luma)
        {
            var t = Threshold is { } limit ? (luma > limit ? 1 : 0) : Math.Pow(luma, Gamma ?? 1);
            if (Mode == IconMode.Steps && Colors is { Length: > 0 } colors)
            {
                var c = colors[Math.Min(colors.Length - 1, (int)(t * colors.Length))];
                return (c.R, c.G, c.B);
            }
            var d = Dark ?? new ThemeColor(0, 0, 0, 1);
            var l = Light ?? new ThemeColor(1, 1, 1, 1);
            return (d.R + (l.R - d.R) * t, d.G + (l.G - d.G) * t, d.B + (l.B - d.B) * t);
        }
    }

    public sealed record FontSet(FontSpec Label, FontSpec Number, FontSpec Title, FontSpec Small);

    /// <param name="Families">앞 글꼴에 없는 글자는 뒤 글꼴로 그린다</param>
    /// <param name="Tracking">em</param>
    public sealed record FontSpec(string[] Families, int? Weight, double Size, double? Tracking, double? SizeCompact, double? UnitSize, double? UnitScale);

    /// <summary>글자에 두르는 빛 번짐의 반지름 (Swift 의 shadow radius 와 같은 값)</summary>
    public double GlowRadius => (Style.GlowRadius ?? 0) * 0.75 / 2;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new ThemeColorConverter() },
    };

    private sealed record File(DeckTheme[] Themes);

    /// <summary>themes.json 을 읽는다. 첫 번째가 기본 테마다.</summary>
    public static DeckTheme[] Parse(Stream json) => JsonSerializer.Deserialize<File>(json, Json)?.Themes ?? [];
}

/// <summary>themes.json 의 색 글자 ("#RRGGBB", "rgba(r,g,b,a)", "transparent"). 성분은 0~1 이다.</summary>
[JsonConverter(typeof(ThemeColorConverter))]
public readonly record struct ThemeColor(double R, double G, double B, double A)
{
    private static readonly Regex Rgba = new(@"^rgba\((\d+),\s*(\d+),\s*(\d+),\s*([\d.]+)\)$");

    public static ThemeColor Parse(string text)
    {
        if (text == "transparent") return new ThemeColor(0, 0, 0, 0);
        if (text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return new ThemeColor((value >> 16 & 0xFF) / 255.0, (value >> 8 & 0xFF) / 255.0, (value & 0xFF) / 255.0, 1);
        }
        if (Rgba.Match(text) is { Success: true } m)
        {
            double N(int i) => double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
            return new ThemeColor(N(1) / 255, N(2) / 255, N(3) / 255, N(4));
        }
        throw new JsonException($"색을 읽을 수 없다: {text}");
    }
}

internal sealed class ThemeColorConverter : JsonConverter<ThemeColor>
{
    public override ThemeColor Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        ThemeColor.Parse(reader.GetString() ?? throw new JsonException("색이 비었다"));

    public override void Write(Utf8JsonWriter writer, ThemeColor value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}
