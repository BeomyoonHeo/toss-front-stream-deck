using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Channels;
using System.Windows.Threading;
using TFDeck.Control;
using TFDeck.Deck;
using TFDeck.Session;
using TFDeck.Store;
using TFDeck.Transport;
using TFDeck.WinSystem;
using DeckStore = TFDeck.Store.Store;

namespace TFDeck.Agent;

/// <summary>
/// 항상 떠 있는 쪽. 덱과 연결을 유지하고, 누른 키를 실행하고, 상태를 보낸다.
/// 설정 앱의 요청도 여기서 처리한다. 상태의 주인은 이쪽이다.
/// 상태는 모두 에이전트 스레드(Dispatcher)에서만 만진다. 다른 스레드의 알림은 <see cref="Post"/> 로 넘긴다.
/// </summary>
internal sealed class Agent
{
    /// <summary>이 에이전트의 버전 (windows/VERSION)</summary>
    private static readonly string? Version = typeof(Agent).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    private readonly Dispatcher thread;
    private readonly DeckStore store;
    private readonly HostIdentity host;
    private readonly Computer computer = new();
    private readonly DeckBrowser browser = new();
    /// <summary>개발용: mDNS 대신 이 주소로 접속한다 (TFDECK_DECK=127.0.0.1:47801)</summary>
    private readonly DeckEndpoint? fixedDeck;
    private ControlServer? control;

    private Profile profile;
    private PairedDeck? pairing;
    private ConnectionSettings settings;
    private IReadOnlyList<FoundDeck> found = [];
    /// <summary>설정 앱에서 주소로 확인한 덱. 같은 Wi-Fi 에서 찾지 못해도 페어링할 수 있게 목록에 넣는다.</summary>
    private FoundDeck? probed;
    private readonly SystemMonitor monitor = new();
    /// <summary>PC 상태를 다른 스레드에서 읽는 중이다</summary>
    private bool sampling;
    private Readings readings = new();
    private readonly StatusBoard board = new();
    private Dictionary<IconSource, string> icons = [];
    private Track? track;
    /// <summary>지금 곡의 앨범 아트: 받은 이미지, 그것을 줄인 PNG 와 그 해시</summary>
    private (byte[] Source, byte[] Png, string Hash)? art;
    private readonly Dictionary<string, string?> appNames = [];
    /// <summary>해시 → PNG. 세션이 다른 스레드에서 꺼내 간다.</summary>
    private readonly Lock assetsGate = new();
    private Dictionary<string, byte[]> assets = [];
    /// <summary>미러링 목록의 앱 아이콘. 해시 → PNG 는 assetsGate 안에서 만진다. 키 아이콘을 다시 그려도 남긴다.</summary>
    private readonly Dictionary<string, byte[]> mirrorIcons = [];
    /// <summary>앱 위치 → 아이콘 해시. 그리지 못한 앱은 null 이다.</summary>
    private readonly Dictionary<string, string?> mirrorIconHashes = [];

    // 연결된 동안만 있다
    private ChannelWriter<Outbound>? outbound;
    /// <summary>지금 덱에 보내는 미러링</summary>
    private (int Stream, ScreenMirror Capture)? mirror;
    private DeckConnection? connection;
    private string? connectedDeck;
    /// <summary>지금 또는 마지막 연결</summary>
    private ConnectionInfo? info;
    /// <summary>이쪽에서 연결을 끊었다. 부른 쪽이 까닭을 기록했으므로 끊김을 따로 남기지 않는다.</summary>
    private bool closedHere;
    private readonly List<LinkEvent> events = [];
    private string? network;
    private bool? privateNetwork;
    private bool? discovery;
    /// <summary>끊긴 뒤 알림을 보내기까지 기다린다</summary>
    private CancellationTokenSource? dropAlert;
    private readonly long startedAt = Environment.TickCount64;
    private readonly Channel<string> presses = Channel.CreateUnbounded<string>();

    // 설정 앱에서 시작한 페어링
    private Task? pairTask;
    private CancellationTokenSource? pairCancel;
    private TaskCompletionSource<bool>? pairAnswer;
    private PairingStep? pairingStep;
    private bool preparingIdle;

    /// <summary>설치 파일에 든 덱 앱. 넣지 않고 만들었으면 null</summary>
    private readonly BundledDeckApp? deckApp = BundledDeckApp.Load();
    /// <summary>연결된 덱에 보낼 수 있는 덱 앱 업데이트. 설치하는 중이면 덱 앱이 다시 시작돼 끊긴 동안에도 남긴다.</summary>
    private DeckUpdate? deckUpdate;
    /// <summary>덱 앱을 보낸 뒤 덱이 받기 시작하는지 지켜본다</summary>
    private CancellationTokenSource? updateWatch;
    /// <summary>개발용: 연결되면 덱 앱 업데이트를 누른 것처럼 보낸다</summary>
    public bool UpdateDeckOnConnect { get; set; }
    /// <summary>PC 화면이 켜져 있다. 덱에 연결 직후와 바뀔 때 알린다.</summary>
    private bool screenOn = true;

    // 다시 접속하기까지 기다리는 것을 깨운다
    private TaskCompletionSource? waiter;
    private bool kicked;

    public Agent(Dispatcher thread, DeckStore store, DeckEndpoint? fixedDeck)
    {
        this.thread = thread;
        this.store = store;
        this.fixedDeck = fixedDeck;
        host = new HostIdentity(store.HostId(), System.Net.Dns.GetHostName());
        if (store.Profile() is { } saved)
        {
            profile = saved;
        }
        else
        {
            profile = StarterProfile.Value;
            store.Save(profile);
        }
        pairing = store.Pairing();
        settings = store.ConnectionSettings();
    }

    /// <summary>에이전트 스레드의 Dispatcher 안에서 부른다. 그래야 await 뒤가 이 스레드로 돌아온다.</summary>
    public void Start()
    {
        Note(LinkEventKind.Note, "백그라운드 시작");
        DrawIcons();
        _ = HandlePresses();

        control = new ControlServer(ControlPipe.Name, request => OnAgent(() => Handle(request)));
        control.Start();

        computer.Audio.Watch(() => Post(StatusChanged));
        computer.NowPlaying.Start(next => Post(() => MediaChanged(next)));
        new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Normal, (_, _) => StatusChanged(), thread).Start();
        new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => SampleSystem(), thread).Start();

        browser.Start(
            decks => Post(() =>
            {
                found = decks;
                Publish();
                Kick();
            }),
            running => Post(() =>
            {
                if (running != discovery && !running) Note(LinkEventKind.Dropped, "덱 찾기를 시작하지 못함", "같은 Wi-Fi에서 덱을 찾지 못함");
                discovery = running;
                Publish();
            }));
        NetworkChanged();
        WinSystem.Network.Watch(() => Post(NetworkChanged));
        Power.OnResume(() => Post(() =>
        {
            // 잠든 사이에 끊긴 연결은 15초를 기다리지 않고 바로 버린다
            Note(LinkEventKind.Note, "PC 깨어남", "이전 연결을 버리고 바로 다시 찾음");
            CloseConnection();
            Kick();
        }));
        // PC 화면이 꺼지거나 잠들거나 꺼지면 덱 화면도 끈다
        Power.WatchScreen(ScreenChanged);
    }

    /// <summary>페어링된 덱에 접속하고, 끊기면 다시 접속한다. 끝나지 않는다.</summary>
    public async Task KeepConnected()
    {
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            // 설정 앱에서 페어링하는 동안에는 그쪽이 연결을 쓴다
            if (pairing is { } paired && pairTask is null)
            {
                var targets = Endpoints(paired);
                // 켜진 직후에는 mDNS 결과가 아직 오지 않았을 뿐이다
                if (targets.Count == 0 && Environment.TickCount64 - startedAt > 5000)
                {
                    Note(LinkEventKind.Searching, "다시 찾는 중", "같은 Wi-Fi에서 이 덱이 보이지 않음");
                }
                foreach (var endpoint in targets)
                {
                    if (pairing != paired || pairTask is not null || !Endpoints(paired).Contains(endpoint)) break;
                    try
                    {
                        await Connect(endpoint, paired);
                        delay = TimeSpan.FromSeconds(1);
                    }
                    catch (Exception e)
                    {
                        Log.Write($"연결 끝: {endpoint.Host}:{endpoint.Port} {e.GetType().Name} {e.Message}");
                    }
                }
            }
            await Pause(delay);
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, TimeSpan.FromSeconds(10).Ticks));
        }
    }

    /// <summary>개발용: 대기 화면을 바꾼다. source 가 "off" 면 끈다. 설정 앱에서는 <see cref="Handle"/> 로 같은 일을 한다.</summary>
    public async Task ChangeIdle(string? source, int? after)
    {
        if (source == "off")
        {
            profile = profile with { Idle = null };
            store.ClearIdle();
        }
        else
        {
            var idle = profile.Idle ?? new IdleSetting(300, null);
            if (after is { } seconds) idle = idle with { AfterS = Math.Max(10, seconds) };
            if (source is not null)
            {
                Log.Write($"대기 화면 파일을 바꾸는 중: {source}");
                var (data, kind) = await IdleMedia.PrepareAsync(Path.GetFullPath(source));
                idle = idle with { File = store.SaveIdle(data, kind) };
                Log.Write($"대기 화면 파일: {kind}, {data.Length} 바이트");
            }
            profile = profile with { Idle = idle, IdleOn = true };
        }
        store.Save(profile);
        Log.Write(profile.Idle is { } set ? $"대기 화면: {set.AfterS}초 뒤, {(set.File is null ? "검은 화면" : "파일")}" : "대기 화면: 끔");
    }

    // MARK: 설정 앱

    private async Task<ControlReply> Handle(ControlRequest request)
    {
        switch (request)
        {
            case ControlRequest.Subscribe:
                Publish();
                return ControlReply.Done;
            case ControlRequest.SetProfile(var next):
                return SetProfile(next);
            case ControlRequest.SetIdleFile(var path):
                return await SetIdleFile(path);
            case ControlRequest.Pair(var deckId):
                return StartPairing(deckId);
            case ControlRequest.AnswerPair(var same):
                pairAnswer?.TrySetResult(same);
                pairAnswer = null;
                return ControlReply.Done;
            case ControlRequest.CancelPair:
                CancelPairing();
                return ControlReply.Done;
            case ControlRequest.Unpair:
                return Unpair();
            case ControlRequest.Reconnect:
                if (connectedDeck is not null)
                {
                    Note(LinkEventKind.Note, "다시 연결", "설정 앱에서 다시 연결을 누름");
                    CloseConnection();
                }
                Kick();
                return ControlReply.Done;
            case ControlRequest.RenameDeck(var name):
                return Rename(name);
            case ControlRequest.SetConnection(var next):
                return SetConnection(next);
            case ControlRequest.Probe(var address):
                return await Probe(address);
            case ControlRequest.UpdateDeckApp:
                return SendDeckApp();
            default:
                return new ControlReply.Failed("알 수 없는 요청이에요");
        }
    }

    /// <summary>찾은 덱과 주소로 확인한 덱</summary>
    private IEnumerable<FoundDeck> Known() => probed is null ? found : [.. found, probed];

    /// <summary>지금 상태를 설정 앱에 보낸다.</summary>
    private void Publish()
    {
        if (control is null) return;
        var decks = Known()
            .DistinctBy(d => d.Id)
            .Select(d => new NearbyDeck(d.Id, d.Name, d.Id == pairing?.DeviceId))
            .ToValueList();
        Link link = pairing is null ? new Link.NotPaired()
            : connectedDeck is { } deck ? new Link.Connected(deck) : new Link.Searching(pairing.Name);
        control.Publish(new ControlState(
            profile, link, decks, readings, Media(),
            Artwork: track?.Artwork is null ? null : art?.Png,
            Pairing: pairingStep,
            PreparingIdle: preparingIdle,
            IdlePath: profile.Idle?.File is { } file ? store.IdlePath(file.Hash) : null,
            Settings: settings,
            Connection: info,
            PairedAt: pairing?.PairedAt,
            Events: events.ToValueList(),
            Network: network,
            Discovery: discovery,
            PrivateNetwork: privateNetwork,
            AgentVersion: Version,
            BundledDeckApp: deckApp?.App.Version,
            DeckUpdate: deckUpdate));
    }

    /// <summary>설정 앱에서 바꾼 배치를 확인해 저장하고 덱에 보낸다. 대기 화면 파일은 <see cref="SetIdleFile"/> 로만 바꾼다.</summary>
    private ControlReply SetProfile(Profile requested)
    {
        var next = requested.Idle is { } idle ? requested with { Idle = idle with { File = profile.Idle?.File } } : requested;
        if (!next.IsValid()) return new ControlReply.Failed("배치가 맞지 않아 저장하지 않았어요");
        try
        {
            store.Save(next);
            if (next.Idle?.File is null && profile.Idle?.File is not null) store.ClearIdle();
        }
        catch (Exception e)
        {
            Log.Write($"설정을 저장하지 못함: {e.Message}");
            return new ControlReply.Failed("설정을 저장하지 못했어요");
        }
        var iconsChanged = !next.IconSources().SetEquals(profile.IconSources());
        profile = next;
        if (iconsChanged) DrawIcons();
        outbound?.TryWrite(new Outbound.ContentOut(FreshContent()));
        Publish();
        return ControlReply.Done;
    }

    /// <summary>사진·GIF·동영상을 덱에 맞게 바꿔 대기 화면 파일로 두고 대기 화면을 켠다. null 이면 파일을 뺀다.</summary>
    private async Task<ControlReply> SetIdleFile(string? path)
    {
        if (preparingIdle) return new ControlReply.Failed("앞의 파일을 바꾸는 중이에요");
        preparingIdle = true;
        Publish();
        try
        {
            var idle = profile.Idle ?? new IdleSetting(300, null);
            if (path is not null)
            {
                Log.Write("대기 화면 파일을 바꾸는 중");
                var (data, kind) = await IdleMedia.PrepareAsync(path);
                idle = idle with { File = store.SaveIdle(data, kind) };
                Log.Write($"대기 화면 파일: {kind}, {data.Length} 바이트");
            }
            else
            {
                idle = idle with { File = null };
                store.ClearIdle();
            }
            var next = profile with { Idle = idle, IdleOn = true };
            store.Save(next);
            profile = next;
        }
        catch (IdleMediaException e)
        {
            return new ControlReply.Failed(e.Failure switch
            {
                IdleMediaFailure.Unsupported => "사진, GIF, 동영상만 쓸 수 있어요",
                IdleMediaFailure.Unreadable => "파일을 읽지 못했어요",
                _ => "덱에 맞게 바꿔도 64MB가 넘어요. 더 짧은 동영상을 골라 주세요",
            });
        }
        catch (Exception e)
        {
            Log.Write($"대기 화면 파일을 저장하지 못함: {e.Message}");
            return new ControlReply.Failed("파일을 저장하지 못했어요");
        }
        finally
        {
            preparingIdle = false;
            Publish();
        }
        outbound?.TryWrite(new Outbound.ContentOut(FreshContent()));
        return ControlReply.Done;
    }

    private ControlReply StartPairing(string deckId)
    {
        if (pairTask is not null) return new ControlReply.Failed("이미 페어링하는 중이에요");
        var deck = Known().FirstOrDefault(d => d.Id == deckId);
        if (deck is null) return new ControlReply.Failed("덱을 찾지 못했어요. 덱이 같은 Wi-Fi에 있는지 확인해 주세요");
        pairingStep = new PairingStep.Connecting(deck.Name);
        Publish();
        // 지금 연결은 끊는다. 다른 덱과 페어링하면 이전 덱은 잊는다.
        Note(LinkEventKind.Note, "페어링 시작", deck.Name);
        CloseConnection();
        pairCancel = new CancellationTokenSource();
        pairTask = Pair(deck, pairCancel.Token);
        return ControlReply.Done;
    }

    private async Task Pair(FoundDeck deck, CancellationToken cancel)
    {
        // 시작한 쪽이 pairTask 를 먼저 넣도록 한 번 양보한다
        await Task.Yield();
        var link = new DeckConnection(deck.Endpoint);
        try
        {
            await link.OpenAsync(cancel: cancel);
            var session = new DeckSession(link, host);
            var greeting = await session.GreetAsync(cancel);
            var key = await session.PairAsync(greeting, (code, asking) => OnAgent(() => Ask(code, asking)), cancel);
            var paired = new PairedDeck(greeting.Device.DeviceId, deck.Name, key, DateTimeOffset.Now);
            if (fixedDeck is null) paired = Reconnect.Authenticated(paired, link.RemoteAddress, link.Endpoint.Port);
            store.Save(paired);
            pairing = paired;
            pairingStep = null;
            info = null;
            Note(LinkEventKind.Note, "페어링함", deck.Name);
            connection = link;
            await Run(session, greeting, forceLayout: true, deck.Name, cancel);
        }
        catch (OperationCanceledException)
        {
            pairingStep = null;
        }
        catch (Exception e)
        {
            if (pairingStep is not null) pairingStep = new PairingStep.Failed(PairingMessage(e));
            Log.Write($"페어링 끝: {e.GetType().Name} {e.Message}");
        }
        finally
        {
            link.Close();
            pairTask = null;
            pairCancel = null;
            Kick();
        }
        Publish();
    }

    /// <summary>코드를 설정 앱에 보여 주고 사람의 답을 기다린다. 덱에서 먼저 거절하면 취소된다.</summary>
    private async Task<bool> Ask(string code, CancellationToken cancel)
    {
        pairingStep = new PairingStep.Code(code);
        Publish();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        pairAnswer = answer;
        bool yes;
        using (cancel.Register(() => Post(() =>
        {
            answer.TrySetResult(false);
            if (pairAnswer == answer) pairAnswer = null;
        })))
        {
            yes = await answer.Task;
        }
        if (yes)
        {
            pairingStep = new PairingStep.WaitingDeck();
            Publish();
        }
        return yes;
    }

    private void CancelPairing()
    {
        pairAnswer?.TrySetResult(false);
        pairAnswer = null;
        pairingStep = null;
        pairCancel?.Cancel();
        Publish();
    }

    private static string PairingMessage(Exception error) => error switch
    {
        SessionException { Error: SessionError.PairingRejected } => "덱에서 거절했거나 시간이 지났어요",
        SessionException { Error: SessionError.PairingCancelled } => "숫자가 다르다고 해서 그만뒀어요",
        _ when LinkText.IsVersionMismatch(error) => LinkText.VersionMismatch,
        _ => "덱과 연결하지 못했어요",
    };

    private ControlReply Unpair()
    {
        try
        {
            store.Save((PairedDeck?)null);
        }
        catch (Exception)
        {
            return new ControlReply.Failed("페어링 정보를 지우지 못했어요");
        }
        Note(LinkEventKind.Note, "연결 해제", pairing?.Name ?? "");
        pairing = null;
        info = null;
        CloseConnection();
        Publish();
        return ControlReply.Done;
    }

    private ControlReply Rename(string name)
    {
        name = name.Trim();
        if (pairing is not { } current) return new ControlReply.Failed("페어링한 덱이 없어요");
        if (name.Length == 0 || name.Length > 40) return new ControlReply.Failed("이름은 1자에서 40자까지 쓸 수 있어요");
        var next = current with { Name = name };
        try
        {
            store.Save(next);
        }
        catch (Exception)
        {
            return new ControlReply.Failed("이름을 저장하지 못했어요");
        }
        pairing = next;
        if (connectedDeck is not null) connectedDeck = name;
        Publish();
        return ControlReply.Done;
    }

    private ControlReply SetConnection(ConnectionSettings requested)
    {
        var next = requested with { Address = requested.Address?.Trim(' ', '\t') };
        if (next.Address is { } address && ConnectionSettings.Parse(address) is null)
        {
            return new ControlReply.Failed("주소 모양이 아니에요. 192.168.0.23처럼 적어 주세요");
        }
        try
        {
            store.Save(next);
        }
        catch (Exception)
        {
            return new ControlReply.Failed("설정을 저장하지 못했어요");
        }
        var moved = next.Address != settings.Address;
        settings = next;
        if (moved)
        {
            Note(LinkEventKind.Note, "찾는 방법 바꿈", next.Address is { } typed ? $"입력한 주소 {typed}" : "자동으로 찾기");
            CloseConnection();
            Kick();
        }
        Publish();
        return ControlReply.Done;
    }

    /// <summary>주소에 인사만 해 보고 끊는다. 응답한 덱은 페어링할 수 있게 목록에 넣는다.</summary>
    private async Task<ControlReply> Probe(string address)
    {
        if (Endpoint(address) is not { } endpoint) return new ControlReply.Failed("주소 모양이 아니에요. 192.168.0.23처럼 적어 주세요");
        var link = new DeckConnection(endpoint);
        try
        {
            await link.OpenAsync(TimeSpan.FromSeconds(3));
            var greeting = await new DeckSession(link, host, new Timing(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5))).GreetAsync();
            var id = greeting.Device.DeviceId;
            var name = $"tfdeck-{id[..Math.Min(8, id.Length)]}";
            probed = new FoundDeck(id, name, endpoint);
            Publish();
            return new ControlReply.Succeeded($"덱이 응답했어요 · {name} · 규격 v{greeting.Device.ProtocolVersion}");
        }
        catch (Exception e) when (LinkText.IsVersionMismatch(e))
        {
            return new ControlReply.Failed(LinkText.VersionMismatch);
        }
        catch (Exception e)
        {
            Log.Write($"주소 확인 실패: {address} {e.GetType().Name} {e.Message}");
            return new ControlReply.Failed("응답이 없어요. 주소와 Wi-Fi를 확인해 주세요");
        }
        finally
        {
            link.Close();
        }
    }

    /// <summary><c>192.168.0.23</c> 또는 <c>호스트:포트</c></summary>
    private static DeckEndpoint? Endpoint(string address) =>
        ConnectionSettings.Parse(address) is { } target ? new DeckEndpoint(target.Host, target.Port, Discovered: false) : null;

    // MARK: 연결 기록과 알림

    /// <summary>기록을 남긴다. 바로 앞 기록과 같으면 남기지 않고, 다시 찾는 기록이 이어지면 마지막 것만 둔다.</summary>
    private void Note(LinkEventKind kind, string title, string detail = "")
    {
        if (events.Count > 0 && events[^1] is var last && last.Kind == kind && last.Title == title && last.Detail == detail) return;
        Log.Write(detail.Length == 0 ? title : $"{title}: {detail}");
        if (kind == LinkEventKind.Searching && events.Count > 0 && events[^1].Kind == LinkEventKind.Searching) events.RemoveAt(events.Count - 1);
        events.Add(new LinkEvent(DateTimeOffset.Now, kind, title, detail));
        if (events.Count > 30) events.RemoveRange(0, events.Count - 30);
        Publish();
    }

    /// <summary>이쪽에서 지금 연결을 끊는다. 까닭은 부른 쪽이 기록한다.</summary>
    private void CloseConnection()
    {
        if (connectedDeck is not null) closedHere = true;
        connection?.Close();
    }

    /// <summary>끊긴 뒤 1분 안에 다시 이어지지 않으면 한 번 알린다. 잠든 사이에 지난 시간은 깨어날 때 연결을 다시 찾으므로 따로 빼지 않는다.</summary>
    private void WatchForDrop()
    {
        dropAlert?.Cancel();
        var cancel = new CancellationTokenSource();
        dropAlert = cancel;
        _ = Watch();

        async Task Watch()
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (cancel.IsCancellationRequested || connectedDeck is not null || pairTask is not null || pairing is not { } paired || !settings.Notify) return;
            if (await Alerts.DeckDroppedAsync(paired.Name) is { } failure) Note(LinkEventKind.Dropped, "알림 못 보냄", failure);
            else Note(LinkEventKind.Note, "알림 보냄", "1분 넘게 다시 연결되지 않음");
        }
    }

    private void NetworkChanged()
    {
        network = WinSystem.Network.Describe();
        privateNetwork = WinSystem.Network.IsPrivate();
        Publish();
        if (network != "연결 안 됨") Kick();
    }

    // MARK: 덱

    private List<DeckEndpoint> Endpoints(PairedDeck paired)
    {
        var direct = fixedDeck ?? (settings.Address is { } address ? Endpoint(address) : null);
        return Reconnect.Targets(paired, found, direct);
    }

    private async Task Connect(DeckEndpoint endpoint, PairedDeck paired)
    {
        var link = new DeckConnection(endpoint);
        connection = link;
        try
        {
            var session = new DeckSession(link, host);
            Greeting greeting;
            try
            {
                await link.OpenAsync();
                greeting = await session.GreetAsync(otherProtocol: true);
                if (greeting.Device.DeviceId != paired.DeviceId) throw new OtherDeckException();
                // 통신 규격이 다른 덱과는 덱 앱을 올릴 수 있을 때만 이어 간다
                if (greeting.OtherProtocol && deckApp?.NewerThan(greeting.Device) is null) throw await session.RefuseAsync(greeting);
                await session.AuthenticateAsync(greeting, paired.Key);
            }
            catch (Exception e)
            {
                Note(LinkEventKind.Searching, "연결하지 못함", LinkText.Reason(e));
                throw;
            }
            // 인증을 기다리는 동안 연결을 해제하거나 다른 덱을 골랐으면 이전 페어링을 되살리지 않는다.
            if (pairing is not { } current || current.DeviceId != paired.DeviceId || pairTask is not null) return;
            if (fixedDeck is null)
            {
                var updated = Reconnect.Authenticated(current, link.RemoteAddress, endpoint.Port);
                if (updated.LastEndpoint != current.LastEndpoint)
                {
                    try
                    {
                        store.Save(updated);
                        pairing = updated;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Log.Write($"마지막 덱 주소를 저장하지 못함: {e.Message}");
                    }
                }
            }
            await Run(session, greeting, forceLayout: false, current.Name);
        }
        finally
        {
            link.Close();
        }
    }

    private async Task Run(DeckSession session, Greeting greeting, bool forceLayout, string name, CancellationToken cancel = default)
    {
        var content = FreshContent();
        var channel = Channel.CreateUnbounded<Outbound>(new UnboundedChannelOptions { SingleReader = true });
        outbound = channel.Writer;
        connectedDeck = name;
        var address = connection?.RemoteAddress ?? "주소 모름";
        var discovered = connection?.Endpoint.Discovered == true;
        var manual = !discovered && (forceLayout || fixedDeck is not null || settings.Address is not null);
        info = new ConnectionInfo(address, manual, DateTimeOffset.Now, greeting.Device.ProtocolVersion,
            greeting.Device.Screen.WidthPx, greeting.Device.Screen.HeightPx, AppVersion: greeting.Device.AppVersion);
        dropAlert?.Cancel();
        Alerts.ClearDropped();
        var source = manual ? "입력한 주소" : discovered ? "자동으로 찾음" : "마지막 연결 주소";
        Note(LinkEventKind.Connected, "연결됨", $"{address} · {source}");
        var installed = deckUpdate?.Step is DeckUpdateStep.Installing;
        deckUpdate = deckApp?.NewerThan(greeting.Device) is { } newer ? new DeckUpdate(newer.Version, new DeckUpdateStep.Ready(), greeting.OtherProtocol) : null;
        if (installed && deckUpdate is null) Note(LinkEventKind.Note, "덱 앱을 업데이트함", greeting.Device.AppVersion ?? "");
        if (greeting.OtherProtocol) Note(LinkEventKind.Note, "덱 앱이 옛것", "덱 앱을 업데이트하기 전에는 덱을 쓸 수 없음");
        if (UpdateDeckOnConnect && deckUpdate is not null) SendDeckApp();
        var app = deckApp;
        try
        {
            await session.RunAsync(greeting, forceLayout, content, channel.Reader, new Handlers
            {
                Asset = hash => { lock (assetsGate) return assets.GetValueOrDefault(hash) ?? mirrorIcons.GetValueOrDefault(hash); },
                Chunk = store.IdleChunk,
                Pressed = id => presses.Writer.TryWrite(id),
                Editing = active => Log.Write(active ? "덱에서 편집을 시작함" : "덱에서 편집을 마침"),
                Edited = pages => Post(() => ApplyEdit(pages)),
                Rotate = rotation => Post(() => ApplyRotation(rotation)),
                Volume = level => Post(() => SetVolume(level)),
                Pong = rtt => Post(() =>
                {
                    if (info is not null) info = info with { RttMs = (int)rtt.TotalMilliseconds };
                }),
                Mirror = request => Post(() => MirrorRequested(request)),
                AppChunk = (offset, length) => app?.Chunk(offset, length),
                Updating = progress => Post(() => DeckUpdated(progress)),
            }, cancel);
        }
        catch (Exception e)
        {
            if (closedHere) closedHere = false;
            else if (deckUpdate?.Step is DeckUpdateStep.Installing) Note(LinkEventKind.Note, "덱 앱이 다시 시작되는 중", "설치되면 저절로 다시 연결됨");
            else Note(LinkEventKind.Dropped, "끊김", LinkText.Reason(e));
            throw;
        }
        finally
        {
            updateWatch?.Cancel();
            // 설치하는 중이면 덱 앱이 다시 시작될 때까지 남긴다
            if (deckUpdate?.Step is not DeckUpdateStep.Installing) deckUpdate = null;
            outbound = null;
            connectedDeck = null;
            if (info is not null) info = info with { Until = DateTimeOffset.Now, RttMs = null };
            channel.Writer.TryComplete();
            StopMirror();
            WatchForDrop();
            Publish();
        }
    }

    // MARK: 덱 앱 업데이트

    /// <summary>설정 앱에서 덱 앱 업데이트를 눌렀다</summary>
    private ControlReply SendDeckApp()
    {
        if (outbound is not { } writer || deckApp?.App is not { } app || deckUpdate is not { } update) return new ControlReply.Failed("보낼 덱 앱이 없어요");
        if (update.Step is DeckUpdateStep.Sending or DeckUpdateStep.Installing) return ControlReply.Done;
        deckUpdate = update with { Step = new DeckUpdateStep.Sending(0) };
        writer.TryWrite(new Outbound.AppUpdateOut(app));
        Note(LinkEventKind.Note, "덱 앱 보내는 중", app.Version);
        // 이 기능보다 옛 덱 앱은 app_update 를 모르므로 답하지 않는다
        updateWatch?.Cancel();
        var cancel = new CancellationTokenSource();
        updateWatch = cancel;
        _ = Watch();
        return ControlReply.Done;

        async Task Watch()
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), cancel.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            DeckUpdated(new UpdateProgress.Failed("덱이 10초 동안 답하지 않았어요. 덱 앱이 이 기능보다 옛것이면 USB로 다시 설치해 주세요."));
        }
    }

    private void DeckUpdated(UpdateProgress progress)
    {
        if (deckUpdate is not { } update || deckApp?.App.Size is not { } size) return;
        switch (progress)
        {
            case UpdateProgress.Received(var offset):
                updateWatch?.Cancel();
                deckUpdate = update with { Step = new DeckUpdateStep.Sending((double)offset / size) };
                Publish();
                break;
            case UpdateProgress.Installing:
                deckUpdate = update with { Step = new DeckUpdateStep.Installing() };
                Note(LinkEventKind.Note, "덱 앱 설치 중", update.Version);
                break;
            case UpdateProgress.Failed(var message):
                updateWatch?.Cancel();
                deckUpdate = update with { Step = new DeckUpdateStep.Failed(message.Length == 0 ? "덱이 덱 앱을 설치하지 못했어요." : message) };
                Note(LinkEventKind.Note, "덱 앱을 업데이트하지 못함", message);
                break;
        }
    }

    /// <summary>layout 과 그 뒤에 보낼 상태 전부. 덱은 layout 을 받으면 상태를 버리므로 처음부터 다시 센다.</summary>
    private Content FreshContent()
    {
        board.Reset();
        readings = CurrentReadings();
        var drawn = icons;
        return new Content(profile.ToLayout(source => drawn.GetValueOrDefault(source)), board.Updates(profile, readings), Media(),
            HasSystemWidget() ? readings.Stats : null, screenOn);
    }

    private bool HasSystemWidget() => profile.AllKeys().Any(k => k.Action.Kind == ActionKind.System);

    /// <summary>덱에서 편집한 배치를 확인해 저장하고, 새 layout 과 상태로 답한다.</summary>
    private void ApplyEdit(IReadOnlyList<IReadOnlyList<Placement>> pages)
    {
        if (profile.Applying(pages) is not { } next)
        {
            Log.Write("덱의 편집을 받지 않음: 배치가 규격에 맞지 않다");
            outbound?.TryWrite(new Outbound.Edited(null));
            return;
        }
        try
        {
            store.Save(next);
        }
        catch (Exception e)
        {
            Log.Write($"덱의 편집을 저장하지 못함: {e.Message}");
            outbound?.TryWrite(new Outbound.Edited(null));
            return;
        }
        profile = next;
        outbound?.TryWrite(new Outbound.Edited(FreshContent()));
        Publish();
        Log.Write("덱의 편집을 저장함");
    }

    /// <summary>덱 메뉴에서 방향을 바꿨다. 설정 앱의 방향과 같게 바꿔 저장하고 새 배치를 보낸다.</summary>
    private void ApplyRotation(int rotation)
    {
        var (next, moved) = profile.Turned(rotation);
        if (next == profile) return;
        try
        {
            store.Save(next);
        }
        catch (Exception e)
        {
            Log.Write($"덱의 방향 바꾸기를 저장하지 못함: {e.Message}");
            return;
        }
        profile = next;
        outbound?.TryWrite(new Outbound.ContentOut(FreshContent()));
        Publish();
        Log.Write($"덱에서 방향을 {rotation}°로 바꿈" + (moved > 0 ? $" · 키 {moved}개를 다음 쪽으로" : ""));
    }

    private void MirrorRequested(MirrorRequest request)
    {
        if (outbound is not { } writer) return;
        switch (request)
        {
            case MirrorRequest.Sources:
                _ = SendMirrorSources(writer);
                break;
            case MirrorRequest.Start start:
            {
                StopMirror();
                var stream = start.Stream;
                var capture = new ScreenMirror(e => writer.TryWrite(new Outbound.MirrorOut(e switch
                {
                    ScreenMirror.Event.Playing p => new MirrorMessage.Playing(stream, p.Width, p.Height),
                    ScreenMirror.Event.Denied => new MirrorMessage.Denied(stream),
                    ScreenMirror.Event.Frame f => new MirrorMessage.Frame(stream, f.Seq, f.Key, f.Data),
                    _ => new MirrorMessage.Ended(stream),
                })));
                mirror = (stream, capture);
                Log.Write($"미러링 시작: {start.Source}");
                capture.Start(start.Source, start.MaxPx);
                break;
            }
            case MirrorRequest.Ack ack:
                if (mirror is { } current && current.Stream == ack.Stream) current.Capture.Ack(ack.Seq);
                break;
            case MirrorRequest.Stop stop:
                if (mirror?.Stream == stop.Stream) StopMirror();
                break;
        }
    }

    private void StopMirror()
    {
        if (mirror is not { } current) return;
        current.Capture.Stop();
        mirror = null;
        Log.Write("미러링 멈춤");
    }

    /// <summary>Windows 에는 화면 기록 권한이 없어 늘 허용된 목록을 보낸다.</summary>
    private async Task SendMirrorSources(ChannelWriter<Outbound> writer)
    {
        var list = await Task.Run(ScreenSources.List);
        var sources = list.Select(s => new MirrorSource(
            s.Id, s.Display ? MirrorSourceKind.Display : MirrorSourceKind.Window, s.Name, s.App,
            s.AppPath is { } path ? MirrorIcon(path) : null, s.Width, s.Height, s.Thumb)).ToList();
        writer.TryWrite(new Outbound.MirrorOut(new MirrorMessage.Sources(true, sources)));
    }

    /// <summary>앱 아이콘을 그려 asset 으로 두고 그 해시를 돌려준다. 앱마다 한 번만 그린다.</summary>
    private string? MirrorIcon(string appPath)
    {
        if (mirrorIconHashes.TryGetValue(appPath, out var known)) return known;
        string? hash = null;
        if (Icons.Png(IconSource.App(appPath)) is { } png)
        {
            hash = Hex(png);
            lock (assetsGate) mirrorIcons[hash] = png;
        }
        mirrorIconHashes[appPath] = hash;
        return hash;
    }

    /// <summary>누른 키를 차례로 실행한다.</summary>
    private async Task HandlePresses()
    {
        await foreach (var id in presses.Reader.ReadAllAsync()) await Press(id);
    }

    /// <summary>볼륨 위젯 막대로 정한 소리 크기. 볼륨 위젯이 있는 배치에서만 따른다.</summary>
    private void SetVolume(double level)
    {
        if (!profile.AllKeys().Any(k => k.Action.Kind == ActionKind.Volume))
        {
            Log.Write("볼륨 위젯이 없는데 소리 크기가 옴");
            return;
        }
        computer.Audio.Set(level);
        StatusChanged();
    }

    private async Task Press(string id)
    {
        switch (profile.CommandFor(id))
        {
            case { Action: { } action }:
                computer.Perform(action);
                StatusChanged();
                break;
            case { Media: { } command }:
                await computer.Perform(command);
                break;
            default:
                Log.Write($"모르는 키: {id}");
                break;
        }
    }

    /// <summary>시스템 위젯이 있으면 PC 상태를 읽어, 바뀌었으면 덱과 설정 앱에 보낸다. 1초마다 불린다.</summary>
    private async void SampleSystem()
    {
        if (!HasSystemWidget())
        {
            if (readings.Stats is null) return;
            readings = readings with { Stats = null };
            Publish();
            return;
        }
        // GPU 카운터를 모으는 데 수십 ms 가 걸릴 수 있어 이 스레드에서 읽지 않는다
        if (sampling) return;
        sampling = true;
        SystemReadings now;
        try
        {
            now = await Task.Run(monitor.Read);
        }
        finally
        {
            sampling = false;
        }
        var stats = now.Stats();
        if (stats == readings.Stats) return;
        readings = readings with { Stats = stats };
        outbound?.TryWrite(new Outbound.StatsOut(stats));
        Publish();
    }

    /// <summary>지금 값을 읽어 설정 앱에 알리고, 덱에는 바뀐 상태만 보낸다.</summary>
    private void StatusChanged()
    {
        var audio = computer.Audio.Read();
        readings = readings with { Volume = audio.Volume, Muted = audio.Muted, MicOn = audio.MicOn };
        if (outbound is { } writer)
        {
            foreach (var update in board.Updates(profile, readings)) writer.TryWrite(new Outbound.UpdateOut(update));
        }
        Publish();
    }

    private void ScreenChanged(bool on)
    {
        if (on == screenOn) return;
        screenOn = on;
        Log.Write(on ? "PC 화면 켜짐: 덱 화면을 켬" : "PC 화면 꺼짐: 덱 화면을 끔");
        outbound?.TryWrite(new Outbound.PowerOut(on));
    }

    private void MediaChanged(Track? next)
    {
        track = next;
        if (next?.Artwork is { } artwork && (art is not { } current || !artwork.AsSpan().SequenceEqual(current.Source))) DrawArt(artwork);
        outbound?.TryWrite(new Outbound.MediaOut(Media()));
        Publish();
    }

    /// <summary>덱의 음악 위젯에 보낼 곡 정보. 위치는 보내는 순간의 값이다.</summary>
    private MediaInfo? Media()
    {
        if (track is not { } t) return null;
        return new MediaInfo(
            t.Playing,
            App: AppName(t.AppId),
            Title: t.Title,
            Artist: t.Artist,
            Art: t.Artwork is null ? null : art?.Hash,
            PositionMs: t.PositionMs(),
            DurationMs: t.DurationMs);
    }

    private string? AppName(string appId)
    {
        if (appNames.TryGetValue(appId, out var known)) return known;
        var name = computer.AppName(appId);
        appNames[appId] = name;
        return name;
    }

    /// <summary>앨범 아트를 줄여 asset 으로 둔다. 이전 곡의 것은 지운다.</summary>
    private void DrawArt(byte[] artwork)
    {
        if (Icons.Png(artwork) is not { } png) return;
        var hash = Hex(png);
        var previous = art?.Hash;
        var iconHashes = icons.Values.ToHashSet();
        art = (artwork, png, hash);
        lock (assetsGate)
        {
            if (previous is not null && !iconHashes.Contains(previous)) assets.Remove(previous);
            assets[hash] = png;
        }
    }

    private Readings CurrentReadings()
    {
        var audio = computer.Audio.Read();
        return new Readings(audio.Volume, audio.Muted, audio.MicOn, readings.Stats);
    }

    /// <summary>키 아이콘을 모두 다시 그린다. 앨범 아트는 남긴다.</summary>
    private void DrawIcons()
    {
        var next = new Dictionary<IconSource, string>();
        var drawn = new Dictionary<string, byte[]>();
        foreach (var source in profile.IconSources())
        {
            if (Icons.Png(source) is not { } png) continue;
            var hash = Hex(png);
            next[source] = hash;
            drawn[hash] = png;
        }
        if (art is { } current) drawn[current.Hash] = current.Png;
        icons = next;
        lock (assetsGate) assets = drawn;
    }

    private static string Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private void Kick()
    {
        kicked = true;
        waiter?.TrySetResult();
        waiter = null;
    }

    /// <summary>duration 동안, 또는 덱 목록·네트워크가 바뀌거나 깨어날 때까지 기다린다.</summary>
    private async Task Pause(TimeSpan duration)
    {
        if (kicked)
        {
            kicked = false;
            return;
        }
        var woken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        waiter = woken;
        await Task.WhenAny(woken.Task, Task.Delay(duration));
        if (waiter == woken) waiter = null;
        kicked = false;
    }

    // MARK: 스레드

    /// <summary>다른 스레드에서 에이전트 스레드로 넘긴다.</summary>
    private void Post(Action action) => thread.BeginInvoke(action);

    /// <summary>에이전트 스레드에서 돌리고 그 결과를 기다린다.</summary>
    private Task<T> OnAgent<T>(Func<Task<T>> work) => thread.InvokeAsync(work).Task.Unwrap();
}
