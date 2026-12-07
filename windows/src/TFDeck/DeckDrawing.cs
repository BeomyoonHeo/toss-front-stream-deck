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
public sealed record Ink(Color Color, Color? Glow)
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

    /// <summary>둥근 면</summary>
    private static Border Rounded(Color color, double radius) => new() { Background = Ui.Brush(color), CornerRadius = new CornerRadius(radius) };

    private static T Offset<T>(this T element, double x, double y) where T : UIElement
    {
        element.RenderTransform = new TranslateTransform(x, y);
        return element;
    }

    /// <summary>키의 면. 입체 방식과 켜짐 방식에 따라 그린다 (keyFace).</summary>
    public static UIElement KeyFace(DeckTheme theme, Color face, bool on)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var radius = theme.Shape.KeyRadius;
        var border = theme.Shape.Border;
        var litFill = on && s.Lit == DeckTheme.Lit.Fill;
        var layers = new Grid();
        if (on && s.Glow == DeckTheme.Glow.All && c.Glow is { } glow) layers.Children.Add(Rounded(glow.ToColor(), radius).Blur(5));
        switch (s.Depth)
        {
            case Depth.Raised:
                layers.Children.Add(Rounded((litFill ? c.LitEdge ?? c.Edge : c.Edge).ToColor(), radius).Offset(0, 2));
                layers.Children.Add(Rounded(face, radius));
                break;
            case Depth.Flat:
                layers.Children.Add(Rounded(face, radius));
                layers.Children.Add(InsetFrame((litFill ? c.Lit : c.Edge).ToColor(), border, radius));
                break;
            case Depth.Offset:
                layers.Children.Add(Rounded(c.Edge.ToColor(), radius).Offset(4, 4));
                layers.Children.Add(Rounded(face, radius));
                layers.Children.Add(InsetFrame(c.Edge.ToColor(), border, radius));
                break;
            case Depth.Bevel:
                layers.Children.Add(new Rectangle { Fill = on ? Checker(c.Key.ToColor()) : Ui.Brush(face) });
                layers.Children.Add(on
                    ? Bevel(Colors.Black, Colors.White, c.Edge.ToColor(), BevelLight, topLeftOnTop: true)
                    : Bevel(Colors.White, Colors.Black, BevelLight, c.Edge.ToColor(), topLeftOnTop: false));
                break;
        }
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

    /// <summary>빈칸 (wellFace)</summary>
    public static UIElement WellFace(DeckTheme theme)
    {
        var c = theme.Colors;
        var radius = theme.Shape.KeyRadius;
        var layers = new Grid();
        layers.Children.Add(Rounded(c.Well.ToColor(), radius));
        if (theme.Style.Dither) layers.Children.Add(new Border { Background = Dots(c.Ink.ToColor()), CornerRadius = new CornerRadius(radius) });
        switch (theme.Style.Depth)
        {
            case Depth.Raised:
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

    /// <summary>미디어 표시창과 안내문의 면 (windowFace). 테두리 안쪽을 잘라 content 를 넣는다.</summary>
    public static UIElement WindowFace(DeckTheme theme, UIElement content)
    {
        var c = theme.Colors;
        var radius = theme.Shape.WindowRadius;
        var border = theme.Shape.Border;
        var depth = theme.Style.Depth;
        var framed = depth is Depth.Flat or Depth.Offset;
        var layers = new Grid();
        if (depth == Depth.Offset) layers.Children.Add(Rounded(c.Edge.ToColor(), radius).Offset(4, 4));
        layers.Children.Add(Rounded(c.Glass.ToColor(), radius));
        switch (depth)
        {
            case Depth.Raised: layers.Children.Add(SunkenTop(Color.FromArgb(128, 0, 0, 0), 5).ClipRounded(radius)); break;
            case Depth.Flat or Depth.Offset: layers.Children.Add(InsetFrame(c.Edge.ToColor(), border, radius)); break;
            case Depth.Bevel: layers.Children.Add(Bevel(c.Edge.ToColor(), Colors.White, Colors.Black, BevelLight, topLeftOnTop: true)); break;
        }
        var inset = framed ? border : 0;
        layers.Children.Add(new Border { Child = content, Margin = new Thickness(inset) }.ClipRounded(Math.Max(0, radius - inset)));
        return layers;
    }

    /// <summary>키 하나의 틀. 면을 그리고 안쪽 색을 정해 content 에 넘긴다 (KeyFrame).</summary>
    public static UIElement KeyFrame(DeckTheme theme, Func<Ink, UIElement> content, bool on = false, int index = 0)
    {
        var c = theme.Colors;
        var s = theme.Style;
        var litFill = on && s.Lit == DeckTheme.Lit.Fill;
        var face = litFill ? c.Lit : c.KeyPalette is { Length: > 0 } palette ? palette[index % palette.Length] : c.Key;
        var color = !on ? c.Ink : s.Lit == DeckTheme.Lit.Fill ? c.LitInk : c.Lit;
        var glowing = s.Glow switch
        {
            DeckTheme.Glow.All => !on,
            DeckTheme.Glow.Lit => on,
            _ => false,
        };
        var inside = content(new Ink(color.ToColor(), glowing ? c.Glow?.ToColor() : null));
        return Ui.Layers(KeyFace(theme, face.ToColor(), on), new Border { Child = inside, Margin = new Thickness(theme.Shape.Border) });
    }

    /// <summary>레이아웃의 키 (DeckKey). 값이나 막대가 있으면 계기처럼, 없으면 아이콘과 이름만 그린다.</summary>
    public static UIElement KeyView(DeckTheme theme, DeckType type, Appearance look, KeyIcon? icon, int index, bool compact, int w, int h)
    {
        var on = look.On == true;
        var big = w >= 2 && h >= 2;
        var scale = big ? 1.6 : h >= 2 ? 1.25 : 1;
        return KeyFrame(theme, ink =>
        {
            if (look.Value is null && look.Level is null)
            {
                var tint = icon?.Tinted == true;
                var size = (tint ? (compact ? 28 : 34) : (compact ? 40 : 48)) * scale;
                var iconView = icon is null ? null : Icon(theme, icon, size, ink);
                if (w >= 2 && h == 1)
                {
                    var row = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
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
                    stack.Margin = new Thickness(10, compact ? 8 : 10, 10, compact ? 8 : 10);
                });
            }
            var grow = big ? 1.4 : 1;
            var head = new DockPanel();
            if (icon is not null) head.Children.Add(Icon(theme, icon, 16 * (big ? 1.3 : 1), ink).With(i => i.Margin = new Thickness(0, 0, look.Label is null ? 0 : 6, 0)));
            if (look.Label is { } name) head.Children.Add(LabelText(name, type.Label(big ? 1.2 : 1), ink, theme));
            // 숫자는 이름과 막대 사이에 남는 자리를 쓴다
            var number = look.Value is { } value
                ? NumberText(value, theme, type, ink, compact, ghost: !(on && theme.Style.Lit == DeckTheme.Lit.Fill), scale)
                    .With(n => n.VerticalAlignment = look.Level is null ? VerticalAlignment.Bottom : VerticalAlignment.Center)
                : null;
            var level = look.Level is { } l ? LevelBar(theme, l, ink.Color, on, tall: big) : null;
            return Ui.Column(0, (head, GridLength.Auto), (number, new GridLength(1, GridUnitType.Star)), (level, GridLength.Auto)).With(g =>
                g.Margin = new Thickness((compact ? 11 : 12) * grow, (compact ? 8 : 11) * grow, (compact ? 11 : 12) * grow, (compact ? 10 : 12) * grow));
        }, on, index);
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
        var fill = Ui.Row(0,
            Ui.Fill(new Rectangle { Fill = Ui.Brush(litFill ? ink : c.LevelFill.ToColor()) }, level),
            Ui.Fill(null, 1 - level));
        if (s.Depth is Depth.Flat or Depth.Offset)
        {
            // 평면과 그림자 방식의 막대는 테두리를 두른다
            const double border = 2;
            var inner = new Grid { Margin = new Thickness(border) };
            if (s.Dither) inner.Children.Add(new Rectangle { Height = 4, Fill = Dots((litFill ? c.LitInk : c.Ink).ToColor()) });
            inner.Children.Add(fill);
            return new Grid
            {
                Height = tall ? 16 : 10,
                Children = { new Rectangle { Fill = c.Track.Brush() }, inner, new Border { BorderBrush = Ui.Brush(ink), BorderThickness = new Thickness(border) } },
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

    /// <summary>상자 안쪽에 두르는 테두리. dash 는 Swift 처럼 길이(dp)로 준다.</summary>
    public static Shape InsetFrame(Color color, double width, double radius, double[]? dash = null)
    {
        var frame = new Rectangle
        {
            Stroke = Ui.Brush(color),
            StrokeThickness = width,
            RadiusX = Math.Max(0, radius - width / 2),
            RadiusY = Math.Max(0, radius - width / 2),
            Visibility = width > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        // WPF 의 점선 길이는 선 굵기의 배수다
        if (dash is not null && width > 0) frame.StrokeDashArray = new DoubleCollection(dash.Select(d => d / width));
        return frame;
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
    private static DrawingBrush Tile(double size, Color color, Geometry shape, Color? background = null)
    {
        var group = new DrawingGroup();
        // 칸 크기를 정하려고 칸 전체를 먼저 깐다
        group.Children.Add(new GeometryDrawing(background is { } b ? Ui.Brush(b) : Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))));
        group.Children.Add(new GeometryDrawing(Ui.Brush(color), null, shape));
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
    private static Brush Dots(Color color) => Tile(4, color, new EllipseGeometry(new Point(2, 2), 0.45, 0.45));

    /// <summary>베벨 키가 켜졌을 때의 바둑판 면</summary>
    private static Brush Checker(Color color) => Tile(2, Colors.White,
        new GeometryGroup { Children = { new RectangleGeometry(new Rect(1, 0, 0.5, 0.5)), new RectangleGeometry(new Rect(0, 1, 0.5, 0.5)) } }, color);

    /// <summary>화면 전체를 덮는 질감. 없으면 null.</summary>
    public static UIElement? Texture(DeckTheme theme) => theme.Style.Texture switch
    {
        DeckTheme.Texture.Mesh => new Rectangle { IsHitTestVisible = false, Fill = Tile(3, Color.FromArgb(153, 0, 0, 0), new EllipseGeometry(new Point(1.5, 1.5), 0.32, 0.32)) },
        DeckTheme.Texture.Pixels => new Rectangle
        {
            IsHitTestVisible = false,
            Fill = Tile(3, Color.FromArgb(33, 15, 56, 15),
                new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, 3, 0.6)), new RectangleGeometry(new Rect(0, 0, 0.6, 3)) } }),
        },
        _ => null,
    };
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
