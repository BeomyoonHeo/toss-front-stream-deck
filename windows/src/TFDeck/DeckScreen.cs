using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using TFDeck.Deck;
using Key = TFDeck.Deck.Key;

namespace TFDeck.App;

// 덱 화면 (kiosk/…/ui/DeckScreen.kt, Grid.kt, Media.kt). 크기와 배치는 모든 테마에서 같다.

/// <summary>덱 화면의 크기 (dp). 800×1280 px 에 밀도 1.75 다.</summary>
public static class DeckSize
{
    public static Size Base(bool landscape) => landscape ? new Size(731, 457) : new Size(457, 731);
    public const double Padding = 12;
    public const double Legend = 26;
    public const double Gap = 10;

    /// <summary>화면 왼쪽 위에서 칸의 왼쪽 위까지</summary>
    public static Point GridOrigin(bool legend) => new(Padding, Padding + (legend ? Legend + Gap : 0));
}

/// <summary>칸 크기와 위치</summary>
public readonly record struct DeckGeometry(int Columns, int Rows, Size CellSize)
{
    public static DeckGeometry Of(int columns, int rows, Size area) => new(columns, rows, new Size(
        (area.Width - DeckSize.Gap * (columns - 1)) / columns,
        (area.Height - DeckSize.Gap * (rows - 1)) / rows));

    public bool Compact => CellSize.Height < 100;

    public Rect RectOf(int x, int y, int w = 1, int h = 1) => new(
        x * (CellSize.Width + DeckSize.Gap), y * (CellSize.Height + DeckSize.Gap),
        w * CellSize.Width + (w - 1) * DeckSize.Gap, h * CellSize.Height + (h - 1) * DeckSize.Gap);

    public Rect RectOf(Key k) => RectOf(k.X, k.Y, k.W, k.H);

    /// <summary>점 아래의 칸. 칸 사이 틈은 가까운 쪽으로 친다.</summary>
    public Cell CellAt(Point p) => new(
        (int)Math.Floor((p.X + DeckSize.Gap / 2) / (CellSize.Width + DeckSize.Gap)),
        (int)Math.Floor((p.Y + DeckSize.Gap / 2) / (CellSize.Height + DeckSize.Gap)));

    /// <summary>그리드 둘레를 조금 벗어나도 그리드 위로 본다.</summary>
    public bool Over(Point p, double margin = 24)
    {
        var size = RectOf(0, 0, Columns, Rows).Size;
        return p.X > -margin && p.Y > -margin && p.X < size.Width + margin && p.Y < size.Height + margin;
    }
}

/// <summary>미리 보기에 그릴 키 하나</summary>
/// <param name="Index">테마의 키 색을 고르는 번호. 끄는 동안 색이 바뀌지 않게 키마다 정해 둔다.</param>
public sealed record ShownKey(Key Key, Appearance Look, KeyIcon? Icon, int Index, bool Faded = false);

/// <summary>음악 위젯에 그릴 것</summary>
/// <param name="At">Info 를 받은 때</param>
public sealed record MediaShown(MediaInfo Info, byte[]? Artwork, DateTimeOffset At);

public sealed record LegendInfo(string Text, bool Online, int Pages, int Page);

/// <summary>덱 화면 하나를 그리는 데 필요한 것</summary>
/// <param name="Legend">null 이면 맨 윗줄을 그리지 않는다 (테마 견본)</param>
/// <param name="Size">화면 크기 (dp)</param>
/// <param name="Stats">시스템 위젯의 칸. null 이면 아직 받지 못했다.</param>
public sealed record DeckScene(DeckTheme Theme, int Columns, int Rows, IReadOnlyList<ShownKey> Keys, MediaShown? Media, LegendInfo? Legend, Size Size,
    IReadOnlyList<Stat>? Stats = null);

/// <summary>
/// 덱 화면 전체: 판, 맨 윗줄, 빈칸과 키. 크기는 dp 그대로이고, 줄여 보이려면 바깥에서 LayoutTransform 이나 Viewbox 를 쓴다.
/// Animate 면 자리가 바뀐 키를 0.2초 동안 옮겨 보인다.
/// </summary>
public sealed class DeckScreenView : Border
{
    private Dictionary<string, Rect> last = [];

    public bool Animate { get; init; }

    public DeckScreenView(DeckScene? scene = null)
    {
        SnapsToDevicePixels = false;
        if (scene is not null) Show(scene);
    }

    public void Show(DeckScene scene)
    {
        var theme = scene.Theme;
        var type = new DeckType(theme);
        Width = scene.Size.Width;
        Height = scene.Size.Height;
        Background = DeckDraw.PlateBrush(theme);

        var canvas = new Canvas();
        if (scene.Legend is { } legend)
        {
            var bar = Legend(theme, type, legend);
            bar.Width = scene.Size.Width - DeckSize.Padding * 2;
            Canvas.SetLeft(bar, DeckSize.Padding);
            Canvas.SetTop(bar, DeckSize.Padding);
            canvas.Children.Add(bar);
        }
        var origin = DeckSize.GridOrigin(scene.Legend is not null);
        var area = new Size(scene.Size.Width - DeckSize.Padding * 2, scene.Size.Height - origin.Y - DeckSize.Padding);
        var g = DeckGeometry.Of(scene.Columns, scene.Rows, area);

        var taken = new HashSet<(int, int)>(scene.Keys.SelectMany(k =>
            Enumerable.Range(k.Key.Y, k.Key.H).SelectMany(y => Enumerable.Range(k.Key.X, k.Key.W).Select(x => (x, y)))));
        for (var i = 0; i < scene.Rows * scene.Columns; i++)
        {
            var (x, y) = (i % scene.Columns, i / scene.Columns);
            if (taken.Contains((x, y))) continue;
            var r = g.RectOf(x, y);
            Place(canvas, new Border { Child = DeckDraw.WellFace(theme) }, origin, r);
        }

        var now = new Dictionary<string, Rect>();
        foreach (var k in scene.Keys)
        {
            var r = g.RectOf(k.Key);
            now[k.Key.Id] = r;
            var view = new Border { Child = KeyContent(theme, type, k, scene.Media, scene.Stats, g, r), Opacity = k.Faded ? 0.28 : 1 };
            Place(canvas, view, origin, r);
            if (Animate && last.TryGetValue(k.Key.Id, out var before) && before.TopLeft != r.TopLeft)
            {
                var shift = new TranslateTransform();
                view.RenderTransform = shift;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                var time = TimeSpan.FromSeconds(0.2);
                shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(before.X - r.X, 0, time) { EasingFunction = ease });
                shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(before.Y - r.Y, 0, time) { EasingFunction = ease });
            }
        }
        last = now;

        Child = Ui.Layers(DeckDraw.PlateTexture(theme, scene.Size), canvas, DeckDraw.ScreenTexture(theme));
    }

    /// <summary>칸 사각형에 둔다. 키와 빈칸은 아래 2dp 를 비운다 (덱과 같다).</summary>
    private static void Place(Canvas canvas, FrameworkElement view, Point origin, Rect r)
    {
        view.Width = r.Width;
        view.Height = Math.Max(0, r.Height - 2);
        Canvas.SetLeft(view, origin.X + r.X);
        Canvas.SetTop(view, origin.Y + r.Y);
        canvas.Children.Add(view);
    }

    /// <summary>키 하나의 그림. 음악·시스템·볼륨 위젯이면 위젯을 그린다.</summary>
    public static UIElement KeyContent(
        DeckTheme theme, DeckType type, ShownKey shown, MediaShown? media, IReadOnlyList<Stat>? stats, DeckGeometry geometry, Rect r)
    {
        var frame = new Size(r.Width, Math.Max(0, r.Height - 2));
        return shown.Key.Action.Kind switch
        {
            ActionKind.Media => MediaWidget(theme, type, media, shown.Key.W, shown.Key.H, shown.Key.Buttons ?? MediaButtons.Large, geometry.CellSize, frame),
            ActionKind.System => SystemWidget(theme, type, stats, shown.Key.W, shown.Key.H, shown.Index, frame),
            ActionKind.Volume => DeckDraw.VolumeWidget(theme, type, shown.Look, shown.Index, geometry.Compact, shown.Key.W, shown.Key.H),
            _ => DeckDraw.KeyView(theme, type, shown.Look, shown.Icon, shown.Index, geometry.Compact, shown.Key.W, shown.Key.H),
        };
    }

    /// <summary>맨 윗줄: 연결 상태와 쪽 점</summary>
    private static FrameworkElement Legend(DeckTheme theme, DeckType type, LegendInfo info)
    {
        if (theme.Colors.LegendBar is { Length: > 0 } bars) return LegendBar(theme, type, info, bars);
        var color = theme.Colors.Legend.ToColor();
        var brush = Ui.Brush(color);
        var glow = theme.Style.Glow == DeckTheme.Glow.All ? theme.GlowColor() : null;
        var dot = info.Online
            ? new Ellipse { Width = 7, Height = 7, Fill = brush }
            : new Ellipse { Width = 7, Height = 7, Stroke = brush, StrokeThickness = 1.5 };
        var text = new TextBlock { Text = info.Text, Foreground = brush, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        type.Small.Apply(text);
        text.Glow(glow, theme.GlowRadius);
        var status = Ui.Row(7, Ui.Auto(dot), Ui.Fill(text));
        Stack? dots = null;
        if (info.Pages > 1)
        {
            dots = Ui.HStack(6, Enumerable.Range(0, info.Pages)
                .Select(i => (UIElement)new Ellipse { Width = 6, Height = 6, Fill = brush, Opacity = i == info.Page ? 1 : 0.3, VerticalAlignment = VerticalAlignment.Center })
                .ToArray());
            dots.VerticalAlignment = VerticalAlignment.Center;
        }
        return Ui.Row(12, Ui.Fill(status), Ui.Auto(dots)).With(row =>
        {
            row.Height = DeckSize.Legend;
            row.Margin = new Thickness(4, 0, 4, 0);
        });
    }

    /// <summary>색 막대로 그린 맨 윗줄 (colors.legendBar). 막대 셋: 연결 상태, 빈 칸, 쪽 표시. 막대 위 글자는 ink 다.</summary>
    private static FrameworkElement LegendBar(DeckTheme theme, DeckType type, LegendInfo info, ThemeColor[] bars)
    {
        var ink = theme.Colors.Ink.Brush();
        const double round = 13;
        var dot = info.Online
            ? new Ellipse { Width = 7, Height = 7, Fill = ink }
            : new Ellipse { Width = 7, Height = 7, Stroke = ink, StrokeThickness = 1.5 };
        var text = new TextBlock { Text = info.Text, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        type.Small.Apply(text);
        var status = new Border
        {
            Background = bars[0].Brush(),
            CornerRadius = new CornerRadius(round, 0, 0, round),
            Padding = new Thickness(12, 0, 12, 0),
            Child = Ui.Row(7, Ui.Auto(dot), Ui.Fill(text)),
        };
        Stack? dots = null;
        if (info.Pages > 1)
        {
            dots = Ui.HStack(6, Enumerable.Range(0, info.Pages)
                .Select(i => (UIElement)new Ellipse { Width = 6, Height = 6, Fill = ink, Opacity = i == info.Page ? 1 : 0.35, VerticalAlignment = VerticalAlignment.Center })
                .ToArray());
            dots.HorizontalAlignment = HorizontalAlignment.Center;
            dots.VerticalAlignment = VerticalAlignment.Center;
        }
        var pages = new Border { Background = bars[2 % bars.Length].Brush(), CornerRadius = new CornerRadius(0, round, round, 0), Child = dots };
        return Ui.Row(6, Ui.Fill(status), Ui.Fixed(new Border { Background = bars[1 % bars.Length].Brush() }, 44), Ui.Fixed(pages, 70))
            .With(row => row.Height = DeckSize.Legend);
    }

    // MARK: - 시스템 위젯

    /// <summary>
    /// 크기로 칸 수가 정해진다 (규격의 '시스템 위젯'). 너비 1 이면 키 한 칸 높이에 둘씩 위아래로,
    /// 너비 2 이상이면 키 한 칸 높이에 한 줄로 ⌊너비×5÷3⌋ 개다. 값은 앞에서부터 들어가는 만큼만 그린다.
    /// </summary>
    private static UIElement SystemWidget(DeckTheme theme, DeckType type, IReadOnlyList<Stat>? stats, int w, int h, int index, Size frame)
    {
        if (stats is not { Count: > 0 })
        {
            return DeckDraw.KeyFrame(theme, ink =>
            {
                var text = new TextBlock
                {
                    Text = "컴퓨터 상태를 기다리고 있어요",
                    Foreground = ink.Brush,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10),
                };
                type.Small.Apply(text);
                return text.Glow(ink.Glow, theme.GlowRadius);
            }, index: index);
        }
        var (columns, rows) = Stat.Grid(w, h);
        var size = new Size(
            Math.Max(0, (frame.Width - DeckSize.Gap * (columns - 1)) / columns),
            Math.Max(0, (frame.Height - DeckSize.Gap * (rows - 1)) / rows));
        var canvas = new Canvas();
        foreach (var (stat, i) in stats.Take(columns * rows).Select((stat, i) => (stat, i)))
        {
            var tile = new Border { Width = size.Width, Height = size.Height, Child = DeckDraw.StatTile(theme, type, stat, index, low: size.Height < 80) };
            Canvas.SetLeft(tile, i % columns * (size.Width + DeckSize.Gap));
            Canvas.SetTop(tile, i / columns * (size.Height + DeckSize.Gap));
            canvas.Children.Add(tile);
        }
        return canvas;
    }

    // MARK: - 음악 위젯

    /// <summary>
    /// 크기에 따라 보이는 것이 다르다 (규격의 '음악 위젯').
    /// 1×1 은 재생/정지 키, 한 줄이면 표시창 옆에 재생 키(너비 5 이상이면 이전·다음도),
    /// 두 줄 이상이면 표시창 아래에 재생 키 줄(너비 2 이상이면 이전·다음도)이다. 재생 키 크기는 buttons 로 정한다.
    /// </summary>
    private static UIElement MediaWidget(DeckTheme theme, DeckType type, MediaShown? media, int w, int h, MediaButtons buttons, Size cell, Size frame)
    {
        // 규격의 음악 위젯 buttons 표: 두 줄 이상일 때 버튼 줄 높이와 칸 높이에 대한 한도, 한 줄일 때 칸 너비에 대한 버튼 너비, 그림 크기
        var (rowHeight, rowShare, widthShare, icon) = buttons switch
        {
            MediaButtons.Medium => (44.0, 0.42, 0.72, 22.0),
            MediaButtons.Small => (32.0, 0.3, 0.5, 18.0),
            _ => (56.0, 0.55, 1.0, 26.0),
        };
        UIElement Transport(TransportGlyph glyph) =>
            DeckDraw.KeyFrame(theme, ink => DeckDraw.Transport(glyph, ink, icon)).With(k => k.Opacity = media is null ? 0.4 : 1);
        var toggle = media?.Info.Playing == true ? TransportGlyph.Pause : TransportGlyph.Play;
        UIElement[] Keys(bool all) => all
            ? [Transport(TransportGlyph.Previous), Transport(toggle), Transport(TransportGlyph.Next)]
            : [Transport(toggle)];

        if (w == 1 && h == 1) return Transport(toggle);
        if (h >= 2)
        {
            var keysHeight = Math.Min(rowHeight, cell.Height * rowShare);
            var window = MediaWindow(theme, type, media, new Size(frame.Width, frame.Height - 12 - keysHeight));
            var row = Ui.Row(DeckSize.Gap, Keys(w >= 2).Select(k => Ui.Fill(k)).ToArray());
            return Ui.Column(12, Ui.Fill(window), (row, new GridLength(keysHeight)));
        }
        var keys = Keys(w >= 5);
        var keyWidth = cell.Width * widthShare;
        var side = MediaWindow(theme, type, media, new Size(frame.Width - keys.Length * (DeckSize.Gap + keyWidth), frame.Height));
        return Ui.Row(DeckSize.Gap, [Ui.Fill(side), .. keys.Select(k => Ui.Fixed(k, keyWidth))]);
    }

    private static UIElement MediaWindow(DeckTheme theme, DeckType type, MediaShown? media, Size size)
    {
        var inset = theme.Style.Depth is DeckTheme.Depth.Flat or DeckTheme.Depth.Offset or DeckTheme.Depth.Gloss ? theme.Shape.Border * 2 : 0;
        var bar = theme.Colors.WindowBar is null ? 0 : DeckDraw.WindowBar;
        var box = new Size(Math.Max(0, size.Width - inset - bar), Math.Max(0, size.Height - inset));
        return DeckDraw.WindowFace(theme, new MediaWindowView(theme, type, media, box));
    }
}

/// <summary>
/// 곡 정보 창. 앨범 그림은 창 크기에 맞춰 키우고, 넓으면 오른쪽에 앱 이름과 시간을 쓴다.
/// 재생 중에는 0.5초마다 다시 그려 받은 위치에서 스스로 늘려 보인다.
/// </summary>
internal sealed class MediaWindowView : Grid
{
    private readonly DeckTheme theme;
    private readonly DeckType type;
    private readonly MediaShown? media;
    private readonly Size box;
    private readonly DispatcherTimer? timer;

    public MediaWindowView(DeckTheme theme, DeckType type, MediaShown? media, Size box)
    {
        this.theme = theme;
        this.type = type;
        this.media = media;
        this.box = box;
        if (media is { Info: { Playing: true, PositionMs: not null } })
        {
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
            timer.Tick += (_, _) => Render();
            Loaded += (_, _) => timer.Start();
            Unloaded += (_, _) => timer.Stop();
        }
        Render();
    }

    /// <summary>재생 중에는 받은 위치에서 스스로 늘려 그린다</summary>
    private int? Position()
    {
        if (media?.Info.PositionMs is not { } start) return null;
        var elapsed = media.Info.Playing ? (int)(DateTimeOffset.Now - media.At).TotalMilliseconds : 0;
        return Math.Min(start + Math.Max(0, elapsed), media.Info.DurationMs ?? int.MaxValue);
    }

    private void Render()
    {
        Children.Clear();
        var c = theme.Colors;
        var glow = theme.Style.Glow == DeckTheme.Glow.All ? theme.GlowColor() : null;
        var position = Position();
        var art = Math.Min(Math.Max(Math.Min(box.Height - 20, box.Width * 0.42), 30), 132);
        var showMeta = box.Width - art > 250;
        var row = new DockPanel { Margin = new Thickness(10, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        if (media is not null)
        {
            if (media.Artwork is { } artwork)
            {
                var cover = DeckDraw.Icon(theme, new KeyIcon.Image(artwork), art, new Ink(c.GlassInk.ToColor(), null)).ClipRounded(Math.Min(6, theme.Shape.WindowRadius));
                cover.Margin = new Thickness(0, 0, 12, 0);
                row.Children.Add(cover);
            }
            row.Children.Add(MediaText(media.Info, position, showMeta, art > 80, glow));
        }
        else
        {
            var note = DeckDraw.Note(c.GlassInk2.ToColor(), art * 0.6);
            note.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(note);
            var empty = new TextBlock { Text = "재생 중인 음악이 없어요", Foreground = c.GlassInk2.Brush(), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            type.Small.Apply(empty);
            row.Children.Add(empty.Glow(glow, theme.GlowRadius));
        }
        Children.Add(row);
        if (position is { } p && media?.Info.DurationMs is { } duration && duration > 0) Children.Add(Progress((double)p / duration));
    }

    private FrameworkElement MediaText(MediaInfo info, int? position, bool showMeta, bool big, Color? glow)
    {
        var c = theme.Colors;
        var text = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        if (showMeta)
        {
            var meta = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            if (info.App is { } app && info.Title is not null) meta.Children.Add(Line(app, type.Small, c.GlassInk2, null, HorizontalAlignment.Right));
            if (position is { } p)
            {
                var clock = Clock(p) + (info.DurationMs is { } d ? " / " + Clock(d) : "");
                var time = Line(clock, type.Small, c.GlassInk, null, HorizontalAlignment.Right);
                Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
                time.Margin = new Thickness(0, meta.Children.Count > 0 ? 2 : 0, 0, 0);
                meta.Children.Add(time);
            }
            meta.Glow(glow, theme.GlowRadius);
            DockPanel.SetDock(meta, Dock.Right);
            text.Children.Add(meta);
        }
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if ((info.Title ?? info.App) is { } title)
        {
            var look = big
                ? type.Sized(theme.Fonts.Title, type.Title.Size * 1.2, theme.Fonts.Title.Weight ?? theme.Fonts.Label.Weight ?? 400)
                : type.Title;
            titles.Children.Add(Line(title, look, c.GlassInk, glow, HorizontalAlignment.Left));
        }
        if (info.Artist is { } artist)
        {
            titles.Children.Add(Line(artist, type.Small, c.GlassInk2, glow, HorizontalAlignment.Left).With(t => t.Margin = new Thickness(0, 2, 0, 0)));
        }
        text.Children.Add(titles);
        return text;
    }

    private TextBlock Line(string text, TextLook look, ThemeColor color, Color? glow, HorizontalAlignment alignment)
    {
        var line = new TextBlock { Text = text, Foreground = color.Brush(), TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = alignment };
        look.Apply(line);
        return line.Glow(glow, theme.GlowRadius);
    }

    private FrameworkElement Progress(double fraction)
    {
        var c = theme.Colors;
        fraction = Math.Clamp(fraction, 0, 1);
        var fill = Ui.Row(0, Ui.Fill(new Rectangle { Fill = c.Progress.Brush() }, fraction), Ui.Fill(null, 1 - fraction));
        if (theme.Style.Depth == DeckTheme.Depth.Offset)
        {
            return new Grid
            {
                Height = 8,
                VerticalAlignment = VerticalAlignment.Bottom,
                Children = { new Rectangle { Fill = c.Glass.Brush() }, fill, new Rectangle { Fill = c.Edge.Brush(), Height = 2, VerticalAlignment = VerticalAlignment.Top } },
            };
        }
        return new Grid
        {
            Height = 3,
            VerticalAlignment = VerticalAlignment.Bottom,
            Children = { new Rectangle { Fill = Ui.Brush(c.GlassInk.ToColor(), 0.16) }, fill },
        };
    }

    private static string Clock(int ms) => $"{ms / 60_000}:{ms / 1000 % 60:00}";
}
