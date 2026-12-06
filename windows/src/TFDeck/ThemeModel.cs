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
        ThemeColor? Glow);

    public sealed record ShapeSpec(double KeyRadius, double WindowRadius, double Border);

    public sealed record StyleSpec(
        Depth Depth, Lit Lit, Level Level, Glow Glow, double? GlowRadius,
        Texture Texture, bool GhostDigits, bool Dither, bool PixelFont);

    public enum Depth { Raised, Flat, Offset, Bevel }
    public enum Lit { Fill, Caption }
    public enum Level { Bar, Segments }
    public enum Glow { None, Lit, All }
    public enum Texture { None, Mesh, Pixels }
    public enum IconMode { Original, Ramp, Threshold, Steps }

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
