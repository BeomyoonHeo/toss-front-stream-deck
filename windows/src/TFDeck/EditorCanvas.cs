using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using TFDeck.Control;
using TFDeck.Deck;
using Key = TFDeck.Deck.Key;
using KeyboardKey = System.Windows.Input.Key;

namespace TFDeck.App;

/// <summary>
/// 가운데: 덱 미리 보기와 쪽. 여기서 바꾼 것은 바로 덱에 보인다.
/// 덱 그림은 dp 로 그려 한꺼번에 줄이고, 손잡이와 테두리는 화면 크기로 그 위에 따로 그린다.
/// 누르면 고르고 정보 창을 열며, 끌면 옮기고, 손잡이를 끌면 크기를 바꾼다. 빈칸을 누르면 넣을 것을 고른다.
/// </summary>
public sealed class EditorCanvas : Grid
{
    /// <summary>왼쪽 목록에서 끄는 것의 끌어 놓기 형식. 무엇을 끄는지는 Editor.LibraryDrag 에 있다.</summary>
    public const string LibraryFormat = "TFDeck.LibraryItem";

    private readonly Editor editor = App.Editor;
    private readonly TextBlock caption = Ui.Text(" ", 13).Secondary();
    private readonly Grid zoneArea = new();
    private readonly Border shadow;
    private readonly Border backing;
    private readonly Grid screenHost = new();
    private readonly Border screen = new();
    private readonly DeckScreenView deck = new() { Animate = true };
    private readonly ScaleTransform zoom = new();
    private readonly Canvas chrome = new() { IsHitTestVisible = false };
    private readonly Canvas overlay = new() { IsHitTestVisible = false };
    private readonly StackPanel pageBar = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid toastHost = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 56) };
    private readonly TextBlock missingTheme = Ui.Text("테마 파일이 없어요. 앱을 다시 설치해 주세요.").Secondary();
    private readonly List<FrameworkElement> pills = [];

    private double scale = 1;
    private DeckGeometry g;
    private Point grid = DeckSize.GridOrigin(legend: true);
    private Size baseSize = DeckSize.Base(false);

    private Press? press;
    private Point pressAt;
    private GridDrag? drag;
    private FrameworkElement? ghost;

    private Popup? keyPopup;
    private string? keyPopupId;
    private Popup? pickerPopup;
    private Cell? pickerCell;
    private IdlePreview? idle;
    private Toast? shownToast;
    private bool hooked;

    public EditorCanvas()
    {
        Margin = new Thickness(20, 16, 20, 16);
        foreach (var height in new[] { GridLength.Auto, new GridLength(14), new GridLength(1, GridUnitType.Star), new GridLength(14), GridLength.Auto })
        {
            RowDefinitions.Add(new RowDefinition { Height = height });
        }
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Height = 18;
        Children.Add(caption);

        shadow = new Border
        {
            CornerRadius = new CornerRadius(26),
            Background = Ui.Brush(Color.FromRgb(26, 26, 26)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.35, BlurRadius = 16 * 2, ShadowDepth = 8, Direction = 270 },
        };
        screen.Child = deck;
        screen.ClipRounded(3);
        screenHost.Children.Add(screen);
        screenHost.Children.Add(chrome);
        backing = new Border
        {
            CornerRadius = new CornerRadius(26),
            Background = Ui.Brush(Color.FromRgb(26, 26, 26)),
            Padding = new Thickness(14),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = screenHost,
            Focusable = true,
            FocusVisualStyle = null,
            AllowDrop = true,
        };
        missingTheme.HorizontalAlignment = HorizontalAlignment.Center;
        missingTheme.Visibility = Visibility.Collapsed;
        zoneArea.Children.Add(shadow);
        zoneArea.Children.Add(backing);
        zoneArea.Children.Add(missingTheme);
        SetRow(zoneArea, 2);
        Children.Add(zoneArea);
        SetRow(pageBar, 4);
        Children.Add(pageBar);
        SetRowSpan(overlay, 5);
        Children.Add(overlay);
        SetRowSpan(toastHost, 5);
        Children.Add(toastHost);

        zoneArea.SizeChanged += (_, _) => RenderAll();
        backing.MouseLeftButtonDown += OnMouseDown;
        backing.MouseMove += OnMouseMove;
        backing.MouseLeftButtonUp += OnMouseUp;
        backing.LostMouseCapture += (_, _) =>
        {
            if (press is null) return;
            press = null;
            drag = null;
            ClearGhost();
            RenderAll();
        };
        backing.KeyDown += OnKeyDown;
        backing.DragEnter += OnDragOver;
        backing.DragOver += OnDragOver;
        backing.DragLeave += OnDragLeave;
        backing.Drop += OnDrop;

        Watch.On(this, editor, RenderAll, nameof(Editor.Profile), nameof(Editor.Page), nameof(Editor.State), nameof(Editor.HoverTheme),
            nameof(Editor.Tab), nameof(Editor.DropTarget), nameof(Editor.ReceivedAt));
        Watch.On(this, editor, RenderChrome, nameof(Editor.Selected), nameof(Editor.Flash));
        Watch.On(this, editor, SyncPopups, nameof(Editor.Popover), nameof(Editor.Picker));
        Watch.On(this, editor, RenderToast, nameof(Editor.Toast));
        Loaded += (_, _) => HookWindow();
        // 에이전트와 끊겨 가운데가 바뀌면 떠 있는 창이 남지 않게 닫는다
        Unloaded += (_, _) =>
        {
            CloseFlyouts();
            SyncPopups();
        };
    }

    // MARK: 그림

    private void RenderAll()
    {
        Layout();
        RenderScreen();
        RenderChrome();
        RenderPages();
        SyncPopups();
    }

    /// <summary>덱 화면을 칸에 맞게 줄인다</summary>
    private void Layout()
    {
        var p = editor.Profile;
        baseSize = DeckSize.Base(editor.Landscape);
        var area = new Size(zoneArea.ActualWidth, zoneArea.ActualHeight);
        scale = Math.Max(0.05, Math.Min(Math.Min((area.Width - 28) / baseSize.Width, (area.Height - 28) / baseSize.Height), 1.3));
        zoom.ScaleX = zoom.ScaleY = scale;
        var shown = new Size(baseSize.Width * scale, baseSize.Height * scale);
        screen.Width = screenHost.Width = shown.Width;
        screen.Height = screenHost.Height = shown.Height;
        shadow.Width = shown.Width + 28;
        shadow.Height = shown.Height + 28;
        grid = DeckSize.GridOrigin(legend: true);
        g = DeckGeometry.Of(p.Columns, p.Rows, new Size(baseSize.Width - DeckSize.Padding * 2, baseSize.Height - grid.Y - DeckSize.Padding));
    }

    /// <summary>덱 dp → 이 화면의 DIP (screenHost 기준)</summary>
    private Rect ToScreen(Rect r) => new((r.X + grid.X) * scale, (r.Y + grid.Y) * scale, r.Width * scale, r.Height * scale);

    /// <summary>screenHost 기준 → 칸 좌표 (dp)</summary>
    private Point ToGrid(Point p) => new(p.X / scale - grid.X, p.Y / scale - grid.Y);

    private string? CaptionText()
    {
        var p = editor.Profile;
        if (editor.Tab == InspectorTab.Idle)
        {
            return !editor.IdleOn ? "대기 화면이 꺼져 있어요"
                : p.Idle?.File is null ? "대기 화면 미리 보기 · 고른 것이 없어 화면을 검게 둬요"
                : $"대기 화면 미리 보기 · 덱을 {IdleTimes.Label(p.Idle?.AfterS ?? 300)} 동안 만지지 않으면 이렇게 보여요";
        }
        if (editor.HoverTheme is { } hover && hover != p.Theme && DeckThemes.Named(hover) is { } theme) return $"미리 보는 중: {theme.Name} · 누르면 덱에 적용돼요";
        if (editor.Connected) return null;
        return "덱이 연결되지 않았어요 · 바꾼 내용은 연결되면 보내요";
    }

    private void RenderScreen()
    {
        caption.Text = CaptionText() ?? " ";
        var theme = editor.Theme;
        var hasTheme = theme is not null;
        missingTheme.Visibility = hasTheme ? Visibility.Collapsed : Visibility.Visible;
        backing.Visibility = shadow.Visibility = hasTheme ? Visibility.Visible : Visibility.Collapsed;
        if (theme is null) return;

        var p = editor.Profile;
        var state = editor.State;
        if (editor.Tab == InspectorTab.Idle && editor.IdleOn)
        {
            var path = p.Idle?.File is null ? null : state?.IdlePath;
            var kind = p.Idle?.File?.Kind;
            if (idle is null || idle.FilePath != path || idle.Kind != kind) idle = new IdlePreview(path, kind) { LayoutTransform = zoom };
            idle.Width = baseSize.Width;
            idle.Height = baseSize.Height;
            screen.Child = idle;
            return;
        }
        deck.LayoutTransform = zoom;
        deck.Show(new DeckScene(theme, p.Columns, p.Rows, ShownKeys(), Media(), new LegendInfo(
            editor.Connected ? $"{App.PcName}에 Wi-Fi로 연결됨" : "연결 끊김", editor.Connected, p.Pages.Count, editor.Page), baseSize,
            editor.State?.Readings.Stats));
        screen.Child = deck;
    }

    private MediaShown? Media() =>
        editor.State is { Media: { } info } state ? new MediaShown(info, state.Artwork, editor.ReceivedAt) : null;

    /// <summary>지금 쪽의 키. 끄는 동안에는 놓으면 어떻게 될지 Arrange 로 미리 놓는다.</summary>
    private List<ShownKey> ShownKeys()
    {
        var p = editor.Profile;
        var pages = p.Pages.Select(pg => pg.Keys.ToList()).ToList();
        var page = editor.Page;
        if (page < 0 || page >= pages.Count) return [];
        string? faded = null;
        if (drag is { Target: { } t, OverPage: null } d)
        {
            TFDeck.Deck.Arrange.Place(pages, p.Columns, p.Rows, page, t, d.Resize ? null : d.Key, d.Resize);
            if (!d.Resize) faded = d.Key.Id;
        }
        else if (editor.DropTarget is { } drop)
        {
            TFDeck.Deck.Arrange.Place(pages, p.Columns, p.Rows, page, drop);
            faded = drop.Id;
        }
        var order = new Dictionary<string, int>();
        var all = p.AllKeys().ToList();
        for (var i = 0; i < all.Count; i++) order.TryAdd(all[i].Id, i);
        var readings = editor.State?.Readings ?? new Readings();
        return pages[page].Select(key => new ShownKey(key, key.Action.Look(key.Label, readings), KeyIcon.From(key.Action.Icon()),
            order.GetValueOrDefault(key.Id, all.Count), key.Id == faded)).ToList();
    }

    private List<Key> PageKeys() =>
        editor.Page >= 0 && editor.Page < editor.Profile.Pages.Count ? editor.Profile.Pages[editor.Page].Keys.ToList() : [];

    /// <summary>고른 키의 테두리와 손잡이, 옮길 자리, 손가락을 따라오는 키</summary>
    private void RenderChrome()
    {
        chrome.Children.Clear();
        if (editor.Tab != InspectorTab.Look || editor.Theme is null) return;
        if (drag is { } d)
        {
            if (d is { Target: { } t, OverPage: null })
            {
                var r = Inflated(ToScreen(g.RectOf(t)));
                chrome.Children.Add(Outline(r, 2, dashed: !d.Resize, fill: !d.Resize));
                if (d.Resize) chrome.Children.Add(Handle(r.Right - 4, r.Bottom - 6));
            }
            if (ghost is not null)
            {
                Canvas.SetLeft(ghost, d.Finger.X - d.Grab.X * scale);
                Canvas.SetTop(ghost, d.Finger.Y - d.Grab.Y * scale);
            }
        }
        else if (editor.DropTarget is { } drop)
        {
            chrome.Children.Add(Outline(Inflated(ToScreen(g.RectOf(drop))), 2, dashed: true, fill: false));
        }
        else
        {
            foreach (var key in PageKeys().Where(k => k.Id == editor.Selected || k.Id == editor.Flash))
            {
                var r = Inflated(ToScreen(g.RectOf(key)));
                var selected = key.Id == editor.Selected;
                chrome.Children.Add(Outline(r, selected ? 2.5 : 2, dashed: false, fill: false));
                if (selected) chrome.Children.Add(Handle(r.Right - 4, r.Bottom - 6));
            }
        }
    }

    private static Rect Inflated(Rect r)
    {
        r.Inflate(4, 4);
        return r;
    }

    private static Rectangle Outline(Rect r, double thickness, bool dashed, bool fill)
    {
        var outline = new Rectangle
        {
            Width = r.Width,
            Height = r.Height,
            RadiusX = 10 - thickness / 2,
            RadiusY = 10 - thickness / 2,
            Stroke = Ui.Brush(Ui.Accent),
            StrokeThickness = thickness,
            Fill = fill ? Ui.Brush(Ui.Accent, 0.12) : null,
        };
        if (dashed) outline.StrokeDashArray = [6 / thickness, 4 / thickness];
        Canvas.SetLeft(outline, r.X);
        Canvas.SetTop(outline, r.Y);
        return outline;
    }

    /// <summary>크기를 바꾸는 손잡이 (가운데가 cx, cy)</summary>
    private static Grid Handle(double cx, double cy)
    {
        var handle = new Grid
        {
            Width = 18,
            Height = 18,
            Children =
            {
                new Ellipse { Fill = Ui.Brush(Ui.Accent) },
                new Ellipse { Width = 6, Height = 6, Fill = Brushes.White },
            },
        };
        Canvas.SetLeft(handle, cx - 9);
        Canvas.SetTop(handle, cy - 9);
        return handle;
    }

    private void ClearGhost()
    {
        if (ghost is not null) overlay.Children.Remove(ghost);
        ghost = null;
    }

    private FrameworkElement Ghost(Key key, DeckTheme theme)
    {
        var r = g.RectOf(key);
        var shown = new ShownKey(key, key.Action.Look(key.Label, editor.State?.Readings ?? new Readings()), KeyIcon.From(key.Action.Icon()), 0);
        var view = new Border
        {
            Width = r.Width,
            Height = Math.Max(0, r.Height - 2),
            Child = DeckScreenView.KeyContent(theme, new DeckType(theme), shown, Media(), editor.State?.Readings.Stats, g, r),
            Opacity = 0.95,
            RenderTransform = new ScaleTransform(scale * 1.04, scale * 1.04),
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.4, BlurRadius = 10 / scale * 2, ShadowDepth = 6 / scale, Direction = 270 },
        };
        overlay.Children.Add(view);
        return view;
    }

    /// <summary>덱 아래의 쪽 단추. 키를 끌어 쪽 단추에 놓으면 그 쪽으로 옮긴다.</summary>
    private void RenderPages()
    {
        pageBar.Children.Clear();
        pills.Clear();
        var count = editor.Profile.Pages.Count;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            var on = i == editor.Page;
            var hot = drag?.OverPage == i;
            var label = Ui.Text($"{i + 1}쪽", 13, on ? FontWeights.SemiBold : FontWeights.Normal);
            var delete = count > 1 && on
                ? Ui.Subtle(Ui.Glyph("", 8), () => editor.DeletePage(index), "쪽 지우기").With(b =>
                {
                    b.Padding = new Thickness(3);
                    b.MinHeight = 0;
                })
                : null;
            var back = new Border { CornerRadius = new CornerRadius(13) };
            if (hot) back.Background = Ui.Brush(Ui.Accent, 0.35);
            else
            {
                back.Res(Border.BackgroundProperty, "TextFillColorPrimaryBrush");
                back.Opacity = on ? 0.14 : 0.05;
            }
            var pill = new Grid
            {
                Height = 26,
                Margin = new Thickness(0, 0, 6, 0),
                Background = Brushes.Transparent,
                AllowDrop = true,
                Children =
                {
                    back,
                    new Border { CornerRadius = new CornerRadius(13), BorderBrush = Ui.Brush(Ui.Accent), BorderThickness = new Thickness(hot ? 1.5 : 0) },
                    Ui.HStack(4, label, delete).With(s =>
                    {
                        s.Margin = new Thickness(12, 0, 12, 0);
                        s.VerticalAlignment = VerticalAlignment.Center;
                    }),
                },
            };
            pill.MouseLeftButtonUp += (_, _) =>
            {
                editor.Page = index;
                editor.Selected = null;
                editor.Popover = null;
            };
            pill.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent(LibraryFormat) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            pill.Drop += (_, e) =>
            {
                e.Handled = true;
                if (editor.LibraryDrag is not { } item) return;
                editor.LibraryDrag = null;
                editor.QuickAdd(item, index);
            };
            pills.Add(pill);
            pageBar.Children.Add(pill);
        }
        pageBar.Children.Add(Ui.Subtle(Ui.HStack(4, Ui.Glyph("", 12), Ui.Text("쪽 추가", 13)), editor.AddPage).With(b => b.Margin = new Thickness(4, 0, 0, 0)));
    }

    /// <summary>잠깐 띄우는 알림. 되돌릴 수 있으면 되돌리기 단추를 붙인다.</summary>
    private void RenderToast()
    {
        if (editor.Toast == shownToast) return;
        shownToast = editor.Toast;
        toastHost.Children.Clear();
        if (shownToast is not { } toast) return;
        var undo = toast.Undoable ? Ui.Link("되돌리기", editor.Undo).With(b => ((TextBlock)b.Content).FontWeight = FontWeights.SemiBold) : null;
        var slide = new TranslateTransform();
        var card = new Border
        {
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(16, 10, 16, 10),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = Ui.HStack(12, Ui.Text(toast.Text, 13), undo),
            Effect = new DropShadowEffect { Opacity = 0.2, BlurRadius = 16, ShadowDepth = 3, Direction = 270 },
            RenderTransform = slide,
        };
        card.Res(Border.BackgroundProperty, "SolidBackgroundFillColorQuarternaryBrush");
        card.Res(Border.BorderBrushProperty, "SurfaceStrokeColorFlyoutBrush");
        toastHost.Children.Add(card);
        var time = TimeSpan.FromSeconds(0.2);
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    // MARK: 떠 있는 창

    /// <summary>키 정보 창과 넣을 것을 고르는 창. 가리키는 칸 오른쪽에 띄운다.</summary>
    private void SyncPopups()
    {
        // 키 정보 창
        string? keyId = null;
        Rect keyRect = default;
        if (editor.Tab == InspectorTab.Look && editor.Popover is { } id)
        {
            if (editor.Find(id) is var (p, key) && p == editor.Page)
            {
                keyId = id;
                keyRect = ToScreen(g.RectOf(key));
            }
            else
            {
                editor.Popover = null;
            }
        }
        if (keyId != keyPopupId)
        {
            if (keyPopup is not null) keyPopup.IsOpen = false;
            keyPopup = null;
            keyPopupId = keyId;
            if (keyId is not null)
            {
                keyPopup = Ui.Flyout(new KeyPopover(keyId), screenHost, keyRect, PlacementMode.Right, staysOpen: true);
                keyPopup.IsOpen = true;
            }
        }
        else if (keyPopup is not null && keyPopup.PlacementRectangle != keyRect)
        {
            keyPopup.PlacementRectangle = keyRect;
        }

        // 넣을 것을 고르는 창
        var cell = editor.Tab == InspectorTab.Look ? editor.Picker : null;
        if (cell != pickerCell)
        {
            if (pickerPopup is not null) pickerPopup.IsOpen = false;
            pickerPopup = null;
            pickerCell = cell;
            if (cell is { } c)
            {
                pickerPopup = Ui.Flyout(new PickerPopover(c), screenHost, ToScreen(g.RectOf(c.X, c.Y)), PlacementMode.Right, staysOpen: true);
                pickerPopup.IsOpen = true;
            }
        }
    }

    private void CloseFlyouts()
    {
        editor.Popover = null;
        editor.Picker = null;
    }

    /// <summary>
    /// 떠 있는 창은 덱 칸에서 누를 때 열고 닫는다 (Mac 처럼 누른 것이 그대로 덱에 간다). 창의 다른 곳을 누르거나,
    /// 창을 옮기거나, 다른 앱으로 넘어가면 닫는다. WPF 의 Popup 은 다른 앱 위에도 남기 때문이다.
    /// </summary>
    private void HookWindow()
    {
        if (hooked || Window.GetWindow(this) is not { } window) return;
        hooked = true;
        window.PreviewMouseDown += (_, _) =>
        {
            if (!backing.IsMouseOver) CloseFlyouts();
        };
        window.LocationChanged += (_, _) => CloseFlyouts();
        window.Deactivated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!Shell.ForegroundIsOurs()) CloseFlyouts();
        });
    }

    // MARK: 손

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (editor.Tab != InspectorTab.Look || editor.Theme is null) return;
        backing.Focus();
        pressAt = e.GetPosition(this);
        press = PressAt(ToGrid(e.GetPosition(screenHost)));
        backing.CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (press is null || !backing.IsMouseCaptured || editor.Theme is not { } theme) return;
        if (drag is null && (e.GetPosition(this) - pressAt).Length > 3 && press is { Kind: PressKind.Key or PressKind.Handle, Key: { } key })
        {
            var r = g.RectOf(key);
            drag = new GridDrag(key, press.Kind == PressKind.Handle, new Point(press.Start.X - r.X, press.Start.Y - r.Y));
            editor.Popover = null;
            editor.Picker = null;
            if (!drag.Resize) ghost = Ghost(key, theme);
        }
        if (drag is not { } d) return;
        d.Finger = e.GetPosition(overlay);
        var overPage = d.Resize ? null : PillAt(e);
        var target = Target(d, ToGrid(e.GetPosition(screenHost)));
        var changed = overPage != d.OverPage || target != d.Target;
        d.OverPage = overPage;
        d.Target = target;
        if (changed)
        {
            RenderScreen();
            RenderPages();
        }
        RenderChrome();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        var (p, d) = (press, drag);
        press = null;
        drag = null;
        ClearGhost();
        if (backing.IsMouseCaptured) backing.ReleaseMouseCapture();
        if (p is null) return;
        if (d is not null)
        {
            if (d.OverPage is { } page)
            {
                if (page != editor.Page) editor.MoveToPage(d.Key.Id, page);
            }
            else if (d.Target is { } t)
            {
                if (d.Resize) editor.Resize(d.Key.Id, t.W, t.H); else editor.Move(d.Key.Id, t.X, t.Y);
            }
            editor.Selected = d.Key.Id;
            RenderAll();
            return;
        }
        switch (p.Kind)
        {
            case PressKind.Key or PressKind.Handle when p.Key is { } key:
                editor.Picker = null;
                editor.Selected = key.Id;
                editor.Popover = editor.Popover == key.Id ? null : key.Id;
                break;
            case PressKind.Cell:
                editor.Selected = null;
                editor.Popover = null;
                editor.Picker = p.Cell;
                break;
            default:
                editor.Selected = null;
                editor.Popover = null;
                editor.Picker = null;
                break;
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case KeyboardKey.Delete or KeyboardKey.Back when editor.Selected is { } id:
                editor.Remove(id);
                e.Handled = true;
                break;
            case KeyboardKey.Escape:
                editor.Selected = null;
                e.Handled = true;
                break;
        }
    }

    /// <summary>쪽 단추 위면 그 쪽</summary>
    private int? PillAt(MouseEventArgs e)
    {
        for (var i = 0; i < pills.Count; i++)
        {
            var q = e.GetPosition(pills[i]);
            if (q.X >= 0 && q.Y >= 0 && q.X <= pills[i].ActualWidth && q.Y <= pills[i].ActualHeight) return i;
        }
        return null;
    }

    private Press PressAt(Point p)
    {
        var keys = PageKeys();
        // 손잡이는 작게 그리지만 넓게 받는다
        if (keys.FirstOrDefault(k => k.Id == editor.Selected) is { } selected)
        {
            var r = g.RectOf(selected);
            if (Math.Sqrt(Math.Pow(p.X - r.Right, 2) + Math.Pow(p.Y - r.Bottom, 2)) < 14 / scale) return new Press(PressKind.Handle, selected, p);
        }
        if (keys.LastOrDefault(k => g.RectOf(k).Contains(p)) is { } key) return new Press(PressKind.Key, key, p);
        var cell = g.CellAt(p);
        var p0 = editor.Profile;
        if (cell.X >= 0 && cell.Y >= 0 && cell.X < p0.Columns && cell.Y < p0.Rows) return new Press(PressKind.Cell, Cell: cell);
        return new Press(PressKind.Outside);
    }

    /// <summary>놓을 자리. 옮기기는 잡은 칸을 기준으로, 크기 바꾸기는 손가락이 있는 칸까지다.</summary>
    private Key? Target(GridDrag d, Point p)
    {
        var cell = g.CellAt(p);
        var key = d.Key;
        if (d.Resize)
        {
            return key with
            {
                W = Math.Max(1, Math.Min(cell.X - key.X + 1, g.Columns - key.X)),
                H = Math.Max(1, Math.Min(cell.Y - key.Y + 1, g.Rows - key.Y)),
            };
        }
        if (!g.Over(p)) return null;
        var grabbed = g.CellAt(d.Grab);
        return key with { X = cell.X - grabbed.X, Y = cell.Y - grabbed.Y };
    }

    // MARK: 끌어 놓기 (왼쪽 목록과 파일 탐색기)

    private static bool FromLibrary(DragEventArgs e) => e.Data.GetDataPresent(LibraryFormat);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (editor.Tab != InspectorTab.Look || editor.Theme is null || !(FromLibrary(e) || e.Data.GetDataPresent(DataFormats.FileDrop)))
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        var p = ToGrid(e.GetPosition(screenHost));
        if (!g.Over(p))
        {
            editor.DropTarget = null;
            return;
        }
        var cell = g.CellAt(p);
        var item = FromLibrary(e) ? editor.LibraryDrag : null;
        var size = item is null ? (W: 1, H: 1) : WidgetInfo.Size(item.Action);
        editor.DropTarget = new Key("drop", item?.Action ?? KeyAction.App(""), cell.X, cell.Y,
            Math.Min(size.W, g.Columns), Math.Min(size.H, g.Rows));
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // 안쪽의 다른 요소로 넘어갈 때도 불리므로 정말 나갔을 때만 지운다
        var p = e.GetPosition(backing);
        if (p.X >= 0 && p.Y >= 0 && p.X < backing.ActualWidth && p.Y < backing.ActualHeight) return;
        editor.DropTarget = null;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var item = FromLibrary(e) ? editor.LibraryDrag : null;
        editor.DropTarget = null;
        editor.LibraryDrag = null;
        if (editor.Tab != InspectorTab.Look) return;
        var p = ToGrid(e.GetPosition(screenHost));
        if (!g.Over(p)) return;
        var found = g.CellAt(p);
        var cell = new Cell(Math.Max(0, Math.Min(found.X, g.Columns - 1)), Math.Max(0, Math.Min(found.Y, g.Rows - 1)));
        if (item is not null)
        {
            editor.Place(item, cell);
            return;
        }
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        foreach (var file in files.Where(AppLibrary.IsProgramFile))
        {
            editor.Place(new LibraryItem.App(file, AppLibrary.FileAppName(file)), cell);
        }
    }

    private enum PressKind { Key, Handle, Cell, Outside }

    /// <summary>누르기 시작한 것. Start 는 칸 좌표(dp)다.</summary>
    private sealed record Press(PressKind Kind, Key? Key = null, Point Start = default, Cell Cell = default);

    /// <summary>끄는 키. Grab 은 키 왼쪽 위에서 잡은 곳까지(dp)다.</summary>
    private sealed class GridDrag(Key key, bool resize, Point grab)
    {
        public Key Key { get; } = key;
        public bool Resize { get; } = resize;
        public Point Grab { get; } = grab;
        /// <summary>overlay 좌표</summary>
        public Point Finger { get; set; }
        /// <summary>지금 놓으면 갈 자리. 그리드 밖이면 null.</summary>
        public Key? Target { get; set; }
        /// <summary>쪽 단추 위에 있으면 그 쪽</summary>
        public int? OverPage { get; set; }
    }
}

/// <summary>대기 화면 미리 보기: 화면을 꽉 채우고 넘치는 가장자리는 자른다. 동영상은 소리 없이 되풀이한다.</summary>
internal sealed class IdlePreview : Grid
{
    public string? FilePath { get; }
    public IdleKind? Kind { get; }

    public IdlePreview(string? path, IdleKind? kind)
    {
        FilePath = path;
        Kind = kind;
        Background = Brushes.Black;
        ClipToBounds = true;
        if (path is null) return;
        switch (kind)
        {
            case IdleKind.Image when LoadImage(path) is { } image:
                Children.Add(new Image { Source = image, Stretch = Stretch.UniformToFill });
                break;
            case IdleKind.Video:
                var video = new MediaElement
                {
                    Source = new Uri(path),
                    LoadedBehavior = MediaState.Manual,
                    UnloadedBehavior = MediaState.Stop,
                    IsMuted = true,
                    Stretch = Stretch.UniformToFill,
                };
                video.MediaEnded += (_, _) =>
                {
                    video.Position = TimeSpan.Zero;
                    video.Play();
                };
                video.Loaded += (_, _) => video.Play();
                Children.Add(video);
                break;
        }
    }

    /// <summary>파일을 잠그지 않게 바로 다 읽는다 (에이전트가 다시 쓸 수 있다)</summary>
    public static BitmapSource? LoadImage(string path, int decodeWidth = 0)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException)
        {
            return null;
        }
    }
}
