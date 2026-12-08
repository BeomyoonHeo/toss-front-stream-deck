using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.Channels;
using TFDeck.Deck;
using TFDeck.Transport;

namespace TFDeck.Session;

/// <summary>이 PC. host_id 는 처음 실행할 때 만들어 저장한다.</summary>
public sealed record HostIdentity(string Id, string Name);

public enum SessionError
{
    /// <summary>규격에 맞지 않는 메시지가 왔다. Detail 이 무엇이 틀렸는지 적는다.</summary>
    BadMessage,
    /// <summary>덱의 protocol 이 다르다. Version 이 덱의 값이다.</summary>
    UnsupportedProtocol,
    /// <summary>덱이 error 를 보내고 끊었다. Code 와 Detail 이 덱이 보낸 code 와 message 다.</summary>
    Refused,
    /// <summary>덱의 auth 값이 틀렸다. 페어링한 덱이 아니다.</summary>
    AuthFailed,
    /// <summary>덱에서 페어링을 거절했거나 덱이 기다리다 그만뒀다</summary>
    PairingRejected,
    /// <summary>PC 에서 사람이 코드가 다르다고 했다</summary>
    PairingCancelled,
    /// <summary>정해진 시간 동안 아무것도 받지 못했다</summary>
    Silent,
}

public sealed class SessionException(SessionError error, string? detail = null, string? code = null, int? version = null)
    : Exception(detail is null ? Describe(error) : $"{Describe(error)}: {detail}")
{
    public SessionError Error { get; } = error;
    /// <summary>Refused 일 때 덱이 보낸 code</summary>
    public string? Code { get; } = code;
    /// <summary>UnsupportedProtocol 일 때 덱의 protocol</summary>
    public int? Version { get; } = version;
    /// <summary>BadMessage 의 설명, Refused 일 때 덱이 보낸 message</summary>
    public string? Detail { get; } = detail;

    internal static SessionException BadMessage(string detail) => new(SessionError.BadMessage, detail);
    internal static SessionException Refused(string code, string message) => new(SessionError.Refused, message, code: code);

    private static string Describe(SessionError error) => error switch
    {
        SessionError.BadMessage => "규격에 맞지 않는 메시지",
        SessionError.UnsupportedProtocol => "덱의 protocol 이 다르다",
        SessionError.Refused => "덱이 거절했다",
        SessionError.AuthFailed => "덱의 auth 값이 틀렸다",
        SessionError.PairingRejected => "덱에서 페어링을 거절했거나 덱이 기다리다 그만뒀다",
        SessionError.PairingCancelled => "PC 에서 코드가 다르다고 했다",
        _ => "정해진 시간 동안 덱에서 아무것도 받지 못했다",
    };
}

/// <summary>hello 를 주고받은 결과</summary>
public sealed class Greeting
{
    internal Greeting(DeviceHello device, byte[] nonce)
    {
        Device = device;
        Nonce = nonce;
    }

    public DeviceHello Device { get; }

    /// <summary>이쪽 nonce</summary>
    internal byte[] Nonce { get; }

    /// <summary>덱의 통신 규격이 이쪽과 다르다. 이 연결로는 덱 앱만 올릴 수 있다.</summary>
    public bool OtherProtocol => Device.ProtocolVersion != Protocol.Version;
}

/// <summary>연결된 동안 덱에 보낼 것</summary>
public abstract record Outbound
{
    /// <summary>PC 에서 바꾼 배치. 새 layout 다음에 상태를 보낸다.</summary>
    public sealed record ContentOut(Content Content) : Outbound;

    /// <summary>키 하나의 모양</summary>
    public sealed record UpdateOut(Update Update) : Outbound;

    /// <summary>음악 재생 상태. null 이면 재생 중인 것이 없다. 새 앨범 그림이면 그림을 먼저 보낸다.</summary>
    public sealed record MediaOut(MediaInfo? Media) : Outbound;

    /// <summary>시스템 위젯의 칸 전부. 바뀔 때만, 1초에 한 번을 넘지 않게 보낸다.</summary>
    public sealed record StatsOut(IReadOnlyList<Stat> Items) : Outbound;

    /// <summary>덱의 <c>edit</c> 에 대한 답. 받아들였으면 새 내용이고, 확인을 통과하지 못했으면 null 이다.</summary>
    public sealed record Edited(Content? Content) : Outbound;

    public sealed record MirrorOut(MirrorMessage Message) : Outbound;

    /// <summary>PC 화면이 켜졌는지. 화면이 꺼지거나 켜질 때, 잠들거나 꺼지기 직전에 보낸다.</summary>
    public sealed record PowerOut(bool ScreenOn) : Outbound;

    /// <summary>덱 앱을 보내 설치하게 한다. 덱이 조각을 달라고 하면 <see cref="Handlers.AppChunk"/> 로 꺼내 보낸다.</summary>
    public sealed record AppUpdateOut(DeckApp App) : Outbound;
}

/// <summary>
/// 덱이 요청하거나 알려 오는 것을 처리한다. 받는 순서대로 바로 불리므로, 오래 걸리는 일은 부른 쪽이 따로 돌린다.
/// 불리는 스레드는 정해져 있지 않다.
/// </summary>
public sealed class Handlers
{
    /// <summary>해시의 이미지. 없으면 null</summary>
    public Func<string, byte[]?> Asset { get; set; } = _ => null;

    /// <summary>대기 화면 파일(hash)의 offset 부터 length 바이트. 지금 layout 의 파일일 때만 불린다.</summary>
    public Func<string, int, int, byte[]?> Chunk { get; set; } = (_, _, _) => null;

    public Action<string> Pressed { get; set; } = _ => { };

    /// <summary>덱이 편집 모드에 들어가거나 나왔다</summary>
    public Action<bool> Editing { get; set; } = _ => { };

    /// <summary>덱에서 편집한 배치. <c>base</c> 는 이미 확인했다. 답은 outbound 의 <see cref="Outbound.Edited"/> 로 한다.</summary>
    public Action<IReadOnlyList<IReadOnlyList<Placement>>> Edited { get; set; } = _ => { };

    /// <summary>덱 메뉴에서 방향(layout 의 rotation)을 골랐다. 바꿨으면 outbound 의 <see cref="Outbound.ContentOut"/> 로 새 배치를 보낸다.</summary>
    public Action<int> Rotate { get; set; } = _ => { };

    /// <summary>볼륨 위젯 조절 창의 막대로 정한 소리 크기 (0~1). 끄는 동안 여러 번 온다.</summary>
    public Action<double> Volume { get; set; } = _ => { };

    /// <summary>ping 을 보내고 pong 을 받기까지 걸린 시간</summary>
    public Action<TimeSpan> Pong { get; set; } = _ => { };

    /// <summary>미러링 요청. 답은 outbound 의 <see cref="Outbound.MirrorOut"/> 로 한다.</summary>
    public Action<MirrorRequest> Mirror { get; set; } = _ => { };

    /// <summary>보낸 덱 앱의 offset 부터 length 바이트. 마지막으로 보낸 <see cref="Outbound.AppUpdateOut"/> 의 파일일 때만 불린다.</summary>
    public Func<int, int, byte[]?> AppChunk { get; set; } = (_, _) => null;

    /// <summary>덱 앱 업데이트에서 덱이 알려 온 것</summary>
    public Action<UpdateProgress> Updating { get; set; } = _ => { };
}

/// <summary>연결 직후 덱에 보내는 전부. 덱은 끊길 때 상태를 버리므로 매번 다시 보낸다.</summary>
/// <param name="Updates">상태가 있는 키의 지금 모양</param>
/// <param name="Stats">시스템 위젯의 칸. 비어 있으면 보내지 않는다.</param>
/// <param name="ScreenOn">PC 화면이 켜졌는지. 연결 직후에만 보낸다. layout 을 다시 보낼 때는 쓰지 않는다.</param>
public sealed record Content(Layout Layout, IReadOnlyList<Update> Updates, MediaInfo? Media, IReadOnlyList<Stat>? Stats = null, bool ScreenOn = true);

/// <param name="Silence">이 시간 동안 아무것도 받지 못하면 끊긴 것으로 본다</param>
public sealed record Timing(TimeSpan Ping, TimeSpan Silence)
{
    public static Timing Default { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15));
}

/// <summary>
/// 덱과의 연결 하나. 규격의 접속 순서를 지킨다.
/// 순서: <see cref="GreetAsync"/> 다음에 <see cref="AuthenticateAsync"/>(페어링된 덱) 또는 <see cref="PairAsync"/>(처음),
/// 그다음 <see cref="RunAsync"/>. 실패하면 던지기만 한다. 연결을 닫는 일은 부른 쪽이 한다.
/// 메서드는 돌아오거나 던지기 전에 자기가 시작한 일을 모두 끝낸다.
/// </summary>
public sealed class DeckSession
{
    /// <summary><c>chunk</c> 하나에 담는 최대 바이트 (규격)</summary>
    internal const int MaxChunk = 512 * 1024;

    private readonly IFrameConnection connection;
    private readonly HostIdentity host;
    private readonly Timing timing;
    private readonly Func<byte[]> newNonce;
    private readonly Func<(ECDiffieHellman Key, byte[] Nonce)> newPairing;

    public DeckSession(IFrameConnection connection, HostIdentity host, Timing? timing = null)
        : this(connection, host, timing ?? Timing.Default,
            () => RandomNumberGenerator.GetBytes(16),
            () => (ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256), RandomNumberGenerator.GetBytes(16)))
    {
    }

    internal DeckSession(
        IFrameConnection connection, HostIdentity host, Timing timing,
        Func<byte[]> newNonce, Func<(ECDiffieHellman Key, byte[] Nonce)> newPairing)
    {
        this.connection = connection;
        this.host = host;
        this.timing = timing;
        this.newNonce = newNonce;
        this.newPairing = newPairing;
    }

    /// <summary>
    /// otherProtocol 이 false 면 통신 규격이 다른 덱을 바로 거절한다.
    /// true 면 그런 덱도 돌려준다. 부른 쪽이 덱 앱을 올릴지 정해 <see cref="AuthenticateAsync"/> 하거나 <see cref="RefuseAsync"/> 한다.
    /// </summary>
    public async Task<Greeting> GreetAsync(CancellationToken cancel = default, bool otherProtocol = false)
    {
        var nonce = newNonce();
        await SendAsync(new Outgoing.Hello(host.Id, host.Name, nonce), cancel).ConfigureAwait(false);
        var message = await NextAsync(cancel).ConfigureAwait(false);
        if (message is not Incoming.Hello { Device: var device }) throw await UnexpectedAsync(message, "hello").ConfigureAwait(false);
        var greeting = new Greeting(device, nonce);
        if (greeting.OtherProtocol && !otherProtocol) throw await RefuseAsync(greeting).ConfigureAwait(false);
        return greeting;
    }

    /// <summary>통신 규격이 다른 덱에 unsupported_protocol 을 보낸다. 던질 오류를 돌려준다.</summary>
    public Task<SessionException> RefuseAsync(Greeting greeting) => FailAsync(
        "unsupported_protocol", $"이 handler 는 protocol {Protocol.Version} 만 안다",
        new SessionException(SessionError.UnsupportedProtocol, $"덱은 protocol {greeting.Device.ProtocolVersion}", version: greeting.Device.ProtocolVersion));

    /// <summary>페어링해 둔 키로 서로를 확인한다. 이 뒤로 오가는 프레임은 암호화한다.</summary>
    public async Task AuthenticateAsync(Greeting greeting, byte[] key, CancellationToken cancel = default)
    {
        await SendAsync(new Outgoing.Auth(PairingMath.Mac(key, "handler", greeting.Device.Nonce, greeting.Nonce)), cancel).ConfigureAwait(false);
        while (true)
        {
            var message = await NextAsync(cancel).ConfigureAwait(false);
            switch (message)
            {
                // 코드 페어링 중에 보낸 ping 의 답이 늦게 올 수 있다
                case Incoming.Pong:
                    continue;
                case Incoming.Auth { Mac: var mac }:
                    var expected = PairingMath.Mac(key, "app", greeting.Nonce, greeting.Device.Nonce);
                    if (!CryptographicOperations.FixedTimeEquals(mac, expected))
                    {
                        throw await FailAsync("auth_failed", "페어링한 덱이 아니다", new SessionException(SessionError.AuthFailed)).ConfigureAwait(false);
                    }
                    var (handler, app) = PairingMath.FrameKeys(key, greeting.Nonce, greeting.Device.Nonce);
                    connection.StartEncrypting(handler, app);
                    return;
                default:
                    throw await UnexpectedAsync(message, "auth").ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 코드 페어링. 양쪽이 승인하면 새 키로 auth 까지 하고 그 키를 돌려준다. 부른 쪽이 덱 id 와 함께 저장한다.
    /// <para>
    /// confirm 은 코드를 PC 화면에 보여 주고 사람의 답을 돌려준다.
    /// 덱에서 먼저 거절하면 토큰이 취소되므로, 취소되면 화면을 닫고 바로 돌아와야 한다.
    /// 답을 기다리는 동안에도 ping 을 보내고 덱의 답을 받는다.
    /// </para>
    /// </summary>
    public async Task<byte[]> PairAsync(Greeting greeting, Func<string, CancellationToken, Task<bool>> confirm, CancellationToken cancel = default)
    {
        var (mine, nonce) = newPairing();
        string code;
        byte[] key;
        using (mine)
        {
            var myPublic = PairingMath.PublicKey(mine);
            await SendAsync(new Outgoing.PairBegin(PairingMath.Commitment(myPublic, nonce)), cancel).ConfigureAwait(false);

            var message = await NextAsync(cancel).ConfigureAwait(false);
            if (message is not Incoming.PairPublic { PublicKey: var theirPublic })
            {
                throw await UnexpectedAsync(message, "pair_public").ConfigureAwait(false);
            }
            if (PairingMath.SharedSecret(mine, theirPublic) is not { } shared)
            {
                throw await FailAsync("pair_failed", "공개 키가 잘못됐다", SessionException.BadMessage("pair_public 의 공개 키가 잘못됐다")).ConfigureAwait(false);
            }
            await SendAsync(new Outgoing.PairReveal(myPublic, nonce), cancel).ConfigureAwait(false);

            code = PairingMath.Code(myPublic, theirPublic, nonce);
            key = PairingMath.Key(shared, nonce, myPublic, theirPublic);
        }

        await AgreeAsync(code, confirm, cancel).ConfigureAwait(false);
        await AuthenticateAsync(greeting, key, cancel).ConfigureAwait(false);
        return key;
    }

    /// <summary>연결된 동안 주고받는다. outbound 가 끝나면 돌아오고, 끊기면 던진다.</summary>
    public async Task RunAsync(
        Greeting greeting,
        bool forceLayout,
        Content content,
        ChannelReader<Outbound> outbound,
        Handlers handlers,
        CancellationToken cancel = default)
    {
        // 아래 셋은 gate 안에서 만진다
        var gate = new Lock();
        // 덱이 지금 가진 layout. 보내는 쪽(outbound)이 바꾸고 받는 쪽이 읽는다.
        var current = content.Layout;
        // 답을 기다리는 ping 을 보낸 때
        long? pinged = null;
        // 이 연결에서 마지막으로 먼저 보낸 앨범 그림. 보내는 쪽만 쓴다.
        string? sentArt = null;
        // 마지막으로 보낸 덱 앱
        DeckApp? offered = null;
        // 통신 규격이 다른 덱과는 덱 앱을 올리는 메시지만 주고받는다. content 는 보내지 않고, 다른 메시지는 무시한다.
        var updateOnly = greeting.OtherProtocol;

        async Task SendLayout(Layout layout, CancellationToken token)
        {
            lock (gate) current = layout;
            await SendAsync(new Outgoing.LayoutMessage(layout, Codec.Hash(layout)), token).ConfigureAwait(false);
        }

        // 앨범 그림은 곡 정보보다 먼저 보낸다. 덱이 곡 정보를 받은 뒤에 달라고 하면 그사이 그림 자리가 빈다.
        async Task SendMedia(MediaInfo? media, CancellationToken token)
        {
            if (media?.Art is { } art && sentArt != art && handlers.Asset(art) is { } data)
            {
                await SendAsync(new Outgoing.Asset(art, data), token).ConfigureAwait(false);
                sentArt = art;
            }
            await SendAsync(new Outgoing.MediaMessage(media), token).ConfigureAwait(false);
        }

        // layout 을 받으면 덱이 상태를 모두 버리므로 그 뒤에 상태를 다시 보낸다
        async Task SendState(Content state, CancellationToken token)
        {
            foreach (var update in state.Updates) await SendAsync(new Outgoing.UpdateMessage(update), token).ConfigureAwait(false);
            await SendMedia(state.Media, token).ConfigureAwait(false);
            if (state.Stats is { Count: > 0 } stats) await SendAsync(new Outgoing.StatsMessage(stats), token).ConfigureAwait(false);
        }

        async Task ReceiveLoop(CancellationToken token)
        {
            while (true)
            {
                var message = await NextAsync(token, lenient: updateOnly).ConfigureAwait(false);
                if (updateOnly && !message.KeptAcrossVersions) continue;
                DeckApp? app;
                lock (gate) app = offered;
                switch (message)
                {
                    case Incoming.NeedChunk { Hash: var hash, Offset: var offset } when app?.Hash == hash:
                    {
                        if (offset < 0 || offset >= app.Size) break;
                        if (handlers.AppChunk(offset, Math.Min(MaxChunk, app.Size - offset)) is not { Length: > 0 } data) break;
                        handlers.Updating(new UpdateProgress.Received(offset));
                        await SendAsync(new Outgoing.Chunk(hash, offset, data), token).ConfigureAwait(false);
                        break;
                    }
                    case Incoming.AppUpdateStatus { Progress: var progress }:
                        if (app is not null) handlers.Updating(progress);
                        break;
                    case Incoming.NeedAssets { Hashes: var hashes }:
                    {
                        // 보낸 적 없는 해시는 줄 것이 없다
                        foreach (var hash in hashes)
                        {
                            if (handlers.Asset(hash) is { } data) await SendAsync(new Outgoing.Asset(hash, data), token).ConfigureAwait(false);
                        }
                        break;
                    }
                    case Incoming.NeedChunk { Hash: var hash, Offset: var offset }:
                    {
                        // 지금 layout 의 파일이 아니거나 파일 끝 이후를 달라는 요청에는 답하지 않는다
                        IdleFile? file;
                        lock (gate) file = current.Idle?.File;
                        if (updateOnly || file is null || file.Hash != hash || offset < 0 || offset >= file.Size) break;
                        if (handlers.Chunk(hash, offset, Math.Min(MaxChunk, file.Size - offset)) is not { Length: > 0 } data) break;
                        await SendAsync(new Outgoing.Chunk(hash, offset, data), token).ConfigureAwait(false);
                        break;
                    }
                    case Incoming.Press { Id: var id }:
                        handlers.Pressed(id);
                        break;
                    case Incoming.Editing { Active: var active }:
                        handlers.Editing(active);
                        break;
                    case Incoming.Edit { Base: var @base, Pages: var pages }:
                    {
                        Layout now;
                        lock (gate) now = current;
                        if (@base != Codec.Hash(now))
                        {
                            await SendAsync(new Outgoing.EditResult(false, "stale"), token).ConfigureAwait(false);
                            break;
                        }
                        handlers.Edited(pages);
                        break;
                    }
                    case Incoming.Rotate { Rotation: var rotation }:
                        handlers.Rotate(rotation);
                        break;
                    case Incoming.Volume { Level: var level }:
                        handlers.Volume(level);
                        break;
                    case Incoming.Mirror { Request: var request }:
                        handlers.Mirror(request);
                        break;
                    case Incoming.Pong:
                    {
                        long? sent;
                        lock (gate)
                        {
                            sent = pinged;
                            pinged = null;
                        }
                        if (sent is { } at) handlers.Pong(Stopwatch.GetElapsedTime(at));
                        break;
                    }
                    default:
                        throw await UnexpectedAsync(message, "연결 중 메시지").ConfigureAwait(false);
                }
            }
        }

        async Task SendLoop(CancellationToken token)
        {
            await foreach (var item in outbound.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (item is Outbound.AppUpdateOut { App: var app })
                {
                    lock (gate) offered = app;
                    await SendAsync(new Outgoing.AppUpdate(app), token).ConfigureAwait(false);
                    continue;
                }
                if (updateOnly) continue;
                switch (item)
                {
                    case Outbound.ContentOut { Content: var next }:
                        await SendLayout(next.Layout, token).ConfigureAwait(false);
                        await SendState(next, token).ConfigureAwait(false);
                        break;
                    case Outbound.UpdateOut { Update: var update }:
                        await SendAsync(new Outgoing.UpdateMessage(update), token).ConfigureAwait(false);
                        break;
                    case Outbound.MediaOut { Media: var media }:
                        await SendMedia(media, token).ConfigureAwait(false);
                        break;
                    case Outbound.StatsOut { Items: var items }:
                        await SendAsync(new Outgoing.StatsMessage(items), token).ConfigureAwait(false);
                        break;
                    case Outbound.Edited { Content: null }:
                        await SendAsync(new Outgoing.EditResult(false, "invalid"), token).ConfigureAwait(false);
                        break;
                    case Outbound.Edited { Content: { } edited }:
                        await SendAsync(new Outgoing.EditResult(true, null), token).ConfigureAwait(false);
                        await SendLayout(edited.Layout, token).ConfigureAwait(false);
                        await SendState(edited, token).ConfigureAwait(false);
                        break;
                    case Outbound.MirrorOut { Message: var mirror }:
                        await SendAsync(new Outgoing.Mirror(mirror), token).ConfigureAwait(false);
                        break;
                    case Outbound.PowerOut { ScreenOn: var screenOn }:
                        await SendAsync(new Outgoing.Power(screenOn), token).ConfigureAwait(false);
                        break;
                }
            }
        }

        if (!updateOnly)
        {
            // 덱은 끊겨도 꺼진 화면을 그대로 두므로 연결마다 먼저 알린다
            await SendAsync(new Outgoing.Power(content.ScreenOn), cancel).ConfigureAwait(false);
            if (forceLayout || greeting.Device.LayoutHash != Codec.Hash(content.Layout))
            {
                await SendLayout(content.Layout, cancel).ConfigureAwait(false);
            }
            await SendState(content, cancel).ConfigureAwait(false);
        }

        using var group = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var pinging = PingForeverAsync(() => { lock (gate) pinged = Stopwatch.GetTimestamp(); }, group.Token);
        var receiving = ReceiveLoop(group.Token);
        var sending = SendLoop(group.Token);
        try
        {
            // 먼저 끝난 것을 따른다: outbound 가 끝나면 돌아오고, 끊기거나 틀린 메시지가 오면 던진다
            await (await Task.WhenAny(pinging, receiving, sending).ConfigureAwait(false)).ConfigureAwait(false);
        }
        finally
        {
            await SettleAsync(group, pinging, receiving, sending).ConfigureAwait(false);
        }
    }

    // MARK: -

    /// <summary>사람과 덱의 답을 기다린다. 기다리는 동안 ping 을 보낸다. 양쪽이 승인하면 돌아온다.</summary>
    private async Task AgreeAsync(string code, Func<string, CancellationToken, Task<bool>> confirm, CancellationToken cancel)
    {
        using var group = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var person = Task.Run(() => confirm(code, group.Token), CancellationToken.None);
        var deck = PairResultAsync(group.Token);
        var pinging = PingForeverAsync(null, group.Token);
        var pending = new List<Task> { person, deck, pinging };
        try
        {
            var confirmed = false;
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(done);
                if (done == person)
                {
                    if (!await person.ConfigureAwait(false))
                    {
                        throw await FailAsync("pair_rejected", "PC 에서 코드가 다르다고 했다", new SessionException(SessionError.PairingCancelled)).ConfigureAwait(false);
                    }
                    confirmed = true;
                    await SendAsync(new Outgoing.PairConfirm(), group.Token).ConfigureAwait(false);
                }
                else if (done == deck)
                {
                    if (!await deck.ConfigureAwait(false)) throw new SessionException(SessionError.PairingRejected);
                    // 덱은 이쪽 승인을 받은 뒤에만 승인할 수 있다
                    if (!confirmed)
                    {
                        throw await FailAsync("bad_message", "pair_confirm 전에 pair_result 가 왔다", SessionException.BadMessage("이른 pair_result")).ConfigureAwait(false);
                    }
                    return;
                }
                else
                {
                    await done.ConfigureAwait(false);
                }
            }
            throw SessionException.BadMessage("페어링이 끝나지 않았다");
        }
        finally
        {
            await SettleAsync(group, person, deck, pinging).ConfigureAwait(false);
        }
    }

    private Task SendAsync(Outgoing message, CancellationToken cancel) => connection.SendAsync(Codec.Encode(message), cancel);

    /// <summary>
    /// 다음 메시지. 모르는 type 은 건너뛰고, <see cref="Timing.Silence"/> 동안 아무것도 오지 않으면 던진다.
    /// lenient 면 읽을 수 없는 메시지도 건너뛴다. 통신 규격이 다른 덱의 메시지는 모양이 다를 수 있다.
    /// </summary>
    private async Task<Incoming> NextAsync(CancellationToken cancel, bool lenient = false)
    {
        while (true)
        {
            byte[] frame;
            using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                var receive = connection.ReceiveAsync(waiting.Token);
                var silence = Task.Delay(timing.Silence, waiting.Token);
                await Task.WhenAny(receive, silence).ConfigureAwait(false);
                waiting.Cancel();
                try
                {
                    // 그사이 프레임이 왔으면 그것을 쓴다. 받기가 취소됐으면 그 뒤에 온 프레임은 다음 호출이 받는다.
                    frame = await receive.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    throw new SessionException(SessionError.Silent);
                }
            }
            Incoming? message;
            try
            {
                message = Codec.Decode(frame);
            }
            catch (SessionException e)
            {
                if (lenient) continue;
                throw await FailAsync("bad_message", e.Detail ?? e.Message, e).ConfigureAwait(false);
            }
            if (message is not null) return message;
        }
    }

    private async Task<bool> PairResultAsync(CancellationToken cancel)
    {
        while (true)
        {
            var message = await NextAsync(cancel).ConfigureAwait(false);
            switch (message)
            {
                case Incoming.Pong:
                    continue;
                case Incoming.PairResult { Accepted: var accepted }:
                    return accepted;
                default:
                    throw await UnexpectedAsync(message, "pair_result").ConfigureAwait(false);
            }
        }
    }

    /// <summary>취소될 때까지 ping 을 보낸다. sent 는 ping 을 보내기 바로 전에 불린다.</summary>
    private async Task PingForeverAsync(Action? sent, CancellationToken cancel)
    {
        while (true)
        {
            await Task.Delay(timing.Ping, cancel).ConfigureAwait(false);
            sent?.Invoke();
            await SendAsync(new Outgoing.Ping(), cancel).ConfigureAwait(false);
        }
    }

    /// <summary>덱이 보낸 error 는 그대로 전하고, 순서에 맞지 않는 메시지는 bad_message 로 끝낸다. 던질 오류를 돌려준다.</summary>
    private async Task<SessionException> UnexpectedAsync(Incoming message, string waiting)
    {
        if (message is Incoming.Error { Code: var code, Message: var text }) return SessionException.Refused(code, text);
        return await FailAsync("bad_message", $"{waiting} 를 기다리는 중이다", SessionException.BadMessage($"{waiting} 대신 {message}")).ConfigureAwait(false);
    }

    /// <summary>error 를 보낸 쪽이 끊는다. 보내지 못해도 같은 오류로 끝낸다. 던질 오류를 돌려준다.</summary>
    private async Task<SessionException> FailAsync(string code, string message, SessionException error)
    {
        try
        {
            await SendAsync(new Outgoing.Error(code, message), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TransportException or OperationCanceledException)
        {
        }
        return error;
    }

    /// <summary>
    /// 함께 돌린 일을 모두 멈추고 끝날 때까지 기다린다 (Swift 의 task group 이 끝날 때처럼).
    /// 남은 일의 오류는 버린다. 알릴 오류는 먼저 끝난 일의 것이다.
    /// </summary>
    private static async Task SettleAsync(CancellationTokenSource group, params Task[] tasks)
    {
        group.Cancel();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            // 위에서 이미 알렸거나, 멈추느라 난 취소다
        }
    }
}
