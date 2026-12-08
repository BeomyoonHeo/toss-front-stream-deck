using System.Text.Json.Serialization;
using TFDeck.Deck;

namespace TFDeck.Control;

// 설정 앱과 에이전트 사이의 메시지. 상태의 주인은 에이전트이고, 설정 앱은 요청하고 상태를 받아 그린다.
// 이름 있는 파이프 위로 JSON 으로 주고받는다 (Pipe.cs). macos/Sources/Control/Messages.swift 와 같은 내용이다.

/// <summary>설정 앱 → 에이전트</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Subscribe), "subscribe")]
[JsonDerivedType(typeof(SetProfile), "setProfile")]
[JsonDerivedType(typeof(SetIdleFile), "setIdleFile")]
[JsonDerivedType(typeof(Pair), "pair")]
[JsonDerivedType(typeof(AnswerPair), "answerPair")]
[JsonDerivedType(typeof(CancelPair), "cancelPair")]
[JsonDerivedType(typeof(Unpair), "unpair")]
[JsonDerivedType(typeof(Reconnect), "reconnect")]
[JsonDerivedType(typeof(RenameDeck), "renameDeck")]
[JsonDerivedType(typeof(SetConnection), "setConnection")]
[JsonDerivedType(typeof(Probe), "probe")]
[JsonDerivedType(typeof(UpdateDeckApp), "updateDeckApp")]
public abstract record ControlRequest
{
    /// <summary>지금 상태를 받고, 그 뒤로 바뀔 때마다 받는다.</summary>
    public sealed record Subscribe : ControlRequest;

    /// <summary>
    /// 배치·테마·방향·칸 수·대기 화면 켜기와 시간. 에이전트가 확인하고 저장해 덱에 보낸다.
    /// 대기 화면 파일은 <see cref="SetIdleFile"/> 로만 바뀐다. 여기 들어 있는 파일 값은 무시한다.
    /// </summary>
    public sealed record SetProfile(Profile Profile) : ControlRequest;

    /// <summary>사진·GIF·동영상을 덱에 맞게 바꿔 대기 화면 파일로 둔다. null 이면 파일을 뺀다(검은 화면).</summary>
    public sealed record SetIdleFile(string? Path) : ControlRequest;

    /// <summary>찾은 덱과 코드 페어링을 시작한다.</summary>
    public sealed record Pair(string DeckId) : ControlRequest;

    /// <summary>PC 화면의 코드가 덱과 같은지에 대한 사람의 답</summary>
    public sealed record AnswerPair(bool Same) : ControlRequest;

    /// <summary>페어링을 그만둔다.</summary>
    public sealed record CancelPair : ControlRequest;

    /// <summary>페어링한 덱을 잊는다.</summary>
    public sealed record Unpair : ControlRequest;

    /// <summary>지금 연결을 끊고 바로 다시 찾는다.</summary>
    public sealed record Reconnect : ControlRequest;

    /// <summary>페어링한 덱을 이 PC 에서 부르는 이름</summary>
    public sealed record RenameDeck(string Name) : ControlRequest;

    /// <summary>덱을 찾는 방법과 알림. 주소가 바뀌면 지금 연결을 끊고 새 방법으로 찾는다.</summary>
    public sealed record SetConnection(ConnectionSettings Settings) : ControlRequest;

    /// <summary>이 주소에 덱 앱이 있는지 인사만 해 본다. 응답한 덱은 페어링할 수 있는 덱 목록에 들어간다.</summary>
    public sealed record Probe(string Address) : ControlRequest;

    /// <summary>설치 파일에 든 덱 앱을 연결된 덱에 보내 설치하게 한다.</summary>
    public sealed record UpdateDeckApp : ControlRequest;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Ok), "ok")]
[JsonDerivedType(typeof(Succeeded), "succeeded")]
[JsonDerivedType(typeof(Failed), "failed")]
public abstract record ControlReply
{
    public sealed record Ok : ControlReply;

    /// <summary>됐고, 사람에게 보여 줄 문장이 있다</summary>
    public sealed record Succeeded(string Message) : ControlReply;

    /// <summary>사람에게 보여 줄 문장</summary>
    public sealed record Failed(string Message) : ControlReply;

    public static readonly ControlReply Done = new Ok();
}

/// <summary>에이전트 → 설정 앱. 바뀔 때마다 전부 보낸다.</summary>
/// <param name="Decks">같은 네트워크에서 찾은 덱</param>
/// <param name="Artwork">지금 곡의 앨범 그림 (PNG)</param>
/// <param name="PreparingIdle">대기 화면 파일을 바꾸는 중</param>
/// <param name="IdlePath">덱에 맞게 바꿔 둔 대기 화면 파일. 미리 보기에 쓴다.</param>
/// <param name="Connection">지금 또는 마지막 연결. 에이전트가 켜진 뒤로 연결한 적이 없으면 null</param>
/// <param name="PairedAt">페어링한 때. 모르면 null</param>
/// <param name="Events">최근 연결 기록. 오래된 것이 앞에 있다. 에이전트가 다시 켜지면 지워진다.</param>
/// <param name="Network">이 PC 의 네트워크 (<c>Wi-Fi · 192.168.0.10</c>)</param>
/// <param name="Discovery">같은 네트워크에서 덱 찾기(mDNS)가 돌고 있는지. 아직 모르면 null</param>
/// <param name="PrivateNetwork">지금 네트워크가 '개인 네트워크'인지. 공용이면 방화벽이 덱 찾기를 막을 수 있다. 모르면 null</param>
/// <param name="AgentVersion">떠 있는 에이전트의 버전</param>
/// <param name="BundledDeckApp">설치 파일에 든 덱 앱의 버전. 넣지 않고 만들었으면 null</param>
/// <param name="DeckUpdate">연결된 덱에 보낼 수 있는 덱 앱 업데이트. 없으면 null</param>
public sealed record ControlState(
    Profile Profile,
    Link Link,
    ValueList<NearbyDeck>? Decks = null,
    Readings? Readings = null,
    MediaInfo? Media = null,
    byte[]? Artwork = null,
    PairingStep? Pairing = null,
    bool PreparingIdle = false,
    string? IdlePath = null,
    ConnectionSettings? Settings = null,
    ConnectionInfo? Connection = null,
    DateTimeOffset? PairedAt = null,
    ValueList<LinkEvent>? Events = null,
    string? Network = null,
    bool? Discovery = null,
    bool? PrivateNetwork = null,
    string? AgentVersion = null,
    string? BundledDeckApp = null,
    DeckUpdate? DeckUpdate = null)
{
    public ValueList<NearbyDeck> Decks { get; init; } = Decks ?? ValueList<NearbyDeck>.Empty;
    public Readings Readings { get; init; } = Readings ?? new Readings();
    public ConnectionSettings Settings { get; init; } = Settings ?? new ConnectionSettings();
    public ValueList<LinkEvent> Events { get; init; } = Events ?? ValueList<LinkEvent>.Empty;
}

/// <summary>덱과의 연결 하나</summary>
/// <param name="Address">덱의 IP</param>
/// <param name="Manual">직접 입력한 주소로 접속했다</param>
/// <param name="Until">끊긴 때. 연결돼 있으면 null</param>
/// <param name="RttMs">마지막 ping 의 응답 시간</param>
/// <param name="ScreenWidth">덱 화면 (회전하지 않은 상태)</param>
/// <param name="AppVersion">덱 앱 버전. 알리지 않는 옛 덱 앱이면 null</param>
public sealed record ConnectionInfo(
    string Address,
    bool Manual,
    DateTimeOffset Since,
    int ProtocolVersion,
    int ScreenWidth,
    int ScreenHeight,
    DateTimeOffset? Until = null,
    int? RttMs = null,
    string? AppVersion = null);

/// <summary>덱 앱 업데이트</summary>
/// <param name="Version">보낼 덱 앱의 버전</param>
/// <param name="Required">덱 앱의 통신 규격이 이 PC 와 달라, 올리기 전에는 덱을 쓸 수 없다</param>
public sealed record DeckUpdate(string Version, DeckUpdateStep Step, bool Required);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Ready), "ready")]
[JsonDerivedType(typeof(Sending), "sending")]
[JsonDerivedType(typeof(Installing), "installing")]
[JsonDerivedType(typeof(Failed), "failed")]
public abstract record DeckUpdateStep
{
    /// <summary>보낼 수 있다</summary>
    public sealed record Ready : DeckUpdateStep;

    /// <summary>덱이 받는 중. Progress 는 0~1</summary>
    public sealed record Sending(double Progress) : DeckUpdateStep;

    /// <summary>덱이 다 받아 설치하는 중. 설치되면 덱 앱이 다시 시작돼 다시 연결된다.</summary>
    public sealed record Installing : DeckUpdateStep;

    /// <summary>사람에게 보여 줄 문장</summary>
    public sealed record Failed(string Message) : DeckUpdateStep;
}

/// <summary>연결 기록 한 줄</summary>
public sealed record LinkEvent(DateTimeOffset Time, LinkEventKind Kind, string Title, string Detail = "");

public enum LinkEventKind { Connected, Searching, Dropped, Note }

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(NotPaired), "notPaired")]
[JsonDerivedType(typeof(Searching), "searching")]
[JsonDerivedType(typeof(Connected), "connected")]
public abstract record Link
{
    /// <summary>페어링한 덱이 없다</summary>
    public sealed record NotPaired : Link;

    /// <summary>페어링한 덱을 찾거나 접속하는 중</summary>
    public sealed record Searching(string Deck) : Link;

    public sealed record Connected(string Deck) : Link;
}

/// <param name="Id">덱의 device_id</param>
/// <param name="Paired">이 PC 와 페어링한 덱인지</param>
public sealed record NearbyDeck(string Id, string Name, bool Paired);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Connecting), "connecting")]
[JsonDerivedType(typeof(Code), "code")]
[JsonDerivedType(typeof(WaitingDeck), "waitingDeck")]
[JsonDerivedType(typeof(Failed), "failed")]
public abstract record PairingStep
{
    public sealed record Connecting(string Deck) : PairingStep;

    /// <summary>덱과 PC 에 같은 숫자가 떠 있다. PC 의 답을 기다린다.</summary>
    public sealed record Code(string Digits) : PairingStep;

    /// <summary>PC 는 승인했고 덱의 승인을 기다린다.</summary>
    public sealed record WaitingDeck : PairingStep;

    public sealed record Failed(string Message) : PairingStep;
}
