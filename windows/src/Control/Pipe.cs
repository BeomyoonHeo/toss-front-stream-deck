using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using TFDeck.Deck;

namespace TFDeck.Control;

/// <summary>
/// 설정 앱 ↔ 에이전트 통로. 이름 있는 파이프에 4바이트 길이(LE)와 JSON 본문을 주고받는다.
/// 설정 앱은 요청마다 id 를 붙이고, 에이전트는 같은 id 로 답한다. 구독한 연결에는 상태를 밀어 넣는다.
/// </summary>
public static class ControlPipe
{
    /// <summary>
    /// 이 사용자의 에이전트 파이프 이름. 파이프 이름은 컴퓨터 전체에서 하나라서 사용자 SID 를 붙인다.
    /// Windows 가 아니면(시험) 사용자 이름을 붙인다.
    /// </summary>
    public static string Name => "dev.tfdeck.win.agent." + User;

    /// <summary>에이전트가 떠 있는 동안 잡고 있는 뮤텍스 이름. 설정 앱은 이것으로 떠 있는지 본다.</summary>
    public static string MutexName => "dev.tfdeck.win.agent." + User;

    /// <summary>설정 앱이 에이전트를 끌 때 켜는 이벤트 이름</summary>
    public static string StopEventName => "dev.tfdeck.win.agent.stop." + User;

    /// <summary>알림 영역 아이콘에서 TF Deck 을 끝낼 때, 떠 있는 설정 앱에 닫으라고 켜는 이벤트 이름</summary>
    public static string AppQuitEventName => "dev.tfdeck.win.app.quit." + User;

    private static string User => OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().User!.Value : Environment.UserName;

    internal const int MaxMessage = 32 << 20;

    internal static async Task WriteAsync(Stream stream, SemaphoreSlim gate, byte[] body, CancellationToken cancel)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
        await gate.WaitAsync(cancel);
        try
        {
            await stream.WriteAsync(length, cancel);
            await stream.WriteAsync(body, cancel);
            await stream.FlushAsync(cancel);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>다음 메시지 본문. 상대가 닫았으면 null.</summary>
    internal static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken cancel)
    {
        var length = new byte[4];
        if (!await FillAsync(stream, length, cancel)) return null;
        var size = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (size < 0 || size > MaxMessage) throw new InvalidDataException($"메시지가 너무 크다: {size}");
        var body = new byte[size];
        return await FillAsync(stream, body, cancel) ? body : null;
    }

    private static async Task<bool> FillAsync(Stream stream, byte[] buffer, CancellationToken cancel)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancel);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }
}

/// <summary>파이프 위의 한 메시지. 요청·답에는 Id 가 있고, 상태에는 없다.</summary>
internal sealed record Envelope(int? Id = null, ControlRequest? Request = null, ControlReply? Reply = null, ControlState? State = null)
{
    public byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, Wire);

    public static Envelope? Decode(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<Envelope>(body, Wire);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions Wire = new(DeckJson.Options) { WriteIndented = false };
}

/// <summary>에이전트 쪽. 설정 앱의 연결을 받고, 구독한 연결 모두에 상태를 보낸다.</summary>
public sealed class ControlServer : IDisposable
{
    private readonly string name;
    private readonly Func<ControlRequest, Task<ControlReply>> handle;
    private readonly CancellationTokenSource stop = new();
    private readonly Lock gate = new();
    private readonly List<Client> subscribers = [];

    /// <param name="name">파이프 이름. 보통 <see cref="ControlPipe.Name"/>.</param>
    public ControlServer(string name, Func<ControlRequest, Task<ControlReply>> handle)
    {
        this.name = name;
        this.handle = handle;
    }

    public void Start() => _ = AcceptForever();

    /// <summary>구독한 설정 앱 모두에 상태를 보낸다.</summary>
    public void Publish(ControlState state)
    {
        var body = new Envelope(State: state).Encode();
        Client[] targets;
        lock (gate) targets = [.. subscribers];
        foreach (var client in targets) _ = client.SendAsync(body);
    }

    public void Dispose() => stop.Cancel();

    private async Task AcceptForever()
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = Create();
                await pipe.WaitForConnectionAsync(stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                await Task.Delay(200);
                continue;
            }
            _ = Serve(new Client(pipe));
        }
    }

    /// <summary>
    /// 같은 사용자만 열 수 있는 파이프. Windows 에서는 CurrentUserOnly 가 소유자와 권한을 이 사용자로만 둔다
    /// (따로 ACL 을 주면 .NET 이 받지 않는다). 다른 사용자는 열지 못한다.
    /// </summary>
    private NamedPipeServerStream Create() =>
        new(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | (OperatingSystem.IsWindows() ? PipeOptions.CurrentUserOnly : 0));

    private async Task Serve(Client client)
    {
        try
        {
            while (await ControlPipe.ReadAsync(client.Pipe, stop.Token) is { } body)
            {
                var envelope = Envelope.Decode(body);
                if (envelope is not { Id: { } id }) continue;
                if (envelope.Request is not { } request)
                {
                    _ = client.SendAsync(new Envelope(id, Reply: new ControlReply.Failed("알 수 없는 요청이에요")).Encode());
                    continue;
                }
                // 답을 주기 전에 구독자로 넣어, 처리하며 보내는 상태가 이 연결에도 가게 한다
                if (request is ControlRequest.Subscribe)
                {
                    lock (gate) { if (!subscribers.Contains(client)) subscribers.Add(client); }
                }
                _ = Answer(client, id, request);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException or ObjectDisposedException)
        {
        }
        finally
        {
            lock (gate) subscribers.Remove(client);
            client.Pipe.Dispose();
        }
    }

    private async Task Answer(Client client, int id, ControlRequest request)
    {
        ControlReply reply;
        try
        {
            reply = await handle(request);
        }
        catch (Exception e)
        {
            reply = new ControlReply.Failed($"처리하지 못했어요: {e.Message}");
        }
        await client.SendAsync(new Envelope(id, Reply: reply).Encode());
    }

    private sealed class Client(NamedPipeServerStream pipe)
    {
        private readonly SemaphoreSlim writing = new(1, 1);
        public NamedPipeServerStream Pipe { get; } = pipe;

        public async Task SendAsync(byte[] body)
        {
            try
            {
                await ControlPipe.WriteAsync(Pipe, writing, body, CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
            {
            }
        }
    }
}

/// <summary>설정 앱 쪽. 에이전트가 끝나면 다시 이어 구독한다.</summary>
public sealed class ControlClient : IDisposable
{
    private readonly string name;
    private readonly Action<ControlState> onState;
    private readonly Action onInterrupted;
    private readonly CancellationTokenSource stop = new();
    private readonly Lock gate = new();
    private readonly Dictionary<int, TaskCompletionSource<ControlReply>> waiting = [];
    private readonly SemaphoreSlim writing = new(1, 1);
    private NamedPipeClientStream? pipe;
    private int nextId;
    private bool subscribed;

    /// <summary>
    /// onState 와 onInterrupted 는 읽는 스레드에서 불린다. onInterrupted 는 에이전트와의 연결이 끊겼을 때다.
    /// 끊긴 뒤에는 다시 이어질 때까지 되풀이하고, 구독한 적이 있으면 다시 구독한다.
    /// </summary>
    public ControlClient(string name, Action<ControlState> onState, Action? onInterrupted = null)
    {
        this.name = name;
        this.onState = onState;
        this.onInterrupted = onInterrupted ?? (() => { });
    }

    public static readonly ControlReply Unreachable = new ControlReply.Failed("백그라운드 프로그램에 연결하지 못했어요");

    public async Task<ControlReply> SendAsync(ControlRequest request, CancellationToken cancel = default)
    {
        if (request is ControlRequest.Subscribe) subscribed = true;
        var stream = await ConnectAsync(TimeSpan.FromSeconds(2));
        if (stream is null) return Unreachable;
        var completion = new TaskCompletionSource<ControlReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id;
        lock (gate)
        {
            id = ++nextId;
            waiting[id] = completion;
        }
        try
        {
            await ControlPipe.WriteAsync(stream, writing, new Envelope(id, request).Encode(), cancel);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            lock (gate) waiting.Remove(id);
            return Unreachable;
        }
        using (cancel.Register(() => completion.TrySetCanceled()))
        {
            return await completion.Task;
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        pipe?.Dispose();
    }

    /// <summary>이어진 파이프. 이어지지 않으면 null.</summary>
    private async Task<NamedPipeClientStream?> ConnectAsync(TimeSpan timeout)
    {
        lock (gate) { if (pipe is { IsConnected: true }) return pipe; }
        var next = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | (OperatingSystem.IsWindows() ? PipeOptions.CurrentUserOnly : 0));
        try
        {
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timer.CancelAfter(timeout);
            await next.ConnectAsync(timer.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or TimeoutException or UnauthorizedAccessException)
        {
            next.Dispose();
            return null;
        }
        lock (gate)
        {
            if (pipe is { IsConnected: true })
            {
                next.Dispose();
                return pipe;
            }
            pipe = next;
        }
        _ = ReadForever(next);
        return next;
    }

    private async Task ReadForever(NamedPipeClientStream stream)
    {
        try
        {
            while (await ControlPipe.ReadAsync(stream, stop.Token) is { } body)
            {
                switch (Envelope.Decode(body))
                {
                    case { State: { } state }:
                        onState(state);
                        break;
                    case { Id: { } id, Reply: { } reply }:
                        TaskCompletionSource<ControlReply>? completion;
                        lock (gate) waiting.Remove(id, out completion);
                        completion?.TrySetResult(reply);
                        break;
                }
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidDataException or ObjectDisposedException)
        {
        }
        List<TaskCompletionSource<ControlReply>> orphans;
        lock (gate)
        {
            orphans = [.. waiting.Values];
            waiting.Clear();
            if (pipe == stream) pipe = null;
        }
        stream.Dispose();
        foreach (var orphan in orphans) orphan.TrySetResult(Unreachable);
        if (stop.IsCancellationRequested) return;
        onInterrupted();
        if (subscribed) await Resubscribe();
    }

    /// <summary>에이전트가 다시 뜨면 이어진다. 구독될 때까지 되풀이한다.</summary>
    private async Task Resubscribe()
    {
        var delay = TimeSpan.FromMilliseconds(500);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (await SendAsync(new ControlRequest.Subscribe()) is ControlReply.Ok) return;
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, TimeSpan.FromSeconds(5).Ticks));
        }
    }
}
