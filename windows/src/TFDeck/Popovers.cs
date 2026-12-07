using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using TFDeck.Deck;
using Key = TFDeck.Deck.Key;
using KeyboardKey = System.Windows.Input.Key;

namespace TFDeck.App;

/// <summary>키를 누르면 뜨는 창: 이름, 크기, 하는 일, 빼기</summary>
public sealed class KeyPopover : Stack
{
    private readonly Editor editor = App.Editor;
    private readonly string id;
    private readonly ContentControl head = new() { Width = 34, Height = 34, Focusable = false };
    private readonly TextBlock title = Ui.Heading("");
    private readonly TextBlock kind = Ui.Caption("");
    private readonly Stack naming;
    private readonly SearchBox name = new("");
    private readonly Button reset;
    private readonly Stepper width;
    private readonly Stepper height;
    private readonly Segmented<MediaButtons> buttons;
    private readonly Stack buttonsRow;
    private readonly TextBlock does = Ui.Note("");
    private readonly Button replace;
    private bool renamed;
    private bool filled;

    public KeyPopover(string id) : base(Orientation.Vertical, 14)
    {
        this.id = id;
        Width = 270;
        Margin = new Thickness(16);
        name.Box.MaxLength = 16;
        name.Box.TextChanged += (_, _) =>
        {
            if (!filled || editor.Find(id) is not var (_, key) || name.Text == (key.Label ?? "")) return;
            editor.Rename(id, name.Text, first: !renamed);
            renamed = true;
        };
        name.Box.KeyDown += (_, e) =>
        {
            if (e.Key != KeyboardKey.Enter) return;
            editor.Popover = null;
            e.Handled = true;
        };
        reset = Ui.Link("원래대로", () => name.Text = "", 12);
        naming = Ui.VStack(4, Ui.Caption("덱에 보이는 이름"), Ui.Row(8, Ui.Fill(name), Ui.Auto(reset)));
        width = new Stepper(w => Resize(w, null));
        height = new Stepper(h => Resize(null, h));
        buttons = new Segmented<MediaButtons>([(MediaButtons.Large, "크게"), (MediaButtons.Medium, "보통"), (MediaButtons.Small, "작게")], b => editor.SetButtons(id, b));
        buttonsRow = Ui.VStack(6, Ui.Caption("재생 버튼"), buttons, Ui.Caption("버튼을 줄이면 곡 정보 창이 커져요."));
        replace = Ui.Button("다른 앱으로 바꾸기…", ChooseApp).With(b => b.FontSize = 13);

        Children.Add(Ui.Row(10, Ui.Auto(head), Ui.Fill(Ui.VStack(1, title, kind).With(s => s.VerticalAlignment = VerticalAlignment.Center))));
        Children.Add(naming);
        Children.Add(Ui.VStack(6, Ui.Caption("크기 (칸)"), width, height));
        Children.Add(buttonsRow);
        Children.Add(Ui.VStack(8, does, replace));
        Children.Add(Ui.Divider());
        Children.Add(Ui.Row(8,
            Ui.Auto(Ui.Destructive("키 빼기", () => editor.Remove(id))),
            Ui.Fill(null),
            Ui.Auto(Ui.Text("Delete 키로도 뺄 수 있어요", 12).Tertiary().With(t => t.VerticalAlignment = VerticalAlignment.Center))));
        Watch.On(this, editor, Refresh, nameof(Editor.Profile));
    }

    private void Refresh()
    {
        if (editor.Find(id) is not var (_, key)) return;
        var p = editor.Profile;
        var widget = WidgetInfo.Of(key.Action);
        var original = Editor.OriginalName(key.Action);
        var app = key.Action.Kind == ActionKind.App;
        if (head.Tag as KeyAction != key.Action)
        {
            head.Tag = key.Action;
            head.Content = app ? AppLibrary.Icon(key.Action.Path ?? "", 34) : AppLibrary.WidgetIcon(widget?.Symbol ?? "music.note", 34);
        }
        title.Text = original;
        kind.Text = $"{(widget is null ? "앱" : "위젯")} · {key.W}×{key.H}";
        naming.Visibility = key.Action.Kind is ActionKind.Media or ActionKind.System ? Visibility.Collapsed : Visibility.Visible;
        name.Placeholder = original;
        // 처음 열 때만 채운다. 치는 동안에는 덮지 않는다.
        if (!filled)
        {
            name.Text = key.Label ?? "";
            filled = true;
        }
        reset.Visibility = key.Label is { } label && label != original ? Visibility.Visible : Visibility.Collapsed;
        width.Update($"가로 {key.W}", null, key.W, 1, Math.Max(1, p.Columns - key.X));
        height.Update($"세로 {key.H}", null, key.H, 1, Math.Max(1, p.Rows - key.Y));
        buttonsRow.Visibility = key.Action.Kind == ActionKind.Media ? Visibility.Visible : Visibility.Collapsed;
        buttons.Selected = key.Buttons ?? MediaButtons.Large;
        var shown = editor.Name(key);
        does.Text = app ? $"누르면 {shown}{Korean.ObjectParticle(shown)} 열어요. 이미 열려 있으면 앞으로 가져와요." : widget?.Does ?? "";
        replace.Visibility = app ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Resize(int? w, int? h)
    {
        if (editor.Find(id) is not var (_, key)) return;
        editor.Resize(id, w ?? key.W, h ?? key.H);
    }

    /// <summary>시작 메뉴의 바로 가기나 실행 파일을 고른다 (Mac 의 /Applications 에서 고르기)</summary>
    private void ChooseApp()
    {
        editor.Popover = null;
        var dialog = new OpenFileDialog
        {
            Title = "다른 앱으로 바꾸기",
            Filter = "앱 (*.exe, 바로 가기)|*.exe;*.lnk",
            DereferenceLinks = false,
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
        };
        if (dialog.ShowDialog(Application.Current.MainWindow) == true) editor.ReplaceApp(id, dialog.FileName, AppLibrary.FileAppName(dialog.FileName));
    }
}

/// <summary>빈칸을 누르면 뜨는 창: 그 칸에 넣을 위젯이나 앱을 고른다.</summary>
public sealed class PickerPopover : Stack
{
    private readonly Editor editor = App.Editor;
    private readonly Cell cell;
    private readonly SearchBox search = new("앱이나 위젯 찾기");
    private readonly StackPanel list = new();
    private LibraryItem? first;

    public PickerPopover(Cell cell) : base(Orientation.Vertical, 10)
    {
        this.cell = cell;
        Width = 280;
        Margin = new Thickness(14);
        search.Box.TextChanged += (_, _) => Render();
        search.Box.KeyDown += (_, e) =>
        {
            if (e.Key != KeyboardKey.Enter) return;
            e.Handled = true;
            if (first is { } item) Pick(item);
        };
        Children.Add(Ui.Heading($"{editor.Page + 1}쪽 빈칸에 넣기"));
        Children.Add(search);
        Children.Add(new ScrollViewer { Content = list, Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Loaded += (_, _) => search.Box.Focus();
        Watch.On(this, App.Library, Render, nameof(AppLibrary.Apps));
    }

    private void Render()
    {
        list.Children.Clear();
        var q = search.Text.Trim();
        var widgets = WidgetInfo.ListedOnes.Where(w => q.Length == 0 || w.Action.DefaultLabel().Contains(q, StringComparison.CurrentCultureIgnoreCase))
            .Select(w => (Item: (LibraryItem)new LibraryItem.Widget(w.Action), Name: w.Action.DefaultLabel(), Group: "위젯",
                Icon: (Func<FrameworkElement>)(() => DeckDraw.SymbolView(w.Symbol, 16))));
        // 실행 중인 앱을 앞으로 (정렬은 안정적이라 이름 순서는 그대로다)
        var apps = App.Library.Matching(q).OrderByDescending(a => a.Running)
            .Select(a => (Item: (LibraryItem)new LibraryItem.App(a.Target, a.Name), a.Name, Group: a.Running ? "실행 중인 앱" : "다른 앱",
                Icon: (Func<FrameworkElement>)(() => AppLibrary.Icon(a.Target, 20))));
        var rows = widgets.Concat(apps).ToList();
        first = rows.FirstOrDefault().Item;
        foreach (var group in new[] { "위젯", "실행 중인 앱", "다른 앱" })
        {
            var inGroup = rows.Where(r => r.Group == group).ToList();
            if (inGroup.Count == 0) continue;
            list.Children.Add(Ui.Text(group, 12, FontWeights.SemiBold).Secondary().With(t => t.Margin = new Thickness(4, 8, 4, 4)));
            foreach (var row in inGroup) list.Children.Add(Row(row.Icon(), row.Name, row.Item));
        }
        if (rows.Count == 0) list.Children.Add(Ui.Text("맞는 것이 없어요").Secondary().With(t => t.Margin = new Thickness(4, 8, 4, 4)));
    }

    private Border Row(FrameworkElement icon, string name, LibraryItem item)
    {
        icon.Width = icon.Height = 20;
        var row = new Border
        {
            Padding = new Thickness(6, 4, 6, 4),
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            Child = Ui.HStack(8, icon, Ui.Text(name).With(t =>
            {
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.VerticalAlignment = VerticalAlignment.Center;
            })),
        };
        row.MouseEnter += (_, _) => row.Res(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => Pick(item);
        return row;
    }

    private void Pick(LibraryItem item)
    {
        editor.Picker = null;
        editor.Place(item, cell);
    }
}

public static class Korean
{
    /// <summary>받침에 맞춘 '을/를'. 한글이 아니면 둘 다 쓴다.</summary>
    public static string ObjectParticle(string word)
    {
        if (word.Length == 0 || word[^1] is < '가' or > '힣') return "을(를)";
        return (word[^1] - 0xAC00) % 28 == 0 ? "를" : "을";
    }
}
