using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Channels;

namespace TFDeck.Transport;

/// <summary>mDNS 로 찾은 덱</summary>
/// <param name="Id">TXT 의 id (덱의 device_id)</param>
/// <param name="Name">서비스 이름 (tfdeck-…)</param>
public sealed record FoundDeck(string Id, string Name, DeckEndpoint Endpoint);

/// <summary>
/// 같은 네트워크의 <c>_tfdeck._tcp</c> 를 찾는다. 응답하지 않는 오래된 광고도 섞여 나온다. 접속해 보기 전에는 가릴 수 없다.
/// <para>
/// 운영체제의 mDNS(Bonjour, Windows DNS 클라이언트)를 쓰지 않고 UDP 로 직접 묻는다. 빈 포트에서 224.0.0.251:5353 으로 묻는
/// "legacy unicast" 질의(RFC 6762 §5.1, §6.7)라서 덱이 이 포트로 바로 답한다. 5353 을 차지하지 않으므로 다른 mDNS 프로그램과
/// 부딪치지 않고, Windows 방화벽은 멀티캐스트로 물은 것의 유니캐스트 답을 기본으로 들인다.
/// 켜져 있는 IPv4 인터페이스마다 5초에 한 번 묻고, 세 번 연달아 답이 없는 덱은 목록에서 뺀다.
/// </para>
/// </summary>
public sealed class DeckBrowser : IDisposable
{
    public const string ServiceType = "_tfdeck._tcp";

    private readonly Lock gate = new();
    private CancellationTokenSource? running;

    /// <summary>
    /// 목록이 바뀔 때마다 onChange 를 부른다 (이름 순). onRunning 은 질의가 나가기 시작하면 true,
    /// 어느 인터페이스로도 보내지 못하면 false 로, 바뀔 때만 불린다. 둘 다 찾는 스레드에서 차례로 불린다.
    /// </summary>
    public void Start(Action<IReadOnlyList<FoundDeck>> onChange, Action<bool>? onRunning = null)
    {
        CancellationToken stop;
        lock (gate)
        {
            if (running is not null) throw new InvalidOperationException("이미 찾는 중이다");
            running = new CancellationTokenSource();
            stop = running.Token;
        }
        var search = new Search(onChange, onRunning ?? (_ => { }), stop);
        _ = Task.Run(search.RunAsync);
    }

    public void Stop()
    {
        lock (gate)
        {
            running?.Cancel();
            running = null;
        }
    }

    public void Dispose() => Stop();

    /// <summary>Start 한 번의 상태. RunAsync 한 흐름에서만 만진다.</summary>
    private sealed class Search(Action<IReadOnlyList<FoundDeck>> onChange, Action<bool> onRunning, CancellationToken stop)
    {
        private static readonly string[] Service = [.. ServiceType.Split('.'), "local"];
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
        /// <summary>이만큼 연달아 답이 없으면 목록에서 뺀다</summary>
        private const int Missed = 3;

        private readonly Channel<(Link Link, byte[] Packet)> packets = Channel.CreateUnbounded<(Link, byte[])>();
        /// <summary>인터페이스의 IPv4 주소마다 묻는 소켓 하나</summary>
        private readonly Dictionary<IPAddress, Link> links = [];
        /// <summary>서비스 인스턴스 이름(<see cref="Mdns.Key"/>)마다</summary>
        private readonly Dictionary<string, Instance> instances = [];
        /// <summary>호스트 이름(<see cref="Mdns.Key"/>)의 주소와, 그 주소를 마지막으로 들은 회차</summary>
        private readonly Dictionary<string, Dictionary<IPAddress, int>> hosts = [];
        /// <summary>이번 회차에 따로 물어본 이름. 답하지 않는 덱에 계속 묻지 않는다.</summary>
        private readonly HashSet<string> asked = [];
        private int round;
        private bool? sending;
        private List<FoundDeck> published = [];

        public async Task RunAsync()
        {
            var clock = Stopwatch.StartNew();
            var next = TimeSpan.Zero;
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    if (clock.Elapsed >= next)
                    {
                        Round();
                        next = clock.Elapsed + Interval;
                    }
                    using (var wait = CancellationTokenSource.CreateLinkedTokenSource(stop))
                    {
                        wait.CancelAfter(next - clock.Elapsed > TimeSpan.Zero ? next - clock.Elapsed : TimeSpan.Zero);
                        try
                        {
                            var (link, packet) = await packets.Reader.ReadAsync(wait.Token);
                            Handle(link, packet);
                            while (packets.Reader.TryRead(out var more)) Handle(more.Link, more.Packet);
                        }
                        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                        {
                        }
                    }
                    Publish();
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                foreach (var link in links.Values) link.Dispose();
            }
        }

        /// <summary>한 회차: 오래 못 들은 것을 빼고, 인터페이스를 다시 보고, 모든 인터페이스로 묻는다.</summary>
        private void Round()
        {
            round += 1;
            asked.Clear();
            foreach (var (key, instance) in instances.ToList())
            {
                if (round - 1 - instance.Seen >= Missed) instances.Remove(key);
            }
            foreach (var (key, addresses) in hosts.ToList())
            {
                foreach (var (address, seen) in addresses.ToList())
                {
                    if (round - 1 - seen >= Missed) addresses.Remove(address);
                }
                if (addresses.Count == 0) hosts.Remove(key);
            }

            var now = InterfaceAddresses();
            foreach (var (address, link) in links.ToList())
            {
                if (now.Contains(address)) continue;
                link.Dispose();
                links.Remove(address);
            }
            foreach (var address in now)
            {
                if (links.ContainsKey(address)) continue;
                try
                {
                    links[address] = new Link(address, packets.Writer, stop);
                }
                catch (SocketException)
                {
                    // 이 인터페이스로는 묻지 못한다. 다음 회차에 다시 해 본다.
                }
            }

            var query = Mdns.Query(NewId(), (Service, Mdns.Ptr));
            var any = false;
            foreach (var link in links.Values) any |= link.Send(query);
            if (sending != any)
            {
                sending = any;
                if (!stop.IsCancellationRequested) onRunning(any);
            }
        }

        private void Handle(Link link, byte[] packet)
        {
            if (Mdns.Parse(packet) is not { } records) return;
            // 같은 답 안에서 SRV·TXT·A 가 PTR 보다 먼저 올 수도 있어서, 이름마다 따로 모아 둔다
            foreach (var record in records)
            {
                switch (record.Type)
                {
                    case Mdns.Ptr when Mdns.Key(record.Name) == Mdns.Key(Service) && IsInstance(record.Target!):
                        if (record.Ttl == 0) instances.Remove(Mdns.Key(record.Target!));
                        else Touch(record.Target!, link);
                        break;
                    case Mdns.Srv when IsInstance(record.Name):
                        if (record.Ttl == 0)
                        {
                            instances.Remove(Mdns.Key(record.Name));
                            break;
                        }
                        var served = Touch(record.Name, link);
                        served.Target = record.Target;
                        served.Port = record.Port;
                        break;
                    case Mdns.Txt when IsInstance(record.Name) && record.Ttl > 0:
                        Touch(record.Name, link).Txt = record.Txt;
                        break;
                    case Mdns.A:
                        var host = Mdns.Key(record.Name);
                        if (record.Ttl == 0)
                        {
                            if (hosts.TryGetValue(host, out var gone)) gone.Remove(record.Address!);
                            break;
                        }
                        if (!hosts.TryGetValue(host, out var addresses)) hosts[host] = addresses = [];
                        addresses[record.Address!] = round;
                        break;
                }
            }

            // 빠진 것은 그 덱이 답한 인터페이스로 따로 묻는다
            foreach (var (key, instance) in instances)
            {
                if (instance.Link != link) continue;
                if ((instance.Host is null || instance.Txt is null) && asked.Add(key))
                {
                    link.Send(Mdns.Query(NewId(), (instance.Name, Mdns.Srv), (instance.Name, Mdns.Txt)));
                }
                if (instance is { Host: { } h } && !hosts.ContainsKey(h) && asked.Add(h))
                {
                    link.Send(Mdns.Query(NewId(), (instance.Target!, Mdns.A)));
                }
            }
        }

        private Instance Touch(string[] name, Link link)
        {
            var key = Mdns.Key(name);
            if (!instances.TryGetValue(key, out var instance)) instances[key] = instance = new Instance(name);
            instance.Seen = round;
            instance.Link = link;
            return instance;
        }

        /// <summary>
        /// 목록이 바뀌었으면 알린다. TXT 에 id 가 있는 덱만 넣는다.
        /// 버전(v)은 보지 않는다. 통신 규격이 다른 덱에도 덱 앱을 올려야 한다.
        /// </summary>
        private void Publish()
        {
            var decks = new List<FoundDeck>();
            foreach (var instance in instances.Values)
            {
                if (instance.Txt is not { } txt || txt.GetValueOrDefault("id") is not { Length: > 0 } id) continue;
                if (instance.Host is not { } host || !hosts.TryGetValue(host, out var addresses) || addresses.Count == 0) continue;
                // 가장 최근에 들은 주소. 같으면 늘 같은 것을 골라 목록이 흔들리지 않게 한다.
                var address = addresses
                    .OrderByDescending(pair => pair.Value)
                    .ThenBy(pair => pair.Key.ToString(), StringComparer.Ordinal)
                    .First().Key;
                decks.Add(new FoundDeck(id, instance.Name[0], new DeckEndpoint(address.ToString(), instance.Port, true)));
            }
            decks.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            if (decks.SequenceEqual(published)) return;
            published = decks;
            if (!stop.IsCancellationRequested) onChange(decks);
        }

        /// <summary><c>이름._tfdeck._tcp.local</c></summary>
        private static bool IsInstance(string[] name) =>
            name.Length == Service.Length + 1 && Mdns.Key(name[1..]) == Mdns.Key(Service);

        private static ushort NewId() => (ushort)Random.Shared.Next(1, ushort.MaxValue + 1);

        /// <summary>멀티캐스트를 보낼 수 있고 켜져 있는 인터페이스의 IPv4 주소</summary>
        private static HashSet<IPAddress> InterfaceAddresses()
        {
            var addresses = new HashSet<IPAddress>();
            foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up || !network.SupportsMulticast
                    || network.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                try
                {
                    foreach (var unicast in network.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork) addresses.Add(unicast.Address);
                    }
                }
                catch (NetworkInformationException)
                {
                }
            }
            return addresses;
        }
    }

    /// <summary>찾은 서비스 인스턴스 하나</summary>
    private sealed class Instance(string[] name)
    {
        public string[] Name { get; } = name;
        /// <summary>마지막으로 들은 회차</summary>
        public int Seen { get; set; }
        /// <summary>답이 온 인터페이스</summary>
        public Link? Link { get; set; }
        /// <summary>SRV 의 호스트 이름과 포트</summary>
        public string[]? Target { get; set; }
        public int Port { get; set; }
        /// <summary>호스트 이름의 <see cref="Mdns.Key"/></summary>
        public string? Host => Target is null ? null : Mdns.Key(Target);
        public Dictionary<string, string>? Txt { get; set; }
    }

    /// <summary>인터페이스 하나로 묻고 답을 받는 소켓</summary>
    private sealed class Link : IDisposable
    {
        private readonly Socket socket;

        public Link(IPAddress address, ChannelWriter<(Link, byte[])> packets, CancellationToken stop)
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                // 빈 포트. 답은 이 주소와 포트로 바로 온다.
                socket.Bind(new IPEndPoint(address, 0));
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, address.GetAddressBytes());
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
            _ = ReceiveForever(packets, stop);
        }

        public bool Send(byte[] query)
        {
            try
            {
                socket.SendTo(query, Mdns.Group);
                return true;
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                return false;
            }
        }

        public void Dispose() => socket.Dispose();

        private async Task ReceiveForever(ChannelWriter<(Link, byte[])> packets, CancellationToken stop)
        {
            var buffer = new byte[9000];
            EndPoint any = new IPEndPoint(IPAddress.Any, 0);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, any, stop);
                    packets.TryWrite((this, buffer[..received.ReceivedBytes]));
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Windows 는 앞서 보낸 데이터그램의 ICMP 거부를 다음 받기에서 알린다. 상관없다.
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
