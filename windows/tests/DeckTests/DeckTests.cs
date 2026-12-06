using System.Text.Json;
using System.Text.Json.Nodes;
using TFDeck.Deck;
using Xunit;

namespace TFDeck.Tests;

/// <summary>
/// macos/Tests/DeckTests/DeckTests.swift 와 같은 경우. 앱 경로만 Windows 의 것이다.
/// v1 프로필 옮기기(migrateV1, migrateV1Landscape)는 Windows 에 예전 파일이 없어서 옮기지 않았다.
/// </summary>
public class DeckTests
{
    private const string Safari = @"C:\Program Files\Safari\Safari.exe";

    private static readonly IdleSetting Idle = new(60, new IdleFile(new string('a', 64), IdleKind.Video, 1000));

    private static readonly Profile Sample = new([
        new Page([
            new Key("safari", KeyAction.App(Safari), 0, 0),
            new Key("vol", KeyAction.Volume, 1, 0, W: 2, Label: "소리"),
            new Key("cpu", KeyAction.Cpu, 2, 1),
            new Key("mic", KeyAction.Mic, 0, 1),
            new Key("music", KeyAction.Media, 0, 3, W: 3, H: 2),
        ]),
        new Page([new Key("up", KeyAction.VolumeUp, 0, 0)]),
    ], Theme: "vfd", Idle: Idle);

    private static Profile WithKey(Profile p, int page, int index, Func<Key, Key> change) =>
        p with { Pages = p.Pages.SetItem(page, p.Pages[page] with { Keys = p.Pages[page].Keys.SetItem(index, change(p.Pages[page].Keys[index])) }) };

    [Fact(DisplayName = "프로필을 layout 으로 바꾸면 자리와 크기, 기본 이름과 기본 모양이 들어가고 읽는 순서로 놓인다")]
    public void LayoutFromProfile()
    {
        var layout = Sample.ToLayout(source => source == IconSource.App(Safari) ? "app-hash" : null);
        Assert.Equal("vfd", layout.Theme);
        Assert.True(layout.Rotation == 0 && layout.Columns == 3 && layout.Rows == 5);
        Assert.Equal(Idle, layout.Idle);

        var keys = layout.Pages[0];
        Assert.Equal(new[] { "safari", "vol", "mic", "cpu", "music" }, keys.Select(k => k.Id));
        Assert.Equal(new LayoutKey("safari", 0, 0, 1, 1, false, new Appearance(Icon: "app-hash", Label: "Safari")), keys[0]);
        Assert.Equal(new LayoutKey("vol", 1, 0, 2, 1, false, new Appearance(Tint: true, Label: "소리", Value: "--", On: false, Level: 0)), keys[1]);
        Assert.Equal(false, keys[2].Appearance.On);
        Assert.Equal("--", keys[3].Appearance.Value);
        Assert.Equal(new LayoutKey("music", 0, 3, 3, 2, media: true), keys[4]);
        Assert.Equal("볼륨 크게", layout.Pages[1][0].Appearance.Label);
    }

    [Fact(DisplayName = "그려야 할 아이콘은 키마다 하나이고, 음악 위젯은 아이콘이 없다")]
    public void IconSources()
    {
        Assert.True(Sample.IconSources().SetEquals([
            IconSource.App(Safari),
            IconSource.Of("speaker.wave.2.fill"),
            IconSource.Of("mic.fill"),
            IconSource.Of("cpu"),
            IconSource.Of("speaker.plus.fill"),
        ]));
    }

    [Fact(DisplayName = "누른 id 를 동작으로 바꾼다")]
    public void Commands()
    {
        Assert.Equal(new Command(Action: KeyAction.Volume), Sample.CommandFor("vol"));
        Assert.Equal(new Command(Action: KeyAction.VolumeUp), Sample.CommandFor("up"));
        Assert.Equal(new Command(Media: MediaCommand.Toggle), Sample.CommandFor("media.toggle"));
        Assert.Equal(new Command(Media: MediaCommand.Previous), Sample.CommandFor("media.prev"));
        Assert.Null(Sample.CommandFor("없는 키"));
    }

    [Fact(DisplayName = "덱에서 편집한 배치를 적용한다: 빠진 키는 지우고, 남은 키는 자리와 크기만 바꾼다")]
    public void ApplyEdit()
    {
        var edited = Sample.Applying(new[]
        {
            new[] { new Placement("music", 0, 0, 3, 2), new Placement("safari", 2, 4) },
            new[] { new Placement("up", 0, 0), new Placement("vol", 1, 0, 2, 2) },
            [],
        });
        Assert.NotNull(edited);
        Assert.Equal(
            new[] { new[] { "music", "safari" }, new[] { "up", "vol" }, [] },
            edited.Pages.Select(p => p.Keys.Select(k => k.Id).ToArray()).ToArray());
        Assert.Equal(new Key("vol", KeyAction.Volume, 1, 0, 2, 2, "소리"), edited.Pages[1].Keys[1]);
        Assert.True(edited.Idle == Idle && edited.Theme == "vfd");
    }

    public static TheoryData<string, Placement[][]> BadEdits => new()
    {
        { "쪽이 없다", [] },
        { "모르는 id", [[new Placement("없는 키", 0, 0)]] },
        { "같은 id 가 두 번", [[new Placement("cpu", 0, 0)], [new Placement("cpu", 0, 0)]] },
        { "칸 밖", [[new Placement("cpu", 2, 0, 2)]] },
        { "크기가 0", [[new Placement("cpu", 0, 0, 0)]] },
        { "겹친다", [[new Placement("cpu", 0, 0, 2), new Placement("mic", 1, 0)]] },
    };

    [Theory(DisplayName = "규격의 edit 확인을 통과하지 못하면 적용하지 않는다")]
    [MemberData(nameof(BadEdits))]
    public void RejectEdit(string reason, Placement[][] edit)
    {
        Assert.True(Sample.Applying(edit) is null, reason);
    }

    [Fact(DisplayName = "v2 프로필 파일을 저장하고 그대로 읽는다")]
    public void ProfileFileRoundTrip()
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(Sample, DeckJson.Options);
        Assert.Equal(2, (int)JsonNode.Parse(data)!["version"]!);
        Assert.Equal(Sample, JsonSerializer.Deserialize<Profile>(data, DeckJson.Options));
    }

    [Fact(DisplayName = "대기 화면을 꺼도 설정은 남고, layout 에는 넣지 않는다. 켜짐 값이 없던 파일은 켜진 것으로 읽는다")]
    public void IdleOff()
    {
        var off = Sample with { IdleOn = false };
        Assert.Null(off.ToLayout(_ => null).Idle);
        var read = JsonSerializer.Deserialize<Profile>(JsonSerializer.SerializeToUtf8Bytes(off, DeckJson.Options), DeckJson.Options)!;
        Assert.True(read.Idle == Idle && !read.IdleOn);

        var old = JsonNode.Parse(JsonSerializer.SerializeToUtf8Bytes(Sample, DeckJson.Options))!.AsObject();
        old.Remove("idleOn");
        Assert.True(JsonSerializer.Deserialize<Profile>(old.ToJsonString(), DeckJson.Options)!.IdleOn);
    }

    [Theory(DisplayName = "덱에 보낼 수 있는 프로필만 맞다고 한다")]
    [InlineData("방향")]
    [InlineData("칸 수")]
    [InlineData("쪽이 없다")]
    [InlineData("같은 id")]
    [InlineData("예약된 id")]
    [InlineData("음악 위젯 둘")]
    [InlineData("칸 밖")]
    [InlineData("겹친다")]
    public void InvalidProfile(string reason)
    {
        Assert.True(Sample.IsValid());
        var p = reason switch
        {
            "방향" => Sample with { Rotation = 45 },
            "칸 수" => Sample with { Columns = 0 },
            "쪽이 없다" => Sample with { Pages = [] },
            "같은 id" => WithKey(Sample, 1, 0, k => k with { Id = "cpu" }),
            "예약된 id" => WithKey(Sample, 1, 0, k => k with { Id = "media.next" }),
            "음악 위젯 둘" => WithKey(Sample, 1, 0, k => k with { Action = KeyAction.Media }),
            "칸 밖" => WithKey(Sample, 0, 2, k => k with { X = 3 }),
            // 겹친다: (0,1) 의 마이크가 (2,1) 의 CPU 까지 덮는다
            _ => WithKey(Sample, 0, 3, k => k with { W = 3 }),
        };
        Assert.False(p.IsValid(), reason);
    }

    [Fact(DisplayName = "처음에는 상태 키 전부를, 그다음에는 바뀐 필드만 보낸다")]
    public void StatusChanges()
    {
        var board = new StatusBoard();
        var first = board.Updates(Sample, new Readings(Volume: 0.45, Muted: false, MicOn: true, Cpu: 0.123));
        Assert.Equal(new[]
        {
            new Update("vol", new Appearance(Value: "45%", On: false, Level: 0.45)),
            new Update("cpu", new Appearance(Value: "12%", Level: 0.123)),
            new Update("mic", new Appearance(On: true)),
        }, first);

        Assert.Empty(board.Updates(Sample, new Readings(Volume: 0.45, Muted: false, MicOn: true, Cpu: 0.123)));

        var muted = board.Updates(Sample, new Readings(Volume: 0.45, Muted: true, MicOn: true, Cpu: 0.123));
        Assert.Equal(new[] { new Update("vol", new Appearance(On: true)) }, muted);
    }

    [Fact(DisplayName = "읽을 수 없게 된 값은 기본 모양으로 되돌린다")]
    public void Unreadable()
    {
        var board = new StatusBoard();
        board.Updates(Sample, new Readings(Volume: 0.5, Cpu: 0.2));
        var lost = board.Updates(Sample, new Readings(Volume: 0.5, Cpu: null));
        Assert.Equal(new[] { new Update("cpu", new Appearance(), [Field.Value, Field.Level]) }, lost);
    }

    [Fact(DisplayName = "다시 연결하면 처음부터 다시 보낸다")]
    public void ResetAfterReconnect()
    {
        var board = new StatusBoard();
        var readings = new Readings(Volume: 0.5, MicOn: false, Cpu: 0.2);
        var first = board.Updates(Sample, readings);
        board.Reset();
        Assert.Equal(first, board.Updates(Sample, readings));
    }

    [Fact(DisplayName = "직접 입력한 덱 주소는 포트를 빼면 47800 이고, 주소 모양이 아니면 받지 않는다")]
    public void TypedAddress()
    {
        Assert.Equal<(string, int)?>(("192.168.0.23", 47800), ConnectionSettings.Parse("192.168.0.23"));
        Assert.Equal<(string, int)?>(("127.0.0.1", 47801), ConnectionSettings.Parse(" 127.0.0.1:47801 "));
        Assert.Equal<(string, int)?>(("tfdeck.local", 47800), ConnectionSettings.Parse("tfdeck.local"));
        Assert.Equal<(string, int)?>(("fe80::1", 47800), ConnectionSettings.Parse("fe80::1"));
        Assert.Null(ConnectionSettings.Parse(""));
        Assert.Null(ConnectionSettings.Parse("192.168.0.23:"));
        Assert.Null(ConnectionSettings.Parse("192.168.0.23:99999"));
        Assert.Null(ConnectionSettings.Parse("192.168 0.23"));
    }
}
