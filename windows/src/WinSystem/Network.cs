using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace TFDeck.WinSystem;

/// <summary>이 PC 의 네트워크</summary>
public static class Network
{
    /// <summary>기본 경로가 나가는 연결: <c>Wi-Fi · 192.168.0.10</c>. 없으면 "연결 안 됨"</summary>
    public static string Describe()
    {
        if (Current() is not { } link) return "연결 안 됨";
        var kind = link.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => "Wi-Fi",
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet => "유선",
            _ => link.Name,
        };
        var address = link.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
        return address is null ? kind : $"{kind} · {address}";
    }

    /// <summary>지금 연결의 Windows 네트워크 프로필이 개인(또는 도메인)인지. 공용이면 false, 알 수 없으면 null</summary>
    public static bool? IsPrivate()
    {
        if (Current() is not { } link || !Guid.TryParse(link.Id, out var adapter)) return null;
        try
        {
            var connections = ((INetworkListManager)new NetworkListManager()).GetNetworkConnections();
            while (connections.Next(1, out var connection, out var fetched) == 0 && fetched == 1 && connection is not null)
            {
                if (connection.GetAdapterId() == adapter) return connection.GetNetwork().GetCategory() != NetworkCategory.Public;
            }
            return null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>주소나 연결이 바뀌면 부른다. 스레드 풀에서 부른다.</summary>
    public static void Watch(Action changed)
    {
        NetworkChange.NetworkAddressChanged += (_, _) => changed();
        NetworkChange.NetworkAvailabilityChanged += (_, _) => changed();
    }

    /// <summary>기본 경로가 나가는 인터페이스. 기본 경로가 없으면 IPv4 주소가 있는 첫 인터페이스</summary>
    private static NetworkInterface? Current()
    {
        var up = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                && n.Supports(NetworkInterfaceComponent.IPv4)
                && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
            .ToList();
        // 0.0.0.0 으로 가는 길이 기본 경로다
        if (GetBestInterface(0, out var index) == 0 && up.FirstOrDefault(n => n.GetIPProperties().GetIPv4Properties()?.Index == index) is { } best)
        {
            return best;
        }
        return up.FirstOrDefault();
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetBestInterface(uint destination, out int index);
}

// 네트워크 목록 관리자 (netlistmgr.h). 모두 이중 인터페이스다. 쓰지 않는 메서드는 자리만 둔다.

internal enum NetworkCategory { Public, Private, DomainAuthenticated }

[ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
internal class NetworkListManager;

[ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetworkListManager
{
    void GetNetworks();
    void GetNetwork();
    IEnumNetworkConnections GetNetworkConnections();
}

[ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IEnumNetworkConnections
{
    void NewEnum();
    [PreserveSig] int Next(uint count, out INetworkConnection? connection, out uint fetched);
}

[ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetworkConnection
{
    INetwork GetNetwork();
    void IsConnectedToInternet();
    void IsConnected();
    void GetConnectivity();
    void GetConnectionId();
    Guid GetAdapterId();
}

[ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface INetwork
{
    void GetName();
    void SetName();
    void GetDescription();
    void SetDescription();
    void GetNetworkId();
    void GetDomainType();
    void GetNetworkConnections();
    void GetTimeCreatedAndConnected();
    void IsConnectedToInternet();
    void IsConnected();
    void GetConnectivity();
    NetworkCategory GetCategory();
}
