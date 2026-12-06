using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace TFDeck.App;

/// <summary>코드로 화면을 짜는 데 쓰는 작은 도구들. 색은 Fluent 테마의 리소스 이름으로 건다(밝게·어둡게 따라 바뀐다).</summary>
public static class Ui
{
    /// <summary>Windows 의 기호 글꼴. Windows 11 은 Segoe Fluent Icons, 10 은 Segoe MDL2 Assets 가 있다.</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>미리 보기의 고른 테두리 색 (Mac 의 시스템 파랑)</summary>
    public static readonly Color Accent = Color.FromRgb(10, 132, 255);

    public static SolidColorBrush Brush(Color color, double opacity = 1)
    {
        var brush = new SolidColorBrush(opacity < 1 ? Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B) : color);
        brush.Freeze();
        return brush;
    }

    /// <summary>테마 리소스를 건다. 테마가 바뀌면 따라 바뀐다.</summary>
    public static T Res<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }

    public static T With<T>(this T element, Action<T> setup)
    {
        setup(element);
        return element;
    }

    public static TextBlock Text(string text, double size = 14, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>여러 줄로 감싸는 글</summary>
    public static TextBlock Para(string text, double size = 14) => new()
    {
        Text = text,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Secondary(this TextBlock text) => text.Res(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
    public static TextBlock Tertiary(this TextBlock text) => text.Res(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");

    /// <summary>굵은 제목 (Mac 의 headline)</summary>
    public static TextBlock Heading(string text) => new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };

    /// <summary>흐린 설명 (Mac 의 callout·secondary)</summary>
    public static TextBlock Note(string text) => Para(text, 13).Secondary();

    /// <summary>작고 흐린 설명 (Mac 의 caption)</summary>
    public static TextBlock Caption(string text) => Para(text, 12).Secondary();

    /// <summary>기호 글꼴의 글자 하나 (예: E7A7 되돌리기)</summary>
    public static TextBlock Glyph(string glyph, double size = 16) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static Button Button(object content, Action click, bool accent = false)
    {
        var button = new Button { Content = content };
        if (accent) button.Res(FrameworkElement.StyleProperty, "AccentButtonStyle");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>글자만 있는 단추 (Mac 의 link·borderless)</summary>
    public static Button Link(string text, Action click, double size = 13)
    {
        var button = new Button { Content = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap } };
        button.Res(FrameworkElement.StyleProperty, "LinkButtonStyle");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>테두리 없는 단추 (도구 막대의 기호, 작은 단추)</summary>
    public static Button Subtle(object content, Action click, string? tip = null)
    {
        var button = new Button { Content = content, ToolTip = tip };
        // 기호만 있는 단추는 화면 읽기 프로그램이 설명을 읽게 한다
        if (tip is not null) System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Res(FrameworkElement.StyleProperty, "SubtleButtonStyle");
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>지우기처럼 되돌리기 어려운 일의 단추. 글자를 빨갛게 한다.</summary>
    public static Button Destructive(string text, Action click)
    {
        var button = Button(text, click);
        button.Res(System.Windows.Controls.Control.ForegroundProperty, "SystemFillColorCriticalBrush");
        return button;
    }

    public static Border Divider(double margin = 0) => new Border { Height = 1, Margin = new Thickness(0, margin, 0, margin) }
        .Res(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");

    public static Stack VStack(double spacing, params UIElement?[] children) => new(Orientation.Vertical, spacing, children);
    public static Stack HStack(double spacing, params UIElement?[] children) => new(Orientation.Horizontal, spacing, children);

    public static (UIElement? Element, GridLength Width) Auto(UIElement? element) => (element, GridLength.Auto);
    public static (UIElement? Element, GridLength Width) Fill(UIElement? element, double weight = 1) => (element, new GridLength(weight, GridUnitType.Star));
    public static (UIElement? Element, GridLength Width) Fixed(UIElement? element, double width) => (element, new GridLength(width));

    /// <summary>가로로 늘어놓되 너비를 칸마다 정한다 (Mac 의 HStack + Spacer). null 칸은 빈 칸이다.</summary>
    public static Grid Row(double spacing, params (UIElement? Element, GridLength Width)[] columns)
    {
        var grid = new Grid();
        for (var i = 0; i < columns.Length; i++)
        {
            if (i > 0 && spacing > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(spacing) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = columns[i].Width });
            if (columns[i].Element is { } element)
            {
                Grid.SetColumn(element, grid.ColumnDefinitions.Count - 1);
                grid.Children.Add(element);
            }
        }
        return grid;
    }

    /// <summary>위아래로 늘어놓되 높이를 칸마다 정한다</summary>
    public static Grid Column(double spacing, params (UIElement? Element, GridLength Height)[] rows)
    {
        var grid = new Grid();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0 && spacing > 0) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(spacing) });
            grid.RowDefinitions.Add(new RowDefinition { Height = rows[i].Height });
            if (rows[i].Element is { } element)
            {
                Grid.SetRow(element, grid.RowDefinitions.Count - 1);
                grid.Children.Add(element);
            }
        }
        return grid;
    }

    /// <summary>겹쳐 놓는다 (Mac 의 ZStack)</summary>
    public static Grid Layers(params UIElement?[] children)
    {
        var grid = new Grid();
        foreach (var child in children) if (child is not null) grid.Children.Add(child);
        return grid;
    }

    /// <summary>둥근 모서리로 자른다. 크기가 바뀌면 다시 자른다.</summary>
    public static T ClipRounded<T>(this T element, double radius) where T : FrameworkElement
    {
        void Update() => element.Clip = new RectangleGeometry(new Rect(0, 0, element.ActualWidth, element.ActualHeight), radius, radius);
        element.SizeChanged += (_, _) => Update();
        return element;
    }

    /// <summary>
    /// 떠 있는 작은 창 (Mac 의 popover). 둥근 카드에 그림자를 두른다.
    /// staysOpen 이 false 면 바깥을 누르면 닫힌다.
    /// </summary>
    public static Popup Flyout(UIElement content, UIElement target, Rect? rect, PlacementMode placement, bool staysOpen)
    {
        const double shadow = 12;
        var card = new Border
        {
            Child = content,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(shadow),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.22 },
        };
        card.Res(Border.BackgroundProperty, "SolidBackgroundFillColorQuarternaryBrush");
        card.Res(Border.BorderBrushProperty, "SurfaceStrokeColorFlyoutBrush");
        card.Res(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        var popup = new Popup
        {
            Child = card,
            PlacementTarget = target,
            Placement = placement,
            StaysOpen = staysOpen,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
        };
        if (rect is { } r) popup.PlacementRectangle = r;
        // 그림자 자리만큼 당겨 카드가 가리키는 것에 붙게 한다
        (popup.HorizontalOffset, popup.VerticalOffset) = placement switch
        {
            PlacementMode.Right => (-shadow + 8, -shadow),
            PlacementMode.Left => (shadow - 8, -shadow),
            PlacementMode.Bottom => (-shadow, -shadow + 6),
            _ => (-shadow, -shadow),
        };
        return popup;
    }

    /// <summary>
    /// 되묻는 창. Windows 관례대로 아래 오른쪽에 [action] 과 취소가 있다. action 을 누르면 true.
    /// </summary>
    public static bool Confirm(Window? owner, string title, string message, string action)
    {
        var dialog = new Window
        {
            Title = "TF Deck",
            Owner = owner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        var ok = Button(action, () => dialog.DialogResult = true, accent: true).With(b => b.MinWidth = 96);
        var cancel = Button("취소", () => dialog.DialogResult = false).With(b =>
        {
            b.MinWidth = 96;
            b.IsCancel = true;
            b.IsDefault = true;
        });
        var footer = new Border
        {
            Padding = new Thickness(24, 16, 24, 16),
            Child = HStack(8, ok, cancel).With(s => s.HorizontalAlignment = HorizontalAlignment.Right),
        }.Res(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        dialog.Content = new StackPanel
        {
            Width = 420,
            Children =
            {
                VStack(12, Para(title, 20).With(t => t.FontWeight = FontWeights.SemiBold), Para(message)).With(s => s.Margin = new Thickness(24, 24, 24, 24)),
                footer,
            },
        };
        return dialog.ShowDialog() == true;
    }
}

/// <summary>간격을 두고 늘어놓는 판 (Mac 의 VStack·HStack). 접힌 것은 건너뛴다.</summary>
public class Stack : Panel
{
    private readonly Orientation orientation;
    private readonly double spacing;

    public Stack(Orientation orientation, double spacing, params UIElement?[] children)
    {
        this.orientation = orientation;
        this.spacing = spacing;
        foreach (var child in children) if (child is not null) Children.Add(child);
    }

    private bool Vertical => orientation == Orientation.Vertical;

    protected override Size MeasureOverride(Size available)
    {
        double main = 0, cross = 0;
        var count = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(Vertical ? new Size(available.Width, double.PositiveInfinity) : new Size(double.PositiveInfinity, available.Height));
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            main += (count++ > 0 ? spacing : 0) + (Vertical ? size.Height : size.Width);
            cross = Math.Max(cross, Vertical ? size.Width : size.Height);
        }
        return Vertical ? new Size(cross, main) : new Size(main, cross);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double at = 0;
        var count = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (count++ > 0) at += spacing;
            var size = child.DesiredSize;
            if (Vertical)
            {
                child.Arrange(new Rect(0, at, final.Width, size.Height));
                at += size.Height;
            }
            else
            {
                child.Arrange(new Rect(at, 0, size.Width, final.Height));
                at += size.Width;
            }
        }
        return final;
    }
}

/// <summary>몇 가지 중 하나를 고르는 막대 (Mac 의 segmented picker)</summary>
public sealed class Segmented<T> : Border
{
    private readonly List<(T Value, RadioButton Button)> items = [];

    public Segmented(IEnumerable<(T Value, string Label)> choices, Action<T> changed)
    {
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(2);
        this.Res(BackgroundProperty, "ControlAltFillColorSecondaryBrush");
        this.Res(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        var grid = new UniformGrid { Rows = 1 };
        var group = Guid.NewGuid().ToString();
        foreach (var (value, label) in choices)
        {
            var button = new RadioButton { Content = label, GroupName = group, FontSize = 13 };
            button.Res(StyleProperty, "SegmentedItemStyle");
            button.Click += (_, _) => changed(value);
            items.Add((value, button));
            grid.Children.Add(button);
        }
        Child = grid;
    }

    /// <summary>고른 것. 어느 것과도 같지 않으면 아무것도 고르지 않은 것으로 보인다.</summary>
    public T? Selected
    {
        set
        {
            foreach (var (v, button) in items) button.IsChecked = EqualityComparer<T>.Default.Equals(v, value);
        }
    }
}

/// <summary>값 하나를 한 칸씩 올리고 내리는 것 (Mac 의 Stepper). 이름은 왼쪽, 값과 단추는 오른쪽이다.</summary>
public sealed class Stepper : Grid
{
    private readonly TextBlock label = Ui.Text("");
    private readonly TextBlock shown = Ui.Text("");
    private readonly Button down;
    private readonly Button up;
    private int value;

    public Stepper(Action<int> changed)
    {
        down = Ui.Subtle(Ui.Glyph("", 12), () => changed(value - 1), "줄이기");
        up = Ui.Subtle(Ui.Glyph("", 12), () => changed(value + 1), "늘리기");
        shown.Margin = new Thickness(8, 0, 8, 0);
        Typography.SetNumeralAlignment(shown, FontNumeralAlignment.Tabular);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var buttons = Ui.HStack(2, down, up);
        SetColumn(shown, 1);
        SetColumn(buttons, 2);
        Children.Add(label);
        Children.Add(shown);
        Children.Add(buttons);
    }

    /// <summary>value 는 null 이면 이름만 보인다.</summary>
    public void Update(string name, int? number, int current, int min, int max)
    {
        value = current;
        label.Text = name;
        shown.Text = number?.ToString() ?? "";
        down.IsEnabled = current > min;
        up.IsEnabled = current < max;
    }
}

/// <summary>도는 고리 (Mac 의 ProgressView)</summary>
public sealed class Spinner : Grid
{
    public Spinner(double size = 16)
    {
        Width = size;
        Height = size;
        const double thickness = 2;
        var circumference = Math.PI * (size - thickness);
        var ring = new Ellipse
        {
            StrokeThickness = thickness,
            StrokeDashArray = [circumference * 0.7 / thickness, 100],
            StrokeDashCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        ring.Res(Shape.StrokeProperty, "AccentFillColorDefaultBrush");
        var turn = new RotateTransform();
        ring.RenderTransform = turn;
        Children.Add(ring);
        Loaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
        Unloaded += (_, _) => turn.BeginAnimation(RotateTransform.AngleProperty, null);
    }
}

/// <summary>안내 글이 비어 있을 때 흐리게 보이는 입력 칸 (WPF 의 TextBox 에는 자리 글자가 없다)</summary>
public sealed class SearchBox : Grid
{
    public TextBox Box { get; } = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock hint;

    public SearchBox(string placeholder)
    {
        hint = Ui.Text(placeholder).Tertiary();
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(12, 0, 12, 1);
        Box.TextChanged += (_, _) => hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Children.Add(Box);
        Children.Add(hint);
    }

    public string Placeholder
    {
        set => hint.Text = value;
    }

    public string Text
    {
        get => Box.Text;
        set => Box.Text = value;
    }
}

/// <summary>상태가 바뀌면 화면을 다시 그리게 잇는다 (Mac 의 @Observable 자리).</summary>
public static class Watch
{
    /// <summary>
    /// element 가 화면에 있는 동안 source 의 names 속성이 바뀌면 update 를 부른다. 이름을 주지 않으면 모든 속성이다.
    /// 한 번에 여러 속성이 바뀌어도 한 번만 부른다. 화면에 올라올 때도 한 번 부른다.
    /// </summary>
    public static void On(FrameworkElement element, System.ComponentModel.INotifyPropertyChanged source, Action update, params string[] names)
    {
        var pending = false;
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (names.Length > 0 && !names.Contains(e.PropertyName)) return;
            if (pending) return;
            pending = true;
            element.Dispatcher.BeginInvoke(() =>
            {
                pending = false;
                update();
            });
        }
        element.Loaded += (_, _) =>
        {
            source.PropertyChanged -= Changed;
            source.PropertyChanged += Changed;
            update();
        };
        element.Unloaded += (_, _) => source.PropertyChanged -= Changed;
    }
}
