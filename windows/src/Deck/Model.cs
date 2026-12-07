using System.Text.Json;
using System.Text.Json.Serialization;

namespace TFDeck.Deck;

/// <summary>사용자가 편집하는 덱 설정. 에이전트가 저장하고 덱에 보낸다.</summary>
/// <param name="Theme">덱이 알려 준 테마 id. null 이면 덱의 기본 테마다.</param>
/// <param name="Rotation">0, 90, 180, 270</param>
/// <param name="Columns">지금 방향에서 보이는 칸 수</param>
/// <param name="Idle">대기 화면 설정. null 이면 정한 적이 없다.</param>
/// <param name="IdleOn">대기 화면을 쓰는지. 꺼도 Idle 은 남겨 두어 다시 켜면 같은 파일이 뜬다.</param>
public sealed record Profile(
    ValueList<Page> Pages,
    string? Theme = null,
    int Rotation = 0,
    int Columns = 3,
    int Rows = 5,
    IdleSetting? Idle = null,
    bool IdleOn = true)
{
    /// <summary>profile.json 의 형식 번호. 키에 자리와 크기가 있는 형식(규격 v2)이 2 다.</summary>
    public int Version => 2;
}

/// <summary>한 쪽의 키. 칸 안에 있고 서로 겹치지 않는다. 키가 없는 칸이 빈칸이다.</summary>
public sealed record Page(ValueList<Key> Keys);

/// <param name="Id">덱이 누름을 알릴 때 쓰는 id. <c>media.</c> 로 시작하면 안 된다.</param>
/// <param name="Label">null 이면 동작에 맞는 기본 이름을 쓴다.</param>
/// <param name="Buttons">음악 위젯의 재생 버튼 크기. null 이면 크게다.</param>
public sealed record Key(string Id, KeyAction Action, int X, int Y, int W = 1, int H = 1, string? Label = null, MediaButtons? Buttons = null) : IPlaced
{
    IPlaced IPlaced.At(int x, int y, int w, int h) => this with { X = x, Y = y, W = w, H = h };
}

/// <summary>음악 위젯의 재생 버튼 크기 (규격의 <c>buttons</c>). JSON 으로는 <c>"large"</c>, <c>"medium"</c>, <c>"small"</c> 이다.</summary>
public enum MediaButtons { Large, Medium, Small }

public enum ActionKind
{
    /// <summary>앱 실행. Path 는 셸로 여는 대상(<c>shell:AppsFolder\…</c>, exe·lnk 경로)이다.</summary>
    App,
    /// <summary>
    /// 볼륨 위젯 (규격의 '볼륨 위젯'). 소리 크기를 보여 주고, 음소거·−·+ 단추와 조절 창의 막대로 바꾼다.
    /// 위젯 id 로 누르면 음소거를 전환한다.
    /// </summary>
    Volume,
    /// <summary>
    /// 예전 볼륨 작게·크게 키. 새로 놓지는 않지만 이미 놓인 키는 그대로 쓴다.
    /// 볼륨 위젯의 −·+ 단추(<see cref="VolumeButtons"/>)도 이 동작이다.
    /// </summary>
    VolumeUp,
    VolumeDown,
    /// <summary>마이크가 켜져 있는지 보여 주고, 누르면 입력 음소거를 전환한다.</summary>
    Mic,
    /// <summary>음악 위젯. 곡 정보와 재생 버튼을 덱이 그린다. 프로필에 하나까지다.</summary>
    Media,
    /// <summary>시스템 위젯. 이 PC 의 상태를 덱이 작은 칸으로 나눠 그린다. 프로필에 하나까지다.</summary>
    System,
}

/// <summary>키를 누르면 하는 일. JSON 으로는 <c>{"app":{"path":"…"}}</c>, <c>{"volume":{}}</c> 처럼 쓴다 (Mac 의 profile.json 과 같은 모양).</summary>
[JsonConverter(typeof(KeyActionConverter))]
public sealed record KeyAction(ActionKind Kind, string? Path = null)
{
    public static KeyAction App(string path) => new(ActionKind.App, path);
    public static readonly KeyAction Volume = new(ActionKind.Volume);
    public static readonly KeyAction VolumeUp = new(ActionKind.VolumeUp);
    public static readonly KeyAction VolumeDown = new(ActionKind.VolumeDown);
    public static readonly KeyAction Mic = new(ActionKind.Mic);
    public static readonly KeyAction Media = new(ActionKind.Media);
    public static readonly KeyAction System = new(ActionKind.System);
}

/// <summary>대기 화면 설정</summary>
/// <param name="AfterS">덱을 마지막으로 만진 뒤 대기 화면을 띄울 때까지의 초. 10 이상이다.</param>
/// <param name="File">null 이면 검은 화면이다.</param>
public sealed record IdleSetting(int AfterS, IdleFile? File);

/// <summary>덱에 맞게 바꿔 저장해 둔 대기 화면 파일</summary>
/// <param name="Hash">파일 바이트의 SHA-256 (16진수 소문자)</param>
public sealed record IdleFile(string Hash, IdleKind Kind, int Size);

/// <summary>규격의 <c>idle.file.kind</c></summary>
[JsonConverter(typeof(JsonStringEnumConverter<IdleKind>))]
public enum IdleKind
{
    /// <summary>JPEG</summary>
    [JsonStringEnumMemberName("image")] Image,
    /// <summary>소리 없는 H.264 MP4</summary>
    [JsonStringEnumMemberName("video")] Video,
}

/// <summary>덱의 음악 위젯 버튼. 규격의 예약된 id 다.</summary>
public enum MediaCommand { Previous, Toggle, Next }

public static class MediaCommands
{
    public static string Id(this MediaCommand command) => command switch
    {
        MediaCommand.Previous => "media.prev",
        MediaCommand.Toggle => "media.toggle",
        _ => "media.next",
    };

    public static MediaCommand? FromId(string id) => id switch
    {
        "media.prev" => MediaCommand.Previous,
        "media.toggle" => MediaCommand.Toggle,
        "media.next" => MediaCommand.Next,
        _ => null,
    };
}

/// <summary>볼륨 위젯의 −·+ 단추. 규격의 예약된 id 다.</summary>
public static class VolumeButtons
{
    public const string Down = "volume.down";
    public const string Up = "volume.up";
}

/// <summary>누름이 뜻하는 것. 둘 중 하나만 있다.</summary>
public sealed record Command(KeyAction? Action = null, MediaCommand? Media = null);

/// <summary>키 아이콘의 출처. 그림으로 만드는 일은 system 레이어가 한다. 둘 중 하나만 있다.</summary>
/// <param name="Symbol">기호 이름 (Mac 의 SF Symbols 이름을 그대로 쓴다. Windows 에서는 <see cref="Symbols"/> 가 글자로 바꾼다)</param>
public sealed record IconSource(string? AppPath = null, string? Symbol = null)
{
    public static IconSource App(string path) => new(AppPath: path);
    public static IconSource Of(string symbol) => new(Symbol: symbol);
}

/// <summary>덱에 보내는 키 모양. null 인 필드는 보내지 않는다.</summary>
/// <param name="Icon">아이콘 이미지의 SHA-256</param>
public sealed record Appearance(
    string? Icon = null,
    bool? Tint = null,
    string? Label = null,
    string? Value = null,
    bool? On = null,
    double? Level = null);

/// <summary>모양의 필드. 규격의 이름은 소문자다.</summary>
public enum Field { Icon, Tint, Label, Value, On, Level }

/// <summary>규격의 layout 에서 hash 를 뺀 것. hash 는 보낼 때 session 이 만든다.</summary>
/// <param name="Pages">쪽마다 읽는 순서의 키</param>
public sealed record Layout(int Rotation, int Columns, int Rows, string? Theme, ValueList<ValueList<LayoutKey>> Pages, IdleSetting? Idle = null);

/// <param name="Media">음악 위젯이면 true. 모양 값을 넣지 않는다.</param>
/// <param name="System">시스템 위젯이면 true. 모양 값을 넣지 않는다.</param>
/// <param name="Buttons">음악 위젯의 재생 버튼 크기. null 이면 크게다.</param>
/// <param name="Volume">볼륨 위젯이면 true. 모양 값은 보통 키처럼 넣는다.</param>
public sealed record LayoutKey(string Id, int X, int Y, int W, int H, bool Media, Appearance Appearance, bool System = false, MediaButtons? Buttons = null, bool Volume = false)
{
    public LayoutKey(string id, int x, int y, int w = 1, int h = 1, bool media = false, bool system = false, MediaButtons? buttons = null)
        : this(id, x, y, w, h, media, new Appearance(), system, buttons) { }
}

/// <summary>덱에서 편집한 키 하나의 자리와 크기 (규격의 <c>edit</c>)</summary>
public sealed record Placement(string Id, int X, int Y, int W = 1, int H = 1) : IPlaced
{
    IPlaced IPlaced.At(int x, int y, int w, int h) => this with { X = x, Y = y, W = w, H = h };
}

/// <summary>키 모양의 일부를 바꾼다. Set 의 null 이 아닌 필드는 바꾸고, Reset 의 필드는 기본 모양으로 되돌린다.</summary>
/// <param name="Reset">필드 순서대로 둔다</param>
public sealed record Update(string Id, Appearance Set, ValueList<Field> Reset)
{
    public Update(string id, Appearance set) : this(id, set, ValueList<Field>.Empty) { }
}

/// <summary>덱의 음악 위젯에 보이는 것</summary>
/// <param name="Art">앨범 아트 이미지의 SHA-256</param>
public sealed record MediaInfo(
    bool Playing,
    string? App = null,
    string? Title = null,
    string? Artist = null,
    string? Art = null,
    int? PositionMs = null,
    int? DurationMs = null);

/// <summary>이 컴퓨터에서 읽은 값. null 은 읽을 수 없다는 뜻이다.</summary>
/// <param name="Volume">0…1</param>
/// <param name="MicOn">입력 장치가 없으면 null</param>
/// <param name="Stats">시스템 위젯의 칸. 프로필에 시스템 위젯이 없거나 아직 읽지 않았으면 null 이다.</param>
public sealed record Readings(
    double? Volume = null,
    bool Muted = false,
    bool? MicOn = null,
    ValueList<Stat>? Stats = null);

internal sealed class KeyActionConverter : JsonConverter<KeyAction>
{
    private static readonly Dictionary<string, ActionKind> Kinds = new()
    {
        ["app"] = ActionKind.App,
        ["volume"] = ActionKind.Volume,
        ["volumeUp"] = ActionKind.VolumeUp,
        ["volumeDown"] = ActionKind.VolumeDown,
        ["mic"] = ActionKind.Mic,
        ["media"] = ActionKind.Media,
        ["system"] = ActionKind.System,
    };

    public static string Name(ActionKind kind) => Kinds.First(pair => pair.Value == kind).Key;

    public override KeyAction Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("action 은 객체다");
        foreach (var property in root.EnumerateObject())
        {
            // 예전의 CPU·메모리 키는 시스템 위젯으로 읽는다. 여럿이면 Profiles.MergingSystem 이 하나로 합친다.
            if (property.Name is "cpu" or "memory") return KeyAction.System;
            if (!Kinds.TryGetValue(property.Name, out var kind)) throw new JsonException($"모르는 action: {property.Name}");
            if (kind != ActionKind.App) return new KeyAction(kind);
            var path = property.Value.TryGetProperty("path", out var p) ? p.GetString() : null;
            return KeyAction.App(path ?? throw new JsonException("app 에 path 가 없다"));
        }
        throw new JsonException("action 이 비어 있다");
    }

    public override void Write(Utf8JsonWriter writer, KeyAction value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WritePropertyName(Name(value.Kind));
        writer.WriteStartObject();
        if (value.Kind == ActionKind.App) writer.WriteString("path", value.Path);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
