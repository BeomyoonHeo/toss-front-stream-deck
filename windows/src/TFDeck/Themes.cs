using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace TFDeck.App;

public static class DeckThemes
{
    /// <summary>리소스의 themes.json. 첫 번째가 기본 테마다.</summary>
    public static readonly DeckTheme[] All = Load();

    public static DeckTheme? Named(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All.FirstOrDefault();

    private static DeckTheme[] Load()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("/themes.json", UriKind.Relative));
            if (resource is null) return [];
            using var stream = resource.Stream;
            return DeckTheme.Parse(stream);
        }
        catch (Exception e)
        {
            Debug.WriteLine($"themes.json 을 읽지 못함: {e}");
            return [];
        }
    }

    public static Color ToColor(this ThemeColor c) =>
        Color.FromArgb((byte)Math.Round(c.A * 255), (byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255));

    public static SolidColorBrush Brush(this ThemeColor c) => Ui.Brush(c.ToColor());

    /// <summary>빛 번짐의 색. 테마가 번지지 않으면 null.</summary>
    public static Color? GlowColor(this DeckTheme theme) =>
        theme.Style.Glow == DeckTheme.Glow.None ? null : theme.Colors.Glow?.ToColor();
}

/// <summary>덱 앱의 글꼴 파일 (kiosk/app/src/main/res/font, 이 앱의 리소스 Fonts/). Type.kt 의 fontFiles 와 같다.</summary>
public static class DeckFonts
{
    /// <summary>themes.json 의 글꼴 이름과 굵기 → 파일 안의 글꼴 이름 (WPF 가 찾는 이름)</summary>
    private static readonly Dictionary<(string Family, int Weight), string> Faces = new()
    {
        [("Orbit", 400)] = "Orbit",
        [("DSEG7-Classic", 700)] = "DSEG7 Classic",
        [("B612", 700)] = "B612",
        [("B612 Mono", 700)] = "B612 Mono",
        [("Gothic A1", 700)] = "Gothic A1",
        [("Gothic A1", 800)] = "Gothic A1",
        [("Gowun Batang", 700)] = "Gowun Batang",
        [("Archivo Black", 400)] = "Archivo Black",
        [("Galmuri14", 400)] = "Galmuri14",
        [("Galmuri11", 400)] = "Galmuri11",
        [("Galmuri11", 700)] = "Galmuri11",
        [("IBM Plex Sans KR", 500)] = "IBM Plex Sans KR",
        [("IBM Plex Sans KR", 600)] = "IBM Plex Sans KR",
        [("IBM Plex Sans Condensed", 600)] = "IBM Plex Sans Condensed",
    };

    private static readonly Uri Base = new("pack://application:,,,/");
    private static readonly Dictionary<string, FontFamily> Cache = [];

    /// <summary>글꼴과 굵기. 파일이 없는 이름과 굵기면 시스템 글꼴이다.</summary>
    public static (FontFamily Family, FontWeight Weight) Font(DeckTheme.FontSpec spec, int weight)
    {
        var found = spec.Families.Where(f => Faces.ContainsKey((f, weight))).Select(f => "./Fonts/#" + Faces[(f, weight)]).ToList();
        var name = found.Count > 0 ? string.Join(", ", found) : "Segoe UI";
        if (!Cache.TryGetValue(name, out var family))
        {
            family = found.Count > 0 ? new FontFamily(Base, name) : new FontFamily(name);
            Cache[name] = family;
        }
        return (family, FontWeight.FromOpenTypeWeight(Math.Clamp(weight, 1, 999)));
    }
}

/// <summary>테마의 글자 모양. Type.kt 와 같다.</summary>
public readonly struct DeckType(DeckTheme theme)
{
    private int LabelWeight => theme.Fonts.Label.Weight ?? 400;

    public TextLook Label(double scale = 1) => Look(theme.Fonts.Label, theme.Fonts.Label.Size * scale);
    public TextLook Small => Look(theme.Fonts.Small, theme.Fonts.Small.Size);
    public TextLook Title => Look(theme.Fonts.Title, theme.Fonts.Title.Size);

    public TextLook Number(bool compact, double scale = 1) => Look(theme.Fonts.Number, NumberSize(compact) * scale);

    /// <summary>단위 크기가 정해진 테마는 키가 커져도 덜 키운다.</summary>
    public TextLook Unit(bool compact, double scale = 1)
    {
        var n = theme.Fonts.Number;
        return Look(theme.Fonts.Small, n.UnitSize is { } unit ? unit * Math.Sqrt(scale) : NumberSize(compact) * scale * (n.UnitScale ?? 0.45));
    }

    /// <summary>굵기만 바꾼 크기 (음악 위젯의 큰 제목)</summary>
    public TextLook Sized(DeckTheme.FontSpec spec, double size, int weight)
    {
        var (family, w) = DeckFonts.Font(spec, weight);
        return new TextLook(family, w, size, (spec.Tracking ?? 0) * size);
    }

    private double NumberSize(bool compact) =>
        compact ? theme.Fonts.Number.SizeCompact ?? theme.Fonts.Number.Size : theme.Fonts.Number.Size;

    private TextLook Look(DeckTheme.FontSpec spec, double size) => Sized(spec, size, spec.Weight ?? LabelWeight);
}

/// <param name="Tracking">글자 사이 (DIP). WPF 의 TextBlock 은 글자 사이를 바꾸지 못해 쓰지 않는다 (0.01~0.02em 이라 거의 차이가 없다).</param>
public sealed record TextLook(FontFamily Family, FontWeight Weight, double Size, double Tracking)
{
    public void Apply(System.Windows.Controls.TextBlock text)
    {
        text.FontFamily = Family;
        text.FontWeight = Weight;
        text.FontSize = Size;
    }
}

/// <summary>빛 번짐과 흐림. 값은 Swift 판의 반지름(가우스 σ 쯤)이고, WPF 의 반지름은 그 [Scale] 배다.</summary>
public static class Effects
{
    /// <summary>WPF 의 흐림 반지름 ÷ σ. Windows 에서 덱과 견주어 맞춘다.</summary>
    public const double Scale = 3;

    /// <summary>글자와 그림에 두르는 빛 번짐. 색이 없으면 그대로 둔다.</summary>
    public static T Glow<T>(this T element, Color? color, double radius) where T : UIElement
    {
        if (color is { } c)
        {
            var effect = new DropShadowEffect
            {
                Color = Color.FromRgb(c.R, c.G, c.B),
                Opacity = c.A / 255.0,
                ShadowDepth = 0,
                BlurRadius = radius * Scale,
            };
            effect.Freeze();
            element.Effect = effect;
        }
        return element;
    }

    public static T Blur<T>(this T element, double radius) where T : UIElement
    {
        var effect = new BlurEffect { Radius = radius * Scale };
        effect.Freeze();
        element.Effect = effect;
        return element;
    }
}
