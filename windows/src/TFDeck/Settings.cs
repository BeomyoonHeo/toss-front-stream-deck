using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using TFDeck.Control;

namespace TFDeck.App;

/// <summary>설정 창 (Ctrl+,): 일반 · 연결 · 진단. 왼쪽 목록에서 고른다 (Windows 11 설정처럼).</summary>
public sealed class SettingsWindow : Window
{
    private static readonly (SettingsTab Tab, string Glyph, string Title)[] Tabs =
    [
        (SettingsTab.General, "", "일반"),
        (SettingsTab.Connection, "", "연결"),
        (SettingsTab.Diagnostics, "", "진단"),
    ];

    private readonly Editor editor = App.Editor;
    private readonly ListBox nav = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(8, 12, 8, 12) };
    private readonly ScrollViewer content = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly GeneralPane general = new();
    private ConnectionPane? connection;
    private DiagnosticsPane? diagnostics;
    private SettingsTab tab;

    public SettingsWindow()
    {
        Title = "TF Deck 설정";
        Width = 860;
        Height = 700;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        tab = Enum.TryParse<SettingsTab>(AppSettings.GetString("settingsTab"), ignoreCase: true, out var saved) ? saved : SettingsTab.Connection;
        foreach (var (t, glyph, title) in Tabs)
        {
            nav.Items.Add(new ListBoxItem
            {
                Tag = t,
                Content = Ui.HStack(12, Ui.Glyph(glyph), Ui.Text(title)).With(s => s.Margin = new Thickness(4, 2, 4, 2)),
            });
        }
        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedItem is ListBoxItem { Tag: SettingsTab t }) Select(t);
        };
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(content, 1);
        root.Children.Add(nav);
        root.Children.Add(content);
        Content = root;
        Guide.HelpKey(this);
        // 사용자가 Windows 설정에서 시작 프로그램을 바꿨을 수 있다
        Activated += (_, _) => App.Background.Refresh();
        Watch.On(this, editor, ShowTab, nameof(Editor.State));
    }

    /// <summary>이 탭을 보인다. 다음에 열 때도 이 탭이다.</summary>
    public void Select(SettingsTab next)
    {
        AppSettings.SetString("settingsTab", next.ToString().ToLowerInvariant());
        tab = next;
        ShowTab();
    }

    private void ShowTab()
    {
        nav.SelectedItem = nav.Items.Cast<ListBoxItem>().First(i => i.Tag is SettingsTab t && t == tab);
        // 연결·진단은 에이전트의 상태가 있어야 그릴 수 있다
        var state = editor.State is not null;
        FrameworkElement next = tab switch
        {
            SettingsTab.General => general,
            SettingsTab.Connection when state => connection ??= new ConnectionPane(),
            SettingsTab.Diagnostics when state => diagnostics ??= new DiagnosticsPane(),
            _ => Unavailable(),
        };
        if (content.Content is FrameworkElement { Tag: "unavailable" } && next.Tag is "unavailable") return;
        if (content.Content != next) content.Content = next;
    }

    private static FrameworkElement Unavailable() => Ui.VStack(8,
        Ui.Glyph("", 40).Secondary().With(t => t.Margin = new Thickness(0, 0, 0, 8)),
        Ui.Para("백그라운드 프로그램에 연결하지 못했어요", 20).With(t =>
        {
            t.FontWeight = FontWeights.SemiBold;
            t.TextAlignment = TextAlignment.Center;
        }),
        Ui.Note("일반 탭에서 ‘로그인할 때 덱 연결 켜기’를 켜 주세요.").With(t => t.TextAlignment = TextAlignment.Center)).With(s =>
        {
            s.Tag = "unavailable";
            s.MaxWidth = 380;
            s.Margin = new Thickness(0, 140, 0, 0);
            s.HorizontalAlignment = HorizontalAlignment.Center;
        });
}

/// <summary>설정 칸의 한 쪽: 큰 제목과 묶음들 (Mac 의 Form .grouped)</summary>
internal abstract class SettingsPage : Stack
{
    protected SettingsPage(string title) : base(Orientation.Vertical, 24)
    {
        Margin = new Thickness(28, 20, 28, 28);
        MaxWidth = 760;
        HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(Ui.Text(title, 28, FontWeights.SemiBold));
    }

    /// <summary>왼쪽에 이름과 설명, 오른쪽에 값 (Mac 의 LabeledContent)</summary>
    public static Grid Labeled(string label, string? detail, UIElement? value) => Ui.Row(12,
        Ui.Fill(Ui.VStack(2, Ui.Text(label), detail is null ? null : Ui.Caption(detail)).With(s => s.VerticalAlignment = VerticalAlignment.Center)),
        Ui.Auto(value is FrameworkElement e ? e.With(v => v.VerticalAlignment = VerticalAlignment.Center) : value));

    public static Grid Labeled(string label, string value) => Labeled(label, null, Value(value));

    public static TextBlock Value(string text) => Ui.Text(text).Secondary().With(t => Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular));

    /// <summary>켜고 끄는 줄 (Mac 의 Toggle). 이름과 설명은 왼쪽, 스위치는 오른쪽이다.</summary>
    public static CheckBox Toggle(string label, string detail) => new CheckBox
    {
        Content = Ui.VStack(2, Ui.Text(label), Ui.Caption(detail)),
    }.Res(StyleProperty, "ToggleSwitchStyle");

    /// <summary>에이전트의 답이 실패면 메인 창에 알린다</summary>
    public static void Reply(ControlReply reply)
    {
        if (reply is ControlReply.Failed failed) App.Editor.Show(failed.Message, undoable: false);
    }
}

/// <summary>설정의 한 묶음: 위 제목, 줄들을 담은 카드, 아래 설명 (Mac 의 Section)</summary>
internal sealed class FormSection : Stack
{
    private readonly StackPanel rows = new();
    private readonly Border footer = new() { Margin = new Thickness(2, 0, 2, 0), Visibility = Visibility.Collapsed };

    public FormSection(string? header, string? note = null) : base(Orientation.Vertical, 8)
    {
        if (header is not null)
        {
            Children.Add(Ui.Row(8, Ui.Fill(Ui.Heading(header)), Ui.Auto(note is null ? null : Ui.Caption(note).With(t => t.VerticalAlignment = VerticalAlignment.Bottom)))
                .With(g => g.Margin = new Thickness(2, 0, 2, 0)));
        }
        Children.Add(Guide.Card(rows, 0));
        Children.Add(footer);
    }

    public FormSection Add(params UIElement?[] items)
    {
        foreach (var item in items)
        {
            if (item is null) continue;
            if (rows.Children.Count > 0) rows.Children.Add(Ui.Divider());
            rows.Children.Add(new Border { Padding = new Thickness(16, 12, 16, 12), Child = item });
        }
        return this;
    }

    public void Clear() => rows.Children.Clear();

    /// <summary>카드 아래의 설명. null 이면 없앤다.</summary>
    public UIElement? Footer
    {
        set
        {
            footer.Child = value;
            footer.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}

// MARK: - 일반

internal sealed class GeneralPane : SettingsPage
{
    private readonly BackgroundAgent background = App.Background;
    private readonly CheckBox toggle = Toggle("로그인할 때 덱 연결 켜기", "덱의 키를 받는 프로그램이에요. 이 창을 닫아도 덱은 계속 동작해요.");
    private readonly FormSection section = new("백그라운드");

    public GeneralPane() : base("일반")
    {
        toggle.Click += (_, _) =>
        {
            if (toggle.IsChecked == true) background.Enable();
            else if (Ui.Confirm(Window.GetWindow(this), "덱 연결을 끌까요?", "끄면 덱의 키가 동작하지 않고, 이 창에서 바꾼 내용도 덱에 가지 않아요.", "끄기")) background.Disable();
            Update();
        };
        Children.Add(section.Add(toggle));
        Children.Add(new FormSection("이 PC").Add(Labeled("덱에 보이는 이름", "페어링할 때 덱 화면에 나와요. Windows 설정 → 시스템 → 정보에서 바꿔요.", Value(App.PcName))));
        Children.Add(new FormSection("안내").Add(
            Labeled("처음 설정 안내", null, Ui.Button("다시 보기", App.ShowOnboarding)),
            Labeled("도움말", null, Ui.Button("열기", () => App.ShowHelp("intro")))));
        Watch.On(this, background, Update, nameof(BackgroundAgent.State), nameof(BackgroundAgent.Error));
    }

    private void Update()
    {
        toggle.IsChecked = background.State != BackgroundAgent.Status.Off;
        var lines = Ui.VStack(6);
        switch (background.State)
        {
            case BackgroundAgent.Status.On:
                lines.Children.Add(Ui.Note("시작 프로그램에 TF Deck이 들어가 있어요."));
                break;
            case BackgroundAgent.Status.Off:
                lines.Children.Add(Ui.Para("꺼져 있어요. 덱의 키가 동작하지 않고, 바꾼 내용도 덱에 가지 않아요.", 13).Res(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush"));
                break;
            case BackgroundAgent.Status.NeedsApproval:
                lines.Children.Add(Ui.Para("Windows 설정 → 앱 → 시작 프로그램에서 TF Deck을 켜 주세요.", 13).Res(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush"));
                lines.Children.Add(Ui.Button("시작 프로그램 열기", BackgroundAgent.OpenStartupSettings).With(b => b.HorizontalAlignment = HorizontalAlignment.Left));
                break;
        }
        if (background.Error is { } error) lines.Children.Add(Ui.Para(error, 13).Res(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush"));
        section.Footer = lines;
    }
}

// MARK: - 연결

internal sealed class ConnectionPane : SettingsPage
{
    private readonly Editor editor = App.Editor;
    private readonly FormSection deck = new("덱");
    private readonly FormSection update = new("덱 앱 업데이트");
    private readonly FormSection finding = new("덱을 찾는 방법");
    private readonly RadioButton automatic;
    private readonly RadioButton manualChoice;
    private readonly SearchBox address = new("192.168.0.23");
    private readonly Button check;
    private readonly Grid addressRow;
    private readonly Border probeLine = new();
    private readonly CheckBox notify = Toggle("덱 연결이 끊기면 알리기", "끊긴 뒤 1분 안에 다시 이어지지 않으면 Windows 알림을 한 번 보내요.");
    private bool started;
    private bool manual;
    private bool probing;
    private ControlReply? probe;
    private bool renaming;
    private string newName = "";
    private string shown = "";
    private string shownUpdate = "";
    private TextBlock? since;
    private TextBlock? rtt;

    private ControlState State => editor.State!;

    public ConnectionPane() : base("연결")
    {
        automatic = Option("자동으로 찾기", "같은 Wi-Fi에서 덱을 찾는 동안 마지막으로 연결한 주소도 시도해요. 주소가 바뀌면 새 주소를 기억해요.", false);
        manualChoice = Option("주소 직접 입력", "공유기가 기기 찾기를 막아 덱이 목록에 안 보일 때 써요.", true);
        check = Ui.Button("확인", Check).With(b => b.MinWidth = 72);
        address.Box.TextChanged += (_, _) => check.IsEnabled = address.Text.Trim(' ', '\t').Length > 0 && !probing;
        address.Box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Check();
            e.Handled = true;
        };
        addressRow = Ui.Row(8, Ui.Fill(address), Ui.Auto(check));
        finding.Add(Ui.VStack(10, automatic, manualChoice, addressRow, probeLine));
        notify.Click += (_, _) => Save(State.Settings with { Notify = notify.IsChecked == true });
        Children.Add(deck);
        Children.Add(update);
        Children.Add(finding);
        Children.Add(new FormSection("알림").Add(notify));
        Watch.On(this, editor, Render, nameof(Editor.State));
    }

    private RadioButton Option(string title, string detail, bool value)
    {
        var option = new RadioButton
        {
            GroupName = "finding",
            Content = Ui.VStack(2, Ui.Text(title), Ui.Caption(detail)),
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        option.Click += (_, _) => SetManual(value);
        return option;
    }

    private void Render()
    {
        if (editor.State is not { } state) return;
        if (!started)
        {
            started = true;
            manual = state.Settings.Address is not null;
            address.Text = state.Settings.Address ?? state.Connection?.Address ?? "";
        }
        RenderDeck(state);
        RenderUpdate(state);
        RenderFinding(state);
        notify.IsChecked = state.Settings.Notify;
    }

    // MARK: 덱

    /// <summary>상태는 2초마다 온다. 응답 시간·연결된 지만 바꾸고, 나머지가 바뀔 때만 다시 만든다 (이름을 고치는 중일 수 있다).</summary>
    private void RenderDeck(ControlState state)
    {
        var info = state.Connection;
        var drop = LastDrop(state);
        var next = $"{state.Link}|{(info is null ? null : info with { RttMs = null })}|{state.PairedAt}|{drop}|{renaming}";
        if (next != shown)
        {
            shown = next;
            BuildDeck(state, info, drop);
        }
        if (info is null) return;
        if (since is not null) since.Text = Span(DateTimeOffset.Now - info.Since);
        if (rtt is not null) rtt.Text = info.RttMs is { } ms ? $"{ms}ms" : "재는 중";
    }

    private void BuildDeck(ControlState state, ConnectionInfo? info, LinkEvent? drop)
    {
        deck.Clear();
        since = null;
        rtt = null;
        string name;
        switch (state.Link)
        {
            case Link.Searching searching:
                name = searching.Deck;
                break;
            case Link.Connected connected:
                name = connected.Deck;
                break;
            default:
                deck.Add(Ui.VStack(6,
                    Ui.Glyph("", 28).Secondary(),
                    Ui.Heading("연결한 덱이 없어요").With(t => t.TextAlignment = TextAlignment.Center),
                    Ui.Note("같은 Wi-Fi에 있는 덱을 골라 6자리 숫자를 맞추면 연결돼요.").With(t => t.TextAlignment = TextAlignment.Center),
                    Ui.Button("덱 연결하기…", Choose).With(b =>
                    {
                        b.HorizontalAlignment = HorizontalAlignment.Center;
                        b.Margin = new Thickness(0, 4, 0, 0);
                    })).With(s => s.Margin = new Thickness(0, 10, 0, 10)));
                return;
        }
        var on = state.Link is Link.Connected;
        deck.Add(Ui.Row(12,
            Ui.Auto(Ui.Glyph("", 26).Secondary()),
            Ui.Fill(Ui.VStack(2, NameRow(name), Ui.Note(on ? "토스 프론트 · Wi-Fi로 연결됨" : "토스 프론트 · 찾는 중"))),
            Ui.Auto(Guide.Pill(on ? true : null, on ? "연결됨" : "찾는 중")),
            Ui.Auto(Ui.Button("다시 연결", async () => Reply(await editor.SendAsync(new ControlRequest.Reconnect()))).With(b => b.ToolTip = "연결을 끊고 바로 다시 찾아요"))));
        if (!on && drop is not null)
        {
            deck.Add(Guide.Warning($"{drop.Time.ToLocalTime():t}에 끊겼어요 ({drop.Detail}). 덱이 켜져 있고 같은 Wi-Fi에 있으면 저절로 다시 이어져요."));
        }
        if (info is not null)
        {
            if (on)
            {
                since = Value("");
                rtt = Value("");
                deck.Add(
                    Labeled("찾은 방법", info.Manual ? "입력한 주소" : "자동으로 찾음"),
                    Labeled("덱 주소", info.Address),
                    Labeled("연결된 지", null, since),
                    Labeled("응답 시간", null, rtt),
                    Labeled("통신 규격", $"v{info.ProtocolVersion} · 암호화"),
                    Labeled("덱 앱 버전", info.AppVersion ?? "모름"),
                    // 통신 규격이 다른 덱은 화면 크기를 알리지 않을 수 있다
                    info.ScreenWidth > 0 ? Labeled("덱 화면", $"{info.ScreenWidth}×{info.ScreenHeight}") : null);
            }
            else if (info.Until is { } until)
            {
                deck.Add(
                    Labeled("마지막 주소", info.Address),
                    Labeled("마지막 연결", $"{until.ToLocalTime():d} {until.ToLocalTime():t}까지 {Span(until - info.Since)}"));
            }
        }
        if (state.PairedAt is { } pairedAt) deck.Add(Labeled("페어링한 날", pairedAt.ToLocalTime().ToString("D", CultureInfo.CurrentCulture)));
        deck.Add(Ui.Row(8,
            Ui.Auto(Ui.Button("다른 덱으로 바꾸기…", Choose)),
            Ui.Fill(null),
            Ui.Auto(Ui.Destructive("연결 해제…", async () =>
            {
                if (!Ui.Confirm(Window.GetWindow(this), "이 덱과 연결을 해제할까요?",
                        "덱의 키가 더는 이 PC에서 동작하지 않아요. 다시 쓰려면 덱을 골라 숫자를 맞춰야 해요.", "연결 해제")) return;
                Reply(await editor.SendAsync(new ControlRequest.Unpair()));
            }))));
    }

    private void RenderUpdate(ControlState state)
    {
        var next = $"{state.DeckUpdate}|{state.Connection?.AppVersion}";
        if (next == shownUpdate) return;
        shownUpdate = next;
        update.Clear();
        update.Visibility = state.DeckUpdate is null ? Visibility.Collapsed : Visibility.Visible;
        if (state.DeckUpdate is { } deckUpdate) update.Add(DeckUpdateView.Build(deckUpdate, state.Connection?.AppVersion));
    }

    /// <summary>덱 이름과 연필. 연필을 누르면 이 PC 에서 부르는 이름을 고친다.</summary>
    private UIElement NameRow(string name)
    {
        if (!renaming)
        {
            return Ui.HStack(4, Ui.Text(name, 14, FontWeights.SemiBold), Ui.Subtle(Ui.Glyph("", 12), () =>
            {
                newName = name;
                renaming = true;
                Render();
            }, "이 PC에서 부르는 이름 바꾸기"));
        }
        var box = new TextBox { Text = newName, MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
        box.TextChanged += (_, _) => newName = box.Text;
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            renaming = false;
            if (e.Key == Key.Enter) Rename();
            Render();
        };
        box.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return box;
    }

    private async void Rename() => Reply(await editor.SendAsync(new ControlRequest.RenameDeck(newName)));

    /// <summary>마지막으로 연결된 뒤에 끊긴 기록</summary>
    private static LinkEvent? LastDrop(ControlState state)
    {
        if (state.Events.LastOrDefault(e => e.Kind == LinkEventKind.Dropped) is not { } drop) return null;
        var connected = state.Events.LastOrDefault(e => e.Kind == LinkEventKind.Connected);
        return connected is null || connected.Time <= drop.Time ? drop : null;
    }

    /// <summary>걸린 시간: "1시간 5분", "5분 12초", "40초" (Mac 의 Duration 의 narrow 단위 둘)</summary>
    public static string Span(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        var hours = (int)span.TotalHours;
        return hours > 0 ? $"{hours}시간 {span.Minutes}분"
            : span.Minutes > 0 ? $"{span.Minutes}분 {span.Seconds}초"
            : $"{span.Seconds}초";
    }

    private void Choose() => new PairDialog { Owner = Window.GetWindow(this) }.ShowDialog();

    // MARK: 찾는 방법

    private void RenderFinding(ControlState state)
    {
        automatic.IsChecked = !manual;
        manualChoice.IsChecked = manual;
        addressRow.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
        check.IsEnabled = address.Text.Trim(' ', '\t').Length > 0 && !probing;
        probeLine.Child = !manual ? null
            : probing ? Ui.HStack(6, new Spinner(12), Ui.Note("덱에 인사하는 중이에요"))
            : probe switch
            {
                ControlReply.Succeeded succeeded => Ui.Row(6,
                    Ui.Auto(Ui.Glyph("", 13).Res(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush")),
                    Ui.Fill(Ui.Para($"{succeeded.Message}. 이 주소로 연결해요.", 13).Res(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush"))),
                ControlReply.Failed failed => Guide.Warning(failed.Message),
                _ => state.Settings.Address is { } saved ? Ui.Note($"{saved}로 찾고 있어요.") : null,
            };
        probeLine.Visibility = probeLine.Child is null ? Visibility.Collapsed : Visibility.Visible;
        finding.Footer = Guide.Rich(manual
            ? "덱 주소는 덱 왼쪽 가장자리의 손잡이를 누르면 나오는 메뉴에 있어요. 주소가 자주 바뀌면 공유기 설정에서 덱에 고정 주소를 주세요. [주소로 직접 연결하기](help:manual)"
            : "덱이 목록에 안 보이면 [덱이 목록에 안 보여요](help:p-notfound)를 먼저 확인해 보세요.", 13).Secondary();
    }

    private void SetManual(bool on)
    {
        if (manual == on) return;
        manual = on;
        probe = null;
        if (!on && State.Settings.Address is not null) Save(State.Settings with { Address = null });
        RenderFinding(State);
    }

    /// <summary>주소에 덱이 있는지 보고, 응답하면 그 주소로 찾게 저장한다.</summary>
    private async void Check()
    {
        var typed = address.Text.Trim(' ', '\t');
        if (typed.Length == 0 || probing) return;
        probing = true;
        probe = null;
        RenderFinding(State);
        var answer = await editor.SendAsync(new ControlRequest.Probe(typed));
        probing = false;
        probe = answer;
        if (answer is ControlReply.Succeeded) Save(State.Settings with { Address = typed });
        if (editor.State is { } state) RenderFinding(state);
    }

    private async void Save(TFDeck.Deck.ConnectionSettings next) => Reply(await editor.SendAsync(new ControlRequest.SetConnection(next)));
}

/// <summary>덱을 고르고 페어링하는 창 (Mac 의 시트). 새 덱과 연결되면 닫힌다.</summary>
internal sealed class PairDialog : Window
{
    private readonly Editor editor = App.Editor;

    public PairDialog()
    {
        Title = "TF Deck";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // IsCancel 단추는 Esc 로도 눌리고 DialogResult 로 닫는다 (Ui.Confirm 과 같다)
        var close = Ui.Button("닫기", () => DialogResult = false).With(b =>
        {
            b.MinWidth = 96;
            b.IsCancel = true;
        });
        var root = new StackPanel
        {
            Width = 420,
            Children =
            {
                Ui.VStack(12,
                    Ui.Para("덱 고르기", 20).With(t => t.FontWeight = FontWeights.SemiBold),
                    Ui.Note("덱 앱이 켜져 있고 이 PC와 같은 Wi-Fi에 있으면 여기에 보여요. 주소를 직접 입력해 확인한 덱도 여기에 보여요."),
                    new PairPicker()).With(s => s.Margin = new Thickness(24)),
                new Border
                {
                    Padding = new Thickness(24, 16, 24, 16),
                    Child = close.With(b => b.HorizontalAlignment = HorizontalAlignment.Right),
                }.Res(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush"),
            },
        };
        Content = root;
        var last = editor.State?.Link;
        Watch.On(root, editor, () =>
        {
            var link = editor.State?.Link;
            if (link != last && link is Link.Connected && editor.State?.Pairing is null) Close();
            last = link;
        }, nameof(Editor.State));
        Closed += (_, _) =>
        {
            if (editor.State?.Pairing is not null) _ = editor.SendAsync(new ControlRequest.CancelPair());
        };
    }
}

// MARK: - 진단

internal sealed class DiagnosticsPane : SettingsPage
{
    private readonly Editor editor = App.Editor;
    private readonly BackgroundAgent background = App.Background;
    private readonly FormSection checks = new("점검");
    private readonly FormSection versions = new("버전");
    private readonly FormSection log = new("최근 연결 기록", "백그라운드 프로그램이 다시 켜지면 지워져요");
    private readonly Button copy;
    private string shownChecks = "";
    private string? shownVersions;
    private object? shownEvents;

    private ControlState State => editor.State!;
    private static string AppVersion => Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "개발 빌드";

    public DiagnosticsPane() : base("진단")
    {
        copy = Ui.Button("진단 정보 복사", Copy).With(b => b.MinWidth = 120);
        Children.Add(checks);
        Children.Add(versions);
        Children.Add(log);
        Children.Add(new FormSection(null).Add(Ui.Row(12,
            Ui.Auto(copy.With(b => b.VerticalAlignment = VerticalAlignment.Top)),
            Ui.Fill(Ui.Note("위의 점검 결과와 기록, 덱 이름·주소·규격을 복사해요. 페어링 키와 키 배치는 넣지 않아요.")))));
        Watch.On(this, editor, Render, nameof(Editor.State));
        Watch.On(this, background, Render, nameof(BackgroundAgent.State));
    }

    private void Render()
    {
        if (editor.State is not { } state) return;
        var next = $"{background.State}|{state.Discovery}|{state.PrivateNetwork}|{state.Network}|{FoundText(state)}|{state.Link}|{state.Connection?.RttMs}";
        if (next != shownChecks)
        {
            shownChecks = next;
            var on = background.State == BackgroundAgent.Status.On;
            checks.Clear();
            checks.Add(
                Labeled("백그라운드 프로그램", null, Guide.Pill(on, on ? "켜짐" : "꺼짐")),
                Labeled("덱 찾기", "같은 네트워크에서 덱을 찾는 기능이에요", state.Discovery switch
                {
                    true => Guide.Pill(true, "돌고 있음"),
                    false => Guide.Pill(false, "시작하지 못함"),
                    null => Value("모름"),
                }),
                Labeled("네트워크 프로필", "공용이면 Windows 방화벽이 덱 찾기를 막을 수 있어요", state.PrivateNetwork switch
                {
                    true => Guide.Pill(true, "개인"),
                    false => Ui.HStack(8, Ui.Button("네트워크 설정 열기", Guide.OpenNetworkSettings), Guide.Pill(false, "공용")),
                    null => Value("모름"),
                }),
                Labeled("이 PC의 네트워크", state.Network ?? "확인 중"),
                Labeled("같은 Wi-Fi에서 찾은 덱", "응답하지 않는 오래된 광고도 섞일 수 있어요", Value(FoundText(state))),
                Labeled("덱 연결", null, state.Link switch
                {
                    Link.Connected => Guide.Pill(true, state.Connection?.RttMs is { } ms ? $"연결됨 · {ms}ms" : "연결됨"),
                    Link.Searching => Guide.Pill(null, "찾는 중"),
                    _ => Value("페어링 없음"),
                }));
        }
        var nextVersions = $"{state.AgentVersion}|{state.Connection?.AppVersion}|{state.BundledDeckApp}";
        if (nextVersions != shownVersions)
        {
            shownVersions = nextVersions;
            versions.Clear();
            versions.Add(
                Labeled("설정 앱", AppVersion),
                Labeled("백그라운드 프로그램", state.AgentVersion ?? "개발 빌드"),
                Labeled("덱 앱", "앞자리가 이 PC와 다르면 덱 앱 업데이트만 할 수 있어요", Value(state.Connection?.AppVersion ?? "모름")),
                Labeled("이 PC에 든 덱 앱", "덱의 것보다 새것이면 연결 탭에서 덱에 보낼 수 있어요", Value(state.BundledDeckApp ?? "없음")));
        }
        if (!Equals(shownEvents, state.Events))
        {
            shownEvents = state.Events;
            log.Clear();
            if (state.Events.Count == 0) log.Add(Ui.Note("아직 기록이 없어요"));
            foreach (var e in state.Events.Reverse()) log.Add(EventRow(e));
        }
    }

    private static Grid EventRow(LinkEvent e) => Ui.Row(10,
        Ui.Auto(Ui.Text(e.Time.ToLocalTime().ToString("T", CultureInfo.CurrentCulture), 13).Secondary().With(t =>
        {
            t.VerticalAlignment = VerticalAlignment.Top;
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        })),
        Ui.Auto(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Top }.Res(Shape.FillProperty, e.Kind switch
        {
            LinkEventKind.Connected => "SystemFillColorSuccessBrush",
            LinkEventKind.Searching => "SystemFillColorCautionBrush",
            LinkEventKind.Dropped => "SystemFillColorCriticalBrush",
            _ => "TextFillColorSecondaryBrush",
        })),
        Ui.Auto(Ui.Text(e.Title, 13).With(t =>
        {
            t.MinWidth = 90;
            t.VerticalAlignment = VerticalAlignment.Top;
        })),
        Ui.Fill(Ui.Para(e.Detail, 13).Secondary().With(t =>
        {
            // 두 줄까지
            t.LineHeight = 18;
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            t.MaxHeight = 36;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
        })));

    private static string FoundText(ControlState state)
    {
        var count = state.Decks.Count;
        if (count == 0) return "없음";
        return state.Link is Link.NotPaired ? $"{count}대" : $"{count}대 · " + (state.Decks.Any(d => d.Paired) ? "이 덱 포함" : "이 덱 없음");
    }

    private async void Copy()
    {
        var state = State;
        var link = state.Link switch
        {
            Link.Connected c => $"연결됨 · {c.Deck}",
            Link.Searching s => $"찾는 중 · {s.Deck}",
            _ => "페어링 없음",
        };
        static string Known(bool? value, string yes, string no) => value is { } v ? v ? yes : no : "모름";
        static string Stamp(DateTimeOffset time) => time.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);
        var lines = new List<string>
        {
            $"TF Deck 진단 · {Stamp(DateTimeOffset.Now)}",
            $"앱: {AppVersion} · 백그라운드 프로그램: {state.AgentVersion ?? "개발 빌드"} · 덱 앱: {state.Connection?.AppVersion ?? "모름"} · 이 PC에 든 덱 앱: {state.BundledDeckApp ?? "없음"} · {RuntimeInformation.OSDescription}",
            $"백그라운드 프로그램: {(background.State == BackgroundAgent.Status.On ? "켜짐" : "꺼짐")}",
            $"덱 찾기: {Known(state.Discovery, "돌고 있음", "시작하지 못함")}",
            $"네트워크 프로필: {Known(state.PrivateNetwork, "개인", "공용")}",
            $"이 PC의 네트워크: {state.Network ?? "모름"}",
            $"덱을 찾는 방법: {(state.Settings.Address is { } a ? $"입력한 주소 {a}" : "자동")}",
            $"끊김 알림: {(state.Settings.Notify ? "켜짐" : "꺼짐")}",
            $"같은 Wi-Fi에서 찾은 덱: {string.Join(", ", state.Decks.Select(d => d.Name))}",
            $"덱 연결: {link}",
        };
        if (state.Connection is { } info)
        {
            lines.Add($"연결: {info.Address} · {(info.Manual ? "입력한 주소" : "자동")} · 규격 v{info.ProtocolVersion} · 화면 {info.ScreenWidth}×{info.ScreenHeight}"
                + $" · {Stamp(info.Since)}부터" + (info.Until is { } until ? $" {Stamp(until)}까지" : "")
                + (info.RttMs is { } ms ? $" · {ms}ms" : ""));
        }
        lines.Add("기록:");
        lines.AddRange(state.Events.Select(e => $"{e.Time.ToLocalTime().ToString("T", CultureInfo.CurrentCulture)} {e.Title} {e.Detail}"));
        try
        {
            Clipboard.SetText(string.Join("\n", lines));
            copy.Content = "복사했어요";
        }
        catch (ExternalException)
        {
            // 다른 프로그램이 클립보드를 잡고 있다
            copy.Content = "복사하지 못했어요";
        }
        await Task.Delay(TimeSpan.FromSeconds(2));
        copy.Content = "진단 정보 복사";
    }
}
