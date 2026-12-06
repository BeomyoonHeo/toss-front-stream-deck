using System.Text;
using TFDeck.Session;
using TFDeck.Transport;
using Xunit;
using static TFDeck.Tests.Examples;

namespace TFDeck.Tests;

/// <summary>프레임 암호화. 예제 값은 protocol/tools/encryption.py 로 따로 계산한 것이다.</summary>
public class EncryptionTests
{
    private static readonly (byte[] Handler, byte[] App) Keys = PairingMath.FrameKeys(
        ExampleKey, Fixture.Bytes("handler/hello.json", "nonce"), Fixture.Bytes("app/hello.json", "nonce"));

    /// <summary>한 방향의 예제 프레임을 순번대로</summary>
    private static List<(byte[] Body, byte[] Sealed)> Frames(string role) =>
        Fixture.Object("encryption.json")["frames"]!.AsArray()
            .Where(f => (string?)f!["from"] == role)
            .OrderBy(f => (int)f!["sequence"]!)
            .Select(f => (Encoding.UTF8.GetBytes((string)f!["body"]!), Convert.FromBase64String((string)f["frame"]!)))
            .ToList();

    [Fact(DisplayName = "방향마다의 키가 예제와 같다")]
    public void FrameKeys()
    {
        Assert.Equal(Fixture.Bytes("encryption.json", "handler_frame_key"), Keys.Handler);
        Assert.Equal(Fixture.Bytes("encryption.json", "app_frame_key"), Keys.App);
    }

    [Fact(DisplayName = "순번대로 암호화한 프레임이 예제와 같고, 풀면 본문이 나온다")]
    public void SealAndOpen()
    {
        foreach (var (role, key) in new[] { ("handler", Keys.Handler), ("app", Keys.App) })
        {
            var sealer = new FrameCipher(key);
            var opener = new FrameCipher(key);
            foreach (var frame in Frames(role))
            {
                var sealedFrame = sealer.Seal(frame.Body);
                Assert.Equal(frame.Sealed, sealedFrame);
                Assert.Equal(frame.Body, opener.Open(sealedFrame));
            }
        }
    }

    [Fact(DisplayName = "태그가 틀리거나 짧으면 풀지 않는다")]
    public void Rejects()
    {
        var sealer = new FrameCipher(Keys.Handler);
        var sealedFrame = sealer.Seal("""{"type":"ping"}"""u8.ToArray());
        var other = new FrameCipher(Keys.App);
        Assert.Null(other.Open(sealedFrame));
        var changed = (byte[])sealedFrame.Clone();
        changed[0] ^= 1;
        var same = new FrameCipher(Keys.Handler);
        Assert.Null(same.Open(changed));
        var shortFrame = new FrameCipher(Keys.Handler);
        Assert.Null(shortFrame.Open(new byte[15]));
    }

    [Fact(DisplayName = "암호화를 켠 연결은 예제와 같은 프레임을 주고받는다")]
    public async Task Wire()
    {
        using var deck = new FakeDeck();
        var client = new DeckConnection(new DeckEndpoint("127.0.0.1", deck.Port, false));
        deck.Client = client;
        await client.OpenAsync();
        await deck.AcceptAsync();
        client.StartEncrypting(Keys.Handler, Keys.App);

        foreach (var (handler, app) in Frames("handler").Zip(Frames("app")))
        {
            await client.SendAsync(handler.Body);
            Assert.Equal(handler.Sealed, await deck.Connection.ReceiveAsync().Soon());
            await deck.Connection.SendAsync(app.Sealed);
            Assert.Equal(app.Body, await client.ReceiveAsync().Soon());
        }
    }

    [Fact(DisplayName = "같은 프레임을 다시 보내면 badTag 로 끊긴다")]
    public async Task Replay()
    {
        using var deck = new FakeDeck();
        var client = new DeckConnection(new DeckEndpoint("127.0.0.1", deck.Port, false));
        deck.Client = client;
        await client.OpenAsync();
        await deck.AcceptAsync();
        client.StartEncrypting(Keys.Handler, Keys.App);

        var first = Frames("app")[0];
        await deck.Connection.SendAsync(first.Sealed);
        await deck.Connection.SendAsync(first.Sealed);
        Assert.Equal(first.Body, await client.ReceiveAsync().Soon());
        var e = await Assert.ThrowsAsync<TransportException>(() => client.ReceiveAsync().Soon());
        Assert.Equal(TransportError.BadTag, e.Error);
    }
}
