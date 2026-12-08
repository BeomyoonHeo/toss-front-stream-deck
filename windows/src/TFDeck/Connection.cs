using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Shapes;
using TFDeck.Control;

namespace TFDeck.App;

/// <summary>명령 막대의 연결 상태. 누르면 덱을 고르고 페어링하고 연결을 해제한다.</summary>
public sealed class StatusButton : Grid
{
    private readonly Editor editor = App.Editor;
    private readonly Ellipse dot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock title = Ui.Text("", 13).With(t => t.VerticalAlignment = VerticalAlignment.Center);
    private readonly Popup popup;
    private PairingStep? pairing;

    public StatusButton()
    {
        var button = Ui.Subtle(Ui.HStack(6, dot, title).With(s => s.Margin = new Thickness(4, 0, 4, 0)), () => popup!.IsOpen = !popup.IsOpen, "연결 정보");
        popup = Ui.Flyout(new StatusPopover(this), button, null, PlacementMode.Bottom, staysOpen: false);
        // 열려 있는 동안 단추를 누르면 바깥 누름으로 닫히고 끝나게 한다 (다시 열리지 않게)
        popup.Opened += (_, _) => button.IsHitTestVisible = false;
        popup.Closed += (_, _) => button.IsHitTestVisible = true;
        Children.Add(button);
        Watch.On(this, editor, Refresh, nameof(Editor.State), nameof(Editor.Unreachable), nameof(Editor.Reconnecting));
    }

    public void Close() => popup.IsOpen = false;

    private void Refresh()
    {
        var state = editor.State;
        title.Text = editor.Unreachable is not null ? "백그라운드 꺼짐"
            : editor.Reconnecting ? "다시 연결하는 중"
            : state?.Pairing is not null ? "페어링 중"
            : state?.DeckUpdate?.Required == true ? "덱 앱 업데이트 필요"
            : state?.Link switch
            {
                Link.Connected => "덱 연결됨",
                Link.Searching => "덱 찾는 중",
                Link.NotPaired => "덱 연결 안 됨",
                _ => "연결하는 중",
            };
        dot.Res(Shape.FillProperty, editor.Unreachable is not null ? "SystemFillColorCriticalBrush"
            : editor.Reconnecting || state?.DeckUpdate?.Required == true ? "SystemFillColorCautionBrush"
            : state?.Link switch
            {
                Link.Connected => "SystemFillColorSuccessBrush",
                Link.NotPaired => "TextFillColorSecondaryBrush",
                _ => "SystemFillColorCautionBrush",
            });
        // 처음 설정 안내에서 페어링하면 숫자는 안내 안에 보인다
        var step = state?.Pairing;
        if (step != pairing && step is PairingStep.Code && !App.OnboardingVisible) popup.IsOpen = true;
        pairing = step;
    }
}

/// <summary>연결 상태 창의 내용</summary>
internal sealed class StatusPopover : Stack
{
    private readonly Editor editor = App.Editor;
    private readonly StatusButton owner;
    private string shown = "";
    private bool choosing;

    public StatusPopover(StatusButton owner) : base(Orientation.Vertical, 12)
    {
        this.owner = owner;
        Width = 300;
        Margin = new Thickness(16);
        Watch.On(this, editor, Render, nameof(Editor.State), nameof(Editor.Unreachable));
    }

    /// <summary>상태는 2초마다 오므라 (계기 값), 보이는 것이 바뀔 때만 다시 만든다.</summary>
    private void Render()
    {
        var state = editor.State;
        var next = $"{editor.Unreachable}|{state is null}|{state?.Pairing is null}|{state?.Link}|{state?.DeckUpdate}|{state?.Connection?.AppVersion}";
        if (next == shown) return;
        shown = next;
        Children.Clear();
        if (editor.Unreachable is { } message)
        {
            Add(Heading("백그라운드 프로그램에 연결하지 못했어요"), Caption($"{message}. 설정의 일반 탭에서 덱 연결을 켜 주세요."));
        }
        else if (state?.Pairing is not null)
        {
            Add(new PairPicker());
        }
        else
        {
            switch (state?.Link)
            {
                case Link.Connected connected when state.DeckUpdate?.Required == true:
                    Add(Heading("덱 앱을 업데이트해야 해요"), Caption($"{connected.Deck}의 덱 앱이 이 PC 프로그램보다 옛것이라 키가 동작하지 않아요."));
                    Update(state);
                    Paired();
                    break;
                case Link.Connected connected:
                    Add(Heading("덱이 Wi-Fi로 연결돼 있어요"), Caption($"{connected.Deck} · 여기서 바꾼 내용은 바로 덱에 보여요. 저장 버튼은 따로 없어요."));
                    Update(state);
                    Paired();
                    break;
                case Link.Searching searching:
                    Add(Heading("덱을 찾고 있어요"),
                        Caption($"{searching.Deck}이 켜져 있고 이 PC와 같은 Wi-Fi에 있으면 저절로 다시 연결돼요. 그동안 바꾼 내용은 저장해 두었다가 연결되면 보내요."));
                    Update(state);
                    Add(NotFound());
                    Paired();
                    break;
                case Link.NotPaired:
                    Add(Heading("연결할 덱을 골라 주세요"), Caption("덱 앱이 켜져 있고 이 PC와 같은 Wi-Fi에 있으면 여기에 보여요."), new PairPicker(), NotFound());
                    break;
                default:
                    Add(Ui.HStack(8, new Spinner(), Ui.Text("백그라운드 프로그램에 연결하는 중이에요", 13)));
                    break;
            }
        }
        if (state is not null)
        {
            Add(Ui.Divider(), Ui.Link("연결 설정…", () =>
            {
                owner.Close();
                App.OpenSettings(SettingsTab.Connection);
            }));
        }
    }

    private void Update(ControlState state)
    {
        if (state.DeckUpdate is { } update) Add(Ui.Divider(), DeckUpdateView.Build(update, state.Connection?.AppVersion));
    }

    private void Paired()
    {
        var expander = new Expander
        {
            Header = "다른 덱으로 바꾸기",
            IsExpanded = choosing,
            Content = new PairPicker { Margin = new Thickness(0, 6, 0, 0) },
        };
        expander.Expanded += (_, _) => choosing = true;
        expander.Collapsed += (_, _) => choosing = false;
        Add(Ui.Divider(), expander, Ui.Destructive("이 덱과 연결 해제…", async () =>
        {
            owner.Close();
            if (!Ui.Confirm(Application.Current.MainWindow, "이 덱과 연결을 해제할까요?",
                    "덱의 키가 더는 이 PC에서 동작하지 않아요. 다시 쓰려면 덱을 골라 숫자를 맞춰야 해요.", "연결 해제")) return;
            await editor.SendAsync(new ControlRequest.Unpair());
        }));
    }

    private Button NotFound() => Ui.Link("덱이 보이지 않나요?", () =>
    {
        owner.Close();
        App.OpenLink(new Uri("help:p-notfound"));
    });

    private void Add(params UIElement[] elements)
    {
        foreach (var element in elements) Children.Add(element);
    }

    internal static TextBlock Heading(string text) => Ui.Heading(text);
    internal static TextBlock Caption(string text) => Ui.Note(text);
}

/// <summary>찾은 덱 목록. 페어링하는 동안에는 그 단계를 보여 준다. 연결 상태 창과 설정 창이 같이 쓴다.</summary>
public sealed class PairPicker : Stack
{
    private readonly Editor editor = App.Editor;
    private string shown = "";

    public PairPicker() : base(Orientation.Vertical, 10)
    {
        Watch.On(this, editor, Render, nameof(Editor.State));
    }

    private void Render()
    {
        var state = editor.State;
        var decks = (state?.Decks ?? []).Where(d => !d.Paired).ToList();
        var next = $"{state?.Pairing}|{string.Join("\n", decks)}";
        if (next == shown) return;
        shown = next;
        Children.Clear();
        if (state?.Pairing is { } step)
        {
            Pairing(step);
            return;
        }
        if (decks.Count == 0) Children.Add(Ui.HStack(8, new Spinner(), Ui.Note("같은 Wi-Fi에서 덱을 찾고 있어요")));
        foreach (var deck in decks)
        {
            Children.Add(Ui.Row(8,
                Ui.Auto(Ui.Glyph("", 14).With(t => t.VerticalAlignment = VerticalAlignment.Center)),
                Ui.Fill(Ui.Text(deck.Name).With(t =>
                {
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    t.VerticalAlignment = VerticalAlignment.Center;
                })),
                Ui.Auto(Ui.Button("연결", async () => Reply(await editor.SendAsync(new ControlRequest.Pair(deck.Id)))))));
        }
    }

    private void Pairing(PairingStep step)
    {
        switch (step)
        {
            case PairingStep.Connecting connecting:
                Add(StatusPopover.Heading($"{connecting.Deck}에 연결하는 중이에요"), Ui.Row(8, Ui.Auto(new Spinner()), Ui.Fill(null), Ui.Auto(Cancel())));
                break;
            case PairingStep.Code code:
                // 세 자리씩 띄워 읽기 쉽게 한다
                var digits = code.Digits.Length > 3 ? $"{code.Digits[..3]} {code.Digits[3..]}" : code.Digits;
                var number = Ui.Text(digits, 34, FontWeights.SemiBold).With(t =>
                {
                    t.HorizontalAlignment = HorizontalAlignment.Center;
                    t.Margin = new Thickness(0, 4, 0, 4);
                    Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
                });
                // Windows 관례대로 [같아요] [달라요] 를 오른쪽에 둔다
                var same = Ui.Button("같아요", async () => await editor.SendAsync(new ControlRequest.AnswerPair(true)), accent: true).With(b =>
                {
                    b.IsDefault = true;
                    b.MinWidth = 80;
                });
                var different = Ui.Button("달라요", async () => await editor.SendAsync(new ControlRequest.AnswerPair(false))).With(b => b.MinWidth = 80);
                Add(StatusPopover.Heading("덱 화면의 숫자와 같나요?"), number,
                    StatusPopover.Caption("같을 때만 연결하세요. 다르면 같은 Wi-Fi에 있는 다른 기기가 끼어든 것일 수 있어요."),
                    Ui.HStack(8, same, different).With(s => s.HorizontalAlignment = HorizontalAlignment.Right));
                break;
            case PairingStep.WaitingDeck:
                Add(StatusPopover.Heading("덱에서 ‘연결’을 눌러 주세요"), StatusPopover.Caption("덱 화면에도 같은 숫자가 떠 있어요."),
                    Ui.Row(8, Ui.Auto(new Spinner()), Ui.Fill(null), Ui.Auto(Cancel())));
                break;
            case PairingStep.Failed failed:
                Add(StatusPopover.Heading("연결하지 못했어요"), StatusPopover.Caption(failed.Message),
                    Ui.Button("다시 고르기", async () => await editor.SendAsync(new ControlRequest.CancelPair())));
                break;
        }
    }

    private Button Cancel() => Ui.Button("그만두기", async () => await editor.SendAsync(new ControlRequest.CancelPair()));

    private void Reply(ControlReply reply)
    {
        if (reply is ControlReply.Failed failed) editor.Show(failed.Message, undoable: false);
    }

    private void Add(params UIElement[] elements)
    {
        foreach (var element in elements) Children.Add(element);
    }
}

/// <summary>덱 앱 업데이트. 설정의 연결 탭과 명령 막대의 연결 정보에 같은 것을 보인다.</summary>
internal static class DeckUpdateView
{
    /// <param name="current">지금 덱에 있는 덱 앱 버전. 알리지 않는 옛 덱 앱이면 null</param>
    public static UIElement Build(DeckUpdate update, string? current) => update.Step switch
    {
        DeckUpdateStep.Sending(var progress) => Ui.VStack(6,
            Ui.Note($"덱에 보내는 중 · {(int)(progress * 100)}%").With(t => Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular)),
            new ProgressBar { Minimum = 0, Maximum = 1, Value = progress }),
        DeckUpdateStep.Installing => Ui.Row(8,
            Ui.Auto(new Spinner(14).With(s => s.VerticalAlignment = VerticalAlignment.Top)),
            Ui.Fill(Ui.Para("덱이 설치하고 있어요. 덱 앱이 다시 시작되면 저절로 다시 연결돼요.", 13))),
        DeckUpdateStep.Failed(var message) => Ui.Row(12,
            Ui.Fill(Guide.Warning(message)),
            Ui.Auto(Send("다시 보내기"))),
        _ => Ui.Row(12,
            Ui.Fill(Ui.Para(update.Required
                ? $"덱 앱을 {update.Version}으로 올리면 다시 쓸 수 있어요."
                : $"덱 앱 {update.Version}이 있어요. 지금 덱은 {current ?? "4.0.0"}이에요.", 13)),
            Ui.Auto(Send("덱 앱 업데이트"))),
    };

    private static Button Send(string title) => Ui.Button(title, async () =>
    {
        if (await App.Editor.SendAsync(new ControlRequest.UpdateDeckApp()) is ControlReply.Failed failed) App.Editor.Show(failed.Message, undoable: false);
    }).With(b =>
    {
        b.ToolTip = "이 PC 프로그램에 든 덱 앱을 Wi-Fi로 덱에 보내 설치해요";
        b.VerticalAlignment = VerticalAlignment.Top;
    });
}
