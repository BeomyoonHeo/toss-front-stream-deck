using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using TFDeck.Control;

namespace TFDeck.App;

/// <summary>
/// 처음 설정 안내. 처음 열었는데 페어링한 덱이 없을 때 메인 창 위에 띄운다. 도움말 단추의 메뉴에서 다시 열 수 있다.
/// 떠 있는 동안 메인 창은 누를 수 없다 (Mac 의 시트). 어떻게 닫든 안내를 마친 것으로 친다.
/// </summary>
public sealed class OnboardingWindow : Window
{
    private static readonly string[] Steps = ["소개", "덱 준비", "PC 준비", "연결", "다루는 법"];

    private readonly Editor editor = App.Editor;
    private readonly BackgroundAgent background = App.Background;
    private readonly StackPanel bar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border body = new() { Padding = new Thickness(36, 26, 36, 26) };
    private readonly Grid footer = new();
    /// <summary>개발용: TFDECK_SNAPSHOT_OPEN=onboarding-&lt;0…4&gt; 이면 그 단계부터 보인다</summary>
    private int step = int.TryParse((Environment.GetEnvironmentVariable("TFDECK_SNAPSHOT_OPEN") ?? "").Split('-').Last(), out var n) ? Math.Clamp(n, 0, Steps.Length - 1) : 0;
    private string shown = "";

    public OnboardingWindow()
    {
        Title = "TF Deck 처음 설정";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Width = 800, Height = 620 };
        var top = Ui.VStack(0, new Border { Padding = new Thickness(0, 14, 0, 14), Child = bar }, Ui.Divider());
        var bottom = new Border { Padding = new Thickness(24, 16, 24, 16), Child = footer }.Res(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        // 글자 크기를 키운 PC 에서도 넘치지 않게 한다
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Guide.HelpKey(this);
        Watch.On(root, editor, Render, nameof(Editor.State));
        Watch.On(root, background, Render, nameof(BackgroundAgent.State));
    }

    private bool Connected => editor.State?.Link is Link.Connected;

    private void Go(int next)
    {
        step = next;
        Render();
    }

    /// <summary>상태는 2초마다 온다. 보이는 것이 바뀔 때만 다시 만든다.</summary>
    private void Render()
    {
        var state = editor.State;
        var next = step switch
        {
            2 => $"2|{background.State}|{state is null}|{state?.Discovery}|{state?.PrivateNetwork}",
            3 => $"3|{state?.Link}|{state?.Pairing is null}",
            _ => $"{step}",
        };
        if (next == shown) return;
        shown = next;
        Bar();
        Footer();
        body.Child = step switch
        {
            0 => Intro(),
            1 => DeckReady(),
            2 => PcReady(),
            3 => Connect(),
            _ => Gestures(),
        };
    }

    private void Bar()
    {
        bar.Children.Clear();
        for (var i = 0; i < Steps.Length; i++)
        {
            if (i > 0)
            {
                bar.Children.Add(new Rectangle { Width = 22, Height = 1, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }
                    .Res(Shape.FillProperty, "DividerStrokeColorDefaultBrush"));
            }
            var reached = i <= step;
            var circle = new Ellipse { Width = 20, Height = 20, Opacity = reached ? 1 : 0.25 }
                .Res(Shape.FillProperty, reached ? "AccentFillColorDefaultBrush" : "TextFillColorSecondaryBrush");
            var mark = i < step
                ? Ui.Glyph("", 10).With(t => t.FontWeight = FontWeights.Bold)
                : Ui.Text($"{i + 1}", 12, FontWeights.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
            mark.Res(TextBlock.ForegroundProperty, i <= step ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
            var title = Ui.Text(Steps[i], 13, i == step ? FontWeights.SemiBold : FontWeights.Normal);
            if (i != step) title.Secondary();
            bar.Children.Add(Ui.HStack(6, Ui.Layers(circle, mark), title));
        }
    }

    /// <summary>아래 단추. Windows 관례대로 [이전] [다음] 을 오른쪽에 둔다.</summary>
    private void Footer()
    {
        var last = step == Steps.Length - 1;
        var primary = step == 3 && !Connected
            ? Ui.Button("나중에 연결하기", () => Go(step + 1))
            : Ui.Button(last ? "덱 꾸미기 시작" : step == 1 ? "준비됐어요" : "다음", () =>
            {
                if (last) Close();
                else Go(step + 1);
            }, accent: true).With(b => b.IsDefault = true);
        footer.Children.Clear();
        footer.Children.Add(Ui.Row(8,
            Ui.Auto(last ? null : Ui.Link("건너뛰기", Close).With(b => b.VerticalAlignment = VerticalAlignment.Center)),
            Ui.Fill(null),
            Ui.Auto(step > 0 ? Ui.Button("이전", () => Go(step - 1)).With(b => b.MinWidth = 96) : null),
            Ui.Auto(primary.With(b => b.MinWidth = 96))));
    }

    // MARK: 1 소개

    private static UIElement Intro() => Ui.VStack(18,
        Ui.HStack(26,
            new TossFrontFigure(TossFrontFigure.Screen.Keys, width: 112),
            Ui.VStack(6, Ui.Glyph("", 22).Res(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush"), Ui.Caption("같은 Wi-Fi"))
                .With(s => s.VerticalAlignment = VerticalAlignment.Center),
            Ui.Glyph("", 92).Secondary().With(t => t.FontWeight = FontWeights.Light)).With(s => s.HorizontalAlignment = HorizontalAlignment.Center),
        Headline("토스 프론트를 PC의 스트림덱으로 써요"),
        Lead("덱 화면의 키를 누르면 이 PC에서 앱을 열고, 소리를 줄이고, 마이크를 꺼요. 덱은 PC의 볼륨·CPU·재생 중인 곡을 실시간으로 보여 줘요."),
        new UniformGrid
        {
            Rows = 1,
            Margin = new Thickness(-6, 0, -6, 0),
            Children =
            {
                Feature("", "선 없이 Wi-Fi로", "덱과 PC가 같은 Wi-Fi에 있으면 저절로 이어져요."),
                Feature("", "창을 닫아도 동작", "로그인하면 백그라운드에서 덱의 키를 받아요."),
                Feature("", "바꾸면 바로 덱에", "저장 버튼 없이 고친 즉시 덱 화면이 바뀌어요."),
            },
        });

    private static Border Feature(string glyph, string title, string text) => Guide.Card(Ui.VStack(6,
        Ui.Glyph(glyph, 20).Res(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush").With(t => t.HorizontalAlignment = HorizontalAlignment.Left),
        Ui.Heading(title),
        Ui.Note(text))).With(b => b.Margin = new Thickness(6, 0, 6, 0));

    // MARK: 2 덱 준비

    private static UIElement DeckReady() => Ui.Row(30,
        Ui.Fill(Ui.VStack(16,
            Headline("덱이 준비됐는지 확인해 주세요"),
            Lead("토스 프론트에 덱 앱이 떠 있어야 이 PC에서 찾을 수 있어요."),
            Check(1, "토스 프론트에 LineageOS와 덱 앱을 설치했어요",
                $"아직이면 Windows PC나 Mac에서 설치 도구로 먼저 설치해요. [설치 안내 열기]({App.InstallUrl})",
                "설치하면 결제 기능과 기기의 앱·데이터가 지워져요. 설치 도구로 백업부터 받으세요."),
            Check(2, "덱 화면에 ‘컴퓨터를 기다리고 있어요’가 보여요", "오른쪽 그림과 같은 화면이에요. 다른 화면이면 덱을 껐다 켜 보세요."),
            Check(3, "덱이 이 PC와 같은 Wi-Fi에 있어요", "덱의 Wi-Fi를 바꾸려면 화면 **왼쪽 가장자리의 손잡이**를 눌러 메뉴 → **Wi-Fi**로 가요."))),
        Ui.Auto(new TossFrontFigure(TossFrontFigure.Screen.Waiting, width: 170).With(f => f.VerticalAlignment = VerticalAlignment.Top)));

    private static Grid Check(int n, string title, string text, string? warning = null) => Ui.Row(12,
        Ui.Auto(Ui.Layers(
                new Ellipse { Width = 24, Height = 24 }.Res(Shape.FillProperty, "SubtleFillColorSecondaryBrush"),
                Ui.Text($"{n}", 13, FontWeights.Bold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center))
            .With(g => g.VerticalAlignment = VerticalAlignment.Top)),
        Ui.Fill(Ui.VStack(4, Ui.Heading(title), Guide.Rich(text, 13).Secondary(), warning is null ? null : Guide.Warning(warning))));

    // MARK: 3 PC 준비

    private UIElement PcReady()
    {
        var state = editor.State;
        UIElement startup = background.State switch
        {
            BackgroundAgent.Status.On => Guide.Pill(true, "켜짐"),
            BackgroundAgent.Status.Off => Ui.Button("켜기", () =>
            {
                background.Enable();
                editor.Subscribe();
            }),
            _ => Ui.Button("시작 프로그램 열기", BackgroundAgent.OpenStartupSettings),
        };
        UIElement network = state is null ? Guide.Pill(null, "기다리는 중")
            : state.PrivateNetwork switch
            {
                true => Guide.Pill(true, "개인 네트워크"),
                false => Ui.Button("네트워크 설정 열기", Guide.OpenNetworkSettings),
                null => Guide.Pill(null, "모름", icon: false),
            };
        UIElement? result = null;
        if (background.State == BackgroundAgent.Status.On && state?.PrivateNetwork == true && state.Discovery != false)
        {
            result = Ui.Row(8,
                Ui.Auto(Ui.Glyph("").Res(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush")),
                Ui.Fill(Ui.Para("준비가 끝났어요. 다음으로 넘어가세요.").Res(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush")));
        }
        else if (state?.PrivateNetwork == false)
        {
            result = Guide.Warning("지금 네트워크가 공용이에요. Windows 설정 → 네트워크 및 인터넷 → Wi-Fi(또는 이더넷) → 속성에서 네트워크 프로필 유형을 ‘개인 네트워크’로 바꿔 주세요. 바꿀 수 없으면 [덱 주소를 직접 입력](help:manual)해 연결할 수 있어요.");
        }
        else if (state?.Discovery == false)
        {
            result = Guide.Warning("덱 찾기를 시작하지 못했어요. [덱 주소를 직접 입력](help:manual)해 연결할 수 있어요.");
        }
        return Ui.VStack(16,
            Headline("PC에서 두 가지를 확인해 주세요"),
            Lead("덱은 이 창이 아니라 백그라운드 프로그램과 이어져요. 그래서 창을 닫아도 키가 동작해요."),
            Item("", "로그인할 때 덱 연결 켜기",
                "백그라운드 프로그램을 시작 프로그램에 넣어요. 나중에 설정(Ctrl+,) → 일반에서 끌 수 있어요.", startup),
            Item("", "네트워크 프로필",
                "같은 Wi-Fi에 있는 덱을 찾는 데 필요해요. 네트워크 프로필이 **공용**이면 Windows 방화벽이 덱 찾기를 막을 수 있어요. **개인 네트워크**로 두세요.", network),
            result);
    }

    private static Border Item(string glyph, string title, string text, UIElement action) => Guide.Card(Ui.Row(14,
        Ui.Auto(Guide.IconTile(glyph, 40, 20).With(b => b.VerticalAlignment = VerticalAlignment.Center)),
        Ui.Fill(Ui.VStack(4, Ui.Heading(title), Guide.Rich(text, 13).Secondary()).With(s => s.VerticalAlignment = VerticalAlignment.Center)),
        Ui.Auto(action is FrameworkElement e ? e.With(a => a.VerticalAlignment = VerticalAlignment.Center) : action)));

    // MARK: 4 연결

    private UIElement Connect()
    {
        var state = editor.State;
        var left = Ui.VStack(12);
        if (state?.Pairing is not null)
        {
            left.Children.Add(new PairPicker());
        }
        else
        {
            switch (state?.Link)
            {
                case Link.Connected connected:
                    left.Children.Add(Ui.Glyph("", 44).Res(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush").With(t => t.HorizontalAlignment = HorizontalAlignment.Left));
                    left.Children.Add(Headline($"{connected.Deck}에 연결됐어요"));
                    left.Children.Add(Lead("이제부터 이 창에서 바꾼 것은 바로 덱에 보여요. 오가는 메시지는 암호화돼 다른 기기가 엿보거나 끼어들 수 없어요."));
                    break;
                case Link.Searching searching:
                    left.Children.Add(Headline("덱을 찾고 있어요"));
                    left.Children.Add(Lead($"{searching.Deck}이 켜져 있고 이 PC와 같은 Wi-Fi에 있으면 저절로 다시 연결돼요. 다른 덱을 쓰려면 아래에서 골라요."));
                    left.Children.Add(new PairPicker());
                    break;
                default:
                    left.Children.Add(Headline("연결할 덱을 골라 주세요"));
                    left.Children.Add(Lead("같은 Wi-Fi에서 찾은 덱이에요. 덱과 PC에 같은 6자리 숫자가 나오면 PC에서 **같아요**, 덱에서 **연결**을 눌러요."));
                    left.Children.Add(new PairPicker());
                    break;
            }
        }
        if (!Connected && state?.Pairing is null)
        {
            left.Children.Add(Guide.Rich("덱이 보이지 않나요? [덱이 목록에 안 보일 때](help:p-notfound) · [주소로 연결](help:manual)", 13)
                .With(t => t.Margin = new Thickness(0, 10, 0, 0)));
        }
        return Ui.Row(30,
            Ui.Fill(left),
            Ui.Auto(new TossFrontFigure(Connected ? TossFrontFigure.Screen.Keys : TossFrontFigure.Screen.Waiting, width: 170)
                .With(f => f.VerticalAlignment = VerticalAlignment.Top)));
    }

    // MARK: 5 다루는 법

    private static UIElement Gestures() => Ui.VStack(16,
        Headline("덱에서는 이렇게 다뤄요"),
        Lead("키 배치는 이 창에서 바꾸는 게 편하지만, 덱에서도 바로 옮길 수 있어요."),
        new UniformGrid
        {
            Columns = 2,
            Margin = new Thickness(-6),
            Children =
            {
                Gesture("", "누르기", "키를 누르면 PC에서 동작해요. 볼륨 위젯은 누르면 옆에 조절 창이 떠요."),
                Gesture("", "옆으로 밀기", "쪽이 여러 개면 밀어서 넘겨요. 맨 윗줄 오른쪽 점이 지금 쪽이에요."),
                Gesture("", "길게 누르기", "편집 모드가 돼요. 끌어서 옮기고, 모서리로 크기를 바꾸고, **완료**를 눌러요."),
                Gesture("", "왼쪽 손잡이", "메뉴가 열려요. Wi-Fi와 기기 설정으로 갈 수 있고, 이 덱의 주소도 나와요."),
            },
        },
        Ui.Row(8,
            Ui.Auto(Ui.Glyph("", 14).Secondary().With(t => t.VerticalAlignment = VerticalAlignment.Top)),
            Ui.Fill(Ui.Note("대기 화면이 떠 있을 때 처음 누르면 덱 화면으로만 돌아오고 키는 눌리지 않아요. 더 자세한 내용은 도움말(F1)에 있어요."))));

    private static Border Gesture(string glyph, string title, string text) => Guide.Card(Ui.Row(12,
        Ui.Auto(Guide.IconTile(glyph, 52, 26)),
        Ui.Fill(Ui.VStack(4, Ui.Heading(title), Guide.Rich(text, 13).Secondary()))), 12).With(b => b.Margin = new Thickness(6));

    private static TextBlock Headline(string text) => Ui.Para(text, 24).With(t => t.FontWeight = FontWeights.Bold);

    private static TextBlock Lead(string text) => Guide.Rich(text, 15).Secondary();
}
