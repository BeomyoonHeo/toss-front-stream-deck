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
    string? LayoutHash);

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
    public sealed record Chunk(string Hash, int Offset, byte[] Data) : Outgoing;
    public sealed record EditResult(bool Accepted, string? Reason) : Outgoing;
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
    public sealed record Pong : Incoming;
    public sealed record Error(string Code, string Message) : Incoming;
}
