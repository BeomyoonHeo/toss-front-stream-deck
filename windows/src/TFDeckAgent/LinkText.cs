using System.IO;
using System.Net.Sockets;
using TFDeck.Session;
using TFDeck.Transport;

namespace TFDeck.Agent;

/// <summary>주소로 접속한 덱이 페어링한 덱이 아니다</summary>
internal sealed class OtherDeckException : Exception;

internal static class LinkText
{
    /// <summary>연결 기록에 남기는 실패·끊김의 까닭</summary>
    public static string Reason(Exception error) => error switch
    {
        SessionException { Error: SessionError.Silent } => "덱이 15초 동안 응답하지 않음",
        SessionException { Error: SessionError.AuthFailed } => "덱의 확인 값이 맞지 않음 · 다시 페어링해야 함",
        SessionException { Error: SessionError.Refused, Code: "not_paired" or "auth_failed" } => "덱이 이 PC와의 페어링을 모름 · 다시 페어링해야 함",
        SessionException { Error: SessionError.UnsupportedProtocol, Version: > Protocol.Version }
            => "덱 앱이 이 PC 프로그램보다 새것 · PC 프로그램을 새로 설치해야 함",
        SessionException { Error: SessionError.Refused, Code: "unsupported_protocol" } or SessionException { Error: SessionError.UnsupportedProtocol }
            => "덱 앱과 앞자리 버전이 다름 · 덱 앱을 USB로 다시 설치해야 함",
        SessionException { Error: SessionError.Refused } s => $"덱이 거절함 ({s.Code})",
        SessionException { Error: SessionError.BadMessage } => "덱이 규격에 맞지 않는 메시지를 보냄",
        TransportException { Error: TransportError.Closed } => "덱이 연결을 끊음",
        TransportException { Error: TransportError.Timeout } => "5초 안에 연결되지 않음",
        TransportException { Error: TransportError.BadTag } => "풀 수 없는 메시지가 옴",
        TransportException or SocketException or IOException => "네트워크 오류",
        OtherDeckException => "이 주소의 덱은 페어링한 덱이 아님",
        OperationCanceledException => "연결을 그만둠",
        _ => error.Message,
    };

    /// <summary>덱 앱과 통신 규격이 달라 연결하지 못했을 때 보이는 문장. 버전 앞자리가 규격 번호와 같다.</summary>
    public static readonly string VersionMismatch =
        $"덱 앱과 PC 프로그램의 앞자리 버전이 달라요. 덱 메뉴에 나온 덱 앱 버전을 보고 앞자리가 같게(이 PC는 {Protocol.Version}.x) 새로 설치해 주세요";

    /// <summary>덱 앱의 규격이 달라 끝난 실패인지</summary>
    public static bool IsVersionMismatch(Exception error) => error is
        SessionException { Error: SessionError.UnsupportedProtocol } or
        SessionException { Error: SessionError.Refused, Code: "unsupported_protocol" };
}
