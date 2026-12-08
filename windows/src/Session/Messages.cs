using TFDeck.Deck;

namespace TFDeck.Session;

public static class Protocol
{
    /// <summary>이 handler 가 아는 규격의 판</summary>
    public const int Version = 4;

    /// <summary>
    /// version 이 other 보다 새것이다. 점으로 나눈 숫자를 앞에서부터 비교한다.
    /// other 가 없으면 4.0.0 으로 본다. app_version 을 넣기 전의 덱 앱은 알리지 않는다.
    /// </summary>
    public static bool IsNewer(string version, string? other)
    {
        static int[] Numbers(string v) => v.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var a = Numbers(version);
        var b = Numbers(other ?? "4.0.0");
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    /// <summary>버전의 앞자리. 통신 규격 번호와 같다.</summary>
    public static int? Major(string version) => int.TryParse(version.Split('.')[0], out var n) ? n : null;
}

/// <summary>덱에 보내 설치할 덱 앱 (규격의 app_update)</summary>
/// <param name="Hash">APK 의 SHA-256 (16진수 소문자)</param>
public sealed record DeckApp(string Version, string Hash, int Size);

/// <summary>덱 앱 업데이트에서 덱이 알려 오는 것</summary>
public abstract record UpdateProgress
{
    /// <summary>덱이 이만큼(바이트) 받고 다음 조각을 달라고 했다</summary>
    public sealed record Received(int Offset) : UpdateProgress;
    /// <summary>다 받아 설치를 시작했다. 설치되면 덱 앱이 다시 시작돼 연결이 끊긴다.</summary>
    public sealed record Installing : UpdateProgress;
    /// <summary>덱이 받거나 설치하지 못했다. 사람이 읽을 까닭이다.</summary>
    public sealed record Failed(string Message) : UpdateProgress;
}

public sealed record Screen(int WidthPx, int HeightPx, double Density);

/// <summary>덱이 그릴 수 있는 테마. 목록의 첫 번째가 기본 테마다.</summary>
public sealed record Theme(string Id, string Name);

/// <summary>덱이 hello 로 알려 주는 것</summary>
public sealed record DeviceHello(
    int ProtocolVersion,
    string DeviceId,
    byte[] Nonce,
    Screen Screen,
    ValueList<Theme> Themes,
    string? PairedHostId,
    string? LayoutHash,
    string? AppVersion = null);

/// <summary>덱에 띄울 수 있는 화면 전체나 창 하나 (규격의 "화면 미러링")</summary>
/// <param name="Id">handler 가 정하는 문자열. 덱은 <c>mirror_start</c> 에 그대로 쓴다.</param>
/// <param name="App">창을 띄운 앱의 이름 (창만)</param>
/// <param name="Icon">앱 아이콘의 asset 해시 (창만)</param>
/// <param name="Width">크기. 덱은 비율만 쓴다.</param>
/// <param name="Thumb">미리보기 JPEG</param>
public sealed record MirrorSource(string Id, MirrorSourceKind Kind, string Name, string? App, string? Icon, int Width, int Height, byte[]? Thumb);

public enum MirrorSourceKind { Display, Window }

/// <summary>미러링에서 덱이 요청하는 것</summary>
public abstract record MirrorRequest
{
    public sealed record Sources : MirrorRequest;
    public sealed record Start(int Stream, string Source, int MaxPx) : MirrorRequest;
    /// <summary>덱이 디코더에 넣은 프레임</summary>
    public sealed record Ack(int Stream, int Seq) : MirrorRequest;
    public sealed record Stop(int Stream) : MirrorRequest;
}

/// <summary>미러링에서 덱에 보내는 것</summary>
public abstract record MirrorMessage
{
    /// <summary>Allowed 가 false 면 화면 기록 권한이 없다</summary>
    public sealed record Sources(bool Allowed, IReadOnlyList<MirrorSource> List) : MirrorMessage;
    public sealed record Playing(int Stream, int Width, int Height) : MirrorMessage;
    public sealed record Denied(int Stream) : MirrorMessage;
    public sealed record Ended(int Stream) : MirrorMessage;
    /// <summary>H.264 Annex B 접근 단위 하나</summary>
    public sealed record Frame(int Stream, int Seq, bool Key, byte[] Data) : MirrorMessage;
}

/// <summary>handler 가 보내는 메시지</summary>
internal abstract record Outgoing
{
    public sealed record Hello(string HostId, string HostName, byte[] Nonce) : Outgoing;
    public sealed record Auth(byte[] Mac) : Outgoing;
    public sealed record PairBegin(byte[] Commitment) : Outgoing;
    public sealed record PairReveal(byte[] PublicKey, byte[] Nonce) : Outgoing;
    public sealed record PairConfirm : Outgoing;
    public sealed record LayoutMessage(Layout Layout, string Hash) : Outgoing;
    public sealed record Asset(string Hash, byte[] Data) : Outgoing;
    public sealed record UpdateMessage(Update Update) : Outgoing;
    public sealed record MediaMessage(MediaInfo? Media) : Outgoing;
    public sealed record StatsMessage(IReadOnlyList<Stat> Items) : Outgoing;
    public sealed record Chunk(string Hash, int Offset, byte[] Data) : Outgoing;
    public sealed record EditResult(bool Accepted, string? Reason) : Outgoing;
    public sealed record Mirror(MirrorMessage Message) : Outgoing;
    public sealed record Power(bool ScreenOn) : Outgoing;
    public sealed record AppUpdate(DeckApp App) : Outgoing;
    public sealed record Ping : Outgoing;
    public sealed record Error(string Code, string Message) : Outgoing;
}

/// <summary>덱이 보내는 메시지</summary>
internal abstract record Incoming
{
    public sealed record Hello(DeviceHello Device) : Incoming;
    public sealed record Auth(byte[] Mac) : Incoming;
    public sealed record PairPublic(byte[] PublicKey) : Incoming;
    public sealed record PairResult(bool Accepted) : Incoming;
    public sealed record NeedAssets(ValueList<string> Hashes) : Incoming;
    public sealed record NeedChunk(string Hash, int Offset) : Incoming;
    public sealed record Press(string Id) : Incoming;
    public sealed record Editing(bool Active) : Incoming;
    public sealed record Edit(string Base, ValueList<ValueList<Placement>> Pages) : Incoming;
    /// <summary>덱 메뉴에서 고른 방향. layout 의 rotation 과 같은 값이다.</summary>
    public sealed record Rotate(int Rotation) : Incoming;
    /// <summary>볼륨 위젯 조절 창의 막대 값 (0~1)</summary>
    public sealed record Volume(double Level) : Incoming;
    public sealed record Mirror(MirrorRequest Request) : Incoming;
    /// <summary>app_update_status. 받은 정도는 오지 않는다.</summary>
    public sealed record AppUpdateStatus(UpdateProgress Progress) : Incoming;
    public sealed record Pong : Incoming;
    public sealed record Error(string Code, string Message) : Incoming;

    /// <summary>앞자리가 다른 덱과도 주고받는 메시지 (규격의 "앞자리가 다를 때")</summary>
    public bool KeptAcrossVersions => this is NeedChunk or AppUpdateStatus or Pong or Error;
}
