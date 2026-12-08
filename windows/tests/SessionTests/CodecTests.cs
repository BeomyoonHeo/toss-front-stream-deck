using System.Text.Json.Nodes;
using TFDeck.Deck;
using TFDeck.Session;
using Xunit;
using static TFDeck.Tests.Examples;

namespace TFDeck.Tests;

public class CodecTests
{
    private static void Same(Outgoing message, string fixture) =>
        JsonAssert.Equal(Fixture.Object(fixture), JsonAssert.Parse(Codec.Encode(message)));

    private static Incoming? Read(string fixture) => Codec.Decode(Fixture.Data(fixture));

    [Fact(DisplayName = "handler 가 보내는 메시지는 예제와 같다")]
    public void EncodeMatchesFixtures()
    {
        var hello = Fixture.Object("handler/hello.json");
        Same(new Outgoing.Hello((string)hello["host_id"]!, (string)hello["host_name"]!, Fixture.Bytes("handler/hello.json", "nonce")), "handler/hello.json");
        Same(new Outgoing.Auth(Fixture.Bytes("handler/auth.json", "mac")), "handler/auth.json");
        Same(new Outgoing.PairBegin(Fixture.Bytes("handler/pair_begin.json", "commitment")), "handler/pair_begin.json");
        Same(new Outgoing.PairReveal(Fixture.Bytes("handler/pair_reveal.json", "public_key"), Fixture.Bytes("handler/pair_reveal.json", "nonce")), "handler/pair_reveal.json");
        Same(new Outgoing.PairConfirm(), "handler/pair_confirm.json");
        Same(new Outgoing.LayoutMessage(ExampleLayout, "b7e2"), "handler/layout.json");
        Same(new Outgoing.Asset(Fixture.String("handler/asset.json", "hash"), Fixture.Bytes("handler/asset.json", "data")), "handler/asset.json");
        Same(new Outgoing.UpdateMessage(ExampleUpdate), "handler/update.json");
        Same(new Outgoing.UpdateMessage(new Update("volume", new Appearance(), [Field.Value])), "handler/update_reset.json");
        Same(new Outgoing.MediaMessage(ExampleMedia), "handler/media.json");
        Same(new Outgoing.MediaMessage(null), "handler/media_none.json");
        Same(new Outgoing.Chunk(Fixture.String("handler/chunk.json", "hash"), 0, Fixture.Bytes("handler/chunk.json", "data")), "handler/chunk.json");
        Same(new Outgoing.Chunk(Fixture.String("handler/chunk_rest.json", "hash"), 64, Fixture.Bytes("handler/chunk_rest.json", "data")), "handler/chunk_rest.json");
        Same(new Outgoing.EditResult(true, null), "handler/edit_result.json");
        Same(new Outgoing.EditResult(false, "stale"), "handler/edit_result_stale.json");
        Same(new Outgoing.LayoutMessage(new Layout(0, 3, 5, "vfd", [[new LayoutKey("system", 0, 0, 3, 2, system: true)]]), "c3d9"), "handler/layout_system.json");
        Same(new Outgoing.LayoutMessage(new Layout(0, 3, 5, "vfd", [[
            new LayoutKey("volume", 1, 1, 1, 1, false, new Appearance(Label: "볼륨", Value: "--", On: false, Level: 0), Volume: true),
        ]]), "e5a1"), "handler/layout_volume.json");
        Same(new Outgoing.StatsMessage([
            new Stat("cpu", "CPU", "12%", 0.12),
            new Stat("temperature", "온도", "51°C", 0.51),
            new Stat("power", "전력", "6W"),
        ]), "handler/stats.json");
        var thumb = Convert.FromBase64String((string)Fixture.Object("handler/mirror_sources.json")["sources"]![0]!["thumb"]!);
        Same(new Outgoing.Mirror(new MirrorMessage.Sources(true, [
            new MirrorSource("display:1", MirrorSourceKind.Display, "내장 디스플레이", null, null, 1512, 982, thumb),
            new MirrorSource("window:4021", MirrorSourceKind.Window, "회의록", "메모", Fixture.String("handler/asset.json", "hash"), 1100, 820, null),
        ])), "handler/mirror_sources.json");
        Same(new Outgoing.Mirror(new MirrorMessage.Sources(false, [])), "handler/mirror_sources_denied.json");
        Same(new Outgoing.Mirror(new MirrorMessage.Playing(1, 1280, 832)), "handler/mirror_state.json");
        Same(new Outgoing.Mirror(new MirrorMessage.Ended(1)), "handler/mirror_state_ended.json");
        Same(new Outgoing.Mirror(new MirrorMessage.Frame(1, 0, true, Fixture.Bytes("handler/mirror_frame.json", "data"))), "handler/mirror_frame.json");
        Same(new Outgoing.Power(false), "handler/power.json");
        Same(new Outgoing.AppUpdate(ExampleApp), "handler/app_update.json");
        Same(new Outgoing.Ping(), "handler/ping.json");
        Same(new Outgoing.Error("auth_failed", "페어링된 컴퓨터가 아니다"), "error.json");
    }

    [Fact(DisplayName = "덱이 보내는 메시지를 읽는다")]
    public void DecodeFixtures()
    {
        var hello = Assert.IsType<Incoming.Hello>(Read("app/hello.json")).Device;
        Assert.Equal(Fixture.Bytes("app/hello.json", "nonce"), hello.Nonce);
        Assert.Equal(new DeviceHello(
            ProtocolVersion: 4,
            DeviceId: "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30",
            Nonce: hello.Nonce,
            Screen: new Screen(800, 1280, 1.75),
            Themes: [new Theme("vfd", "형광 표시창"), new Theme("cockpit", "조종석")],
            PairedHostId: "8f1c2d3e-4a5b-4c6d-8e7f-90a1b2c3d4e5",
            LayoutHash: "b7e2",
            AppVersion: "4.0.0"), hello);
        Assert.Equal(Fixture.Bytes("app/auth.json", "mac"), Assert.IsType<Incoming.Auth>(Read("app/auth.json")).Mac);
        Assert.Equal(Fixture.Bytes("app/pair_public.json", "public_key"), Assert.IsType<Incoming.PairPublic>(Read("app/pair_public.json")).PublicKey);
        Assert.Equal<Incoming?>(new Incoming.PairResult(true), Read("app/pair_result.json"));
        var hashes = Fixture.Object("app/need_assets.json")["hashes"]!.AsArray().Select(h => (string)h!).ToValueList();
        Assert.Equal<Incoming?>(new Incoming.NeedAssets(hashes), Read("app/need_assets.json"));
        Assert.Equal<Incoming?>(new Incoming.Press("browser"), Read("app/press.json"));
        var file = ExampleLayout.Idle!.File!.Hash;
        Assert.Equal<Incoming?>(new Incoming.NeedChunk(file, 0), Read("app/need_chunk.json"));
        Assert.Equal<Incoming?>(new Incoming.NeedChunk(file, 64), Read("app/need_chunk_rest.json"));
        Assert.Equal<Incoming?>(new Incoming.Editing(true), Read("app/editing.json"));
        Assert.Equal<Incoming?>(new Incoming.Edit("b7e2", [
            [new Placement("volume", 1, 0, 2), new Placement("cpu", 0, 1), new Placement("browser", 1, 1), new Placement("music", 0, 3, 3, 2)],
            [new Placement("memory", 0, 0)],
        ]), Read("app/edit.json"));
        Assert.Equal<Incoming?>(new Incoming.Rotate(270), Read("app/rotate.json"));
        Assert.Equal<Incoming?>(new Incoming.Volume(0.52), Read("app/volume.json"));
        Assert.Equal<Incoming?>(new Incoming.Mirror(new MirrorRequest.Sources()), Read("app/mirror_sources.json"));
        Assert.Equal<Incoming?>(new Incoming.Mirror(new MirrorRequest.Start(1, "display:1", 1280)), Read("app/mirror_start.json"));
        Assert.Equal<Incoming?>(new Incoming.Mirror(new MirrorRequest.Ack(1, 0)), Read("app/mirror_ack.json"));
        Assert.Equal<Incoming?>(new Incoming.Mirror(new MirrorRequest.Stop(1)), Read("app/mirror_stop.json"));
        Assert.Equal<Incoming?>(new Incoming.AppUpdateStatus(new UpdateProgress.Installing()), Read("app/app_update_status.json"));
        Assert.Equal<Incoming?>(new Incoming.AppUpdateStatus(new UpdateProgress.Failed("덱 앱을 설치하지 못했어요")), Read("app/app_update_failed.json"));
        Assert.Equal<Incoming?>(new Incoming.Pong(), Read("app/pong.json"));
        Assert.Equal<Incoming?>(new Incoming.Error("auth_failed", "페어링된 컴퓨터가 아니다"), Read("error.json"));
    }

    [Fact(DisplayName = "페어링 전의 hello 는 빈 값이 null 이다")]
    public void HelloBeforePairing()
    {
        var hello = Fixture.Object("app/hello.json");
        hello["paired_host_id"] = null;
        hello["layout_hash"] = null;
        var device = Assert.IsType<Incoming.Hello>(Codec.Decode(System.Text.Encoding.UTF8.GetBytes(hello.ToJsonString()))).Device;
        Assert.True(device.PairedHostId is null && device.LayoutHash is null);
    }

    [Fact(DisplayName = "통신 규격이 다른 hello 는 바꾸지 않기로 한 필드만 읽는다")]
    public void HelloFromOtherProtocol()
    {
        var hello = Fixture.Object("app/hello.json");
        hello["protocol"] = 5;
        hello.Remove("screen");
        hello["themes"] = "모양이 바뀐 값";
        var device = Assert.IsType<Incoming.Hello>(Codec.Decode(System.Text.Encoding.UTF8.GetBytes(hello.ToJsonString()))).Device;
        Assert.Equal((5, "4.0.0", "3a90c5e2-6f0b-4d7e-9a41-2b8c1d5e7f30"), (device.ProtocolVersion, device.AppVersion, device.DeviceId));
    }

    [Fact(DisplayName = "덱 앱 버전은 점으로 나눈 숫자를 앞에서부터 비교하고, 없으면 4.0.0 이다")]
    public void VersionOrder()
    {
        Assert.True(Protocol.IsNewer("4.1.0", "4.0.9"));
        Assert.True(Protocol.IsNewer("4.0.10", "4.0.9"));
        Assert.True(Protocol.IsNewer("5.0.0", "4.12.3"));
        Assert.True(Protocol.IsNewer("4.0.1", null));
        Assert.False(Protocol.IsNewer("4.0.0", null));
        Assert.False(Protocol.IsNewer("4.0.0", "4.0.0"));
        Assert.False(Protocol.IsNewer("4.0", "4.0.0"));
        Assert.False(Protocol.IsNewer("3.9.9", "4.0.0"));
        Assert.Equal((4, (int?)null), (Protocol.Major("4.1.0"), Protocol.Major("x")));
    }

    [Fact(DisplayName = "모르는 type 은 무시하고, 해석할 수 없으면 badMessage 다")]
    public void UnknownAndBroken()
    {
        Assert.Null(Codec.Decode("""{"type":"from_the_future","x":1}"""u8.ToArray()));
        Assert.Null(Codec.Decode("""{"type":"app_update_status","state":"from_the_future"}"""u8.ToArray()));
        Assert.Equal(SessionError.BadMessage, Assert.Throws<SessionException>(() => Codec.Decode("not json"u8.ToArray())).Error);
        Assert.Equal(SessionError.BadMessage, Assert.Throws<SessionException>(() => Codec.Decode("""{"type":"press"}"""u8.ToArray())).Error);
        Assert.Equal(SessionError.BadMessage, Assert.Throws<SessionException>(() => Codec.Decode("""{"type":"pair_result","accepted":1}"""u8.ToArray())).Error);
        Assert.Equal(SessionError.BadMessage, Assert.Throws<SessionException>(() =>
            Codec.Decode("""{"type":"edit","base":"b","pages":[{"keys":[{"id":"a","x":0,"y":0,"w":1}]}]}"""u8.ToArray())).Error);
    }

    [Fact(DisplayName = "layout 해시는 내용이 같으면 같고 다르면 다르다")]
    public void LayoutHash()
    {
        var other = ExampleLayout with { Rotation = 90 };
        var wider = ExampleLayout with { Pages = ExampleLayout.Pages.SetItem(0, ExampleLayout.Pages[0].SetItem(3, ExampleLayout.Pages[0][3] with { W = 2 })) };
        var slower = ExampleLayout with { Idle = ExampleLayout.Idle! with { AfterS = 600 } };
        Assert.Equal(Codec.Hash(ExampleLayout), Codec.Hash(ExampleLayout));
        Assert.NotEqual(Codec.Hash(ExampleLayout), Codec.Hash(other));
        Assert.NotEqual(Codec.Hash(ExampleLayout), Codec.Hash(wider));
        Assert.NotEqual(Codec.Hash(ExampleLayout), Codec.Hash(slower));
        Assert.Equal(16, Codec.Hash(ExampleLayout).Length);
    }

    [Fact(DisplayName = "코드 페어링 값이 예제와 같다")]
    public void PairingMatchesFixture()
    {
        using var mine = Sessions.PrivateKey(Fixture.Bytes("pairing.json", "handler_private_key"));
        var myPublic = PairingMath.PublicKey(mine);
        var nonce = Fixture.Bytes("handler/pair_reveal.json", "nonce");
        var theirPublic = Fixture.Bytes("app/pair_public.json", "public_key");
        Assert.Equal(Fixture.Bytes("handler/pair_reveal.json", "public_key"), myPublic);
        Assert.Equal(Fixture.Bytes("handler/pair_begin.json", "commitment"), PairingMath.Commitment(myPublic, nonce));
        Assert.Equal(Fixture.String("pairing.json", "code"), PairingMath.Code(myPublic, theirPublic, nonce));

        var shared = PairingMath.SharedSecret(mine, theirPublic);
        Assert.Equal(Fixture.Bytes("pairing.json", "shared_secret"), shared);
        Assert.Equal(Fixture.Bytes("pairing.json", "key"), PairingMath.Key(shared!, nonce, myPublic, theirPublic));
    }

    [Fact(DisplayName = "auth 값이 예제와 같다")]
    public void AuthMatchesFixture()
    {
        var handlerNonce = Fixture.Bytes("handler/hello.json", "nonce");
        var appNonce = Fixture.Bytes("app/hello.json", "nonce");
        Assert.Equal(Fixture.Bytes("handler/auth.json", "mac"), PairingMath.Mac(ExampleKey, "handler", appNonce, handlerNonce));
        Assert.Equal(Fixture.Bytes("app/auth.json", "mac"), PairingMath.Mac(ExampleKey, "app", handlerNonce, appNonce));
    }
}
