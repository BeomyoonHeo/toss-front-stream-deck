namespace TFDeck.Deck;

/// <summary>덱을 찾는 방법과 끊김 알림. 설정 앱의 연결 탭에서 바꾸고 에이전트가 저장한다.</summary>
/// <param name="Address">직접 입력한 덱 주소. null 이면 같은 Wi-Fi 에서 mDNS 로 찾는다.</param>
/// <param name="Notify">끊긴 뒤 1분 안에 다시 이어지지 않으면 Windows 알림을 한 번 보낸다</param>
public sealed record ConnectionSettings(string? Address = null, bool Notify = false)
{
    /// <summary>덱 앱이 듣는 포트 (규격)</summary>
    public const int Port = 47800;

    /// <summary><c>192.168.0.23</c> 이나 <c>호스트:포트</c>. 포트를 빼면 <see cref="Port"/> 다. 주소 모양이 아니면 null.</summary>
    public static (string Host, int Port)? Parse(string text)
    {
        text = text.Trim(' ', '\t');
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        // IPv6 는 콜론이 여럿이라 포트를 붙이지 않은 것으로 본다
        var parts = text.Split(':');
        if (parts.Length != 2) return (text, Port);
        if (parts[0].Length == 0 || !ushort.TryParse(parts[1], out var port) || port == 0) return null;
        return (parts[0], port);
    }
}
