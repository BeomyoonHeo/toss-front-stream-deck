using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using TFDeck.Deck;
using TFDeck.Session;
using TFDeck.Transport;
using Xunit;

namespace TFDeck.Tests;

/// <summary>
/// 저장소의 <c>protocol/fixtures</c>. 세 구현이 같은 파일로 시험한다.
/// </summary>
internal static class Fixture
{
    public static readonly string Root = FindRoot();

    public static byte[] Data(string name) => File.ReadAllBytes(Path.Combine(Root, name));
    public static JsonObject Object(string name) => JsonNode.Parse(Data(name))!.AsObject();
    public static string String(string name, string field) => (string)Object(name)[field]!;
    public static byte[] Bytes(string name, string field) => Convert.FromBase64String(String(name, field));

    /// <summary>시험이 도는 폴더에서 위로 올라가며 찾는다</summary>
    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var root = Path.Combine(folder.FullName, "protocol", "fixtures");
            if (Directory.Exists(root)) return root;
        }
        throw new DirectoryNotFoundException("protocol/fixtures 를 찾지 못했다");
    }
}

/// <summary>JSON 을 내용으로 비교한다 (Swift 시험의 NSDictionary == 처럼). 수는 값으로 본다.</summary>
internal static class JsonAssert
{
    public static JsonObject Parse(byte[] data) => JsonNode.Parse(data)!.AsObject();

    public static void Equal(JsonNode? expected, JsonNode? actual) =>
        Assert.True(Same(JsonSerializer.SerializeToElement(expected), JsonSerializer.SerializeToElement(actual)),
            $"expected: {expected?.ToJsonString()}\nactual:   {actual?.ToJsonString()}");

    private static bool Same(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind) return false;
        switch (a.ValueKind)
        {
            case JsonValueKind.Object:
                var left = a.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                var right = b.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                return left.Count == right.Count && left.All(p => right.TryGetValue(p.Key, out var v) && Same(p.Value, v));
            case JsonValueKind.Array:
                return a.GetArrayLength() == b.GetArrayLength() && a.EnumerateArray().Zip(b.EnumerateArray()).All(p => Same(p.First, p.Second));
            case JsonValueKind.Number:
                return a.GetDouble() == b.GetDouble();
            case JsonValueKind.String:
                return a.GetString() == b.GetString();
            default:
                return true;
        }
    }
}

/// <summary>Swift 시험의 스위트 시간 한도 대신 기다림마다 한도를 둔다. 멈추지 않고 실패하게 한다.</summary>
internal static class Waiting
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    public static Task<T> Soon<T>(this Task<T> task) => task.WaitAsync(Limit);
    public static Task Soon(this Task task) => task.WaitAsync(Limit);
    public static Task<T> Soon<T>(this ValueTask<T> task) => task.AsTask().WaitAsync(Limit);

    public static byte[] Concat(byte[] a, byte[] b) => [.. a, .. b];
}

internal static class Examples
{
    /// <summary>handler/layout.json 과 같은 layout</summary>
    public static readonly Layout ExampleLayout = MakeLayout();

    /// <summary>handler/layout.json 의 대기 화면 파일. handler/chunk.json 과 handler/chunk_rest.json 의 data 를 이은 것이다.</summary>
    public static readonly byte[] ExampleIdleFile =
        Waiting.Concat(Fixture.Bytes("handler/chunk.json", "data"), Fixture.Bytes("handler/chunk_rest.json", "data"));

    /// <summary>handler/update.json, handler/media.json 과 같은 값</summary>
    public static readonly Update ExampleUpdate = new("volume", new Appearance(Value: "45%", On: false, Level: 0.45));

    public static readonly MediaInfo ExampleMedia = new(
        Playing: true, App: "Spotify", Title: "곡 제목", Artist: "아티스트",
        Art: (string?)Fixture.Object("handler/media.json")["session"]!["art"], PositionMs: 63000, DurationMs: 215000);

    /// <summary>handler/app_update.json 의 덱 앱. 내용은 이 문자열의 바이트다.</summary>
    public static readonly byte[] ExampleAppFile = System.Text.Encoding.UTF8.GetBytes("TF Deck 덱 앱 예제");

    public static readonly DeckApp ExampleApp = new("4.1.0", Fixture.String("handler/app_update.json", "hash"), ExampleAppFile.Length);

    /// <summary>handler/pair.json 의 키. 예제의 auth 값이 이 키로 계산돼 있다.</summary>
    public static readonly byte[] ExampleKey = Fixture.Bytes("handler/pair.json", "key");

    private static Layout MakeLayout()
    {
        var layout = Fixture.Object("handler/layout.json");
        var keys = layout["pages"]![0]!["keys"]!.AsArray();
        string? Icon(int i) => (string?)keys[i]!["icon"];
        var file = layout["idle"]!["file"]!;
        return new Layout(0, 3, 5, "vfd", [
            [
                new LayoutKey("browser", 0, 0, 1, 1, false, new Appearance(Icon: Icon(0), Label: "브라우저")),
                new LayoutKey("volume", 1, 0, 2, 1, false, new Appearance(Icon: Icon(1), Tint: true, Label: "볼륨", Value: "--", Level: 0)),
                new LayoutKey("mute", 0, 1, 1, 1, false, new Appearance(Label: "음소거", On: false)),
                new LayoutKey("cpu", 1, 1, 1, 1, false, new Appearance(Label: "CPU")),
                new LayoutKey("music", 0, 3, 3, 2, media: true, buttons: MediaButtons.Small),
            ],
            [new LayoutKey("memory", 0, 0, 1, 1, false, new Appearance(Label: "메모리"))],
        ], new IdleSetting(300, new IdleFile((string)file["hash"]!, IdleKind.Image, (int)file["size"]!)));
    }
}

/// <summary>루프백에서 handler 의 접속을 받는 가짜 덱. 규격의 덱 쪽을 시험이 한 줄씩 말한다.</summary>
internal sealed class FakeDeck : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);

    public FakeDeck()
    {
        listener.Start();
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public DeckConnection Connection { get; private set; } = null!;

    /// <summary>이 덱에 접속한 handler 쪽 연결. 끝날 때 같이 닫는다.</summary>
    public DeckConnection? Client { get; set; }

    public async Task AcceptAsync()
    {
        var socket = await listener.AcceptSocketAsync().Soon();
        Connection = new DeckConnection(socket);
        await Connection.OpenAsync();
    }

    /// <summary>auth 를 주고받은 뒤처럼 암호화를 켠다. key 는 페어링 키다.</summary>
    public void Encrypt(byte[]? key = null)
    {
        var (handler, app) = PairingMath.FrameKeys(
            key ?? Examples.ExampleKey, Fixture.Bytes("handler/hello.json", "nonce"), Fixture.Bytes("app/hello.json", "nonce"));
        Connection.StartEncrypting(app, handler);
    }

    public Task Send(string fixture) => Connection.SendAsync(Fixture.Data(fixture));
    public Task Send(JsonObject json) => Connection.SendAsync(JsonSerializer.SerializeToUtf8Bytes(json));
    public async Task<JsonObject> Receive() => JsonAssert.Parse(await Connection.ReceiveAsync().Soon());

    /// <summary>다음 메시지가 예제 파일과 같은지 본다.</summary>
    public async Task Expect(string fixture) => JsonAssert.Equal(Fixture.Object(fixture), await Receive());

    public void Dispose()
    {
        Connection?.Close();
        Client?.Close();
        listener.Stop();
    }
}

internal static class Sessions
{
    /// <summary>예제의 nonce 와 비밀 키를 쓰는 세션과, 그 세션이 접속한 가짜 덱</summary>
    public static async Task<(DeckSession Session, FakeDeck Deck)> Connect(Timing? timing = null)
    {
        var deck = new FakeDeck();
        var client = new DeckConnection(new DeckEndpoint("127.0.0.1", deck.Port, false));
        deck.Client = client;
        await client.OpenAsync();
        await deck.AcceptAsync();
        var hello = Fixture.Object("handler/hello.json");
        var session = new DeckSession(
            client,
            new HostIdentity((string)hello["host_id"]!, (string)hello["host_name"]!),
            timing ?? new Timing(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)),
            () => Fixture.Bytes("handler/hello.json", "nonce"),
            () => (PrivateKey(Fixture.Bytes("pairing.json", "handler_private_key")), Fixture.Bytes("handler/pair_reveal.json", "nonce")));
        return (session, deck);
    }

    /// <summary>P-256 비밀 키 (32바이트)</summary>
    public static ECDiffieHellman PrivateKey(byte[] raw) =>
        ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = raw });
}
