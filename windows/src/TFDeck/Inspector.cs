using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using TFDeck.Deck;
using Key = TFDeck.Deck.Key;

namespace TFDeck.App;

/// <summary>오른쪽: 꾸미기와 대기 화면</summary>
public sealed class InspectorView : DockPanel
{
    private readonly Editor editor = App.Editor;

    public InspectorView()
    {
        var tabs = new Segmented<InspectorTab>([(InspectorTab.Look, "꾸미기"), (InspectorTab.Idle, "대기 화면")], t => editor.Tab = t)
        {
            Margin = new Thickness(12),
        };
        var look = new LookPane();
        var idle = new IdlePane();
        var panes = new Grid { Margin = new Thickness(14, 0, 14, 16), Children = { look, idle } };
        SetDock(tabs, Dock.Top);
        Children.Add(tabs);
        Children.Add(new ScrollViewer { Content = panes, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Watch.On(this, editor, () =>
        {
            tabs.Selected = editor.Tab;
            look.Visibility = editor.Tab == InspectorTab.Look ? Visibility.Visible : Visibility.Collapsed;
            idle.Visibility = editor.Tab == InspectorTab.Idle ? Visibility.Visible : Visibility.Collapsed;
        }, nameof(Editor.Tab));
    }
}

/// <summary>꾸미기: 테마, 세로·가로, 칸 수</summary>
internal sealed class LookPane : Stack
{
    private readonly Editor editor = App.Editor;
    private readonly List<ThemeCard> cards = [];

    public LookPane() : base(Orientation.Vertical, 10)
    {
        Children.Add(Ui.HStack(8, Ui.Heading("테마"), Ui.Caption("올리면 미리 보고, 누르면 적용").With(t => t.VerticalAlignment = VerticalAlignment.Bottom)));
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5) };
        foreach (var theme in DeckThemes.All)
        {
            var card = new ThemeCard(theme) { Margin = new Thickness(5) };
            card.MouseEnter += (_, _) => editor.HoverTheme = theme.Id;
            card.MouseLeave += (_, _) =>
            {
                if (editor.HoverTheme == theme.Id) editor.HoverTheme = null;
            };
            card.MouseLeftButtonUp += (_, _) => editor.SetTheme(theme.Id);
            cards.Add(card);
            grid.Children.Add(card);
        }
        Children.Add(grid);
        Children.Add(Ui.Divider(6));
        Children.Add(Ui.Heading("배치"));
        var rotation = new Segmented<int>([(0, "세로"), (90, "왼쪽"), (270, "오른쪽")], editor.SetRotation);
        var direction = Ui.Caption("");
        var columns = new Stepper(n => editor.SetGrid(n, editor.Profile.Rows));
        var rows = new Stepper(n => editor.SetGrid(editor.Profile.Columns, n));
        Children.Add(rotation);
        Children.Add(direction);
        Children.Add(columns);
        Children.Add(rows);
        Children.Add(Ui.Caption("칸을 줄여도 키는 지우지 않아요. 넘치는 키는 다음 쪽으로 옮겨요."));

        Watch.On(this, editor, () =>
        {
            var p = editor.Profile;
            var current = p.Theme ?? DeckThemes.All.FirstOrDefault()?.Id;
            foreach (var card in cards) card.On = card.Theme.Id == current;
            rotation.Selected = p.Rotation;
            direction.Text = p.Rotation switch { 90 => "덱 위쪽이 왼쪽으로 가게 눕혀요.", 270 => "덱 위쪽이 오른쪽으로 가게 눕혀요.", _ => "덱을 세워서 써요." };
            columns.Update("가로 칸", p.Columns, p.Columns, editor.ColumnRange.Min, editor.ColumnRange.Max);
            rows.Update("세로 칸", p.Rows, p.Rows, editor.RowRange.Min, editor.RowRange.Max);
        }, nameof(Editor.Profile));
    }
}

/// <summary>테마 견본: 같은 키 네 개를 그 테마로 그린다.</summary>
internal sealed class ThemeCard : Stack
{
    private static readonly Size Size = new(284, 210);
    private const string Edge = Shell.AppsFolder + "MSEdge";

    private static readonly ShownKey[] Sample =
    [
        new(new Key("a", KeyAction.Volume, 0, 0), new Appearance(Tint: true, Label: "볼륨", Value: "45%", Level: 0.45), new KeyIcon.Symbol("speaker.wave.2.fill"), 0),
        new(new Key("b", KeyAction.Mic, 1, 0), new Appearance(Tint: true, Label: "마이크", On: true), new KeyIcon.Symbol("mic.fill"), 1),
        new(new Key("c", KeyAction.App(Edge), 0, 1), new Appearance(Label: "Edge"), new KeyIcon.App(Edge), 2),
        // 계기 모양을 보이려는 견본이라 동작은 상관없다
        new(new Key("d", KeyAction.Mic, 1, 1), new Appearance(Tint: true, Label: "메모리", Value: "78%", Level: 0.78), new KeyIcon.Symbol("memorychip"), 3),
    ];

    private readonly Border frame;
    private readonly TextBlock check = Ui.Glyph("", 10);

    public DeckTheme Theme { get; }

    public ThemeCard(DeckTheme theme) : base(Orientation.Vertical, 5)
    {
        Theme = theme;
        Background = Brushes.Transparent;
        Cursor = Cursors.Hand;
        var screen = new DeckScreenView(new DeckScene(theme, 2, 2, Sample, null, null, Size)) { Width = Size.Width, Height = Size.Height, IsHitTestVisible = false };
        var picture = new Viewbox { Child = screen, Stretch = Stretch.Uniform }.ClipRounded(6);
        frame = new Border { CornerRadius = new CornerRadius(6) };
        check.FontWeight = FontWeights.Bold;
        check.Res(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        Children.Add(Ui.Layers(picture, frame));
        Children.Add(Ui.HStack(3, check, Ui.Text(theme.Name, 12).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis)));
        On = false;
    }

    public bool On
    {
        set
        {
            check.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            frame.BorderThickness = new Thickness(value ? 2.5 : 1);
            frame.Res(Border.BorderBrushProperty, value ? "AccentFillColorDefaultBrush" : "ControlStrokeColorDefaultBrush");
        }
    }
}

/// <summary>대기 화면: 켜고 끄기, 대기 시간, 보여 줄 사진·동영상</summary>
internal sealed class IdlePane : Stack
{
    private readonly Editor editor = App.Editor;
    private readonly CheckBox toggle;
    private readonly Segmented<int> after;
    private readonly TextBlock afterLabel = Ui.Text("", 12, FontWeights.SemiBold);
    /// <summary>10초부터 60분까지 칸을 나눈 막대. 끄는 동안에는 글자만 바꾸고, 놓을 때 한 번 바꾼다.</summary>
    private readonly Slider slider = new()
    {
        Minimum = 0,
        Maximum = IdleTimes.Stops.Length - 1,
        TickFrequency = 1,
        IsSnapToTickEnabled = true,
        SmallChange = 1,
        LargeChange = 1,
    };
    private bool dragging;
    /// <summary>편집기 값으로 막대를 맞추는 중이다. 이때 바뀐 값은 다시 보내지 않는다.</summary>
    private bool syncing;
    private readonly Border media = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5), AllowDrop = true };
    private readonly System.Windows.Shapes.Rectangle dashes = new()
    {
        RadiusX = 10,
        RadiusY = 10,
        StrokeThickness = 1.5,
        StrokeDashArray = [5 / 1.5, 4 / 1.5],
        IsHitTestVisible = false,
    };
    private string shown = "";
    private bool targeted;

    public IdlePane() : base(Orientation.Vertical, 12)
    {
        toggle = new CheckBox
        {
            Content = Ui.VStack(2, Ui.Heading("대기 화면"), Ui.Caption("덱을 만지지 않으면 사진이나 동영상으로 바꿔요")),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        toggle.Res(StyleProperty, "ToggleSwitchStyle");
        toggle.Click += (_, _) => editor.SetIdleOn(toggle.IsChecked == true);
        after = new Segmented<int>(IdleTimes.Presets.Select(s => (s, IdleTimes.Label(s))), editor.SetIdleAfter);
        System.Windows.Documents.Typography.SetNumeralAlignment(afterLabel, FontNumeralAlignment.Tabular);
        slider.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            var seconds = IdleTimes.Stops[(int)slider.Value];
            afterLabel.Text = IdleTimes.Label(seconds);
            if (!dragging) editor.SetIdleAfter(seconds);
        };
        slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => dragging = true));
        slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            dragging = false;
            editor.SetIdleAfter(IdleTimes.Stops[(int)slider.Value]);
        }));
        var range = Ui.Row(8,
            Ui.Fill(Ui.Caption(IdleTimes.Label(IdleTimes.Stops[0]))),
            Ui.Auto(Ui.Caption(IdleTimes.Label(IdleTimes.Stops[^1]))));
        media.DragEnter += OnDragOver;
        media.DragOver += OnDragOver;
        media.DragLeave += (_, _) => Highlight(false);
        media.Drop += (_, e) =>
        {
            e.Handled = true;
            Highlight(false);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) editor.SetIdleFile(files[0]);
        };
        var notes = Ui.VStack(5,
            Ui.Caption("덱을 한 번 누르면 원래 화면으로 돌아와요. 이때 누른 키는 동작하지 않아요."),
            Ui.Caption("화면을 꽉 채우고, 넘치는 가장자리는 잘라요."),
            Ui.Caption("동영상과 GIF는 소리 없이 반복해요. 덱에 맞게 바꾼 파일이 64MB를 넘으면 쓸 수 없어요."),
            Ui.Caption("아무것도 고르지 않으면 화면을 검게 둬요."));
        var group = Ui.VStack(12,
            Ui.VStack(6,
                Ui.Row(8, Ui.Fill(Ui.Caption("대기 시간 · 마지막으로 만진 뒤부터")), Ui.Auto(afterLabel)),
                after,
                Ui.VStack(0, slider, range).With(v => v.Margin = new Thickness(0, 4, 0, 0))),
            Ui.VStack(6, Ui.Caption("보여 줄 것"), Ui.Layers(media, dashes)),
            notes);
        Children.Add(toggle);
        Children.Add(group);

        Watch.On(this, editor, () =>
        {
            var on = editor.IdleOn;
            toggle.IsChecked = on;
            group.IsEnabled = on;
            group.Opacity = on ? 1 : 0.45;
            var seconds = editor.Profile.Idle?.AfterS ?? 300;
            after.Selected = seconds;
            if (!dragging)
            {
                syncing = true;
                slider.Value = IdleTimes.Stop(seconds);
                syncing = false;
                afterLabel.Text = IdleTimes.Label(seconds);
            }
            RenderMedia();
        }, nameof(Editor.Profile), nameof(Editor.State));
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        Highlight(files);
    }

    private void Highlight(bool on)
    {
        targeted = on;
        Paint(editor.Profile.Idle?.File is null);
    }

    private void Paint(bool empty)
    {
        if (targeted)
        {
            media.Background = Ui.Brush(Ui.Accent, 0.12);
            media.BorderBrush = Ui.Brush(Ui.Accent);
            dashes.Stroke = Brushes.Transparent;
            return;
        }
        media.Res(Border.BackgroundProperty, "SubtleFillColorTertiaryBrush");
        // 고른 것이 없으면 점선, 있으면 실선
        if (empty)
        {
            media.BorderBrush = Brushes.Transparent;
            dashes.Res(System.Windows.Shapes.Shape.StrokeProperty, "ControlStrongStrokeColorDefaultBrush");
        }
        else
        {
            media.Res(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
            dashes.Stroke = Brushes.Transparent;
        }
    }

    private void RenderMedia()
    {
        var file = editor.Profile.Idle?.File;
        var busy = editor.State?.PreparingIdle == true;
        var path = editor.State?.IdlePath;
        var next = $"{busy}|{file}|{path}|{editor.Landscape}";
        Paint(file is null);
        if (next == shown) return;
        shown = next;
        if (busy)
        {
            media.Child = Ui.HStack(10, new Spinner(), Ui.Text("덱에 맞게 바꾸는 중이에요", 13)).With(s =>
            {
                s.HorizontalAlignment = HorizontalAlignment.Center;
                s.VerticalAlignment = VerticalAlignment.Center;
                s.MinHeight = 120;
            });
        }
        else if (file is not null)
        {
            var buttons = Ui.HStack(8,
                Ui.Button("바꾸기…", Choose).With(b => b.FontSize = 12),
                Ui.Destructive("빼기", () => editor.SetIdleFile(null)).With(b => b.FontSize = 12));
            buttons.Margin = new Thickness(0, 4, 0, 0);
            media.Child = Ui.Row(12,
                Ui.Auto(Thumbnail(path, file.Kind, editor.Landscape)),
                Ui.Fill(Ui.VStack(4,
                    Ui.Text(file.Kind == IdleKind.Video ? "동영상" : "사진", 13, FontWeights.SemiBold),
                    Ui.Caption(Bytes(file.Size)),
                    buttons).With(s => s.VerticalAlignment = VerticalAlignment.Center))).With(g => g.Margin = new Thickness(10));
        }
        else
        {
            media.Child = Ui.VStack(8,
                Ui.Glyph("", 26).With(t =>
                {
                    t.HorizontalAlignment = HorizontalAlignment.Center;
                    t.Res(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                }),
                Ui.Para("사진, GIF, 동영상을\n여기로 끌어 놓으세요", 13).Secondary().With(t => t.TextAlignment = TextAlignment.Center),
                Ui.Button("파일 고르기…", Choose).With(b => b.HorizontalAlignment = HorizontalAlignment.Center)).With(s =>
                {
                    s.MinHeight = 150;
                    s.Margin = new Thickness(0, 22, 0, 22);
                });
        }
    }

    /// <summary>덱에 맞게 바꾼 파일의 첫 장면. 동영상은 셸의 미리 보기를 쓴다.</summary>
    private static Border Thumbnail(string? path, IdleKind kind, bool landscape)
    {
        var image = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var box = new Border
        {
            Width = landscape ? 120 : 76,
            Height = landscape ? 75 : 122,
            Background = Brushes.Black,
            Child = image,
        }.ClipRounded(6);
        if (path is null) return box;
        if (kind == IdleKind.Image)
        {
            image.Source = IdlePreview.LoadImage(path, decodeWidth: 240);
            return box;
        }
        Load();
        return box;

        async void Load()
        {
            try
            {
                image.Source = await Shell.ThumbnailAsync(path, 256);
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine($"동영상 미리 보기를 얻지 못함: {e.Message}");
            }
        }
    }

    /// <summary>파일 탐색기와 같은 크기 표기</summary>
    private static string Bytes(long size)
    {
        string[] units = ["바이트", "KB", "MB", "GB"];
        double value = size;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{size} {units[0]}" : $"{value:0.#} {units[unit]}";
    }

    private void Choose()
    {
        var dialog = new OpenFileDialog
        {
            Title = "대기 화면에 보여 줄 것",
            Filter = "사진과 동영상|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp;*.heic;*.heif;*.tif;*.tiff;*.mp4;*.mov;*.m4v;*.avi;*.wmv;*.mkv;*.webm|모든 파일|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) editor.SetIdleFile(dialog.FileName);
    }
}
