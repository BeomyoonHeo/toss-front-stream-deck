namespace TFDeck.Deck;

public static class Actions
{
    /// <summary>키 이름을 따로 정하지 않았을 때 쓰는 이름</summary>
    public static string DefaultLabel(this KeyAction action) => action.Kind switch
    {
        ActionKind.App => AppName(action.Path ?? ""),
        ActionKind.Volume => "볼륨",
        ActionKind.VolumeUp => "볼륨 크게",
        ActionKind.VolumeDown => "볼륨 작게",
        ActionKind.Mic => "마이크",
        ActionKind.System => "시스템",
        _ => "음악",
    };

    /// <summary>음악 위젯과 시스템 위젯은 아이콘이 없다.</summary>
    public static IconSource? Icon(this KeyAction action) => action.Kind switch
    {
        ActionKind.App => IconSource.App(action.Path ?? ""),
        ActionKind.Volume => IconSource.Of("speaker.wave.2.fill"),
        ActionKind.VolumeUp => IconSource.Of("speaker.plus.fill"),
        ActionKind.VolumeDown => IconSource.Of("speaker.minus.fill"),
        ActionKind.Mic => IconSource.Of("mic.fill"),
        _ => null,
    };

    /// <summary>상태를 보여 주는 키인지. 이런 키만 update 를 받는다.</summary>
    public static bool HasStatus(this KeyAction action) =>
        action.Kind is ActionKind.Volume or ActionKind.Mic;

    /// <summary>layout 에 넣는 기본 모양. 연결 직후와 끊긴 동안 이 모양으로 보인다.</summary>
    public static Appearance Base(this KeyAction action, string? label, string? icon)
    {
        // 앱 아이콘만 원래 색으로 그린다. 기호 아이콘은 테마 글자색으로 칠한다. 볼륨 위젯은 스피커를 덱이 그린다.
        var look = new Appearance(Icon: icon, Label: label ?? action.DefaultLabel(), Tint: action.Kind == ActionKind.App ? null : true);
        return action.Kind switch
        {
            ActionKind.Volume => look with { Icon = null, Tint = null, Value = "--", Level = 0, On = false },
            ActionKind.Mic => look with { On = false },
            _ => look,
        };
    }

    /// <summary>지금 값으로 덱에 보일 모양. 설정 앱의 미리 보기에 쓴다. 아이콘 해시는 넣지 않는다.</summary>
    public static Appearance Look(this KeyAction action, string? label, Readings readings)
    {
        var look = action.Base(label, null);
        var now = action.Status(readings);
        return look with
        {
            Value = now.Value ?? look.Value,
            On = now.On ?? look.On,
            Level = now.Level ?? look.Level,
        };
    }

    /// <summary>지금 값으로 바뀌는 부분. null 인 필드는 기본 모양을 쓴다.</summary>
    public static Appearance Status(this KeyAction action, Readings r) => action.Kind switch
    {
        ActionKind.Volume => new Appearance(Value: Percent(r.Volume), On: r.Muted, Level: r.Volume),
        ActionKind.Mic => new Appearance(On: r.MicOn ?? false),
        _ => new Appearance(),
    };

    /// <summary>
    /// 셸로 여는 대상에서 사람이 읽을 이름. 설정 앱은 키를 넣을 때 시작 메뉴의 이름을 Label 로 넣으므로
    /// 이 이름은 그것이 없을 때만 쓴다.
    /// </summary>
    public static string AppName(string path)
    {
        var name = path.Replace('/', '\\');
        name = name[(name.LastIndexOf('\\') + 1)..];
        foreach (var extension in new[] { ".exe", ".lnk", ".url" })
        {
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return name[..^extension.Length];
        }
        return name;
    }

    private static string? Percent(double? fraction) =>
        fraction is { } f ? $"{(int)Math.Round(f * 100, MidpointRounding.AwayFromZero)}%" : null;
}

public static class Profiles
{
    public static IEnumerable<Key> AllKeys(this Profile profile) => profile.Pages.SelectMany(p => p.Keys);

    /// <summary>아이콘으로 그려야 하는 것 전부. 볼륨 위젯은 스피커를 덱이 그리므로 빠진다.</summary>
    public static HashSet<IconSource> IconSources(this Profile profile) =>
        profile.AllKeys().Where(k => k.Action.Kind != ActionKind.Volume).Select(k => k.Action.Icon()).OfType<IconSource>().ToHashSet();

    /// <summary>덱에 보낼 layout. iconHash 는 아이콘 이미지의 해시를 돌려주고, 아직 없으면 null 이다.</summary>
    public static Layout ToLayout(this Profile profile, Func<IconSource, string?> iconHash) => new(
        profile.Rotation,
        profile.Columns,
        profile.Rows,
        profile.Theme,
        profile.Pages.Select(page => page.Keys.InReadingOrder().Select(key =>
        {
            if (key.Action.Kind == ActionKind.Media) return new LayoutKey(key.Id, key.X, key.Y, key.W, key.H, media: true, buttons: key.Buttons);
            if (key.Action.Kind == ActionKind.System) return new LayoutKey(key.Id, key.X, key.Y, key.W, key.H, system: true);
            if (key.Action.Kind == ActionKind.Volume) return new LayoutKey(key.Id, key.X, key.Y, key.W, key.H, false, key.Action.Base(key.Label, null), Volume: true);
            var icon = key.Action.Icon() is { } source ? iconHash(source) : null;
            return new LayoutKey(key.Id, key.X, key.Y, key.W, key.H, false, key.Action.Base(key.Label, icon));
        }).ToValueList()).ToValueList(),
        profile.IdleOn ? profile.Idle : null);

    /// <summary>
    /// 덱에 보낼 수 있는 프로필인가. 규격의 layout 조건과 같다: 방향은 0·90·180·270, 칸 수와 쪽은 하나 이상,
    /// id 는 비지 않고 하나뿐이며 <c>media.</c>·<c>volume.</c> 로 시작하지 않는다. 음악 위젯과 시스템 위젯은 하나까지, 키는 칸 안에 있고 같은 쪽에서 겹치지 않는다.
    /// </summary>
    public static bool IsValid(this Profile profile)
    {
        if (profile.Rotation is not (0 or 90 or 180 or 270) || profile.Columns < 1 || profile.Rows < 1 || profile.Pages.Count == 0) return false;
        var keys = profile.AllKeys().ToList();
        var ids = keys.Select(k => k.Id).ToList();
        if (ids.Distinct().Count() != ids.Count || ids.Any(id => id.Length == 0 || id.StartsWith("media.", StringComparison.Ordinal) || id.StartsWith("volume.", StringComparison.Ordinal))) return false;
        if (keys.Count(k => k.Action.Kind == ActionKind.Media) > 1 || keys.Count(k => k.Action.Kind == ActionKind.System) > 1) return false;
        return profile.Pages.All(page => page.Keys.Select((key, i) =>
            key.Inside(profile.Columns, profile.Rows) && !page.Keys.Take(i).Any(other => other.Overlaps(key))).All(ok => ok));
    }

    /// <summary>
    /// 방향을 <paramref name="rotation"/>(0 세로, 90·270 가로)으로 바꾼 프로필과 다음 쪽으로 넘긴 키 수.
    /// 세로와 가로가 바뀌면 칸 수를 맞바꾸고 키를 읽는 순서대로 다시 놓는다. 가로끼리(90 ↔ 270)는 방향만 바꾼다.
    /// 이미 그 방향이면 그대로다. 설정 앱의 방향과 덱의 <c>rotate</c> 가 함께 쓴다.
    /// </summary>
    public static (Profile Profile, int Moved) Turned(this Profile profile, int rotation)
    {
        if ((rotation % 180 != 0) == (profile.Rotation % 180 != 0)) return (profile with { Rotation = rotation }, 0);
        var pages = profile.Pages.Select(page => page.Keys.ToList()).ToList();
        var moved = Arrange.Refit(pages, profile.Rows, profile.Columns, keep: false);
        return (profile with
        {
            Rotation = rotation,
            Columns = profile.Rows,
            Rows = profile.Columns,
            Pages = pages.Select(keys => new Page(keys.ToValueList())).ToValueList(),
        }, moved);
    }

    /// <summary>
    /// 예전 CPU·메모리 키는 시스템 위젯으로 읽히므로 여럿일 수 있다. 읽는 순서로 첫 것만 남긴다.
    /// 첫 것의 바로 오른쪽에 같은 줄, 같은 높이의 것이 붙어 있으면 그 칸까지 넓힌다. 나머지는 뺀다.
    /// </summary>
    public static Profile MergingSystem(this Profile profile)
    {
        var found = profile.Pages
            .SelectMany((page, p) => page.Keys.InReadingOrder().Where(k => k.Action.Kind == ActionKind.System).Select(k => (Page: p, Key: k)))
            .ToList();
        if (found.Count == 0) return profile;
        var (at, first) = found[0];
        var next = profile.Pages[at].Keys.FirstOrDefault(k =>
            k.Action.Kind == ActionKind.System && k.Y == first.Y && k.H == first.H && k.X == first.X + first.W);
        // 시스템 위젯은 이름을 쓰지 않는다
        var widget = first with { Label = null, W = first.W + (next?.W ?? 0) };
        return profile with
        {
            Pages = profile.Pages.Select(page => new Page(page.Keys
                .Where(k => k.Action.Kind != ActionKind.System || k.Id == first.Id)
                .Select(k => k.Id == first.Id ? widget : k)
                .ToValueList())).ToValueList(),
        };
    }

    /// <summary>덱에서 누른 id 가 뜻하는 것. 모르는 id 면 null 이다.</summary>
    public static Command? CommandFor(this Profile profile, string id)
    {
        if (MediaCommands.FromId(id) is { } media) return new Command(Media: media);
        if (id == VolumeButtons.Up) return new Command(Action: KeyAction.VolumeUp);
        if (id == VolumeButtons.Down) return new Command(Action: KeyAction.VolumeDown);
        return profile.AllKeys().FirstOrDefault(k => k.Id == id) is { } key ? new Command(Action: key.Action) : null;
    }

    /// <summary>
    /// 덱에서 편집한 배치를 적용한 프로필. 규격의 <c>edit</c> 확인을 통과하지 못하면 null 이다.
    /// 빠진 키는 지우고, 남은 키는 자리와 크기만 바꾼다.
    /// </summary>
    public static Profile? Applying(this Profile profile, IReadOnlyList<IReadOnlyList<Placement>> edit)
    {
        var known = profile.AllKeys().ToDictionary(k => k.Id);
        var ids = edit.SelectMany(page => page.Select(p => p.Id)).ToList();
        if (edit.Count == 0 || ids.Distinct().Count() != ids.Count || !ids.All(known.ContainsKey)) return null;
        var pages = new List<Page>();
        foreach (var placements in edit)
        {
            for (var i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                if (!p.Inside(profile.Columns, profile.Rows) || placements.Take(i).Any(other => other.Overlaps(p))) return null;
            }
            pages.Add(new Page(placements
                .Select(p => known[p.Id] with { X = p.X, Y = p.Y, W = p.W, H = p.H })
                .InReadingOrder()
                .ToValueList()));
        }
        return profile with { Pages = pages.ToValueList() };
    }
}

/// <summary>덱에 보낸 상태를 기억했다가 바뀐 것만 update 로 만든다.</summary>
public sealed class StatusBoard
{
    private readonly Dictionary<string, Appearance> sent = [];

    /// <summary>새 연결이나 새 layout 뒤에 부른다. 덱은 그때 상태를 모두 버린다.</summary>
    public void Reset() => sent.Clear();

    public List<Update> Updates(Profile profile, Readings readings)
    {
        var updates = new List<Update>();
        foreach (var key in profile.AllKeys().Where(k => k.Action.HasStatus()))
        {
            var now = key.Action.Status(readings);
            var before = sent.GetValueOrDefault(key.Id) ?? new Appearance();
            if (now == before) continue;
            sent[key.Id] = now;
            updates.Add(Changing(key.Id, before, now));
        }
        return updates;
    }

    /// <summary>before 에서 after 로 바꾸는 update. null 이 된 필드는 기본 모양으로 되돌린다.</summary>
    public static Update Changing(string id, Appearance before, Appearance after)
    {
        var set = new Appearance();
        var reset = new List<Field>();
        void Diff<T>(Field field, T? a, T? b, Func<Appearance, Appearance> apply)
        {
            if (EqualityComparer<T?>.Default.Equals(a, b)) return;
            if (b is null) reset.Add(field); else set = apply(set);
        }
        Diff(Field.Icon, before.Icon, after.Icon, s => s with { Icon = after.Icon });
        Diff(Field.Tint, before.Tint, after.Tint, s => s with { Tint = after.Tint });
        Diff(Field.Label, before.Label, after.Label, s => s with { Label = after.Label });
        Diff(Field.Value, before.Value, after.Value, s => s with { Value = after.Value });
        Diff(Field.On, before.On, after.On, s => s with { On = after.On });
        Diff(Field.Level, before.Level, after.Level, s => s with { Level = after.Level });
        return new Update(id, set, reset.ToValueList());
    }
}
