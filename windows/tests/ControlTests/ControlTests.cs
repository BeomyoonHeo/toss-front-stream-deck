using System.Threading.Channels;
using TFDeck.Control;
using TFDeck.Deck;
using Xunit;

namespace TFDeck.Tests;

/// <summary>
/// 설정 앱과 에이전트 사이. 시험마다 이름이 다른 파이프로 서버와 클라이언트를 잇는다
/// (Mac 이 아닌 곳에서는 .NET 이 Unix 도메인 소켓으로 만든다).
/// Mac 의 "서명되지 않은 개발 빌드에는 서명 조건을 걸지 않는다"는 XPC 의 코드 서명 조건이라 Windows 에는 없다.
/// </summary>
public class ControlTests
{
    private static readonly Profile Sample = new([new Page([new Key("system", KeyAction.System, 0, 0)])]);

    /// <summary>Unix 도메인 소켓 경로 길이 한도(104자)에 걸리지 않게 짧게 만든다</summary>
    private static string UniqueName() => "tfdeck." + Guid.NewGuid().ToString("N")[..12];

    [Fact(DisplayName = "요청을 넘기고 답을 돌려준다")]
    public async Task RequestAndReply()
    {
        var requests = Channel.CreateUnbounded<ControlRequest>();
        var name = UniqueName();
        using var server = new ControlServer(name, request =>
        {
            requests.Writer.TryWrite(request);
            return Task.FromResult<ControlReply>(request is ControlRequest.Unpair ? new ControlReply.Failed("안 돼요") : new ControlReply.Ok());
        });
        server.Start();
        using var client = new ControlClient(name, _ => { });

        var next = Sample with { Columns = 4 };
        Assert.Equal<ControlReply>(new ControlReply.Ok(), await client.SendAsync(new ControlRequest.SetProfile(next)).Soon());
        Assert.Equal<ControlReply>(new ControlReply.Failed("안 돼요"), await client.SendAsync(new ControlRequest.Unpair()).Soon());
        Assert.Equal<ControlReply>(new ControlReply.Ok(), await client.SendAsync(new ControlRequest.UpdateDeckApp()).Soon());
        Assert.Equal<ControlRequest>(new ControlRequest.SetProfile(next), await requests.Reader.ReadAsync().Soon());
        Assert.Equal<ControlRequest>(new ControlRequest.Unpair(), await requests.Reader.ReadAsync().Soon());
        Assert.Equal<ControlRequest>(new ControlRequest.UpdateDeckApp(), await requests.Reader.ReadAsync().Soon());
    }

    [Fact(DisplayName = "구독한 뒤로 에이전트가 보내는 상태를 받는다")]
    public async Task PublishesToSubscribers()
    {
        var states = Channel.CreateUnbounded<ControlState>();
        var name = UniqueName();
        ControlServer? box = null;
        using var server = new ControlServer(name, request =>
        {
            // 구독 요청을 처리하는 동안 보내는 상태도 그 연결에 간다
            if (request is ControlRequest.Subscribe) box?.Publish(new ControlState(Sample, new Link.NotPaired()));
            return Task.FromResult<ControlReply>(new ControlReply.Ok());
        });
        box = server;
        server.Start();
        using var client = new ControlClient(name, state => states.Writer.TryWrite(state));

        Assert.Equal<ControlReply>(new ControlReply.Ok(), await client.SendAsync(new ControlRequest.Subscribe()).Soon());
        Assert.Equal(new ControlState(Sample, new Link.NotPaired()), await states.Reader.ReadAsync().Soon());

        server.Publish(new ControlState(Sample, new Link.Connected("tfdeck-1"), Readings: new Readings(Stats: [new Stat("cpu", "CPU", "50%", 0.5)])));
        var state = await states.Reader.ReadAsync().Soon();
        Assert.True(state.Link == new Link.Connected("tfdeck-1") && state.Readings.Stats == [new Stat("cpu", "CPU", "50%", 0.5)]);

        var update = new DeckUpdate("4.1.0", new DeckUpdateStep.Sending(0.5), Required: true);
        server.Publish(new ControlState(Sample, new Link.Connected("tfdeck-1"), BundledDeckApp: "4.1.0", DeckUpdate: update));
        state = await states.Reader.ReadAsync().Soon();
        Assert.Equal(("4.1.0", update), (state.BundledDeckApp, state.DeckUpdate));
    }
}
