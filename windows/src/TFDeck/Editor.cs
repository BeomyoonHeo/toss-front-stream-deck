using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using TFDeck.Control;
using TFDeck.Deck;
using Key = TFDeck.Deck.Key;
using DeckPage = TFDeck.Deck.Page;

namespace TFDeck.App;

/// <summary>왼쪽 목록에서 덱에 넣을 수 있는 것</summary>
public abstract record LibraryItem
{
    /// <param name="Name">시작 메뉴·탐색기에 보이는 이름. 키의 이름으로 넣는다.</param>
    public sealed record App(string Path, string Name) : LibraryItem;

    public sealed record Widget(KeyAction Kind) : LibraryItem;

    public KeyAction Action => this switch
    {
        App app => KeyAction.App(app.Path),
        Widget widget => widget.Kind,
        _ => throw new UnreachableException(),
    };
}

/// <summary>위젯 목록. 이름은 덱의 기본 이름과 같다.</summary>
/// <param name="Listed">목록에 보이는지. 볼륨 작게·크게는 볼륨 위젯에 합쳐져 새로 놓지 않지만, 이미 놓인 키의 설명은 보여 준다.</param>
public sealed record WidgetInfo(KeyAction Action, string Does, string Short, bool Listed = true)
{
    public static readonly WidgetInfo[] All =
    [
        new(KeyAction.Volume, "PC 소리 크기를 보여 주고 바꿔요. 1×1 은 누르면 옆에 조절 창이 떠서 막대와 −·+ 로 바꿔요. 크게 놓으면 위젯 안에 −·+ 단추가 생기고, 넓으면 음소거 단추도 생겨요. 소리가 꺼져 있으면 불이 들어와요.",
            "소리 크기를 보여 주고, 막대와 −·+ 로 바꿔요"),
        new(KeyAction.VolumeDown, "누를 때마다 볼륨이 한 칸씩 작아져요. 새로 놓을 수 없는 예전 키예요. 볼륨 위젯의 − 단추가 같은 일을 해요.", "누를 때마다 한 칸씩", Listed: false),
        new(KeyAction.VolumeUp, "누를 때마다 볼륨이 한 칸씩 커져요. 새로 놓을 수 없는 예전 키예요. 볼륨 위젯의 + 단추가 같은 일을 해요.", "누를 때마다 한 칸씩", Listed: false),
        new(KeyAction.Mic, "누르면 마이크를 끄고 켜요. 켜져 있으면 불이 들어와요.", "누르면 마이크를 끄고 켜요"),
        new(KeyAction.System, "CPU·메모리·GPU·네트워크·디스크·배터리 가운데 이 PC에서 읽을 수 있는 것을 1초마다 작은 칸으로 보여 줘요. 클수록 많이 보여요. 눌러도 아무 일도 없어요. 하나만 놓을 수 있어요.",
            "CPU·메모리·GPU 같은 PC 상태를 칸으로 보여 줘요"),
        new(KeyAction.Media, "곡 정보와 재생 버튼이에요. 크기에 따라 모양이 바뀌어요. 하나만 놓을 수 있어요.", "곡 정보와 재생 버튼. 크기에 따라 모양이 바뀌어요"),
    ];

    public static WidgetInfo? Of(KeyAction action) => All.FirstOrDefault(w => w.Action == action);

    /// <summary>왼쪽 목록과 빈칸 고르기에 보이는 위젯</summary>
    public static IEnumerable<WidgetInfo> ListedOnes => All.Where(w => w.Listed);

    public string Id => Action.DefaultLabel();

    /// <summary>목록과 키 정보에 쓰는 기호. 음악 위젯과 시스템 위젯은 덱에서 아이콘이 없어 따로 정한다.</summary>
    public string Symbol => Action.Icon()?.Symbol ?? (Action.Kind == ActionKind.System ? "gauge.with.dots.needle.33percent" : "music.note");

    /// <summary>프로필에 하나만 놓는 위젯</summary>
    public bool Single => Action.Kind is ActionKind.Media or ActionKind.System;

    /// <summary>새로 놓을 때의 크기 (칸). 음악 위젯은 2×2, 시스템 위젯은 3×1 이고 나머지는 1×1 이다.</summary>
    public static (int W, int H) Size(KeyAction action) => action.Kind switch
    {
        ActionKind.Media => (2, 2),
        ActionKind.System => (3, 1),
        _ => (1, 1),
    };
}

/// <summary>잠깐 띄우는 알림</summary>
public sealed record Toast(string Text, bool Undoable)
{
    public Guid Id { get; } = Guid.NewGuid();
}

/// <summary>오른쪽 칸의 탭</summary>
public enum InspectorTab { Look, Idle }

/// <summary>대기 시간 고르기. 버튼은 자주 쓰는 값이고, 막대는 10초부터 60분까지 칸을 나눠 고른다.</summary>
public static class IdleTimes
{
    public static readonly int[] Presets = [30, 60, 300, 600, 1800];

    /// <summary>막대의 칸. 짧은 쪽을 촘촘하게 나눈다.</summary>
    public static readonly int[] Stops =
    [
        10, 15, 20, 25, 30, 35, 40, 45, 50, 55,
        60, 90, 120, 150, 180, 210, 240, 270,
        300, 360, 420, 480, 540,
        600, 900, 1200, 1500,
        1800, 2400, 3000, 3600,
    ];

    /// <summary>초에 가장 가까운 막대 칸</summary>
    public static int Stop(int seconds) => Enumerable.Range(0, Stops.Length).MinBy(i => Math.Abs(Stops[i] - seconds));

    public static string Label(int seconds) => (seconds / 60, seconds % 60) switch
    {
        (0, var s) => $"{s}초",
        (var m, 0) => $"{m}분",
        var (m, s) => $"{m}분 {s}초",
    };
}

/// <summary>덱에서 고른 빈칸</summary>
public readonly record struct Cell(int X, int Y);

/// <summary>바뀐 속성을 알리는 바탕</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>
/// 설정 앱의 상태. 상태의 주인은 에이전트이고, 여기서는 바꾼 것을 바로 보여 주고 에이전트에 보낸다.
/// 화면 스레드에서만 다룬다. 파이프에서 오는 것은 화면 스레드로 옮겨 받는다.
/// 속성이 바뀌면 그 이름으로 PropertyChanged 를 낸다. Theme·Keys·Landscape·IdleOn 처럼 계산하는 속성은
/// 따로 알리지 않으니 Profile·HoverTheme 의 알림을 본다.
/// </summary>
public sealed class Editor : Observable
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

    private ControlState? state;
    private string? unreachable;
    private bool reconnecting;
    private DateTimeOffset receivedAt = DateTimeOffset.Now;
    private Profile profile = new([new DeckPage([])]);
    private int page;
    private string? selected;
    private string? popover;
    private Cell? picker;
    private string? hoverTheme;
    private InspectorTab tab = InspectorTab.Look;
    private string? flash;
    private Toast? toast;
    private LibraryItem? libraryDrag;
    private Key? dropTarget;
    private bool canUndo;
    private bool canRedo;

    /// <summary>에이전트가 마지막으로 알려 준 것</summary>
    public ControlState? State { get => state; private set => Set(ref state, value); }
    /// <summary>에이전트에 연결할 수 없다 (백그라운드가 꺼졌거나 아직 뜨지 않았다)</summary>
    public string? Unreachable { get => unreachable; private set => Set(ref unreachable, value); }
    /// <summary>에이전트가 끝나서 다시 붙는 중이다. 그동안 State 는 마지막 것이다.</summary>
    public bool Reconnecting { get => reconnecting; private set => Set(ref reconnecting, value); }
    /// <summary>State 를 받은 때. 재생 위치를 늘려 그리는 데 쓴다.</summary>
    public DateTimeOffset ReceivedAt { get => receivedAt; private set => Set(ref receivedAt, value); }

    /// <summary>편집 중인 프로필. 바꾸면 바로 보이고, 잠시 뒤 에이전트에 보낸다.</summary>
    public Profile Profile { get => profile; private set => Set(ref profile, value); }
    public int Page { get => page; set => Set(ref page, value); }
    public string? Selected { get => selected; set => Set(ref selected, value); }
    /// <summary>키 정보 창이 열린 키</summary>
    public string? Popover { get => popover; set => Set(ref popover, value); }
    /// <summary>넣을 것을 고르는 창이 열린 빈칸</summary>
    public Cell? Picker { get => picker; set => Set(ref picker, value); }
    public string? HoverTheme { get => hoverTheme; set => Set(ref hoverTheme, value); }
    public InspectorTab Tab { get => tab; set => Set(ref tab, value); }
    /// <summary>방금 넣거나 바꾼 키</summary>
    public string? Flash { get => flash; private set => Set(ref flash, value); }
    public Toast? Toast { get => toast; private set => Set(ref toast, value); }
    /// <summary>왼쪽 목록에서 끌고 있는 것</summary>
    public LibraryItem? LibraryDrag { get => libraryDrag; set => Set(ref libraryDrag, value); }
    /// <summary>덱 위로 끌어 온 것을 놓으면 갈 자리</summary>
    public Key? DropTarget { get => dropTarget; set => Set(ref dropTarget, value); }

    public bool CanUndo { get => canUndo; private set => Set(ref canUndo, value); }
    public bool CanRedo { get => canRedo; private set => Set(ref canRedo, value); }

    private readonly List<Profile> undoStack = [];
    private readonly List<Profile> redoStack = [];

    private ControlClient? client;
    /// <summary>아직 에이전트가 받지 않은 편집이 있다. 그동안 받은 상태의 프로필로 덮지 않는다.</summary>
    private int edits;
    private int sentEdits;
    private CancellationTokenSource? sending;

    public DeckTheme? Theme => DeckThemes.Named(HoverTheme ?? Profile.Theme);
    public List<Key> Keys => Profile.AllKeys().ToList();
    public bool Has(ActionKind kind) => Profile.AllKeys().Any(k => k.Action.Kind == kind);
    public bool Connected => State?.Link is Link.Connected;

    // MARK: - 에이전트

    public void Connect()
    {
        client = new ControlClient(
            ControlPipe.Name,
            next => dispatcher.BeginInvoke(() => Received(next)),
            () => dispatcher.BeginInvoke(() =>
            {
                Debug.WriteLine("에이전트가 끝나 다시 구독함");
                Reconnecting = true;
            }));
        Subscribe();
    }

    /// <summary>상태를 받기 시작한다. 실패하면 조금 뒤 다시 한다.</summary>
    public async void Subscribe()
    {
        if (client is null) return;
        switch (await client.SendAsync(new ControlRequest.Subscribe()))
        {
            case ControlReply.Failed failed:
                Debug.WriteLine($"에이전트에 연결하지 못함: {failed.Message}");
                Unreachable = failed.Message;
                await Task.Delay(TimeSpan.FromSeconds(2));
                Subscribe();
                break;
            default:
                Unreachable = null;
                break;
        }
    }

    private void Received(ControlState next)
    {
        var first = State is null;
        State = next;
        ReceivedAt = DateTimeOffset.Now;
        Unreachable = null;
        if (Reconnecting)
        {
            Reconnecting = false;
            Debug.WriteLine("에이전트에 다시 붙음");
        }
        if (edits == sentEdits && (first || next.Profile != Profile))
        {
            Profile = next.Profile;
            Page = Math.Min(Page, Profile.Pages.Count - 1);
            if (Selected is { } id && !Profile.AllKeys().Any(k => k.Id == id)) Selected = null;
        }
        if (first) OpenForSnapshot();
    }

    /// <summary>개발용: TFDECK_SNAPSHOT_OPEN=popover|picker|idle 이면 그 창을 열어 둔다 (TFDECK_SNAPSHOT 과 함께 쓴다)</summary>
    private void OpenForSnapshot()
    {
        switch (Environment.GetEnvironmentVariable("TFDECK_SNAPSHOT_OPEN"))
        {
            case "popover":
                Selected = Profile.Pages[0].Keys.FirstOrDefault(k => k.Action.Kind != ActionKind.Media)?.Id;
                Popover = Selected;
                break;
            case "picker":
                var keys = Profile.Pages[0].Keys;
                var free = Enumerable.Range(0, Profile.Rows * Profile.Columns)
                    .Select(i => new Cell(i % Profile.Columns, i / Profile.Columns))
                    .Where(c => !keys.Any(k => c.X >= k.X && c.X < k.X + k.W && c.Y >= k.Y && c.Y < k.Y + k.H))
                    .ToList();
                if (free.Count > 0) Picker = free[0];
                break;
            case "idle":
                Tab = InspectorTab.Idle;
                break;
        }
    }

    public Task<ControlReply> SendAsync(ControlRequest request) =>
        client?.SendAsync(request) ?? Task.FromResult(ControlClient.Unreachable);

    // MARK: - 바꾸기

    /// <summary>되돌릴 수 있게 바꾸고 에이전트에 보낸다.</summary>
    public void Commit(string? toast, Func<Profile, Profile> change)
    {
        var next = change(Profile);
        if (next == Profile) return;
        undoStack.Add(Profile);
        if (undoStack.Count > 100) undoStack.RemoveAt(0);
        redoStack.Clear();
        Apply(next);
        if (toast is not null) Show(toast);
    }

    public void Commit(Func<Profile, Profile> change) => Commit(null, change);

    public void Undo()
    {
        if (undoStack.Count == 0) return;
        var previous = undoStack[^1];
        undoStack.RemoveAt(undoStack.Count - 1);
        redoStack.Add(Profile);
        Selected = null;
        Popover = null;
        Apply(previous);
        Toast = null;
    }

    public void Redo()
    {
        if (redoStack.Count == 0) return;
        var next = redoStack[^1];
        redoStack.RemoveAt(redoStack.Count - 1);
        undoStack.Add(Profile);
        Selected = null;
        Popover = null;
        Apply(next);
    }

    private async void Apply(Profile next)
    {
        Profile = next;
        Page = Math.Max(0, Math.Min(Page, Profile.Pages.Count - 1));
        CanUndo = undoStack.Count > 0;
        CanRedo = redoStack.Count > 0;
        edits += 1;
        // 이름을 치는 동안처럼 잇달아 바뀌면 마지막 것만 보낸다
        sending?.Cancel();
        var mine = sending = new CancellationTokenSource();
        try
        {
            await Task.Delay(250, mine.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }
        var sent = edits;
        var reply = await SendAsync(new ControlRequest.SetProfile(Profile));
        sentEdits = Math.Max(sentEdits, sent);
        if (reply is ControlReply.Failed failed)
        {
            Show(failed.Message, undoable: false);
            // 에이전트가 가진 것으로 되돌린다
            if (State is { } s && edits == sent) Profile = s.Profile;
        }
    }

    public async void Show(string text, bool undoable = true)
    {
        var next = new Toast(text, undoable && CanUndo);
        Toast = next;
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (Toast == next) Toast = null;
    }

    public void HideToast() => Toast = null;

    private async void Highlight(string id)
    {
        Flash = id;
        await Task.Delay(TimeSpan.FromSeconds(1));
        if (Flash == id) Flash = null;
    }

    // MARK: - 키

    /// <summary>앱 키의 원래 이름: 시작 메뉴·탐색기에 보이는 이름. 찾지 못하면 덱의 기본 이름이다.</summary>
    public static string OriginalName(KeyAction action) =>
        action.Kind == ActionKind.App && action.Path is { } path ? Shell.DisplayName(path) ?? action.DefaultLabel() : action.DefaultLabel();

    /// <summary>새 키. 앱은 셸에 보이는 이름을 이름으로 넣는다 (경로나 AUMID 는 이름으로 쓰기 어렵다).</summary>
    public Key NewKey(LibraryItem item, int x = 0, int y = 0)
    {
        var keys = Keys;
        string id;
        do id = "k" + Guid.NewGuid().ToString("N")[..8]; while (keys.Any(k => k.Id == id));
        var action = item.Action;
        var label = item is LibraryItem.App app ? app.Name : null;
        var size = WidgetInfo.Size(action);
        return new Key(id, action, x, y, Math.Min(size.W, Profile.Columns), Math.Min(size.H, Profile.Rows), label);
    }

    /// <summary>음악 위젯과 시스템 위젯은 하나만 놓는다. 이미 있으면 그것을 보여 주고 true.</summary>
    private bool SingleBlocked(LibraryItem item)
    {
        var kind = item.Action.Kind;
        if (WidgetInfo.Of(item.Action)?.Single != true) return false;
        var at = Profile.Pages.ToList().FindIndex(p => p.Keys.Any(k => k.Action.Kind == kind));
        if (at < 0) return false;
        Page = at;
        Selected = Profile.Pages[at].Keys.First(k => k.Action.Kind == kind).Id;
        Show($"{item.Action.DefaultLabel()} 위젯은 하나만 놓을 수 있어요. 지금 있는 것을 표시했어요", undoable: false);
        return true;
    }

    /// <summary>빈칸이나 끌어 놓은 자리에 넣는다. 겹친 키는 옆으로 비킨다.</summary>
    public void Place(LibraryItem item, Cell cell)
    {
        if (SingleBlocked(item)) return;
        var key = NewKey(item, cell.X, cell.Y);
        var target = Page;
        var moved = 0;
        Commit(p =>
        {
            var pages = Pages(p);
            moved = Arrange.Place(pages, p.Columns, p.Rows, target, key);
            return WithPages(p, pages);
        });
        if (moved > 0) Show(OverflowNote(moved));
        Highlight(key.Id);
    }

    /// <summary>지금 쪽부터 첫 빈칸에 넣는다. 자리가 없으면 다음 쪽이나 새 쪽에 넣는다.</summary>
    public void QuickAdd(LibraryItem item, int? start = null)
    {
        if (SingleBlocked(item)) return;
        var key = NewKey(item);
        var from = start ?? Page;
        var before = Profile.Pages.Count;
        Commit(p =>
        {
            var pages = Pages(p);
            Arrange.PutFrom(pages, p.Columns, p.Rows, from, key);
            return WithPages(p, pages);
        });
        var landed = PageOf(key.Id) ?? from;
        if (landed >= before) Show($"{from + 1}쪽에 자리가 없어서 새 쪽에 넣었어요");
        else if (landed != from) Show($"{from + 1}쪽에 자리가 없어서 {landed + 1}쪽에 넣었어요");
        Page = landed;
        Highlight(key.Id);
    }

    /// <summary>같은 쪽 안에서 옮긴다. 겹친 키만 비킨다.</summary>
    public void Move(string id, int x, int y)
    {
        if (Find(id) is not var (p, key) || (key.X == x && key.Y == y)) return;
        var moved = 0;
        Commit(profile =>
        {
            var pages = Pages(profile);
            moved = Arrange.Place(pages, profile.Columns, profile.Rows, p, key with { X = x, Y = y }, vacated: key);
            return WithPages(profile, pages);
        });
        if (moved > 0) Show(OverflowNote(moved));
    }

    /// <summary>다른 쪽의 첫 빈칸으로 보낸다.</summary>
    public void MoveToPage(string id, int target)
    {
        if (Find(id) is not var (p, key) || p == target) return;
        Commit(profile =>
        {
            var pages = Pages(profile);
            pages[p].RemoveAll(k => k.Id == id);
            Arrange.PutFrom(pages, profile.Columns, profile.Rows, target, key);
            return WithPages(profile, pages);
        });
        Page = PageOf(id) ?? target;
        Show($"{Page + 1}쪽으로 옮겼어요");
        Highlight(id);
    }

    public void Resize(string id, int w, int h)
    {
        if (Find(id) is not var (p, key) || (key.W == w && key.H == h)) return;
        var moved = 0;
        Commit(profile =>
        {
            var pages = Pages(profile);
            moved = Arrange.Place(pages, profile.Columns, profile.Rows, p, key with { W = w, H = h }, resize: true);
            return WithPages(profile, pages);
        });
        if (moved > 0) Show(OverflowNote(moved));
    }

    public void Remove(string id)
    {
        if (Find(id) is not var (_, key)) return;
        Commit($"{Name(key)} 키를 뺐어요", profile => profile with
        {
            Pages = profile.Pages.Select(pg => new DeckPage(pg.Keys.Where(k => k.Id != id).ToValueList())).ToValueList(),
        });
        Selected = null;
        Popover = null;
    }

    /// <summary>
    /// 덱에 보이는 이름. 빈 글자면 원래 이름으로 돌아간다 (앱은 셸의 이름, 위젯은 기본 이름).
    /// 이름을 치는 동안은 한 번만 되돌리게 first 에만 기록한다.
    /// </summary>
    public void Rename(string id, string label, bool first)
    {
        var trimmed = label.Trim();
        Profile Change(Profile p) => Updating(p, id, k => k with
        {
            Label = trimmed.Length > 0 ? trimmed : k.Action.Kind == ActionKind.App ? OriginalName(k.Action) : null,
        });
        if (first) Commit(Change); else Apply(Change(Profile));
    }

    /// <summary>음악 위젯의 재생 버튼 크기. 크게는 저장하지 않는다(기본값).</summary>
    public void SetButtons(string id, MediaButtons buttons) =>
        Commit(p => Updating(p, id, k => k with { Buttons = buttons == MediaButtons.Large ? null : buttons }));

    public void ReplaceApp(string id, string path, string name)
    {
        Commit("다른 앱으로 바꿨어요", p => Updating(p, id, k => k with { Action = KeyAction.App(path), Label = name }));
        Highlight(id);
    }

    public (int Page, Key Key)? Find(string id)
    {
        for (var p = 0; p < Profile.Pages.Count; p++)
        {
            if (Profile.Pages[p].Keys.FirstOrDefault(k => k.Id == id) is { } key) return (p, key);
        }
        return null;
    }

    public string Name(Key key) => key.Label ?? key.Action.DefaultLabel();

    private int? PageOf(string id) => Find(id)?.Page;

    private static string OverflowNote(int n) => $"자리가 없는 키 {n}개를 다음 쪽으로 옮겼어요";

    private static List<List<Key>> Pages(Profile p) => p.Pages.Select(pg => pg.Keys.ToList()).ToList();

    private static Profile WithPages(Profile p, List<List<Key>> pages) =>
        p with { Pages = pages.Select(keys => new DeckPage(keys.ToValueList())).ToValueList() };

    private static Profile Updating(Profile p, string id, Func<Key, Key> change) => p with
    {
        Pages = p.Pages.Select(pg => new DeckPage(pg.Keys.Select(k => k.Id == id ? change(k) : k).ToValueList())).ToValueList(),
    };

    // MARK: - 쪽

    public void AddPage()
    {
        Commit(p => p with { Pages = p.Pages.Add(new DeckPage([])) });
        Page = Profile.Pages.Count - 1;
    }

    public void DeletePage(int index)
    {
        if (Profile.Pages.Count <= 1) return;
        var count = Profile.Pages[index].Keys.Count;
        Commit(count > 0 ? $"{index + 1}쪽과 키 {count}개를 지웠어요" : $"{index + 1}쪽을 지웠어요",
            p => p with { Pages = p.Pages.RemoveAt(index) });
    }

    // MARK: - 꾸미기

    public void SetTheme(string id) => Commit(p => p with { Theme = id });

    public static readonly (int Min, int Max) PortraitColumns = (2, 4), PortraitRows = (3, 6), LandscapeColumns = (3, 6), LandscapeRows = (2, 4);

    public bool Landscape => Profile.Rotation % 180 != 0;
    public (int Min, int Max) ColumnRange => Landscape ? LandscapeColumns : PortraitColumns;
    public (int Min, int Max) RowRange => Landscape ? LandscapeRows : PortraitRows;

    /// <summary>방향(0 세로, 90 왼쪽으로 눕힌 가로, 270 오른쪽으로 눕힌 가로). 세로와 가로가 바뀌면 칸 수를 맞바꾸고 키를 읽는 순서대로 다시 놓는다.</summary>
    public void SetRotation(int rotation)
    {
        if (rotation == Profile.Rotation) return;
        var moved = 0;
        Commit(p =>
        {
            var turned = p.Turned(rotation);
            moved = turned.Moved;
            return turned.Profile;
        });
        if (moved > 0) Show(OverflowNote(moved));
    }

    /// <summary>칸 수. 칸을 줄여도 키는 지우지 않고, 넘치는 키는 다음 쪽으로 옮긴다.</summary>
    public void SetGrid(int columns, int rows)
    {
        if (columns < ColumnRange.Min || columns > ColumnRange.Max || rows < RowRange.Min || rows > RowRange.Max) return;
        var moved = 0;
        Commit(p =>
        {
            var pages = Pages(p);
            moved = Arrange.Refit(pages, columns, rows, keep: true);
            return WithPages(p with { Columns = columns, Rows = rows }, pages);
        });
        if (moved > 0) Show(OverflowNote(moved));
    }

    // MARK: - 대기 화면

    public bool IdleOn => Profile.IdleOn && Profile.Idle is not null;

    public void SetIdleOn(bool on) => Commit(p => p with { Idle = p.Idle ?? new IdleSetting(300, null), IdleOn = on });

    public void SetIdleAfter(int seconds) => Commit(p => p with { Idle = new IdleSetting(seconds, p.Idle?.File), IdleOn = true });

    /// <summary>파일을 덱에 맞게 바꿔 대기 화면으로 둔다. null 이면 파일을 뺀다.</summary>
    public async void SetIdleFile(string? path)
    {
        if (await SendAsync(new ControlRequest.SetIdleFile(path)) is ControlReply.Failed failed) Show(failed.Message, undoable: false);
    }
}
