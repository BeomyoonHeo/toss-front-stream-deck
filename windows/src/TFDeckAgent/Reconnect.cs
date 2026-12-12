using System.Net;
using TFDeck.Store;
using TFDeck.Transport;

namespace TFDeck.Agent;

internal static class Reconnect
{
    public static List<DeckEndpoint> Targets(PairedDeck paired, IReadOnlyList<FoundDeck> found, DeckEndpoint? direct)
    {
        if (direct is not null) return [direct];
        var discovered = found.Where(d => d.Id == paired.DeviceId).Select(d => d.Endpoint).ToList();
        // mDNS 는 계속 돈다. 현재 주소를 찾았으면 이전에 다른 기기에 할당됐을 수 있는 주소는 쓰지 않는다.
        if (discovered.Count > 0) return discovered;
        if (paired.LastEndpoint is not { Port: > 0 and <= 65535 } last || !ValidIp(last.Ip)) return [];
        return [new DeckEndpoint(last.Ip, last.Port, Discovered: false)];
    }

    // 개발용 USB 포워딩 주소는 다음 로그인에서 쓰지 않는다.
    private static bool ValidIp(string? text) => IPAddress.TryParse(text, out var ip) && !IPAddress.IsLoopback(ip);

    public static PairedDeck Authenticated(PairedDeck paired, string? ip, int port) =>
        ip is not null && ValidIp(ip) ? paired with { LastEndpoint = new(ip, port) } : paired;
}
