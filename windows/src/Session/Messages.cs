using TFDeck.Deck;

namespace TFDeck.Session;

public static class Protocol
{
    /// <summary>이 handler 가 아는 규격의 판</summary>
    public const int Version = 4;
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
    public sealed record Pong : Incoming;
    public sealed record Error(string Code, string Message) : Incoming;
}
