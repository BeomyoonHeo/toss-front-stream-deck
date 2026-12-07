using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TFDeck.Deck;

namespace TFDeck.App;

/// <summary>이 PC 의 앱 하나</summary>
/// <param name="Target">셸로 여는 대상 (<c>shell:AppsFolder\…</c> 이나 exe 경로). 키의 앱 경로가 된다.</param>
public sealed record AppEntry(string Target, string Name, bool Running);

/// <summary>
/// 덱에 넣을 수 있는 앱 목록. 시작 메뉴의 '모든 앱'을 훑고, 창이 떠 있는 앱에 실행 중 표시를 한다.
/// 실행 중인데 시작 메뉴에서 찾지 못한 앱은 실행 파일 경로로 목록에 더한다.
/// </summary>
public sealed class AppLibrary : Observable
{
    private static readonly StringComparer Order = StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);

    private IReadOnlyList<AppEntry> apps = [];
    private List<(string Target, string Name)> listed = [];
    private bool marking;

    public IReadOnlyList<AppEntry> Apps { get => apps; private set => Set(ref apps, value); }

    public async void Load()
    {
        try
        {
            listed = (await Shell.RunAsync(Shell.StartMenuApps)).Where(a => !IsSelf(a.Name, a.Target)).ToList();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"시작 메뉴의 앱을 읽지 못함: {e}");
        }
        await MarkRunning();
        // 다른 앱을 켜고 돌아오면 실행 중 표시를 다시 한다 (Mac 의 didBecomeActive)
        Application.Current.Activated += async (_, _) => await MarkRunning();
    }

    private async Task MarkRunning()
    {
        if (marking) return;
        marking = true;
        try
        {
            var running = await Task.Run(() => Shell.RunningApps().Select(r => (r.Path, r.Aumid, Name: Shell.ProgramName(r.Path))).ToList());
            var targets = new HashSet<string>(listed.Select(a => a.Target), StringComparer.OrdinalIgnoreCase);
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (target, name) in listed) names.TryAdd(name, target);
            var on = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var extra = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, aumid, name) in running)
            {
                // 패키지 앱은 AUMID 로, 나머지는 시작 메뉴의 이름과 실행 파일의 이름이 같으면 같은 앱으로 본다
                if (aumid is { } id && targets.Contains(Shell.AppsFolder + id)) on.Add(Shell.AppsFolder + id);
                else if (names.TryGetValue(name, out var target)) on.Add(target);
                else if (!IsSelf(name, path))
                {
                    var own = aumid is { } a ? Shell.AppsFolder + a : path;
                    extra.TryAdd(own, new AppEntry(own, name, true));
                }
            }
            Apps = listed.Select(a => new AppEntry(a.Target, a.Name, on.Contains(a.Target)))
                .Concat(extra.Values)
                .OrderBy(a => a.Name, Order)
                .ToList();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"실행 중인 앱을 읽지 못함: {e}");
        }
        finally
        {
            marking = false;
        }
    }

    public List<AppEntry> Matching(string query)
    {
        var q = query.Trim();
        return q.Length == 0 ? [.. Apps] : Apps.Where(a => a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    /// <summary>덱에 넣을 수 있는 파일 (파일 탐색기에서 끌어 온 것)</summary>
    public static bool IsProgramFile(string path) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

    /// <summary>파일의 앱 이름. 탐색기에 보이는 이름에서 확장자를 뗀다.</summary>
    public static string FileAppName(string path) => Actions.AppName(Shell.DisplayName(path) ?? path);

    private static bool IsSelf(string name, string target) =>
        name.StartsWith("TF Deck", StringComparison.OrdinalIgnoreCase) ||
        target.EndsWith("TFDeck.exe", StringComparison.OrdinalIgnoreCase) ||
        target.EndsWith("TFDeckAgent.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>앱 아이콘. 셸에서 늦게 오면 그때 채운다.</summary>
    public static Image Icon(string target, double size)
    {
        var image = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        Fill();
        return image;

        async void Fill()
        {
            try
            {
                image.Source = await Shell.IconAsync(target, 48);
            }
            catch (Exception e)
            {
                Debug.WriteLine($"아이콘을 얻지 못함: {target} {e.Message}");
            }
        }
    }

    /// <summary>위젯의 기호를 둥근 네모에 넣은 것 (목록과 키 정보에 쓴다)</summary>
    public static Border WidgetIcon(string symbol, double size) => new Border
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size * 0.23),
        Child = DeckDraw.SymbolView(symbol, size * 0.6),
        VerticalAlignment = VerticalAlignment.Center,
    }.Res(Border.BackgroundProperty, "ControlAltFillColorTertiaryBrush");
}

/// <summary>왼쪽 목록: 앱과 위젯. 끌어서 덱에 놓거나, 두 번 눌러 첫 빈칸에 넣는다.</summary>
public sealed class LibraryView : DockPanel
{
    private readonly Editor editor = App.Editor;
    private readonly AppLibrary library = App.Library;
    private readonly SearchBox search = new("앱 찾기");
    private readonly StackPanel list = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock footer = Ui.Caption("");
    private int tab;
    private string shown = "";

    public LibraryView()
    {
        var tabs = new Segmented<int>([(0, "앱"), (1, "위젯")], t =>
        {
            tab = t;
            search.Placeholder = t == 0 ? "앱 찾기" : "위젯 찾기";
            Render();
        })
        {
            Margin = new Thickness(12, 8, 12, 0),
            Selected = 0,
        };
        search.Margin = new Thickness(12);
        search.Box.TextChanged += (_, _) => Render();
        footer.Margin = new Thickness(12);
        SetDock(tabs, Dock.Top);
        SetDock(search, Dock.Top);
        SetDock(footer, Dock.Bottom);
        Children.Add(tabs);
        Children.Add(search);
        Children.Add(footer);
        Children.Add(new ScrollViewer
        {
            Content = list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        Watch.On(this, editor, Render, nameof(Editor.Profile));
        Watch.On(this, library, Render, nameof(AppLibrary.Apps));
    }

    private void Render()
    {
        footer.Text = tab == 0 ? "파일 탐색기에서 앱(.exe·바로 가기)을 끌어와도 돼요" : "두 번 누르면 첫 빈칸에 바로 들어가요";
        var query = search.Text.Trim();
        var keys = editor.Keys;
        var onDeck = new HashSet<string>(keys.Where(k => k.Action.Kind == ActionKind.App).Select(k => k.Action.Path ?? ""), StringComparer.OrdinalIgnoreCase);
        // 이름을 치는 동안처럼 목록에 드러나지 않는 변경에는 다시 만들지 않는다
        var next = $"{tab}|{query}|{library.Apps.GetHashCode()}|{editor.Has(ActionKind.Media)}|{editor.Has(ActionKind.System)}|{string.Join("\n", onDeck.Order())}";
        if (next == shown) return;
        shown = next;
        list.Children.Clear();
        if (tab == 0) Apps(query, onDeck); else Widgets(query);
    }

    private void Apps(string query, HashSet<string> onDeck)
    {
        var found = library.Matching(query);
        var running = found.Where(a => a.Running).ToList();
        if (running.Count > 0 && query.Length == 0)
        {
            list.Children.Add(Section("실행 중"));
            foreach (var app in running) list.Children.Add(AppRow(app, onDeck.Contains(app.Target)));
        }
        list.Children.Add(Section(query.Length == 0 ? "모든 앱" : "찾은 앱"));
        if (found.Count == 0) list.Children.Add(Ui.Text($"\"{query}\"에 맞는 앱이 없어요", 13).Secondary().With(t => t.Margin = new Thickness(12, 4, 12, 4)));
        foreach (var app in found) list.Children.Add(AppRow(app, onDeck.Contains(app.Target)));
    }

    private void Widgets(string query)
    {
        list.Children.Add(Section("PC 상태와 조작"));
        foreach (var widget in WidgetInfo.ListedOnes.Where(w => query.Length == 0 || w.Action.DefaultLabel().Contains(query, StringComparison.CurrentCultureIgnoreCase)))
        {
            var size = WidgetInfo.Size(widget.Action);
            var name = Ui.HStack(4, Ui.Text(widget.Action.DefaultLabel()), size != (1, 1) ? Ui.Text($"{size.W}×{size.H}", 11).Secondary() : null);
            var detail = Ui.Caption(widget.Short).With(t =>
            {
                t.LineHeight = 16;
                t.MaxHeight = 32;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
            });
            list.Children.Add(Row(AppLibrary.WidgetIcon(widget.Symbol, 22), Ui.VStack(1, name, detail), new LibraryItem.Widget(widget.Action),
                onDeck: widget.Single && editor.Has(widget.Action.Kind)));
        }
        list.Children.Add(Ui.Caption("놓은 뒤에 키를 누르고 오른쪽 아래 손잡이를 끌면 크기가 바뀌어요. 겹치는 키는 옆으로 비켜요.")
            .With(t => t.Margin = new Thickness(12, 12, 12, 0)));
    }

    private static TextBlock Section(string title) =>
        Ui.Text(title, 12, FontWeights.SemiBold).Secondary().With(t => t.Margin = new Thickness(12, 10, 12, 4));

    private FrameworkElement AppRow(AppEntry app, bool onDeck) =>
        Row(AppLibrary.Icon(app.Target, 22), Ui.Text(app.Name), new LibraryItem.App(app.Target, app.Name), onDeck);

    /// <summary>목록 한 줄. 올리면 '첫 빈칸에 넣기' 단추가 '덱에 있음' 자리에 뜬다.</summary>
    private FrameworkElement Row(UIElement icon, UIElement text, LibraryItem item, bool onDeck)
    {
        var add = Ui.Subtle(Ui.Glyph("", 12), () => editor.QuickAdd(item), "첫 빈칸에 넣기").With(b =>
        {
            b.Visibility = Visibility.Collapsed;
            b.Padding = new Thickness(6);
            b.MinHeight = 0;
        });
        var badge = onDeck ? Ui.Text("덱에 있음", 12).Secondary() : null;
        var row = new Border
        {
            Child = Ui.Row(8, Ui.Auto(icon), Ui.Fill(text), Ui.Auto(Ui.Layers(badge, add))),
            Padding = new Thickness(8, 4, 6, 4),
            Margin = new Thickness(4, 0, 4, 0),
            MinHeight = 32,
            CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
        };
        row.MouseEnter += (_, _) =>
        {
            row.Res(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            add.Visibility = Visibility.Visible;
            if (badge is not null) badge.Visibility = Visibility.Hidden;
        };
        row.MouseLeave += (_, _) =>
        {
            row.Background = Brushes.Transparent;
            add.Visibility = Visibility.Collapsed;
            if (badge is not null) badge.Visibility = Visibility.Visible;
        };
        LibraryDragging.Attach(row, item);
        return row;
    }
}

/// <summary>목록에서 끌어서 덱에 놓고, 두 번 눌러 첫 빈칸에 넣는다.</summary>
public static class LibraryDragging
{
    public static void Attach(FrameworkElement row, LibraryItem item)
    {
        Point? start = null;
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                start = null;
                App.Editor.QuickAdd(item);
                e.Handled = true;
                return;
            }
            start = e.GetPosition(row);
        };
        row.MouseLeftButtonUp += (_, _) => start = null;
        row.MouseMove += (_, e) =>
        {
            if (start is not { } from || e.LeftButton != MouseButtonState.Pressed)
            {
                start = null;
                return;
            }
            var at = e.GetPosition(row);
            if (Math.Abs(at.X - from.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(at.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            start = null;
            // 끄는 동안 덱에 자리를 미리 보이려고 무엇을 끄는지 적어 둔다
            App.Editor.LibraryDrag = item;
            try
            {
                DragDrop.DoDragDrop(row, new DataObject(EditorCanvas.LibraryFormat, "tfdeck-library"), DragDropEffects.Copy);
            }
            finally
            {
                App.Editor.LibraryDrag = null;
                App.Editor.DropTarget = null;
            }
        };
    }
}
