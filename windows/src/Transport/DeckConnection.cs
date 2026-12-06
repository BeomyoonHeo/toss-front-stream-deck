using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace TFDeck.Transport;

/// <summary>프레임을 주고받는 연결. session 은 이것만 안다.</summary>
public interface IFrameConnection
{
    Task SendAsync(byte[] body, CancellationToken cancel = default);

    /// <summary>
    /// 다음 프레임 본문. 받는 쪽은 한 번에 하나만 기다린다.
    /// 기다리다 취소되면 OperationCanceledException 을 던지고, 그 뒤에 온 프레임은 다음 호출이 받는다.
    /// </summary>
    Task<byte[]> ReceiveAsync(CancellationToken cancel = default);

    /// <summary>
    /// 이 뒤로 보내는 프레임을 암호화하고, 이 뒤로 꺼내는 프레임을 푼다.
    /// 태그가 틀린 프레임을 꺼내면 연결을 끊고 <see cref="TransportError.BadTag"/> 를 던진다.
    /// </summary>
    void StartEncrypting(byte[] sendKey, byte[] receiveKey);

    void Close();
}

/// <summary>접속할 덱</summary>
/// <param name="Discovered">mDNS 로 찾았으면 true 다 (Host 는 IPv4 주소). 직접 입력한 주소면 false 다.</param>
public sealed record DeckEndpoint(string Host, int Port, bool Discovered);

/// <summary>TCP 위의 프레임 연결. 받은 프레임은 꺼내 갈 때까지 쌓아 둔다.</summary>
public sealed class DeckConnection : IFrameConnection, IDisposable
{
    /// <summary>리스너가 받은 접속이면 이미 이어진 소켓</summary>
    private readonly Socket? accepted;

    // 아래 상태는 모두 gate 안에서만 만진다
    private readonly Lock gate = new();
    private Socket? socket;
    private string? remoteAddress;
    private bool closed;
    private readonly Queue<byte[]> frames = new();
    private TransportException? failure;
    private TaskCompletionSource<byte[]>? waiter;
    /// <summary>꺼내는 쪽에서 쓴다</summary>
    private FrameCipher? opener;

    /// <summary>암호화한 순서대로 나가야 하므로 암호화와 보낼 줄에 넣기를 이 잠금 안에서 한 번에 한다</summary>
    private readonly Lock sending = new();
    private FrameCipher? sealer;
    private readonly Channel<(byte[] Frame, TaskCompletionSource Sent)> outgoing =
        Channel.CreateUnbounded<(byte[], TaskCompletionSource)>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>읽는 쪽(ReadLoop)만 쓴다</summary>
    private readonly FrameReader reader = new();

    public DeckConnection(DeckEndpoint endpoint)
    {
        Endpoint = endpoint;
    }

    /// <summary>이미 이어진 소켓(리스너가 받은 접속)을 감싼다. <see cref="OpenAsync"/> 를 부르면 주고받기 시작한다.</summary>
    public DeckConnection(Socket connected)
    {
        accepted = connected;
        var remote = (IPEndPoint)connected.RemoteEndPoint!;
        Endpoint = new DeckEndpoint(Text(remote.Address), remote.Port, false);
    }

    /// <summary>접속하려는 곳. mDNS 로 찾았으면 Discovered 가 true 다.</summary>
    public DeckEndpoint Endpoint { get; }

    /// <summary>연결된 상대의 IP. 연결되기 전이면 null</summary>
    public string? RemoteAddress
    {
        get { lock (gate) return remoteAddress; }
    }

    /// <summary>연결될 때까지 기다린다. 상대가 없으면 다시 시도하지 않고 바로 실패한다.</summary>
    public async Task OpenAsync(TimeSpan? timeout = null, CancellationToken cancel = default)
    {
        Socket connected;
        try
        {
            connected = accepted ?? await ConnectAsync(timeout ?? TimeSpan.FromSeconds(5), cancel);
        }
        catch (TransportException e)
        {
            Fail(e);
            Shut();
            throw;
        }
        catch (OperationCanceledException)
        {
            Close();
            throw;
        }

        bool open;
        lock (gate)
        {
            open = !closed;
            if (open)
            {
                socket = connected;
                remoteAddress = (connected.RemoteEndPoint as IPEndPoint)?.Address is { } address ? Text(address) : null;
            }
        }
        if (!open)
        {
            // 여는 동안 닫았다
            connected.Dispose();
            throw new TransportException(TransportError.Closed);
        }
        _ = ReadLoop(connected);
        _ = WriteLoop(connected);
    }

    public Task SendAsync(byte[] body, CancellationToken cancel = default)
    {
        if (cancel.IsCancellationRequested) return Task.FromCanceled(cancel);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sending)
        {
            byte[] frame;
            try
            {
                frame = Frame.Encode(sealer?.Seal(body) ?? body);
            }
            catch (TransportException e)
            {
                return Task.FromException(e);
            }
            if (!outgoing.Writer.TryWrite((frame, sent))) return Task.FromException(CurrentFailure());
        }
        // 줄에 넣은 프레임은 취소해도 나간다. 암호화의 순번을 이미 썼기 때문이다.
        return sent.Task.WaitAsync(cancel);
    }

    public void StartEncrypting(byte[] sendKey, byte[] receiveKey)
    {
        lock (sending) sealer = new FrameCipher(sendKey);
        lock (gate) opener = new FrameCipher(receiveKey);
    }

    public async Task<byte[]> ReceiveAsync(CancellationToken cancel = default)
    {
        TaskCompletionSource<byte[]>? waiting = null;
        var forged = false;
        lock (gate)
        {
            cancel.ThrowIfCancellationRequested();
            if (frames.Count > 0)
            {
                if (Take() is { } body) return body;
                forged = true;
            }
            else if (failure is null)
            {
                if (waiter is not null) throw new InvalidOperationException("받는 쪽은 한 번에 하나만 기다린다");
                waiting = waiter = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        if (waiting is null)
        {
            if (forged) Shut();
            throw CurrentFailure();
        }
        using (cancel.Register(() =>
        {
            lock (gate)
            {
                if (waiter != waiting) return;
                waiter = null;
            }
            waiting.TrySetCanceled(cancel);
        }))
        {
            return await waiting.Task;
        }
    }

    public void Close()
    {
        lock (gate) closed = true;
        Fail(new TransportException(TransportError.Closed));
        Shut();
    }

    public void Dispose() => Close();

    private async Task<Socket> ConnectAsync(TimeSpan timeout, CancellationToken cancel)
    {
        // mDNS 로 찾은 덱은 IPv4 주소다. 직접 입력한 이름은 운영체제가 푼 주소를 차례로 시도한다.
        var address = IPAddress.TryParse(Endpoint.Host, out var parsed) ? parsed : null;
        var connecting = address is null
            ? new Socket(SocketType.Stream, ProtocolType.Tcp)
            : new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        connecting.NoDelay = true;
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timer.CancelAfter(timeout);
        try
        {
            if (address is null) await connecting.ConnectAsync(Endpoint.Host, Endpoint.Port, timer.Token);
            else await connecting.ConnectAsync(new IPEndPoint(address, Endpoint.Port), timer.Token);
            return connecting;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            connecting.Dispose();
            throw new TransportException(TransportError.Timeout);
        }
        catch (SocketException e)
        {
            // 상대가 없거나 막혔다. 기다리며 다시 시도하는 대신 실패로 본다.
            connecting.Dispose();
            throw new TransportException(TransportError.Failed, e.Message);
        }
        catch
        {
            connecting.Dispose();
            throw;
        }
    }

    private async Task ReadLoop(Socket connected)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var n = await connected.ReceiveAsync(buffer, SocketFlags.None);
                if (n == 0)
                {
                    Fail(new TransportException(TransportError.Closed));
                    return;
                }
                List<byte[]> got;
                try
                {
                    got = reader.Push(buffer.AsSpan(0, n));
                }
                catch (TransportException e)
                {
                    Fail(e);
                    Shut();
                    return;
                }
                Deliver(got);
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // 이쪽에서 닫았으면 이미 Closed 가 남아 있다
            Fail(new TransportException(TransportError.Failed, e.Message));
        }
    }

    private async Task WriteLoop(Socket connected)
    {
        await foreach (var (frame, sent) in outgoing.Reader.ReadAllAsync())
        {
            try
            {
                for (var written = 0; written < frame.Length;)
                {
                    written += await connected.SendAsync(frame.AsMemory(written), SocketFlags.None);
                }
                sent.TrySetResult();
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                Fail(new TransportException(TransportError.Failed, e.Message));
                Shut();
                sent.TrySetException(CurrentFailure());
            }
        }
    }

    private void Deliver(List<byte[]> got)
    {
        TaskCompletionSource<byte[]> waiting;
        byte[]? body;
        lock (gate)
        {
            foreach (var frame in got) frames.Enqueue(frame);
            if (waiter is null || frames.Count == 0) return;
            waiting = waiter;
            waiter = null;
            body = Take();
        }
        if (body is not null)
        {
            waiting.TrySetResult(body);
            return;
        }
        waiting.TrySetException(CurrentFailure());
        Shut();
    }

    /// <summary>
    /// 쌓인 프레임 하나를 꺼낸다. 암호화를 켰으면 푼다.
    /// 틀리면 null 이고, 부른 쪽이 gate 밖에서 소켓을 닫는다. gate 안에서 부른다.
    /// </summary>
    private byte[]? Take()
    {
        var frame = frames.Dequeue();
        if (opener is null) return frame;
        if (opener.Open(frame) is { } body) return body;
        frames.Clear();
        failure ??= new TransportException(TransportError.BadTag);
        return null;
    }

    /// <summary>처음 난 오류를 남기고, 기다리던 쪽에 그 오류를 알린다.</summary>
    private void Fail(TransportException error)
    {
        TaskCompletionSource<byte[]>? waiting;
        lock (gate)
        {
            failure ??= error;
            waiting = waiter;
            waiter = null;
        }
        waiting?.TrySetException(CurrentFailure());
    }

    /// <summary>남은 오류. 같은 예외 객체를 여러 곳에서 던지지 않도록 새로 만든다.</summary>
    private TransportException CurrentFailure()
    {
        lock (gate)
        {
            var f = failure ?? new TransportException(TransportError.Closed);
            return new TransportException(f.Error, f.Detail);
        }
    }

    /// <summary>더 보내지 않고 소켓을 닫는다. 몇 번 불러도 된다.</summary>
    private void Shut()
    {
        outgoing.Writer.TryComplete();
        Socket? s;
        lock (gate) s = socket;
        if (s is null) return;
        try
        {
            s.Shutdown(SocketShutdown.Both);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
        }
        s.Dispose();
    }

    /// <summary>뒤에 붙는 인터페이스 이름(…%en0)은 사람이 쓸 일이 없다</summary>
    private static string Text(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.ToString().Split('%')[0];
    }
}
