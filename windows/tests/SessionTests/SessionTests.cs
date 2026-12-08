using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using TFDeck.Deck;
using TFDeck.Session;
using TFDeck.Transport;
using Xunit;
using static TFDeck.Tests.Examples;
using static TFDeck.Tests.Sessions;

namespace TFDeck.Tests;

internal static class Flows
{
    /// <summary>hello 와 auth 까지 하고 그 결과를 돌려준다.</summary>
    public static async Task<Greeting> GreetAndAuthenticate(DeckSession session)
    {
        var greeting = await session.GreetAsync();
        await session.AuthenticateAsync(greeting, ExampleKey);
        return greeting;
    }

    public static async Task DeckSaysHelloAndAuth(FakeDeck deck)
    {
        await deck.Expect("handler/hello.json");
        await deck.Send("app/hello.json");
        await deck.Expect("handler/auth.json");
        await deck.Send("app/auth.json");
        deck.Encrypt();
    }

    /// <summary>연결 직후 맨 먼저 오는 화면 상태. 시험의 Content 는 화면이 켜져 있다.</summary>
    public static async Task ExpectScreenOn(FakeDeck deck) =>
        JsonAssert.Equal(new JsonObject { ["type"] = "power", ["screen_on"] = true }, await deck.Receive());

    /// <summary>페어링이 끝난 뒤 새 키로 auth 를 주고받고 암호화를 켠다. 그 전에 보낸 ping 은 건너뛴다.</summary>
    public static async Task DeckAuthAfterPairing(FakeDeck deck)
    {
        var key = Fixture.Bytes("pairing.json", "key");
        var handlerNonce = Fixture.Bytes("handler/hello.json", "nonce");
        var appNonce = Fixture.Bytes("app/hello.json", "nonce");
        var message = await deck.Receive();
        while ((string?)message["type"] == "ping") message = await deck.Receive();
        Assert.Equal("auth", (string?)message["type"]);
        Assert.Equal(Convert.ToBase64String(PairingMath.Mac(key, "handler", appNonce, handlerNonce)), (string?)message["mac"]);
        await deck.Send(new JsonObject { ["type"] = "auth", ["mac"] = Convert.ToBase64String(PairingMath.Mac(key, "app", handlerNonce, appNonce)) });
        deck.Encrypt(key);
    }

    /// <summary>공개 키를 밝히는 데까지 덱 쪽을 진행한다.</summary>
    public static async Task DeckUntilReveal(FakeDeck deck)
    {
        await deck.Expect("handler/hello.json");
        await deck.Send("app/hello.json");
        await deck.Expect("handler/pair_begin.json");
        await deck.Send("app/pair_public.json");
        await deck.Expect("handler/pair_reveal.json");
    }

    /// <summary>hello·auth 를 마치고 layout, update, media 를 받은 상태의 세션</summary>
    public static async Task<(FakeDeck Deck, ChannelWriter<Outbound> Push, Task Flow)> Connected(Handlers handlers, bool deckHasLayout = true)
    {
        var (session, deck) = await Connect();
        var outbound = Channel.CreateUnbounded<Outbound>();
        var flow = Task.Run(async () =>
        {
            var greeting = await GreetAndAuthenticate(session);
            await session.RunAsync(greeting, false, new Content(ExampleLayout, [ExampleUpdate], null), outbound.Reader, handlers);
        });
        await deck.Expect("handler/hello.json");
        var hello = Fixture.Object("app/hello.json");
        hello["layout_hash"] = deckHasLayout ? Codec.Hash(ExampleLayout) : null;
        await deck.Send(hello);
        await deck.Expect("handler/auth.json");
        await deck.Send("app/auth.json");
        deck.Encrypt();
        await ExpectScreenOn(deck);
        if (!deckHasLayout) Assert.Equal("layout", (string?)(await deck.Receive())["type"]);
        await deck.Expect("handler/update.json");
        await deck.Expect("handler/media_none.json");
        return (deck, outbound.Writer, flow);
    }
}

/// <summary>접속과 인증</summary>
public class Connecting
{
    [Fact(DisplayName = "hello 와 auth 가 예제와 같다")]
    public async Task HelloAndAuth()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(() => Flows.GreetAndAuthenticate(session));

        await Flows.DeckSaysHelloAndAuth(deck);
        Assert.Equal("3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30", (await flow.Soon()).Device.DeviceId);
    }

    [Fact(DisplayName = "덱의 auth 가 틀리면 auth_failed 를 보내고 끝낸다")]
    public async Task WrongDeck()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(() => Flows.GreetAndAuthenticate(session));

        await deck.Expect("handler/hello.json");
        await deck.Send("app/hello.json");
        await deck.Expect("handler/auth.json");
        await deck.Send(new JsonObject { ["type"] = "auth", ["mac"] = Convert.ToBase64String(new byte[32]) });

        Assert.Equal("auth_failed", (string?)(await deck.Receive())["code"]);
        Assert.Equal(SessionError.AuthFailed, (await Assert.ThrowsAsync<SessionException>(() => flow.Soon())).Error);
    }

    [Fact(DisplayName = "덱이 error 로 거절하면 그 code 로 끝난다")]
    public async Task RefusedByDeck()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(() => Flows.GreetAndAuthenticate(session));

        await deck.Expect("handler/hello.json");
        await deck.Send("app/hello.json");
        await deck.Expect("handler/auth.json");
        await deck.Send(new JsonObject { ["type"] = "error", ["code"] = "not_paired", ["message"] = "먼저 페어링해야 한다" });

        var e = await Assert.ThrowsAsync<SessionException>(() => flow.Soon());
        Assert.Equal((SessionError.Refused, "not_paired", "먼저 페어링해야 한다"), (e.Error, e.Code, e.Detail));
    }

    [Fact(DisplayName = "protocol 이 다른 덱은 unsupported_protocol 로 끝낸다")]
    public async Task OtherProtocol()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(() => session.GreetAsync());

        await deck.Expect("handler/hello.json");
        var hello = Fixture.Object("app/hello.json");
        hello["protocol"] = 2;
        await deck.Send(hello);

        Assert.Equal("unsupported_protocol", (string?)(await deck.Receive())["code"]);
        var e = await Assert.ThrowsAsync<SessionException>(() => flow.Soon());
        Assert.Equal((SessionError.UnsupportedProtocol, 2), (e.Error, e.Version));
    }

    [Theory(DisplayName = "auth 뒤에 암호화하지 않았거나 틀린 프레임이 오면 badTag 로 끊는다")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlainAfterAuth(bool forged)
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var pressed = false;
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(
                greeting, false, new Content(ExampleLayout, [], null),
                Channel.CreateUnbounded<Outbound>().Reader, new Handlers { Pressed = _ => pressed = true });
        });

        await deck.Expect("handler/hello.json");
        await deck.Send("app/hello.json");
        await deck.Expect("handler/auth.json");
        await deck.Send("app/auth.json");
        // 덱 쪽은 암호화를 켜지 않았다
        var press = Fixture.Data("app/press.json");
        await deck.Connection.SendAsync(forged ? Waiting.Concat(press, new byte[16]) : press);

        Assert.Equal(TransportError.BadTag, (await Assert.ThrowsAsync<TransportException>(() => flow.Soon())).Error);
        Assert.False(pressed, "암호화하지 않은 누름을 처리했다");
    }
}

/// <summary>코드 페어링</summary>
public class Pairing
{
    [Fact(DisplayName = "예제와 같은 메시지를 보내고, 양쪽이 승인하면 예제의 키를 돌려준다")]
    public async Task BothApprove()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var codes = Channel.CreateUnbounded<string>();
        var flow = Task.Run(async () => await session.PairAsync(await session.GreetAsync(), (code, _) =>
        {
            codes.Writer.TryWrite(code);
            return Task.FromResult(true);
        }));

        await Flows.DeckUntilReveal(deck);
        Assert.Equal(Fixture.String("pairing.json", "code"), await codes.Reader.ReadAsync().Soon());
        await deck.Expect("handler/pair_confirm.json");
        await deck.Send("app/pair_result.json");
        await Flows.DeckAuthAfterPairing(deck);

        Assert.Equal(Fixture.Bytes("pairing.json", "key"), await flow.Soon());
        // 새 키로 암호화를 켰으니 암호화한 프레임이 오간다
        await deck.Send("app/pong.json");
    }

    [Fact(DisplayName = "사람의 답을 기다리는 동안 ping 을 보낸다")]
    public async Task PingsWhileWaiting()
    {
        var (session, deck) = await Connect(new Timing(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1)));
        using var closing = deck;
        var flow = Task.Run(async () => await session.PairAsync(await session.GreetAsync(), async (_, cancel) =>
        {
            try
            {
                await Task.Delay(1500, cancel);
            }
            catch (OperationCanceledException)
            {
            }
            return true;
        }));

        await Flows.DeckUntilReveal(deck);
        var pings = 0;
        while (true)
        {
            var message = await deck.Receive();
            if ((string?)message["type"] == "pair_confirm") break;
            Assert.Equal("ping", (string?)message["type"]);
            pings += 1;
            await deck.Send("app/pong.json");
        }
        await deck.Send("app/pair_result.json");
        // 승인 전에 온 ping 의 답이 auth 보다 먼저 간다
        await deck.Send("app/pong.json");
        await Flows.DeckAuthAfterPairing(deck);

        // 확인은 침묵 한도(1초)보다 오래 걸렸지만 pong 이 오가서 끊기지 않았다
        Assert.Equal(32, (await flow.Soon()).Length);
        Assert.True(pings >= 10, $"ping 이 {pings}번뿐이다");
    }

    [Fact(DisplayName = "덱에서 거절하면 PC 의 확인을 거두고 pairingRejected 다")]
    public async Task DeckRejects()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var events = Channel.CreateUnbounded<string>();
        var flow = Task.Run(async () => await session.PairAsync(await session.GreetAsync(), async (_, cancel) =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancel);
            }
            catch (OperationCanceledException)
            {
                events.Writer.TryWrite("거둠");
            }
            return false;
        }));

        await Flows.DeckUntilReveal(deck);
        await deck.Send(new JsonObject { ["type"] = "pair_result", ["accepted"] = false });

        Assert.Equal(SessionError.PairingRejected, (await Assert.ThrowsAsync<SessionException>(() => flow.Soon())).Error);
        Assert.Equal("거둠", await events.Reader.ReadAsync().Soon());
    }

    [Fact(DisplayName = "PC 에서 거절하면 pair_rejected 를 보낸다")]
    public async Task PersonRejects()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(async () => await session.PairAsync(await session.GreetAsync(), (_, _) => Task.FromResult(false)));

        await Flows.DeckUntilReveal(deck);
        Assert.Equal("pair_rejected", (string?)(await deck.Receive())["code"]);
        Assert.Equal(SessionError.PairingCancelled, (await Assert.ThrowsAsync<SessionException>(() => flow.Soon())).Error);
    }

    [Fact(DisplayName = "PC 가 승인하기 전에 온 승인은 받지 않는다")]
    public async Task EarlyApproval()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(async () => await session.PairAsync(await session.GreetAsync(), async (_, cancel) =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancel);
            }
            catch (OperationCanceledException)
            {
            }
            return true;
        }));

        await Flows.DeckUntilReveal(deck);
        await deck.Send("app/pair_result.json");

        Assert.Equal("bad_message", (string?)(await deck.Receive())["code"]);
        await Assert.ThrowsAsync<SessionException>(() => flow.Soon());
    }

    [Fact(DisplayName = "곡선 위의 점이 아닌 공개 키는 pair_failed 로 끝낸다")]
    public async Task BadPublicKey()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(async () => await session.PairAsync(await session.GreetAsync(), (_, _) => Task.FromResult(true)));

        await deck.Expect("handler/hello.json");
        await deck.Send("app/hello.json");
        await deck.Expect("handler/pair_begin.json");
        var key = Fixture.Bytes("app/pair_public.json", "public_key");
        key[64] ^= 1;
        await deck.Send(new JsonObject { ["type"] = "pair_public", ["public_key"] = Convert.ToBase64String(key) });

        Assert.Equal("pair_failed", (string?)(await deck.Receive())["code"]);
        await Assert.ThrowsAsync<SessionException>(() => flow.Soon());
    }
}

/// <summary>연결된 동안</summary>
public class Running
{
    [Fact(DisplayName = "layout, update, media 를 보내고 need_assets 와 press 를 처리한다")]
    public async Task FullExchange()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var presses = Channel.CreateUnbounded<string>();
        var iconHash = Fixture.String("handler/asset.json", "hash");
        var icon = Fixture.Bytes("handler/asset.json", "data");
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(
                greeting, false, new Content(ExampleLayout, [ExampleUpdate], ExampleMedia), outbound.Reader,
                new Handlers { Asset = hash => hash == iconHash ? icon : null, Pressed = id => presses.Writer.TryWrite(id) });
        });

        await Flows.DeckSaysHelloAndAuth(deck);
        await Flows.ExpectScreenOn(deck);
        // app/hello.json 의 layout_hash("b7e2")는 이 layout 의 해시가 아니라서 layout 이 간다
        var layout = await deck.Receive();
        Assert.Equal(Codec.Hash(ExampleLayout), (string?)layout["hash"]);
        layout["hash"] = "b7e2";
        JsonAssert.Equal(Fixture.Object("handler/layout.json"), layout);
        await deck.Expect("handler/update.json");
        await deck.Expect("handler/media.json");

        // 두 번째 해시는 가진 것이 없어서 첫 번째만 간다
        await deck.Send("app/need_assets.json");
        await deck.Expect("handler/asset.json");

        await deck.Send("app/press.json");
        Assert.Equal("browser", await presses.Reader.ReadAsync().Soon());

        outbound.Writer.TryWrite(new Outbound.UpdateOut(new Update("volume", new Appearance(), [Field.Value])));
        await deck.Expect("handler/update_reset.json");
        outbound.Writer.TryWrite(new Outbound.MediaOut(null));
        await deck.Expect("handler/media_none.json");

        outbound.Writer.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "시스템 위젯의 값은 layout 다음에 다시 보내고, 바뀌면 또 보낸다")]
    public async Task StatsAfterLayout()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var layout = new Layout(0, 3, 5, "vfd", [[new LayoutKey("system", 0, 0, 3, 2, system: true)]]);
        Stat[] stats = [new("cpu", "CPU", "12%", 0.12), new("temperature", "온도", "51°C", 0.51), new("power", "전력", "6W")];
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(greeting, false, new Content(layout, [], null, stats), outbound.Reader, new Handlers());
        });

        await Flows.DeckSaysHelloAndAuth(deck);
        await Flows.ExpectScreenOn(deck);
        var sent = await deck.Receive();
        sent["hash"] = "c3d9";
        JsonAssert.Equal(Fixture.Object("handler/layout_system.json"), sent);
        await deck.Expect("handler/media_none.json");
        await deck.Expect("handler/stats.json");

        outbound.Writer.TryWrite(new Outbound.StatsOut(stats));
        await deck.Expect("handler/stats.json");
        outbound.Writer.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "화면 상태는 연결 직후 layout 보다 먼저 보내고, 바뀌면 또 보낸다")]
    public async Task PowerFirst()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(greeting, false, new Content(ExampleLayout, [], null, ScreenOn: false), outbound.Reader, new Handlers());
        });

        await Flows.DeckSaysHelloAndAuth(deck);
        await deck.Expect("handler/power.json");
        Assert.Equal("layout", (string?)(await deck.Receive())["type"]);
        await deck.Expect("handler/media_none.json");

        outbound.Writer.TryWrite(new Outbound.PowerOut(true));
        await Flows.ExpectScreenOn(deck);
        outbound.Writer.TryWrite(new Outbound.PowerOut(false));
        await deck.Expect("handler/power.json");
        outbound.Writer.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "덱 메뉴의 방향 바꾸기를 넘긴다")]
    public async Task Rotate()
    {
        var turns = Channel.CreateUnbounded<int>();
        var (deck, push, flow) = await Flows.Connected(new Handlers { Rotate = rotation => turns.Writer.TryWrite(rotation) });
        using var closing = deck;

        await deck.Send("app/rotate.json");
        Assert.Equal(270, await turns.Reader.ReadAsync().Soon());
        push.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "덱이 같은 layout 을 갖고 있으면 다시 보내지 않는다")]
    public async Task SameLayout()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(greeting, false, new Content(ExampleLayout, [ExampleUpdate], null), outbound.Reader, new Handlers());
        });

        await deck.Expect("handler/hello.json");
        var hello = Fixture.Object("app/hello.json");
        hello["layout_hash"] = Codec.Hash(ExampleLayout);
        await deck.Send(hello);
        await deck.Expect("handler/auth.json");
        await deck.Send("app/auth.json");
        deck.Encrypt();

        await Flows.ExpectScreenOn(deck);
        await deck.Expect("handler/update.json");
        outbound.Writer.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "방금 페어링했으면 해시가 같아도 layout 을 보낸다")]
    public async Task LayoutAfterPairing()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(greeting, true, new Content(ExampleLayout, [], null), outbound.Reader, new Handlers());
        });

        await deck.Expect("handler/hello.json");
        var hello = Fixture.Object("app/hello.json");
        hello["layout_hash"] = Codec.Hash(ExampleLayout);
        await deck.Send(hello);
        await deck.Expect("handler/auth.json");
        await deck.Send("app/auth.json");
        deck.Encrypt();

        await Flows.ExpectScreenOn(deck);
        Assert.Equal("layout", (string?)(await deck.Receive())["type"]);
        outbound.Writer.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "pong 이 오지 않으면 침묵 한도 뒤에 끊는다")]
    public async Task SilentDeck()
    {
        var (session, deck) = await Connect(new Timing(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500)));
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(greeting, false, new Content(ExampleLayout, [], null), outbound.Reader, new Handlers());
        });

        await Flows.DeckSaysHelloAndAuth(deck);
        var clock = Stopwatch.StartNew();
        Assert.Equal(SessionError.Silent, (await Assert.ThrowsAsync<SessionException>(() => flow.Soon())).Error);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"{clock.Elapsed} 걸렸다");
    }

    [Fact(DisplayName = "ping 을 보내고 pong 을 받기까지 걸린 시간을 알린다")]
    public async Task RoundTrip()
    {
        var (session, deck) = await Connect(new Timing(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(5)));
        using var closing = deck;
        var outbound = Channel.CreateUnbounded<Outbound>();
        var times = Channel.CreateUnbounded<TimeSpan>();
        var flow = Task.Run(async () =>
        {
            var greeting = await Flows.GreetAndAuthenticate(session);
            await session.RunAsync(
                greeting, false, new Content(ExampleLayout, [], null), outbound.Reader,
                new Handlers { Pong = rtt => times.Writer.TryWrite(rtt) });
        });

        await Flows.DeckSaysHelloAndAuth(deck);
        while ((string?)(await deck.Receive())["type"] != "ping")
        {
        }
        await Task.Delay(80);
        await deck.Send("app/pong.json");
        var rtt = await times.Reader.ReadAsync().Soon();
        Assert.True(rtt >= TimeSpan.FromMilliseconds(80) && rtt < TimeSpan.FromSeconds(1), $"{rtt}");
        outbound.Writer.Complete();
        try
        {
            await flow.Soon();
        }
        catch
        {
        }
    }

    [Fact(DisplayName = "앨범 그림은 곡 정보보다 먼저 보내고, 한 연결에서 같은 그림은 다시 보내지 않는다")]
    public async Task ArtBeforeMedia()
    {
        var art = ExampleMedia.Art!;
        byte[] picture = [1, 2, 3];
        var (deck, push, flow) = await Flows.Connected(new Handlers { Asset = hash => hash == art ? picture : null });
        using var closing = deck;

        push.TryWrite(new Outbound.MediaOut(ExampleMedia));
        var asset = await deck.Receive();
        Assert.True((string?)asset["type"] == "asset" && (string?)asset["hash"] == art);
        Assert.Equal(Convert.ToBase64String(picture), (string?)asset["data"]);
        await deck.Expect("handler/media.json");

        // 같은 곡의 재생 위치만 바뀌어도 media 는 다시 가지만 그림은 다시 가지 않는다
        push.TryWrite(new Outbound.MediaOut(ExampleMedia));
        await deck.Expect("handler/media.json");

        push.Complete();
        await flow.Soon();
    }
}

/// <summary>대기 화면 파일</summary>
public class IdleChunks
{
    private static Handlers Chunks() => new()
    {
        Chunk = (hash, offset, length) =>
            hash == ExampleLayout.Idle?.File?.Hash ? ExampleIdleFile.Skip(offset).Take(length).ToArray() : null,
    };

    [Fact(DisplayName = "need_chunk 하나에 그 위치부터의 chunk 하나로 답한다")]
    public async Task ServesChunks()
    {
        var (deck, push, flow) = await Flows.Connected(Chunks());
        using var closing = deck;

        await deck.Send("app/need_chunk_rest.json");
        await deck.Expect("handler/chunk_rest.json");
        await deck.Send("app/need_chunk.json");
        var whole = await deck.Receive();
        Assert.Equal(0, (int)whole["offset"]!);
        Assert.Equal(ExampleIdleFile, Convert.FromBase64String((string)whole["data"]!));

        push.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "지금 layout 의 파일이 아니거나 파일 끝 이후를 달라면 답하지 않는다")]
    public async Task IgnoresWrongRequests()
    {
        var presses = Channel.CreateUnbounded<string>();
        var handlers = Chunks();
        handlers.Pressed = id => presses.Writer.TryWrite(id);
        var (deck, push, flow) = await Flows.Connected(handlers);
        using var closing = deck;

        // 덱의 메시지는 순서대로 처리되므로, 누름이 전해졌으면 그 앞의 요청에 답했을 것은 이미 보냈다.
        // 그 뒤에 보낸 media 가 바로 오면 아무 답도 없었던 것이다.
        async Task ExpectNoAnswer()
        {
            await deck.Send("app/press.json");
            await presses.Reader.ReadAsync().Soon();
            push.TryWrite(new Outbound.MediaOut(null));
            JsonAssert.Equal(Fixture.Object("handler/media_none.json"), await deck.Receive());
        }
        var file = ExampleLayout.Idle!.File!;

        await deck.Send(new JsonObject { ["type"] = "need_chunk", ["hash"] = new string('0', 64), ["offset"] = 0 });
        await deck.Send(new JsonObject { ["type"] = "need_chunk", ["hash"] = file.Hash, ["offset"] = file.Size });
        await deck.Send(new JsonObject { ["type"] = "need_chunk", ["hash"] = file.Hash, ["offset"] = -1 });
        await ExpectNoAnswer();

        // 대기 화면 파일이 없는 layout 으로 바꾸면 이전 파일도 주지 않는다
        var plain = ExampleLayout with { Idle = null };
        push.TryWrite(new Outbound.ContentOut(new Content(plain, [], null)));
        Assert.Equal("layout", (string?)(await deck.Receive())["type"]);
        await deck.Expect("handler/media_none.json");
        await deck.Send("app/need_chunk.json");
        await ExpectNoAnswer();

        push.Complete();
        await flow.Soon();
    }
}

/// <summary>덱에서 편집</summary>
public class DeckEditing
{
    [Fact(DisplayName = "기준 해시가 맞으면 넘기고, 받아들이면 edit_result 다음에 새 layout 과 상태를 보낸다")]
    public async Task Accepted()
    {
        var edits = Channel.CreateUnbounded<IReadOnlyList<IReadOnlyList<Placement>>>();
        var modes = Channel.CreateUnbounded<bool>();
        var (deck, push, flow) = await Flows.Connected(new Handlers
        {
            Editing = active => modes.Writer.TryWrite(active),
            Edited = pages => edits.Writer.TryWrite(pages),
        });
        using var closing = deck;

        await deck.Send("app/editing.json");
        Assert.True(await modes.Reader.ReadAsync().Soon());

        var edit = Fixture.Object("app/edit.json");
        edit["base"] = Codec.Hash(ExampleLayout);
        await deck.Send(edit);
        var pages = await edits.Reader.ReadAsync().Soon();
        Assert.Equal(new[] { new[] { "volume", "cpu", "browser", "music" }, new[] { "memory" } }, pages.Select(p => p.Select(k => k.Id).ToArray()).ToArray());

        var next = ExampleLayout with { Pages = ExampleLayout.Pages.SetItem(0, ExampleLayout.Pages[0].RemoveAt(2)) };
        push.TryWrite(new Outbound.Edited(new Content(next, [ExampleUpdate], ExampleMedia)));
        await deck.Expect("handler/edit_result.json");
        var layout = await deck.Receive();
        Assert.Equal(Codec.Hash(next), (string?)layout["hash"]);
        await deck.Expect("handler/update.json");
        await deck.Expect("handler/media.json");

        // 이제 새 layout 이 기준이라 이전 기준의 edit 는 늦은 것이다
        await deck.Send(edit);
        await deck.Expect("handler/edit_result_stale.json");

        push.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "기준 해시가 다르면 stale 로, 배치가 틀리면 invalid 로 거절한다")]
    public async Task Rejected()
    {
        var edits = Channel.CreateUnbounded<IReadOnlyList<IReadOnlyList<Placement>>>();
        var (deck, push, flow) = await Flows.Connected(new Handlers { Edited = pages => edits.Writer.TryWrite(pages) });
        using var closing = deck;

        await deck.Send("app/edit.json");
        await deck.Expect("handler/edit_result_stale.json");

        var edit = Fixture.Object("app/edit.json");
        edit["base"] = Codec.Hash(ExampleLayout);
        await deck.Send(edit);
        await edits.Reader.ReadAsync().Soon();
        push.TryWrite(new Outbound.Edited(null));
        JsonAssert.Equal(new JsonObject { ["type"] = "edit_result", ["accepted"] = false, ["reason"] = "invalid" }, await deck.Receive());

        push.Complete();
        await flow.Soon();
    }
}

public class Mirroring
{
    [Fact(DisplayName = "덱의 미러링 요청을 넘기고, 목록과 상태와 프레임을 예제대로 보낸다")]
    public async Task RequestsAndReplies()
    {
        var requests = Channel.CreateUnbounded<MirrorRequest>();
        var (deck, push, flow) = await Flows.Connected(new Handlers { Mirror = request => requests.Writer.TryWrite(request) });
        using var closing = deck;

        foreach (var name in new[] { "app/mirror_sources.json", "app/mirror_start.json", "app/mirror_ack.json", "app/mirror_stop.json" })
        {
            await deck.Send(name);
        }
        Assert.Equal<MirrorRequest>(new MirrorRequest.Sources(), await requests.Reader.ReadAsync().Soon());
        Assert.Equal<MirrorRequest>(new MirrorRequest.Start(1, "display:1", 1280), await requests.Reader.ReadAsync().Soon());
        Assert.Equal<MirrorRequest>(new MirrorRequest.Ack(1, 0), await requests.Reader.ReadAsync().Soon());
        Assert.Equal<MirrorRequest>(new MirrorRequest.Stop(1), await requests.Reader.ReadAsync().Soon());

        push.TryWrite(new Outbound.MirrorOut(new MirrorMessage.Sources(false, [])));
        push.TryWrite(new Outbound.MirrorOut(new MirrorMessage.Playing(1, 1280, 832)));
        push.TryWrite(new Outbound.MirrorOut(new MirrorMessage.Frame(1, 0, true, Fixture.Bytes("handler/mirror_frame.json", "data"))));
        await deck.Expect("handler/mirror_sources_denied.json");
        await deck.Expect("handler/mirror_state.json");
        await deck.Expect("handler/mirror_frame.json");
        push.Complete();
        await flow.Soon();
    }
}

/// <summary>덱 앱 업데이트</summary>
public class AppUpdates
{
    /// <summary>덱 앱 조각을 꺼내 주고, 덱이 알려 온 것을 모은다</summary>
    private static (Handlers, ChannelReader<UpdateProgress>) Updates()
    {
        var progress = Channel.CreateUnbounded<UpdateProgress>();
        return (new Handlers
        {
            AppChunk = (offset, length) => ExampleAppFile.Skip(offset).Take(length).ToArray(),
            Updating = p => progress.Writer.TryWrite(p),
        }, progress.Reader);
    }

    private static JsonObject NeedApp(int offset) => new() { ["type"] = "need_chunk", ["hash"] = ExampleApp.Hash, ["offset"] = offset };

    [Fact(DisplayName = "덱 앱을 보내고 need_chunk 에 조각으로 답하며, 덱이 알려 온 것을 넘긴다")]
    public async Task SendsApp()
    {
        var (handlers, progress) = Updates();
        var (deck, push, flow) = await Flows.Connected(handlers);
        using var closing = deck;

        push.TryWrite(new Outbound.AppUpdateOut(ExampleApp));
        await deck.Expect("handler/app_update.json");
        await deck.Send(NeedApp(0));
        var whole = await deck.Receive();
        Assert.Equal((ExampleApp.Hash, 0), ((string?)whole["hash"], (int)whole["offset"]!));
        Assert.Equal(ExampleAppFile, Convert.FromBase64String((string)whole["data"]!));
        Assert.Equal<UpdateProgress>(new UpdateProgress.Received(0), await progress.ReadAsync().Soon());

        await deck.Send("app/app_update_failed.json");
        Assert.Equal<UpdateProgress>(new UpdateProgress.Failed("덱 앱을 설치하지 못했어요"), await progress.ReadAsync().Soon());
        await deck.Send("app/app_update_status.json");
        Assert.Equal<UpdateProgress>(new UpdateProgress.Installing(), await progress.ReadAsync().Soon());

        push.Complete();
        await flow.Soon();
    }

    [Fact(DisplayName = "통신 규격이 다른 덱은 greet 에서 거절하지 않고, 부른 쪽이 refuse 하면 unsupported_protocol 이다")]
    public async Task RefuseOther()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var flow = Task.Run(async () =>
        {
            var greeting = await session.GreetAsync(otherProtocol: true);
            Assert.True(greeting.OtherProtocol);
            throw await session.RefuseAsync(greeting);
        });
        await deck.Expect("handler/hello.json");
        var hello = Fixture.Object("app/hello.json");
        hello["protocol"] = 5;
        await deck.Send(hello);
        Assert.Equal("unsupported_protocol", (string?)(await deck.Receive())["code"]);
        var e = await Assert.ThrowsAsync<SessionException>(() => flow.Soon());
        Assert.Equal((SessionError.UnsupportedProtocol, 5), (e.Error, e.Version));
    }

    [Fact(DisplayName = "통신 규격이 다른 덱과는 화면을 보내지 않고 덱 앱을 올리는 메시지만 주고받는다")]
    public async Task UpdateOnly()
    {
        var (session, deck) = await Connect();
        using var closing = deck;
        var (handlers, progress) = Updates();
        var presses = Channel.CreateUnbounded<string>();
        handlers.Pressed = id => presses.Writer.TryWrite(id);
        var outbound = Channel.CreateUnbounded<Outbound>();
        var flow = Task.Run(async () =>
        {
            var greeting = await session.GreetAsync(otherProtocol: true);
            await session.AuthenticateAsync(greeting, ExampleKey);
            await session.RunAsync(greeting, true, new Content(ExampleLayout, [ExampleUpdate], null), outbound.Reader, handlers);
        });
        await deck.Expect("handler/hello.json");
        var hello = Fixture.Object("app/hello.json");
        hello["protocol"] = 3;
        hello.Remove("screen");
        await deck.Send(hello);
        await deck.Expect("handler/auth.json");
        await deck.Send("app/auth.json");
        deck.Encrypt();

        // 화면 상태와 layout 은 보내지 않고, 다른 메시지도 보내지 않는다
        outbound.Writer.TryWrite(new Outbound.MediaOut(null));
        outbound.Writer.TryWrite(new Outbound.PowerOut(false));
        outbound.Writer.TryWrite(new Outbound.AppUpdateOut(ExampleApp));
        await deck.Expect("handler/app_update.json");

        // 누름과 읽을 수 없는 메시지는 무시한다
        await deck.Send("app/press.json");
        await deck.Send(new JsonObject { ["type"] = "press" });
        await deck.Send(new JsonObject { ["type"] = "need_chunk", ["hash"] = ExampleLayout.Idle!.File!.Hash, ["offset"] = 0 });
        await deck.Send(NeedApp(8));
        var rest = await deck.Receive();
        Assert.Equal(8, (int)rest["offset"]!);
        Assert.Equal(ExampleAppFile.Skip(8).ToArray(), Convert.FromBase64String((string)rest["data"]!));
        Assert.Equal<UpdateProgress>(new UpdateProgress.Received(8), await progress.ReadAsync().Soon());

        await deck.Send("app/app_update_status.json");
        Assert.Equal<UpdateProgress>(new UpdateProgress.Installing(), await progress.ReadAsync().Soon());
        Assert.False(presses.Reader.TryRead(out _));

        outbound.Writer.Complete();
        await flow.Soon();
    }
}
