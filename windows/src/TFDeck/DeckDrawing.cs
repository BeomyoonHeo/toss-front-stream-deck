using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using TFDeck.Deck;
using Depth = TFDeck.App.DeckTheme.Depth;

namespace TFDeck.App;

// 덱 앱의 그리기(kiosk/…/ui/Surfaces.kt, Keys.kt, Icons.kt)를 옮긴 것. 미리 보기가 덱과 같아 보이게 한다.
// 길이는 덱의 dp 를 DIP 로 그대로 쓰고, 화면 전체를 한꺼번에 줄여 보여 준다. macos/…/DeckDrawing.swift 와 같은 순서다.

/// <summary>키 안의 글자와 그림이 쓰는 색</summary>
/// <param name="Glow">글자에 두르는 빛</param>
/// <param name="Accent">이 키의 장식 색 (accentPalette)</param>
public sealed record Ink(Color Color, Color? Glow, Color? Accent = null)
{
    public SolidColorBrush Brush => Ui.Brush(Color);
}

/// <summary>키에 그릴 그림. 기호 아이콘은 글자색 한 가지로 칠한다.</summary>
public abstract record KeyIcon
{
    public sealed record Symbol(string Name) : KeyIcon;
    public sealed record App(string Path) : KeyIcon;
    /// <summary>앨범 그림 (PNG)</summary>
    public sealed record Image(byte[] Data) : KeyIcon;

    public bool Tinted => this is Symbol;

    public static KeyIcon? From(IconSource? source) => source switch
    {
        { Symbol: { } name } => new Symbol(name),
        { AppPath: { } path } => new App(path),
        _ => null,
    };
}

/// <summary>재생 키의 그림</summary>
public enum TransportGlyph { Previous, Play, Pause, Next }

public static class DeckDraw
{
    private static readonly Color BevelLight = Color.FromRgb(0xDF, 0xDF, 0xDF);
    private const double Hairline = 1;

    /// <summary>표시창 왼쪽 끝 막대의 너비 (colors.windowBar)</summary>
    public const double WindowBar = 24;

    /// <summary>둥근 면. left 면 왼쪽만 radius 로 둥글고 오른쪽은 거의 각지다 (Corners.Left).</summary>
    private static Border Rounded(Color color, double radius, bool left = false)
    {
        var small = left ? Math.Min(radius, 4) : radius;
        return new() { Background = Ui.Brush(color), CornerRadius = new CornerRadius(radius, small, small, radius) };
    }

    private static T Offset<T>(this T element, double x, double y) where T : UIElement
    {
        element.RenderTransform = new TranslateTransform(x, y);
        return element;
    }

    /// <summary>
    /// 키의 면. 입체 방식과 켜짐 방식에 따라 그린다 (keyFace).
    /// index 는 키마다 돌려 쓰는 색(edgePalette, accentPalette)을 고르는 데 쓰고, decorated 인 키에만 장식을 그린다.
    /// </summary>
    public static UIElement KeyFace(DeckTheme theme, Color face, bool on, int index = 0, bool decorated = false)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var radius = theme.Shape.KeyRadius;
        var border = theme.Shape.Border;
        var left = theme.Shape.Corners == DeckTheme.Corners.Left;
        var litFill = on && s.Lit == DeckTheme.Lit.Fill;
        var edge = (c.EdgePalette is { Length: > 0 } edges ? edges[index % edges.Length] : c.Edge).ToColor();
        var layers = new Grid();
        if (on && s.Glow == DeckTheme.Glow.All && c.Glow is { } glow) layers.Children.Add(Rounded(glow.ToColor(), radius).Blur(5));
        switch (s.Depth)
        {
            case Depth.Raised:
                layers.Children.Add(Rounded(litFill ? c.LitEdge?.ToColor() ?? edge : edge, radius, left).Offset(0, 2));
                layers.Children.Add(Rounded(face, radius, left));
                break;
            case Depth.Flat:
                var line = litFill ? face : edge;
                if (s.Frame == DeckTheme.Frame.Neon) layers.Children.Add(Neon(line, radius));
                layers.Children.Add(Rounded(face, radius, left));
                var dashed = s.Frame == DeckTheme.Frame.Ticks && !litFill;
                layers.Children.Add(InsetFrame(line, border, radius, dashed ? [4, 3] : null, left));
                break;
            case Depth.Offset:
                layers.Children.Add(Rounded(edge, radius, left).Offset(4, 4));
                layers.Children.Add(Rounded(face, radius, left));
                layers.Children.Add(InsetFrame(edge, border, radius, left: left));
                break;
            case Depth.Bevel:
                layers.Children.Add(new Rectangle { Fill = on ? Checker(c.Key.ToColor()) : Ui.Brush(face) });
                layers.Children.Add(on
                    ? Bevel(Colors.Black, Colors.White, edge, BevelLight, topLeftOnTop: true)
                    : Bevel(Colors.White, Colors.Black, BevelLight, edge, topLeftOnTop: false));
                break;
            case Depth.Gloss:
                layers.Children.Add(Gloss(face, (litFill ? c.LitBottom : c.KeyBottom)?.ToColor() ?? face, litFill ? c.LitEdge?.ToColor() ?? edge : edge, border, radius, litFill));
                break;
        }
        switch (s.Frame)
        {
            case DeckTheme.Frame.Ticks:
                layers.Children.Add(Ticks(c.Ink.ToColor()));
                break;
            case DeckTheme.Frame.Double:
                const double gap = 1.5;
                layers.Children.Add(InsetFrame((litFill ? c.LitInk : c.Ink).ToColor(), gap, Math.Max(0, radius - border - gap), left: left)
                    .With(f => f.Margin = new Thickness(border + gap)));
                break;
        }
        if (decorated && Accent(theme, index) is { } accent) layers.Children.Add(accent);
        if (on && s.Lit == DeckTheme.Lit.Caption)
        {
            // 키는 그대로 두고 안쪽 테두리에 불이 들어온다
            var inner = Math.Max(0, radius - border);
            var halo = new Rectangle
            {
                Stroke = Ui.Brush(c.Lit.ToColor(), 0.35),
                StrokeThickness = 5,
                RadiusX = inner,
                RadiusY = inner,
                Margin = new Thickness(-2.5),
            }.Blur(3.5);
            layers.Children.Add(new Grid { Margin = new Thickness(border), Children = { halo } }.ClipRounded(inner));
            layers.Children.Add(InsetFrame(c.Lit.ToColor(), 2, inner).With(f => f.Margin = new Thickness(border)));
        }
        return layers;
    }

    /// <summary>젤 키: 위아래로 칠하고, 아래에서 올라오는 반사광과 위쪽 광택을 얹는다</summary>
    private static UIElement Gloss(Color top, Color bottom, Color edge, double border, double radius, bool lit)
    {
        var corner = new CornerRadius(radius);
        // 아래쪽 반사광. Compose 의 Color.Transparent 처럼 투명한 검정에서 시작한다.
        var reflection = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(115, 255, 255, 255), new Point(0, 0.55), new Point(0, 1));
        reflection.Freeze();
        var shine = new Painted((dc, size) =>
        {
            var side = size.Width * 0.07;
            const double from = 3;
            var to = size.Height * 0.48;
            if (to <= from) return;
            var r = new Size(Math.Max(0, radius - from), Math.Max(0, radius - from));
            var curve = new Size(size.Width * 0.4, 14);
            var brush = new LinearGradientBrush(Color.FromArgb(242, 255, 255, 255), Color.FromArgb((byte)(lit ? 31 : 64), 255, 255, 255), 90);
            dc.DrawGeometry(brush, null, RoundRect(new Rect(side, from, Math.Max(0, size.Width - side * 2), to - from), r, r, curve, curve));
        });
        return Ui.Layers(
            new Border { Background = Ui.Brush(Color.FromArgb(56, 0, 0, 0)), CornerRadius = corner }.Offset(0, 1.5),
            new Border { Background = new LinearGradientBrush(top, bottom, 90), CornerRadius = corner },
            new Border { Background = reflection, CornerRadius = corner },
            InsetFrame(edge, border, radius),
            shine);
    }

    /// <summary>테두리 색이 번진 빛 (Frame.Neon). 굵기 3 의 선을 상자 가장자리에 걸쳐 흐린다.</summary>
    private static UIElement Neon(Color color, double radius) =>
        new Rectangle { Stroke = Ui.Brush(color), StrokeThickness = 3, RadiusX = radius, RadiusY = radius, Margin = new Thickness(-1.5) }.Blur(4);

    /// <summary>상자 바깥 네 모서리의 재단 표시</summary>
    private static UIElement Ticks(Color color) => new Painted((dc, size) =>
    {
        const double away = 5, length = 11, width = 1.5;
        var brush = Ui.Brush(color);
        var (l, t, r, b) = (-away, -away, size.Width + away, size.Height + away);
        Rect[] marks =
        [
            new(l, t, length, width), new(l, t, width, length),
            new(r - length, t, length, width), new(r - width, t, width, length),
            new(l, b - width, length, width), new(l, b - length, width, length),
            new(r - length, b - width, length, width), new(r - width, b - length, width, length),
        ];
        foreach (var mark in marks) dc.DrawRectangle(brush, null, mark);
    });

    /// <summary>키 장식: 색 점이나 머리 띠. 배지는 아이콘과 함께 KeyIconView 에서 그린다.</summary>
    private static UIElement? Accent(DeckTheme theme, int index)
    {
        var c = theme.Colors;
        switch (theme.Style.Accent)
        {
            case DeckTheme.Accent.Dot when c.AccentPalette is { Length: > 0 } palette:
                const double r = 5;
                var color = palette[index % palette.Length].ToColor();
                var dot = new Ellipse
                {
                    Width = r * 2,
                    Height = r * 2,
                    Fill = Ui.Brush(color),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 15 - r, 15 - r, 0),
                };
                // 흰 점은 테두리를 둘러야 보인다
                if (Luminance(color) > 0.9)
                {
                    dot.Stroke = c.Edge.Brush();
                    dot.StrokeThickness = Hairline;
                }
                return dot;
            case DeckTheme.Accent.Band when c.Band is { Length: > 0 } stripes:
                const double inset = 6;
                var band = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(inset, inset, inset, 0) };
                foreach (var stripe in stripes) band.Children.Add(new Rectangle { Height = 9.0 / stripes.Length, Fill = stripe.Brush() });
                return band;
            default:
                return null;
        }
    }

    /// <summary>상대 밝기 (Compose 의 Color.luminance)</summary>
    private static double Luminance(Color color)
    {
        static double Linear(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    /// <summary>빈칸 (wellFace)</summary>
    public static UIElement WellFace(DeckTheme theme)
    {
        var c = theme.Colors;
        var radius = theme.Shape.KeyRadius;
        var layers = new Grid();
        layers.Children.Add(Rounded(c.Well.ToColor(), radius, theme.Shape.Corners == DeckTheme.Corners.Left));
        if (theme.Style.Dither) layers.Children.Add(new Border { Background = Dots(c.Ink.ToColor()), CornerRadius = new CornerRadius(radius) });
        switch (theme.Style.Depth)
        {
            case Depth.Raised or Depth.Gloss:
                layers.Children.Add(SunkenTop(Color.FromArgb(46, 29, 33, 37), 4).ClipRounded(radius));
                break;
            case Depth.Offset:
                var border = theme.Shape.Border;
                layers.Children.Add(InsetFrame(c.Edge.ToColor(), border, radius, [border * 3, border * 2]));
                break;
            case Depth.Bevel:
                layers.Children.Add(InsetLines(Color.FromArgb(115, 0, 0, 0), topLeft: true, Hairline));
                layers.Children.Add(InsetLines(Color.FromArgb(89, 255, 255, 255), topLeft: false, Hairline));
                break;
        }
        return layers;
    }

    /// <summary>
    /// 미디어 표시창과 안내문의 면 (windowFace). 테두리 안쪽을 잘라 content 를 넣는다.
    /// 테두리 색을 키마다 돌려 쓰는 테마는 마지막 색을 쓴다.
    /// </summary>
    public static UIElement WindowFace(DeckTheme theme, UIElement content)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var radius = theme.Shape.WindowRadius;
        var border = theme.Shape.Border;
        var depth = s.Depth;
        var framed = depth is Depth.Flat or Depth.Offset or Depth.Gloss;
        var edge = (c.EdgePalette is { Length: > 0 } edges ? edges[^1] : c.Edge).ToColor();
        var layers = new Grid();
        if (depth == Depth.Offset) layers.Children.Add(Rounded(c.Edge.ToColor(), radius).Offset(4, 4));
        if (s.Frame == DeckTheme.Frame.Neon) layers.Children.Add(Neon(edge, radius));
        layers.Children.Add(Rounded(c.Glass.ToColor(), radius));
        switch (depth)
        {
            case Depth.Raised: layers.Children.Add(SunkenTop(Color.FromArgb(128, 0, 0, 0), 5).ClipRounded(radius)); break;
            case Depth.Flat or Depth.Offset: layers.Children.Add(InsetFrame(edge, border, radius)); break;
            case Depth.Bevel: layers.Children.Add(Bevel(c.Edge.ToColor(), Colors.White, Colors.Black, BevelLight, topLeftOnTop: true)); break;
            case Depth.Gloss:
                layers.Children.Add(SunkenTop(Color.FromArgb(64, 0, 0, 0), 4).ClipRounded(radius));
                layers.Children.Add(InsetFrame(c.Edge.ToColor(), border, radius));
                break;
        }
        switch (s.Frame)
        {
            case DeckTheme.Frame.Ticks:
                layers.Children.Add(Ticks(c.Ink.ToColor()));
                break;
            case DeckTheme.Frame.Double:
                const double gap = 1.5;
                layers.Children.Add(InsetFrame(c.GlassInk.ToColor(), gap, Math.Max(0, radius - border - gap)).With(f => f.Margin = new Thickness(border + gap)));
                break;
        }
        var bar = c.WindowBar is { } barColor
            ? new Border { Width = WindowBar, HorizontalAlignment = HorizontalAlignment.Left, Background = barColor.Brush(), CornerRadius = new CornerRadius(WindowBar, 0, 0, WindowBar) }
            : null;
        if (bar is not null) layers.Children.Add(bar);
        var inset = framed ? border : 0;
        layers.Children.Add(new Border { Child = content, Margin = new Thickness(inset + (bar is null ? 0 : WindowBar), inset, inset, inset) }.ClipRounded(Math.Max(0, radius - inset)));
        return layers;
    }

    /// <summary>
    /// 키 하나의 틀. 면을 그리고 안쪽 색을 정해 content 에 넘긴다 (KeyFrame).
    /// index 는 키마다 다른 색을 쓰는 테마에서 색을 고르는 데 쓴다. decorated 인 키(레이아웃의 키)에만 장식을 그린다.
    /// </summary>
    public static UIElement KeyFrame(DeckTheme theme, Func<Ink, UIElement> content, bool on = false, int index = 0, bool decorated = false)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var litFill = on && s.Lit == DeckTheme.Lit.Fill;
        ThemeColor? accent = c.AccentPalette is { Length: > 0 } accents ? accents[index % accents.Length] : null;
        var face = litFill ? (s.LitPalette ? accent ?? c.Lit : c.Lit) : c.KeyPalette is { Length: > 0 } palette ? palette[index % palette.Length] : c.Key;
        var color = !on ? c.Ink : s.Lit == DeckTheme.Lit.Fill ? c.LitInk : c.Lit;
        var glowing = s.Glow switch
        {
            DeckTheme.Glow.All => !on,
            DeckTheme.Glow.Lit => on,
            _ => false,
        };
        var inside = content(new Ink(color.ToColor(), glowing ? c.Glow?.ToColor() : null, accent?.ToColor()));
        return Ui.Layers(KeyFace(theme, face.ToColor(), on, index, decorated), new Border { Child = inside, Margin = new Thickness(theme.Shape.Border) });
    }

    /// <summary>레이아웃의 키 (DeckKey). 값이나 막대가 있으면 계기처럼, 없으면 아이콘과 이름만 그린다.</summary>
    public static UIElement KeyView(DeckTheme theme, DeckType type, Appearance look, KeyIcon? icon, int index, bool compact, int w, int h)
    {
        var on = look.On == true;
        var big = w >= 2 && h >= 2;
        var scale = big ? 1.6 : h >= 2 ? 1.25 : 1;
        var s = theme.Style;
        // 머리 띠가 있으면 그만큼 내려 쓴다
        var band = s.Accent == DeckTheme.Accent.Band ? 10 : 0;
        var end = s.LabelAlign == DeckTheme.LabelAlign.End;
        return KeyFrame(theme, ink =>
        {
            if (look.Value is null && look.Level is null)
            {
                var tint = icon?.Tinted == true;
                if (end)
                {
                    // 아이콘은 왼쪽 위, 이름은 오른쪽 아래
                    var corner = new Grid { Margin = new Thickness(14, 12 + band, 16, 10) };
                    if (icon is not null)
                    {
                        corner.Children.Add(KeyIconView(theme, icon, (tint ? 26 : 30) * scale, ink, on).With(i =>
                        {
                            i.HorizontalAlignment = HorizontalAlignment.Left;
                            i.VerticalAlignment = VerticalAlignment.Top;
                        }));
                    }
                    if (look.Label is { } caption)
                    {
                        corner.Children.Add(LabelText(caption, type.Label(w >= 2 || big ? 1.2 : 1), ink, theme).With(t =>
                        {
                            t.HorizontalAlignment = HorizontalAlignment.Right;
                            t.VerticalAlignment = VerticalAlignment.Bottom;
                        }));
                    }
                    return corner;
                }
                var size = (tint ? (compact ? 28 : 34) : (compact ? 40 : 48)) * scale;
                var iconView = icon is null ? null : KeyIconView(theme, icon, size, ink, on);
                if (w >= 2 && h == 1)
                {
                    var row = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, band, 16, 0) };
                    if (iconView is not null)
                    {
                        iconView.Margin = new Thickness(0, 0, look.Label is null ? 0 : 14, 0);
                        row.Children.Add(iconView);
                    }
                    if (look.Label is { } label) row.Children.Add(LabelText(label, type.Label(1.1), ink, theme));
                    return row;
                }
                var labelView = look.Label is { } text ? LabelText(text, type.Label(big ? 1.2 : 1), ink, theme) : null;
                if (labelView is not null) labelView.HorizontalAlignment = HorizontalAlignment.Center;
                if (iconView is not null) iconView.HorizontalAlignment = HorizontalAlignment.Center;
                return Ui.VStack((compact ? 6 : 8) * scale, iconView, labelView).With(stack =>
                {
                    stack.VerticalAlignment = VerticalAlignment.Center;
                    stack.Margin = new Thickness(10, (compact ? 8 : 10) + band, 10, compact ? 8 : 10);
                });
            }
            var grow = big ? 1.4 : 1;
            // 색 점 자리는 비워 둔다
            var head = new DockPanel { Margin = new Thickness(0, 0, s.Accent == DeckTheme.Accent.Dot ? 14 : 0, 0) };
            if (icon is not null) head.Children.Add(KeyIconView(theme, icon, 16 * (big ? 1.3 : 1), ink, on).With(i => i.Margin = new Thickness(0, 0, look.Label is null ? 0 : 6, 0)));
            if (look.Label is { } name)
            {
                var label = LabelText(name, type.Label(big ? 1.2 : 1), ink, theme);
                // end 는 아이콘과 이름을 양끝에 둔다 (하나뿐이면 앞에)
                if (end && icon is not null) label.HorizontalAlignment = HorizontalAlignment.Right;
                head.Children.Add(label);
            }
            // 숫자는 이름과 막대 사이에 남는 자리를 쓴다
            var number = look.Value is { } value
                ? NumberText(value, theme, type, ink, compact, ghost: !(on && theme.Style.Lit == DeckTheme.Lit.Fill), scale).With(n =>
                {
                    n.VerticalAlignment = look.Level is null ? VerticalAlignment.Bottom : VerticalAlignment.Center;
                    n.HorizontalAlignment = end ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                })
                : null;
            var level = look.Level is { } l ? LevelBar(theme, l, ink.Color, on, tall: big) : null;
            return Ui.Column(0, (head, GridLength.Auto), (number, new GridLength(1, GridUnitType.Star)), (level, GridLength.Auto)).With(g =>
                g.Margin = new Thickness((compact ? 11 : 12) * grow, (compact ? 8 : 11) * grow + band, (compact ? 11 : 12) * grow, (compact ? 10 : 12) * grow));
        }, on, index, decorated: true);
    }

    /// <summary>
    /// 키의 아이콘. 배지를 쓰는 테마는 단색 아이콘을 이 키의 색 동그라미에 넣는다.
    /// 켜지면 동그라미와 아이콘의 색이 서로 바뀐다(동그라미 litInk, 아이콘 키 색).
    /// </summary>
    private static FrameworkElement KeyIconView(DeckTheme theme, KeyIcon icon, double size, Ink ink, bool on)
    {
        if (theme.Style.Accent != DeckTheme.Accent.Badge || !icon.Tinted || ink.Accent is not { } accent) return Icon(theme, icon, size, ink);
        var litInk = theme.Colors.LitInk.ToColor();
        var mark = Icon(theme, icon, size * 0.7, new Ink(on ? accent : litInk, null));
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        return new Grid { Width = size * 1.1, Height = size * 1.1, Children = { new Ellipse { Fill = Ui.Brush(on ? litInk : accent) }, mark } };
    }

    /// <summary>
    /// 볼륨 위젯 (규격의 '볼륨 위젯'). 1×1 은 값 키처럼 이름·소리 크기·막대를 그리고,
    /// 크면 −·+ 단추(넓으면 음소거도)를 함께 그린다. 음소거면 켜진 키에 꺼진 스피커다. 그림은 덱(ui/Volume.kt)과 같다.
    /// </summary>
    public static UIElement VolumeWidget(DeckTheme theme, DeckType type, Appearance look, int index, bool compact, int w, int h)
    {
        var muted = look.On == true;
        var s = theme.Style;
        var band = s.Accent == DeckTheme.Accent.Band ? 10 : 0;
        // 한 줄짜리는 오른쪽 + 단추가 색 점 자리를 덮으므로 점을 그리지 않는다
        var decorated = w == 1 || h > 1 || s.Accent != DeckTheme.Accent.Dot;
        return KeyFrame(theme, ink =>
        {
            if (w == 1 && h == 1)
            {
                return VolumeValue(theme, type, look, ink, compact, big: false)
                    .With(v => v.Margin = new Thickness(compact ? 11 : 12, (compact ? 8 : 11) + band, compact ? 11 : 12, compact ? 10 : 12));
            }
            var pad = new Thickness(8, 8 + band, 8, 8);
            if (h == 1)
            {
                var columns = new List<(UIElement?, GridLength)>();
                if (w >= 3) columns.Add(Ui.Fixed(VolumeButton(theme, VolumeGlyph.Muted, ink, muted, look), 56));
                columns.Add(Ui.Fixed(VolumeButton(theme, VolumeGlyph.Minus, ink, false, look), 56));
                columns.Add(Ui.Fill(VolumeValue(theme, type, look, ink, compact, big: false).With(v => v.Margin = new Thickness(4, 3, 4, 4))));
                columns.Add(Ui.Fixed(VolumeButton(theme, VolumeGlyph.Plus, ink, false, look), 56));
                return Ui.Row(8, columns.ToArray()).With(g => g.Margin = pad);
            }
            var big = w >= 2;
            var buttons = new List<(UIElement?, GridLength)>();
            if (big) buttons.Add(Ui.Fill(VolumeButton(theme, VolumeGlyph.Muted, ink, muted, look)));
            buttons.Add(Ui.Fill(VolumeButton(theme, VolumeGlyph.Minus, ink, false, look)));
            buttons.Add(Ui.Fill(VolumeButton(theme, VolumeGlyph.Plus, ink, false, look)));
            var value = VolumeValue(theme, type, look, ink, compact, big).With(v => v.Margin = new Thickness(4, 3, 4, 2));
            return Ui.Column(8, (value, new GridLength(1, GridUnitType.Star)), (Ui.Row(8, buttons.ToArray()), new GridLength(big ? 60 : 52)))
                .With(g => g.Margin = pad);
        }, muted, index, decorated);
    }

    /// <summary>볼륨 위젯의 이름 줄(스피커와 이름), 소리 크기, 막대. 값 키(KeyView)와 같은 배치다.</summary>
    private static FrameworkElement VolumeValue(DeckTheme theme, DeckType type, Appearance look, Ink ink, bool compact, bool big)
    {
        var muted = look.On == true;
        var end = theme.Style.LabelAlign == DeckTheme.LabelAlign.End;
        var head = new DockPanel { Margin = new Thickness(0, 0, theme.Style.Accent == DeckTheme.Accent.Dot ? 14 : 0, 0) };
        head.Children.Add(VolumeIcon(muted ? VolumeGlyph.Muted : VolumeGlyph.Speaker, ink.Color, ink.Glow, 16 * (big ? 1.3 : 1)).With(i => i.Margin = new Thickness(0, 0, 6, 0)));
        var label = LabelText(look.Label ?? "볼륨", type.Label(big ? 1.2 : 1), ink, theme);
        if (end) label.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(label);
        var number = NumberText(look.Value ?? "--", theme, type, ink, compact, ghost: !(muted && theme.Style.Lit == DeckTheme.Lit.Fill), big ? 1.6 : 1).With(n =>
        {
            n.VerticalAlignment = VerticalAlignment.Center;
            n.HorizontalAlignment = end ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        });
        var level = LevelBar(theme, look.Level ?? 0, ink.Color, muted, tall: big);
        return Ui.Column(0, (head, GridLength.Auto), (number, new GridLength(1, GridUnitType.Star)), (level, GridLength.Auto));
    }

    /// <summary>
    /// 볼륨 위젯 안의 단추. 음소거 중인 음소거 단추는 켜진 색으로 칠하고, 키 면이 이미 켜진 색이면 색을 서로 바꾼다.
    /// 켜짐을 테두리로 나타내는 테마는 칠하지 않고 테두리와 그림만 켠다.
    /// </summary>
    private static FrameworkElement VolumeButton(DeckTheme theme, VolumeGlyph glyph, Ink ink, bool on, Appearance look)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var outlined = s.Depth is Depth.Flat or Depth.Offset or Depth.Bevel;
        var caption = s.Lit == DeckTheme.Lit.Caption;
        var litFace = look.On == true && s.Lit == DeckTheme.Lit.Fill;
        static Color Alpha(Color color, double a) => Color.FromArgb((byte)Math.Round(color.A * a), color.R, color.G, color.B);
        var (fill, color) = (on, litFace, caption) switch
        {
            (true, true, _) => (c.LitInk.ToColor(), c.Lit.ToColor()),
            (true, false, true) => (Alpha(c.Lit.ToColor(), 0.14), c.Lit.ToColor()),
            (true, false, false) => (c.Lit.ToColor(), c.LitInk.ToColor()),
            _ => (Alpha(ink.Color, outlined ? 0.05 : 0.08), ink.Color),
        };
        Color? edge = on && caption ? c.Lit.ToColor() : outlined && !on ? Alpha(ink.Color, 0.35) : null;
        var icon = VolumeIcon(glyph, color, on && !caption ? null : ink.Glow, 22);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Background = Ui.Brush(fill),
            BorderBrush = edge is { } e ? Ui.Brush(e) : null,
            BorderThickness = new Thickness(edge is null ? 0 : on ? 1.5 : 1),
            CornerRadius = new CornerRadius(Math.Max(4, theme.Shape.KeyRadius - 4)),
            Child = icon,
        };
    }

    private enum VolumeGlyph { Speaker, Muted, Minus, Plus }

    /// <summary>볼륨 위젯의 그림 (24×24 칸). 몸통은 칠하고 나머지는 둥근 선으로 그린다. 덱의 VolumeGlyph 와 같다.</summary>
    private static FrameworkElement VolumeIcon(VolumeGlyph glyph, Color color, Color? glow, double size)
    {
        const string body = "M3.5 9.2h3.3l4.7-3.9v13.4l-4.7-3.9H3.5z";
        var (fill, lines, width) = glyph switch
        {
            VolumeGlyph.Speaker => (body, "M15 9.2a3.8 3.8 0 0 1 0 5.6M17.6 6.6a7.5 7.5 0 0 1 0 10.8", 2.0),
            VolumeGlyph.Muted => (body, "M15.5 9.5l5 5M20.5 9.5l-5 5", 2.0),
            VolumeGlyph.Minus => ((string?)null, "M5.5 12h13", 2.4),
            _ => (null, "M12 5.5v13M5.5 12h13", 2.4),
        };
        var brush = Ui.Brush(color);
        var canvas = new Canvas { Width = 24, Height = 24 };
        if (fill is not null) canvas.Children.Add(new Path { Data = Geometry.Parse(fill), Fill = brush });
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse(lines),
            Stroke = brush,
            StrokeThickness = width,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        });
        return new Viewbox { Width = size, Height = size, Child = canvas }.Glow(glow, 1.4);
    }

    /// <summary>
    /// 시스템 위젯의 칸 하나 (StatTile). 계기 키처럼 이름, 숫자, 막대(level 이 있을 때)를 그린다.
    /// 낮은 칸은 이름과 숫자를 한 줄에 놓는다. 좁은 칸에서는 숫자를 줄여 넣는다.
    /// </summary>
    public static UIElement StatTile(DeckTheme theme, DeckType type, Stat stat, int index, bool low) => KeyFrame(theme, ink =>
    {
        var label = LabelText(stat.Label, type.Label(1), ink, theme);
        var number = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = NumberText(stat.Value, theme, type, ink, compact: low, ghost: true, low ? 0.85 : 1),
        };
        var level = stat.Level is { } l ? LevelBar(theme, l, ink.Color, on: false, tall: false) : null;
        UIElement body;
        if (low)
        {
            // 숫자를 먼저 놓고 이름은 남는 자리에 줄여 쓴다
            number.HorizontalAlignment = HorizontalAlignment.Right;
            number.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(number, Dock.Right);
            var row = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Children = { number, label } };
            body = Ui.Column(0, (row, new GridLength(1, GridUnitType.Star)), (level, GridLength.Auto));
        }
        else
        {
            number.VerticalAlignment = stat.Level is null ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            body = Ui.Column(0, (label, GridLength.Auto), (number, new GridLength(1, GridUnitType.Star)), (level, GridLength.Auto));
        }
        return new Border { Child = body, Margin = new Thickness(10, low ? 7 : 10, 10, low ? 8 : 11) };
    }, index: index);

    public static TextBlock LabelText(string text, TextLook look, Ink ink, DeckTheme theme)
    {
        var label = new TextBlock
        {
            Text = text,
            Foreground = ink.Brush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        look.Apply(label);
        return label.Glow(ink.Glow, theme.GlowRadius);
    }

    private static readonly Regex NumberAndUnit = new(@"^([\d.,]+)(.*)$", RegexOptions.Singleline);

    /// <summary>값 텍스트. 앞의 숫자는 크게, 뒤의 단위는 작게 쓴다. 숫자와 단위는 밑줄(기준선)을 맞춘다.</summary>
    private static FrameworkElement NumberText(string value, DeckTheme theme, DeckType type, Ink ink, bool compact, bool ghost, double scale)
    {
        var match = NumberAndUnit.Match(value);
        var number = match.Success ? match.Groups[1].Value : value;
        var unit = match.Success ? match.Groups[2].Value : "";
        var style = type.Number(compact, scale);
        var unitStyle = type.Unit(compact, scale);

        TextBlock Line(string digits, Brush numberBrush, Brush unitBrush)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left };
            style.Apply(line);
            Typography.SetNumeralAlignment(line, FontNumeralAlignment.Tabular);
            line.Inlines.Add(new Run(digits) { Foreground = numberBrush });
            if (unit.Length > 0)
            {
                line.Inlines.Add(new InlineUIContainer(new Border { Width = 3 }) { BaselineAlignment = BaselineAlignment.Baseline });
                line.Inlines.Add(new Run(unit) { Foreground = unitBrush, FontFamily = unitStyle.Family, FontWeight = unitStyle.Weight, FontSize = unitStyle.Size });
            }
            return line;
        }

        var layers = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        // 꺼진 칸이 희미하게 비치는 표시관처럼 모든 자리에 8 을 깔아 둔다
        if (theme.Style.GhostDigits && ghost) layers.Children.Add(Line(Regex.Replace(number, @"\d", "8"), theme.Colors.Track.Brush(), Brushes.Transparent));
        layers.Children.Add(Line(number, ink.Brush, ink.Brush).Glow(ink.Glow, theme.GlowRadius));
        return layers;
    }

    /// <summary>막대. 칸 막대는 12칸이고 끝 세 칸은 다른 색이다.</summary>
    private static FrameworkElement LevelBar(DeckTheme theme, double level, Color ink, bool on, bool tall)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var litFill = on && s.Lit == DeckTheme.Lit.Fill;
        level = Math.Clamp(level, 0, 1);
        if (s.Level == DeckTheme.Level.Segments)
        {
            var bevel = s.Depth == Depth.Bevel;
            var recolor = litFill && !bevel;
            var filled = (int)Math.Round(level * 12, MidpointRounding.AwayFromZero);
            var segments = new Grid { Margin = new Thickness(bevel ? 3 : 0) };
            for (var i = 0; i < 12; i++)
            {
                if (i > 0) segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
                segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Color color = i >= filled
                    ? bevel ? Colors.Transparent : recolor ? Color.FromArgb((byte)(ink.A * 0.2), ink.R, ink.G, ink.B) : c.Track.ToColor()
                    : recolor ? ink : i >= 9 ? (c.Peak ?? c.LevelFill).ToColor() : c.LevelFill.ToColor();
                var segment = new Rectangle { Fill = Ui.Brush(color) };
                if (i < filled && !on && s.Glow == DeckTheme.Glow.All) segment.Glow(c.Glow?.ToColor(), 2);
                Grid.SetColumn(segment, segments.ColumnDefinitions.Count - 1);
                segments.Children.Add(segment);
            }
            var bar = new Grid { Height = bevel ? (tall ? 22 : 15) : (tall ? 14 : 8) };
            if (bevel)
            {
                bar.Children.Add(new Rectangle { Fill = c.Track.Brush() });
                bar.Children.Add(Bevel(c.Edge.ToColor(), Colors.White, Colors.Black, BevelLight, topLeftOnTop: true));
            }
            bar.Children.Add(segments);
            return bar;
        }
        var solid = new Rectangle { Fill = Ui.Brush(litFill ? ink : c.LevelFill.ToColor()) };
        var fill = Ui.Row(0, Ui.Fill(solid, level), Ui.Fill(null, 1 - level));
        if (s.Level == DeckTheme.Level.Bar && s.Depth is Depth.Flat or Depth.Offset)
        {
            // 평면과 그림자 방식의 막대는 테두리를 두른다
            const double border = 2;
            // 테두리가 기기 픽셀에 안 맞으면 채움과 맞닿은 곳에 틈이 비친다. 채움을 테두리 밑까지 넓힌다.
            solid.Margin = new Thickness(-border / 2, -border / 2, 0, -border / 2);
            var inner = new Grid { Margin = new Thickness(border) };
            if (s.Dither) inner.Children.Add(new Rectangle { Height = 4, Fill = Dots((litFill ? c.LitInk : c.Ink).ToColor()) });
            inner.Children.Add(fill);
            return new Grid
            {
                Height = tall ? 16 : 10,
                Children = { new Rectangle { Fill = c.Track.Brush() }, inner, new Border { BorderBrush = Ui.Brush(ink), BorderThickness = new Thickness(border) } },
            };
        }
        if (s.Depth == Depth.Gloss)
        {
            // 젤 막대: 위아래로 칠하고 위쪽에 광택
            var gel = tall ? 12.0 : 8.0;
            var round = new CornerRadius(gel / 2);
            var filled = new Grid
            {
                Children =
                {
                    new Border { Background = new LinearGradientBrush(c.LevelFill.ToColor(), (c.LitBottom ?? c.LevelFill).ToColor(), 90), CornerRadius = round },
                    new Border
                    {
                        Background = Ui.Brush(Color.FromArgb(102, 255, 255, 255)),
                        CornerRadius = new CornerRadius(gel * 0.2),
                        Height = gel * 0.35,
                        VerticalAlignment = VerticalAlignment.Top,
                        Margin = new Thickness(gel / 4, 1, gel / 4, 0),
                    },
                },
            };
            return new Grid
            {
                Height = gel,
                Children = { new Border { Background = c.Track.Brush(), CornerRadius = round }, Ui.Row(0, Ui.Fill(filled, level), Ui.Fill(null, 1 - level)) },
            };
        }
        var height = tall ? 10.0 : 6.0;
        var capsule = new CornerRadius(height / 2);
        var track = new Border { Background = c.Track.Brush(), CornerRadius = capsule };
        var filling = Ui.Row(0,
            Ui.Fill(new Border { Background = Ui.Brush(litFill ? ink : c.LevelFill.ToColor()), CornerRadius = capsule }, level),
            Ui.Fill(null, 1 - level));
        return new Grid { Height = height, Children = { track, filling } };
    }

    // MARK: - 아이콘

    public static FrameworkElement Icon(DeckTheme theme, KeyIcon icon, double size, Ink ink)
    {
        var box = new Grid { Width = size, Height = size };
        switch (icon)
        {
            case KeyIcon.Symbol symbol:
                // 덱에는 정사각형의 75% 를 채운 그림이 간다
                if (SymbolGeometry(symbol.Name) is { } geometry)
                {
                    box.Children.Add(new Path { Data = geometry, Fill = ink.Brush, Stretch = Stretch.Uniform, Width = size * 0.75, Height = size * 0.75 }.Glow(ink.Glow, 1.5));
                }
                break;
            default:
                if (ThemedImages.Image(icon, theme) is { } image)
                {
                    var view = new Image { Source = image, Stretch = Stretch.Uniform };
                    RenderOptions.SetBitmapScalingMode(view, theme.Style.PixelFont ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
                    box.Children.Add(view);
                }
                break;
        }
        return box;
    }

    private static readonly Dictionary<string, Geometry?> SymbolCache = [];

    /// <summary>기호의 모양 (24×24 칸). 음악 위젯의 음표는 덱에 아이콘이 없어 여기서 그린다.</summary>
    public static Geometry? SymbolGeometry(string name)
    {
        if (SymbolCache.TryGetValue(name, out var cached)) return cached;
        // F0 은 짝수-홀수 규칙이다
        Geometry? geometry = name == "music.note" ? NoteGeometry() : Symbols.Path(name) is { } path ? Geometry.Parse("F0 " + path) : null;
        if (geometry is { IsFrozen: false, CanFreeze: true }) geometry.Freeze();
        SymbolCache[name] = geometry;
        return geometry;
    }

    /// <summary>기호 아이콘 한 개 (목록과 키 정보에 쓴다). 테마와 상관없이 글자색으로 칠한다.</summary>
    public static FrameworkElement SymbolView(string name, double size)
    {
        var path = new Path { Data = SymbolGeometry(name), Stretch = Stretch.Uniform, Width = size, Height = size };
        return path.Res(Shape.FillProperty, "TextFillColorPrimaryBrush");
    }

    public static Geometry TransportGeometry(TransportGlyph glyph, double side)
    {
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        void Bar(double x, double y, double w, double h, double r) => group.Children.Add(new RectangleGeometry(new Rect(x, y, w, h), r, r));
        void Triangle(params Point[] points)
        {
            var figure = new PathFigure { StartPoint = points[0], IsClosed = true, IsFilled = true };
            foreach (var p in points.Skip(1)) figure.Segments.Add(new LineSegment(p, true));
            group.Children.Add(new PathGeometry([figure]));
        }
        switch (glyph)
        {
            case TransportGlyph.Previous:
                Bar(5, 6, 2.4, 12, 1);
                Triangle(new(19, 6.6), new(19, 17.4), new(9.6, 12));
                break;
            case TransportGlyph.Play:
                Triangle(new(8.4, 5.4), new(8.4, 18.6), new(18.6, 12));
                break;
            case TransportGlyph.Pause:
                Bar(6.5, 5.5, 4, 13, 1.2);
                Bar(13.5, 5.5, 4, 13, 1.2);
                break;
            case TransportGlyph.Next:
                Bar(16.6, 6, 2.4, 12, 1);
                Triangle(new(5, 6.6), new(5, 17.4), new(14.4, 12));
                break;
        }
        group.Transform = new ScaleTransform(side / 24, side / 24);
        group.Freeze();
        return group;
    }

    public static FrameworkElement Transport(TransportGlyph glyph, Ink ink, double size = 26)
    {
        // 세모의 모서리를 둥글게 하려고 같은 색으로 테를 두른다
        var path = new Path
        {
            Data = TransportGeometry(glyph, size),
            Fill = ink.Brush,
            Stroke = ink.Brush,
            StrokeThickness = size / 24 * 1.4,
            StrokeLineJoin = PenLineJoin.Round,
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return path.Glow(ink.Glow, 1.4);
    }

    /// <summary>음표. 24×24 칸에 그린 것이다.</summary>
    private static Geometry NoteGeometry()
    {
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        group.Children.Add(new EllipseGeometry(new Rect(4.9, 14.9, 5.2, 5.2)));
        group.Children.Add(new EllipseGeometry(new Rect(13.9, 12.9, 5.2, 5.2)));
        group.Children.Add(new RectangleGeometry(new Rect(8.9, 5.5, 1.4, 12)));
        group.Children.Add(new RectangleGeometry(new Rect(17.9, 3.5, 1.4, 12)));
        var flag = new PathFigure { StartPoint = new Point(8.9, 5.5), IsClosed = true, IsFilled = true };
        flag.Segments.Add(new PolyLineSegment([new Point(19.3, 3.5), new Point(19.3, 6.5), new Point(8.9, 8.5)], true));
        group.Children.Add(new PathGeometry([flag]));
        return group;
    }

    /// <summary>음표 그림 (24×24 칸을 size 에 맞춘다)</summary>
    public static FrameworkElement Note(Color color, double size)
    {
        var geometry = NoteGeometry();
        geometry.Transform = new ScaleTransform(size / 24, size / 24);
        return new Path { Data = geometry, Fill = Ui.Brush(color), Width = size, Height = size };
    }

    // MARK: - 선과 무늬

    /// <summary>상자 안쪽에 두르는 테두리. dash 는 Swift 처럼 길이(dp)로 준다. left 면 왼쪽만 둥글다 (Corners.Left).</summary>
    public static FrameworkElement InsetFrame(Color color, double width, double radius, double[]? dash = null, bool left = false)
    {
        // WPF 의 점선 길이는 선 굵기의 배수다
        var dashes = dash is not null && width > 0 ? new DoubleCollection(dash.Select(d => d / width)) : null;
        if (left && width > 0)
        {
            var pen = new Pen(Ui.Brush(color), width) { DashStyle = dashes is null ? DashStyles.Solid : new DashStyle(dashes, 0) };
            pen.Freeze();
            return new Painted((dc, size) =>
            {
                if (size.Width <= width || size.Height <= width) return;
                var half = width / 2;
                dc.DrawGeometry(null, pen, OneSided(new Rect(half, half, size.Width - width, size.Height - width), Math.Max(0, radius - half)));
            });
        }
        var frame = new Rectangle
        {
            Stroke = Ui.Brush(color),
            StrokeThickness = width,
            RadiusX = Math.Max(0, radius - width / 2),
            RadiusY = Math.Max(0, radius - width / 2),
            Visibility = width > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        if (dashes is not null) frame.StrokeDashArray = dashes;
        return frame;
    }

    /// <summary>왼쪽만 radius 로 둥글고 오른쪽은 거의 각진 사각형 (Corners.Left)</summary>
    private static Geometry OneSided(Rect rect, double radius)
    {
        var big = new Size(radius, radius);
        var small = new Size(Math.Min(radius, 4), Math.Min(radius, 4));
        return RoundRect(rect, big, small, small, big);
    }

    /// <summary>모서리마다 반지름(가로, 세로)이 다른 둥근 사각형. 반지름이 변보다 길면 Skia 처럼 모두 같은 비율로 줄인다.</summary>
    private static Geometry RoundRect(Rect r, Size topLeft, Size topRight, Size bottomRight, Size bottomLeft)
    {
        double[] fits =
        [
            1,
            r.Width / (topLeft.Width + topRight.Width), r.Width / (bottomLeft.Width + bottomRight.Width),
            r.Height / (topLeft.Height + bottomLeft.Height), r.Height / (topRight.Height + bottomRight.Height),
        ];
        var k = fits.Where(double.IsFinite).Min();
        Size Fit(Size s) => new(s.Width * k, s.Height * k);
        var (tl, tr, br, bl) = (Fit(topLeft), Fit(topRight), Fit(bottomRight), Fit(bottomLeft));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(r.Left + tl.Width, r.Top), true, true);
            g.LineTo(new Point(r.Right - tr.Width, r.Top), true, false);
            g.ArcTo(new Point(r.Right, r.Top + tr.Height), tr, 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(r.Right, r.Bottom - br.Height), true, false);
            g.ArcTo(new Point(r.Right - br.Width, r.Bottom), br, 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(r.Left + bl.Width, r.Bottom), true, false);
            g.ArcTo(new Point(r.Left, r.Bottom - bl.Height), bl, 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(r.Left, r.Top + tl.Height), true, false);
            g.ArcTo(new Point(r.Left + tl.Width, r.Top), tl, 0, false, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>크기에 맞춰 직접 그리는 그림 (Compose 의 drawBehind). 크기가 바뀌면 다시 그린다.</summary>
    private sealed class Painted(Action<DrawingContext, Size> paint) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => paint(dc, RenderSize);
    }

    /// <summary>베벨: 위·왼쪽과 아래·오른쪽에 두 줄씩. 모서리에서 어느 쪽이 위에 오는지도 정한다.</summary>
    private static UIElement Bevel(Color outerTopLeft, Color outerBottomRight, Color innerTopLeft, Color innerBottomRight, bool topLeftOnTop) =>
        topLeftOnTop
            ? Ui.Layers(
                InsetLines(innerBottomRight, topLeft: false, Hairline * 2),
                InsetLines(innerTopLeft, topLeft: true, Hairline * 2),
                InsetLines(outerBottomRight, topLeft: false, Hairline),
                InsetLines(outerTopLeft, topLeft: true, Hairline))
            : Ui.Layers(
                InsetLines(innerTopLeft, topLeft: true, Hairline * 2),
                InsetLines(innerBottomRight, topLeft: false, Hairline * 2),
                InsetLines(outerTopLeft, topLeft: true, Hairline),
                InsetLines(outerBottomRight, topLeft: false, Hairline));

    private static UIElement InsetLines(Color color, bool topLeft, double width)
    {
        var brush = Ui.Brush(color);
        var vertical = topLeft ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        var horizontal = topLeft ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        return Ui.Layers(
            new Rectangle { Fill = brush, Height = width, VerticalAlignment = vertical },
            new Rectangle { Fill = brush, Width = width, HorizontalAlignment = horizontal });
    }

    /// <summary>위쪽 안에 드리운 그림자</summary>
    private static Grid SunkenTop(Color color, double depth) => new()
    {
        Children =
        {
            new Rectangle
            {
                Height = depth,
                VerticalAlignment = VerticalAlignment.Top,
                Fill = new LinearGradientBrush(color, Color.FromArgb(0, color.R, color.G, color.B), 90),
            },
        },
    };

    /// <summary>size 칸마다 같은 무늬를 되풀이하는 붓</summary>
    private static DrawingBrush Tile(double size, Color color, Geometry shape, Color? background = null) =>
        Tile(size, background is { } b ? [(b, new RectangleGeometry(new Rect(0, 0, size, size))), (color, shape)] : [(color, shape)]);

    /// <summary>size 칸마다 같은 무늬를 되풀이하는 붓. 모양을 차례로 칠한다.</summary>
    private static DrawingBrush Tile(double size, params (Color Color, Geometry Shape)[] shapes)
    {
        var group = new DrawingGroup();
        // 칸 크기를 정하려고 칸 전체를 먼저 깐다
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))));
        foreach (var (color, shape) in shapes) group.Children.Add(new GeometryDrawing(Ui.Brush(color), null, shape));
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, size, size),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, size, size),
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>회색 대신 쓰는 점 무늬 (전자잉크 테마)</summary>
    private static Brush Dots(Color color) => Tile(4, color, new EllipseGeometry(new Point(2, 2), 0.8, 0.8));

    /// <summary>베벨 키가 켜졌을 때의 바둑판 면</summary>
    private static Brush Checker(Color color) => Tile(2, Colors.White,
        new GeometryGroup { Children = { new RectangleGeometry(new Rect(1, 0, 1, 1)), new RectangleGeometry(new Rect(0, 1, 1, 1)) } }, color);

    /// <summary>되풀이하는 질감. 판에 까는지 화면을 덮는지는 DeckTheme.UnderKeys 가 정한다. 없으면 null.</summary>
    private static Brush? TextureBrush(DeckTheme.Texture texture)
    {
        switch (texture)
        {
            case DeckTheme.Texture.Mesh:
                return Tile(3, Color.FromArgb(153, 0, 0, 0), new EllipseGeometry(new Point(1.5, 1.5), 0.55, 0.55));
            case DeckTheme.Texture.Pixels:
                return Tile(3, Color.FromArgb(33, 15, 56, 15),
                    new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 3, 1)), new RectangleGeometry(new Rect(0, 0, 1, 3)) } });
            case DeckTheme.Texture.Crt:
                return Tile(3, Color.FromArgb(82, 0, 0, 0), new RectangleGeometry(new Rect(0, 0, 3, 1)));
            case DeckTheme.Texture.Grain:
            {
                // 종이 결: 점마다 진하기가 다른 검정
                const int side = 128;
                var random = new Random(7);
                var pixels = new byte[side * side * 4];
                for (var i = 3; i < pixels.Length; i += 4) pixels[i] = (byte)(random.NextDouble() * 0.2 * 255);
                return PixelTile(side, side, pixels);
            }
            case DeckTheme.Texture.Brushed:
            {
                // 가로로 긴 결. 줄마다 밝기와 길이를 조금씩 다르게 한다.
                const int width = 512, height = 128;
                var random = new Random(11);
                var pixels = new byte[width * height * 4];
                for (var y = 0; y < height; y++)
                {
                    var light = random.Next(2) == 0;
                    for (var x = 0; x < width;)
                    {
                        var length = 30 + random.Next(160);
                        var alpha = (byte)(random.NextDouble() * (light ? 0.3 : 0.07) * 255);
                        // 미리 곱한 색이라 흰색은 색 성분이 알파와 같다
                        var tone = light ? alpha : (byte)0;
                        for (var i = x; i < Math.Min(width, x + length); i++)
                        {
                            var p = (y * width + i) * 4;
                            pixels[p] = pixels[p + 1] = pixels[p + 2] = tone;
                            pixels[p + 3] = alpha;
                        }
                        x += length;
                    }
                }
                return PixelTile(width, height, pixels);
            }
            case DeckTheme.Texture.Grid:
            {
                // 모눈: 10 마다 옅은 선, 50 마다 진한 선
                var minor = new GeometryGroup { FillRule = FillRule.Nonzero };
                for (var i = 1; i < 5; i++)
                {
                    minor.Children.Add(new RectangleGeometry(new Rect(i * 10, 0, 1, 50)));
                    minor.Children.Add(new RectangleGeometry(new Rect(0, i * 10, 50, 1)));
                }
                var major = new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 1, 50)), new RectangleGeometry(new Rect(1, 0, 49, 1)) } };
                return Tile(50, (Color.FromArgb(18, 255, 255, 255), minor), (Color.FromArgb(51, 255, 255, 255), major));
            }
            case DeckTheme.Texture.Pinstripe:
                return Tile(4, Color.FromArgb(140, 255, 255, 255), new RectangleGeometry(new Rect(0, 0, 4, 2)));
            default:
                return null;
        }
    }

    /// <summary>기기 픽셀(밀도 1.75)로 만든 그림을 덱과 같은 크기로 되풀이하는 붓. 색은 미리 곱한 BGRA 다.</summary>
    private static ImageBrush PixelTile(int width, int height, byte[] pixels)
    {
        const double density = 1.75;
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        image.Freeze();
        var brush = new ImageBrush(image)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, width / density, height / density),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill,
        };
        brush.Freeze();
        return brush;
    }

    /// <summary>판의 바탕: 바탕색이나 위에서 아래로 칠한 그라데이션 (plate)</summary>
    public static Brush PlateBrush(DeckTheme theme)
    {
        if (theme.Colors.PlateGradient is not { Length: > 0 } colors) return theme.Colors.Plate.Brush();
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (var i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(colors[i].ToColor(), colors.Length > 1 ? (double)i / (colors.Length - 1) : 0));
        brush.Freeze();
        return brush;
    }

    /// <summary>판에 까는 질감. 키 아래에 둔다. size 는 화면 크기다. 없으면 null.</summary>
    public static UIElement? PlateTexture(DeckTheme theme, Size size)
    {
        var texture = theme.Style.Texture;
        if (!DeckTheme.UnderKeys(texture)) return null;
        if (texture == DeckTheme.Texture.Horizon) return Horizon(theme, size);
        return TextureBrush(texture) is { } brush ? Cover(brush) : null;
    }

    /// <summary>질감을 칠한 덮개. 점으로 만든 무늬(ImageBrush)는 덱처럼 또렷하게 늘린다. 부드럽게 늘리면 결이 흐려진다.</summary>
    private static Rectangle Cover(Brush brush)
    {
        var cover = new Rectangle { IsHitTestVisible = false, Fill = brush };
        if (brush is ImageBrush) RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.NearestNeighbor);
        return cover;
    }

    /// <summary>화면 전체를 덮는 질감. 없으면 null.</summary>
    public static UIElement? ScreenTexture(DeckTheme theme)
    {
        var texture = theme.Style.Texture;
        if (DeckTheme.UnderKeys(texture) || TextureBrush(texture) is not { } brush) return null;
        var cover = Cover(brush);
        if (texture != DeckTheme.Texture.Crt) return cover;
        // 둥근 화면처럼 가장자리를 어둡게. 화면 비율대로 늘린 원이다.
        var clear = Color.FromArgb(0, 0, 0, 0);
        var vignette = new RadialGradientBrush
        {
            RadiusX = 0.65,
            RadiusY = 0.65,
            GradientStops = { new GradientStop(clear, 0), new GradientStop(clear, 0.65), new GradientStop(Color.FromArgb(153, 0, 0, 0), 1) },
        };
        vignette.Freeze();
        return Ui.Layers(cover, new Rectangle { IsHitTestVisible = false, Fill = vignette });
    }

    /// <summary>지는 해와 지평선 격자. 해는 progress 에서 lit 으로, 격자는 edge 로 칠한다.</summary>
    private static UIElement Horizon(DeckTheme theme, Size size)
    {
        var c = theme.Colors;
        var (w, h) = (size.Width, size.Height);
        var line = h * 0.74;
        var r = w * 0.24;
        var sun = new Point(w / 2, line - r * 0.7);
        var depth = h - line;
        var canvas = new Canvas { Width = w, Height = h, ClipToBounds = true, IsHitTestVisible = false };
        void Add(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            canvas.Children.Add(element);
        }
        Add(new Ellipse { Width = r * 2, Height = r * 2, Fill = (c.Lit with { A = 0.45 }).Brush() }.Blur(18), sun.X - r, sun.Y - r);
        // 해는 지평선 위만 그린다. 아래로 갈수록 굵어지는 틈을 낸다.
        var gaps = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (var i = 0; i < 3; i++) gaps.Children.Add(new RectangleGeometry(new Rect(sun.X - r, sun.Y + r * (0.04 + i * 0.24), r * 2, r * (0.08 + i * 0.02))));
        var disc = Geometry.Combine(new EllipseGeometry(sun, r, r), gaps, GeometryCombineMode.Exclude, null);
        var sky = Geometry.Combine(disc, new RectangleGeometry(new Rect(0, 0, w, line)), GeometryCombineMode.Intersect, null);
        var glow = new LinearGradientBrush(c.Progress.ToColor(), c.Lit.ToColor(), new Point(0, sun.Y - r), new Point(0, sun.Y + r)) { MappingMode = BrushMappingMode.Absolute };
        Add(new Path { Data = sky, Fill = glow }, 0, 0);
        Add(new Rectangle { Width = w, Height = depth, Fill = c.Plate.Brush() }, 0, line);
        var grid = new GeometryGroup();
        for (var i = 1; i <= 8; i++)
        {
            var y = line + depth * (i / 8.0) * (i / 8.0);
            grid.Children.Add(new LineGeometry(new Point(0, y), new Point(w, y)));
        }
        var spacing = w / 6;
        for (var k = -6; k <= 6; k++) grid.Children.Add(new LineGeometry(new Point(w / 2 + k * spacing * 0.12, line), new Point(w / 2 + k * spacing * 1.4, h)));
        Add(new Path { Data = grid, Stroke = (c.Edge with { A = 0.85 }).Brush(), StrokeThickness = 1.5 }, 0, 0);
        Add(new Rectangle { Width = w, Height = depth * 0.3, Fill = new LinearGradientBrush((c.Lit with { A = 0.45 }).ToColor(), Color.FromArgb(0, 0, 0, 0), 90) }, 0, line);
        return canvas;
    }
}

/// <summary>앱 아이콘과 앨범 그림을 테마의 아이콘 처리대로 바꿔 둔다 (IconStore).</summary>
public static class ThemedImages
{
    private static readonly Dictionary<string, BitmapSource?> Cache = [];
    private const int Side = 128;

    public static BitmapSource? Image(KeyIcon icon, DeckTheme theme)
    {
        string id;
        Func<BitmapSource?> source;
        switch (icon)
        {
            case KeyIcon.App app:
                id = app.Path;
                source = () => Shell.Icon(app.Path, Side);
                break;
            case KeyIcon.Image image:
                id = "art:" + Convert.ToHexString(SHA256.HashData(image.Data));
                source = () => Decode(image.Data);
                break;
            default:
                return null;
        }
        var key = theme.Icons.Mode == DeckTheme.IconMode.Original ? id : $"{id}@{theme.Id}";
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var original = source();
        var made = original is null ? null : theme.Icons.Mode == DeckTheme.IconMode.Original ? original : Recolor(original, theme.Icons);
        if (Cache.Count > 200) Cache.Clear();
        // 셸이 아직 아이콘을 못 준 것은 기억하지 않아 다음에 다시 찾는다
        if (made is not null) Cache[key] = made;
        return made;
    }

    private static BitmapSource? Decode(byte[] data)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new System.IO.MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or System.IO.FileFormatException or System.IO.IOException)
        {
            return null;
        }
    }

    /// <summary>정사각형에 맞춰 그리고, 밝기만 남겨 테마 색으로 칠한다.</summary>
    private static BitmapSource Recolor(BitmapSource image, DeckTheme.IconStyle style)
    {
        var scale = Side / Math.Max(image.Width, image.Height);
        var (w, h) = (image.Width * scale, image.Height * scale);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(image, new Rect((Side - w) / 2, (Side - h) / 2, w, h));
        }
        var target = new RenderTargetBitmap(Side, Side, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var pixels = new byte[Side * Side * 4];
        target.CopyPixels(pixels, Side * 4, 0);
        var table = Enumerable.Range(0, 256).Select(i => style.Rgb(i / 255.0)).ToArray();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            double a = pixels[i + 3];
            if (a == 0) continue;
            // 미리 곱한 알파를 풀어 밝기를 구하고, 새 색에 다시 곱한다 (BGRA 순서)
            double b = pixels[i] / a, g = pixels[i + 1] / a, r = pixels[i + 2] / a;
            var luma = Math.Min(255, (int)((0.299 * r + 0.587 * g + 0.114 * b) * 255));
            var (nr, ng, nb) = table[luma];
            pixels[i] = (byte)(nb * a);
            pixels[i + 1] = (byte)(ng * a);
            pixels[i + 2] = (byte)(nr * a);
        }
        var result = BitmapSource.Create(Side, Side, 96, 96, PixelFormats.Pbgra32, null, pixels, Side * 4);
        result.Freeze();
        return result;
    }
}
