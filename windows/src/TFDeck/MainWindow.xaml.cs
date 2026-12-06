using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TFDeck.Control;
using KeyboardKey = System.Windows.Input.Key;

namespace TFDeck.App;

/// <summary>메인 창. 닫으면 앱이 끝나고, 덱은 에이전트가 계속 맡는다.</summary>
public partial class MainWindow : Window
{
    private readonly Editor editor = App.Editor;
    private readonly EditorCanvas canvas = new();
    private readonly Button undo;
    private readonly Button redo;
    private bool waiting = true;

    public MainWindow()
    {
        InitializeComponent();
        undo = Ui.Subtle(Ui.Glyph(""), editor.Undo, "되돌리기 (Ctrl+Z)");
        redo = Ui.Subtle(Ui.Glyph(""), editor.Redo, "다시 하기 (Ctrl+Y)");
        Leading.Children.Add(undo);
        Leading.Children.Add(redo);
        Trailing.Children.Add(new StatusButton { Margin = new Thickness(0, 0, 4, 0) });
        Trailing.Children.Add(Ui.Subtle(Ui.Glyph(""), () => App.OpenSettings(), "설정 (Ctrl+,)"));
        Trailing.Children.Add(HelpButton());
        LibraryPane.Child = new LibraryView();
        InspectorPane.Child = new InspectorView();

        Watch.On(this, editor, () =>
        {
            undo.IsEnabled = editor.CanUndo;
            redo.IsEnabled = editor.CanRedo;
        }, nameof(Editor.CanUndo), nameof(Editor.CanRedo));
        Watch.On(this, editor, ShowCenter, nameof(Editor.State), nameof(Editor.Unreachable));
        Watch.On(this, App.Background, ShowCenter, nameof(BackgroundAgent.State));
        Watch.On(this, editor, Onboard, nameof(Editor.State));
        Loaded += (_, _) => OpenForSnapshot();
    }

    /// <summary>Mac 의 메뉴 막대 단축키. 입력 칸이 먼저 받은 것(글자 되돌리기 등)은 건드리지 않는다.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case KeyboardKey.Z when ctrl && !shift && editor.CanUndo:
                editor.Undo();
                break;
            case KeyboardKey.Y when ctrl && editor.CanRedo:
            case KeyboardKey.Z when ctrl && shift && editor.CanRedo:
                editor.Redo();
                break;
            case KeyboardKey.OemComma when ctrl:
                App.OpenSettings();
                break;
            case KeyboardKey.F1:
                App.ShowHelp();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>도움말 단추. Mac 의 도움말 메뉴에 있던 것을 여기 모은다.</summary>
    private Button HelpButton()
    {
        var menu = new ContextMenu
        {
            Items =
            {
                Item("TF Deck 도움말", () => App.ShowHelp(), "F1"),
                Item("처음 설정 다시 하기", App.ShowOnboarding),
                new Separator(),
                Item("덱 설치 안내 (GitHub)", () => App.OpenLink(new Uri(App.InstallUrl))),
            },
        };
        Button? button = null;
        button = Ui.Subtle(Ui.Glyph(""), () =>
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }, "도움말 (F1)");
        return button;

        static MenuItem Item(string header, Action click, string? gesture = null)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            item.Click += (_, _) => click();
            return item;
        }
    }

    /// <summary>가운데: 덱 편집, 또는 에이전트에 닿지 못했을 때의 안내</summary>
    private void ShowCenter()
    {
        if (editor.State is not null)
        {
            Center.Content = canvas;
            return;
        }
        if (editor.Unreachable is not { } message)
        {
            Center.Content = Ui.VStack(10, new Spinner(24).With(s => s.HorizontalAlignment = HorizontalAlignment.Center),
                Ui.Text("백그라운드 프로그램에 연결하는 중이에요", 13).Secondary()).With(Centered);
            return;
        }
        var actions = Ui.VStack(8,
            Ui.Button("덱 연결 켜기", () =>
            {
                App.Background.Enable();
                editor.Subscribe();
            }, accent: true).With(b => b.HorizontalAlignment = HorizontalAlignment.Center),
            App.Background.State == BackgroundAgent.Status.NeedsApproval
                ? Ui.Button("시작 프로그램 열기", BackgroundAgent.OpenStartupSettings).With(b => b.HorizontalAlignment = HorizontalAlignment.Center)
                : null,
            Ui.Link("백그라운드 프로그램 도움말", () => App.OpenLink(new Uri("help:background"))).With(b => b.HorizontalAlignment = HorizontalAlignment.Center));
        actions.Margin = new Thickness(0, 8, 0, 0);
        Center.Content = Ui.VStack(8,
            Ui.Glyph("", 40).Secondary().With(t =>
            {
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Margin = new Thickness(0, 0, 0, 8);
            }),
            Ui.Text("덱 연결이 꺼져 있어요", 20, FontWeights.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            Ui.Para($"{message}. 덱 연결을 켜면 여기서 덱을 꾸밀 수 있어요.", 13).Secondary().With(t => t.TextAlignment = TextAlignment.Center),
            actions).With(s =>
            {
                Centered(s);
                s.MaxWidth = 380;
            });
    }

    private static void Centered(FrameworkElement element)
    {
        element.HorizontalAlignment = HorizontalAlignment.Center;
        element.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>처음 연 사람이고 페어링한 덱이 없을 때만 안내를 띄운다. 이미 쓰던 사람은 띄우지 않는다.</summary>
    private void Onboard()
    {
        var link = editor.State?.Link;
        var was = waiting;
        waiting = link is null;
        if (!was || link is null || AppSettings.GetBool("onboarded")) return;
        if (link is Link.NotPaired) App.ShowOnboarding();
        else AppSettings.SetBool("onboarded", true);
    }

    /// <summary>
    /// 개발용: TFDECK_SNAPSHOT_OPEN=settings-general|settings-connection|settings-diagnostics 이면 설정 창을,
    /// onboarding-&lt;0…4&gt; 이면 처음 설정 안내를, help-&lt;글&gt; 이면 도움말을 연다. (popover|picker|idle 은 Editor 가 연다)
    /// </summary>
    private static void OpenForSnapshot()
    {
        var open = Environment.GetEnvironmentVariable("TFDECK_SNAPSHOT_OPEN") ?? "";
        if (open.StartsWith("settings-") && Enum.TryParse<SettingsTab>(open["settings-".Length..], ignoreCase: true, out var tab)) App.OpenSettings(tab);
        if (open.StartsWith("onboarding")) App.ShowOnboarding();
        if (open.StartsWith("help-")) App.ShowHelp(open["help-".Length..]);
    }
}
