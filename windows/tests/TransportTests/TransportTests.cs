using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TFDeck.Transport;
using Xunit;

namespace TFDeck.Tests;

/// <summary>루프백에서 접속을 하나 받는 상대</summary>
internal sealed class Peer : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);

    public Peer()
    {
        listener.Start();
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public async Task<DeckConnection> AcceptAsync()
    {
        var connection = new DeckConnection(await listener.AcceptSocketAsync().Soon());
        await connection.OpenAsync();
        return connection;
    }

    public void Stop() => listener.Stop();

    public void Dispose() => Stop();

    /// <summary>연결된 한 쌍</summary>
    public static async Task<(DeckConnection Client, DeckConnection Server, Peer Peer)> ConnectedPair()
    {
        var peer = new Peer();
        var client = new DeckConnection(new DeckEndpoint("127.0.0.1", peer.Port, false));
        await client.OpenAsync();
        return (client, await peer.AcceptAsync(), peer);
    }
}

public class TransportTests
{
    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    [Fact(DisplayName = "프레임은 4바이트 길이와 본문이다")]
    public void EncodeFrame()
    {
        Assert.Equal(new byte[] { 0, 0, 0, 2, (byte)'{', (byte)'}' }, Frame.Encode(Text("{}")));
        var e = Assert.Throws<TransportException>(() => Frame.Encode(new byte[Frame.MaxLength + 1]));
        Assert.Equal((TransportError.TooLarge, (Frame.MaxLength + 1).ToString(CultureInfo.InvariantCulture)), (e.Error, e.Detail));
    }

    [Fact(DisplayName = "나뉘어 오거나 붙어 와도 프레임으로 자른다")]
    public void ReadFrames()
    {
        var reader = new FrameReader();
        var bytes = Waiting.Concat(Frame.Encode(Text("first")), Frame.Encode(Text("second")));
        Assert.Empty(reader.Push(bytes[..3]));
        Assert.Equal(new[] { Text("first") }, reader.Push(bytes[3..12]));
        Assert.Equal(new[] { Text("second") }, reader.Push(bytes[12..]));
    }

    [Fact(DisplayName = "1 MiB 를 넘는다고 적힌 프레임은 받지 않는다")]
    public void RejectHugeFrame()
    {
        var reader = new FrameReader();
        var e = Assert.Throws<TransportException>(() => reader.Push(new byte[] { 0, 0x10, 0, 1 }));
        Assert.Equal((TransportError.TooLarge, (Frame.MaxLength + 1).ToString(CultureInfo.InvariantCulture)), (e.Error, e.Detail));
    }

    [Fact(DisplayName = "루프백에서 프레임을 주고받는다")]
    public async Task RoundTrip()
    {
        var (client, server, peer) = await Peer.ConnectedPair();
        try
        {
            await client.SendAsync(Text("하나"));
            await client.SendAsync(Text("둘"));
            Assert.Equal(Text("하나"), await server.ReceiveAsync().Soon());
            Assert.Equal(Text("둘"), await server.ReceiveAsync().Soon());

            await server.SendAsync(new byte[200_000]);
            Assert.Equal(200_000, (await client.ReceiveAsync().Soon()).Length);
        }
        finally
        {
            client.Close();
            server.Close();
            peer.Stop();
        }
    }

    [Fact(DisplayName = "기다리다 취소해도 그 뒤에 온 프레임을 잃지 않는다")]
    public async Task CancelledReceiveKeepsFrame()
    {
        var (client, server, peer) = await Peer.ConnectedPair();
        try
        {
            using var cancel = new CancellationTokenSource();
            var waiting = server.ReceiveAsync(cancel.Token);
            await Task.Delay(50);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.Soon());

            await client.SendAsync(Text("나중"));
            Assert.Equal(Text("나중"), await server.ReceiveAsync().Soon());
        }
        finally
        {
            client.Close();
            server.Close();
            peer.Stop();
        }
    }

    [Fact(DisplayName = "상대가 끊으면 받던 쪽이 closed 로 끝난다")]
    public async Task ClosedByPeer()
    {
        var (client, server, peer) = await Peer.ConnectedPair();
        try
        {
            var waiting = server.ReceiveAsync();
            client.Close();
            Assert.Equal(TransportError.Closed, (await Assert.ThrowsAsync<TransportException>(() => waiting.Soon())).Error);
        }
        finally
        {
            server.Close();
            peer.Stop();
        }
    }

    [Fact(DisplayName = "아무도 듣지 않는 포트에는 기다리지 않고 실패한다")]
    public async Task NobodyListening()
    {
        var peer = new Peer();
        var port = peer.Port;
        peer.Stop();
        await Task.Delay(100);

        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TransportException>(() =>
            new DeckConnection(new DeckEndpoint("127.0.0.1", port, false)).OpenAsync(TimeSpan.FromSeconds(5)));
        // Windows 는 거절당한 연결을 두 번 더 시도해 2초쯤 걸린다. 5초 시간 제한까지 기다리지만 않으면 된다.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"{clock.Elapsed} 걸렸다");
    }
}
