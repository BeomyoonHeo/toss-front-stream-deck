using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using TFDeck.Deck;

namespace TFDeck.App;

/// <summary>처음 설정 안내·도움말·설정 창이 같이 쓰는 작은 부품 (Mac 의 Guide.swift)</summary>
public static partial class Guide
{
    [GeneratedRegex(@"\*\*(.+?)\*\*|\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex Markdown();

    /// <summary>
    /// 마크다운 한 줄(**굵게**, [링크](주소))을 여러 줄 글로 만든다 (Mac 의 rich).
    /// 링크는 <see cref="App.OpenLink"/> 로 연다: help:글, tfdeck:…, https:, ms-settings:.
    /// </summary>
    public static TextBlock Rich(string text, double size = 14)
    {
        var block = Ui.Para("", size);
        var at = 0;
        foreach (Match m in Markdown().Matches(text))
        {
            if (m.Index > at) block.Inlines.Add(new Run(text[at..m.Index]));
            if (m.Groups[1].Success)
            {
                block.Inlines.Add(new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold });
            }
            else
            {
                var uri = new Uri(m.Groups[3].Value);
                var link = new Hyperlink(new Run(m.Groups[2].Value)) { ToolTip = uri.OriginalString };
                link.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
                link.Click += (_, _) => App.OpenLink(uri);
                block.Inlines.Add(link);
            }
            at = m.Index + m.Length;
        }
        if (at < text.Length) block.Inlines.Add(new Run(text[at..]));
        return block;
    }

    /// <summary>
    /// 작은 상태 표시 (Mac 의 StatusPill·Pill). ok 가 true 면 초록 체크, false 면 빨강,
    /// null 이면 기다리는 중(주황, 도는 고리)이다. icon 이 false 면 글자만 둔다.
    /// </summary>
    public static Grid Pill(bool? ok, string text, bool icon = true)
    {
        var key = ok switch
        {
            true => "SystemFillColorSuccessBrush",
            false => "SystemFillColorCriticalBrush",
            null => "SystemFillColorCautionBrush",
        };
        UIElement? mark = !icon ? null
            : ok == true ? Ui.Glyph("", 10).With(t => t.FontWeight = FontWeights.Bold).Res(TextBlock.ForegroundProperty, key)
            : ok is null ? new Spinner(10)
            : null;
        var content = new Border
        {
            Padding = new Thickness(8, 3, 8, 3),
            Child = Ui.HStack(5, mark, Ui.Text(text, 12, FontWeights.SemiBold).Res(TextBlock.ForegroundProperty, key)),
        };
        return Tinted(content, key, 0.14, new CornerRadius(11)).With(g =>
        {
            g.HorizontalAlignment = HorizontalAlignment.Left;
            g.VerticalAlignment = VerticalAlignment.Center;
        });
    }

    /// <summary>테마 색을 옅게 깐 판 (Mac 의 tint.opacity(…) 바탕)</summary>
    public static Grid Tinted(UIElement content, string key, double opacity, CornerRadius radius) =>
        Ui.Layers(new Border { CornerRadius = radius, Opacity = opacity }.Res(Border.BackgroundProperty, key), content);

    /// <summary>둥근 카드 (Mac 의 quaternary 바탕을 깐 칸). Windows 11 설정의 카드와 같은 색이다.</summary>
    public static Border Card(UIElement content, double padding = 14) => new Border
    {
        Child = content,
        Padding = new Thickness(padding),
        CornerRadius = new CornerRadius(8),
        BorderThickness = new Thickness(1),
    }.Res(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush").Res(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

    /// <summary>기호를 둥근 네모에 넣은 것 (손동작·준비 항목의 아이콘)</summary>
    public static Border IconTile(string glyph, double size, double glyphSize) => new Border
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size * 0.2),
        Child = Ui.Glyph(glyph, glyphSize),
        VerticalAlignment = VerticalAlignment.Top,
    }.Res(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");

    /// <summary>경고 줄: 주황 세모와 글</summary>
    public static Grid Warning(string text, double size = 13) => Ui.Row(6,
        Ui.Auto(Ui.Glyph("", size).Res(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush").With(t => t.VerticalAlignment = VerticalAlignment.Top)),
        Ui.Fill(Rich(text, size).Res(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush")));

    /// <summary>Windows 설정 → 네트워크 및 인터넷. 네트워크 프로필(개인·공용)을 여기서 바꾼다.</summary>
    public static void OpenNetworkSettings() => App.OpenLink(new Uri("ms-settings:network-status"));

    /// <summary>F1 은 어느 창에서든 도움말을 연다 (Mac 의 ⌘? 메뉴 단축키)</summary>
    public static void HelpKey(Window window) => window.KeyDown += (_, e) =>
    {
        if (e.Key != System.Windows.Input.Key.F1 || e.Handled) return;
        App.ShowHelp();
        e.Handled = true;
    };
}

/// <summary>
/// 토스 프론트 그림. 1·1.5세대는 두꺼운 흰 베젤에 아래 IC 카드 홈이 있고, 위쪽은 1세대는 비어 있고
/// 1.5세대는 가운데 가로 홈이 있다(실물 확인). 2세대는 검정이고 위 카메라 두 개와 오른쪽 옆 카드 리더가 있다.
/// </summary>
public sealed class TossFrontFigure : Grid
{
    public enum Screen { Keys, Waiting }
    public enum Model { Gen1, Gen15, Gen2 }

    /// <param name="model">덱 앱을 실기에서 확인한 1.5세대가 기본</param>
    public TossFrontFigure(Screen screen = Screen.Keys, Model model = Model.Gen15, double width = 150)
    {
        var gen2 = model == Model.Gen2;
        var size = DeckSize.Base(false);
        var bezel = width * (gen2 ? 0.07 : 0.09);
        var top = width * (gen2 ? 0.1 : 0.14);
        var bottom = width * (gen2 ? 0.1 : 0.2);
        var screenWidth = width - bezel * 2;
        var scale = screenWidth / size.Width;
        var detail = Gray(gen2 ? 0.3 : 0.78);
        var corner = new CornerRadius(width * 0.08);
        Width = width;
        HorizontalAlignment = HorizontalAlignment.Center;

        UIElement? topDetail = model switch
        {
            Model.Gen15 => Capsule(width * 0.16, width * 0.024, Gray(0.2)),
            Model.Gen2 => Ui.HStack(width * 0.05, Dot(width * 0.035), Dot(width * 0.035)),
            _ => null,
        };
        var picture = new Viewbox
        {
            Child = new DeckPicture(screen) { Width = size.Width, Height = size.Height },
            Width = screenWidth,
            Height = size.Height * scale,
            Stretch = Stretch.Fill,
        }.ClipRounded(width * 0.02);

        Children.Add(new Border
        {
            Background = Gray(gen2 ? 0.13 : 0.97),
            CornerRadius = corner,
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.25, BlurRadius = width * 0.12, ShadowDepth = width * 0.03, Direction = 270 },
        });
        Children.Add(Ui.Column(0,
            (Centered(topDetail), new GridLength(top)),
            (picture, GridLength.Auto),
            (Centered(gen2 ? null : Capsule(width * 0.36, width * 0.02, detail)), new GridLength(bottom))).With(g => g.Margin = new Thickness(bezel, 0, bezel, 0)));
        Children.Add(new Border { CornerRadius = corner, BorderThickness = new Thickness(1), BorderBrush = Ui.Brush(Colors.Black, 0.18) });
        if (gen2)
        {
            Children.Add(Capsule(width * 0.025, width * 0.5, detail).With(c =>
            {
                c.HorizontalAlignment = HorizontalAlignment.Right;
                c.RenderTransform = new TranslateTransform(width * 0.012, 0);
            }));
        }
    }

    private static SolidColorBrush Gray(double white)
    {
        var v = (byte)Math.Round(white * 255);
        return Ui.Brush(Color.FromRgb(v, v, v));
    }

    private static Border Capsule(double width, double height, Brush fill) =>
        new() { Width = width, Height = height, CornerRadius = new CornerRadius(Math.Min(width, height) / 2), Background = fill, VerticalAlignment = VerticalAlignment.Center };

    private static Ellipse Dot(double size) => new() { Width = size, Height = size, Fill = Gray(0.2), VerticalAlignment = VerticalAlignment.Center };

    private static UIElement? Centered(UIElement? element)
    {
        if (element is FrameworkElement e)
        {
            e.HorizontalAlignment = HorizontalAlignment.Center;
            e.VerticalAlignment = VerticalAlignment.Center;
        }
        return element;
    }
}

/// <summary>덱 화면 그림. 키는 지금 배치의 첫 쪽을 지금 테마로 그린다.</summary>
internal sealed class DeckPicture : Border
{
    private readonly Editor editor = App.Editor;
    private readonly DeckScreenView deck = new();

    public DeckPicture(TossFrontFigure.Screen screen)
    {
        Watch.On(this, editor, () => Render(screen), nameof(Editor.Profile), nameof(Editor.State), nameof(Editor.HoverTheme));
    }

    private void Render(TossFrontFigure.Screen screen)
    {
        if ((editor.Theme ?? DeckThemes.All.FirstOrDefault()) is not { } theme) return;
        if (screen == TossFrontFigure.Screen.Keys)
        {
            var p = editor.Profile;
            var readings = editor.State?.Readings ?? new Readings();
            var keys = (p.Pages.FirstOrDefault()?.Keys ?? []).Select((key, i) =>
                new ShownKey(key, key.Action.Look(key.Label, readings), KeyIcon.From(key.Action.Icon()), i)).ToList();
            deck.Show(new DeckScene(theme, p.Columns, p.Rows, keys, null,
                new LegendInfo($"{App.PcName}에 Wi-Fi로 연결됨", true, 1, 0), DeckSize.Base(false), readings.Stats));
            Child = deck;
            return;
        }
        Background = DeckDraw.PlateBrush(theme);
        var ink = theme.Colors.Legend.Brush();
        var message = Ui.VStack(14,
            Ui.Para("컴퓨터를 기다리고 있어요", 40).With(t =>
            {
                t.FontWeight = FontWeights.Bold;
                t.Foreground = ink;
                t.TextAlignment = TextAlignment.Center;
            }),
            Ui.Para("같은 Wi-Fi에 있는 컴퓨터의\n덱 설정 앱에서 이 덱을 골라\n연결해 주세요.", 26).With(t =>
            {
                t.Foreground = ink;
                t.TextAlignment = TextAlignment.Center;
            })).With(s =>
            {
                s.VerticalAlignment = VerticalAlignment.Center;
                s.Margin = new Thickness(12, 0, 12, 0);
            });
        Child = Ui.Layers(DeckDraw.PlateTexture(theme, DeckSize.Base(false)), message);
    }
}
