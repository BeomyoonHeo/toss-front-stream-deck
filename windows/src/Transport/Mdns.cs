using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace TFDeck.Transport;

/// <summary>
/// 덱 찾기에 필요한 만큼의 DNS 메시지 (RFC 1035, mDNS 는 RFC 6762). 질의를 만들고, 답에서 PTR·SRV·TXT·A 를 읽는다.
/// 이름은 라벨 배열이다.
/// </summary>
internal static class Mdns
{
    public static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);

    public const ushort A = 1;
    public const ushort Ptr = 12;
    public const ushort Txt = 16;
    public const ushort Srv = 33;

    /// <summary>답에서 읽은 레코드 하나. 종류에 맞는 값만 들어 있다.</summary>
    public sealed class Record
    {
        public required string[] Name { get; init; }
        public required ushort Type { get; init; }
        public required uint Ttl { get; init; }
        /// <summary>PTR 이 가리키는 이름, SRV 의 호스트 이름</summary>
        public string[]? Target { get; init; }
        /// <summary>SRV 의 포트</summary>
        public int Port { get; init; }
        /// <summary>TXT 의 키(소문자)와 값. 같은 키가 또 나오면 앞의 것만 둔다 (RFC 6763 §6.4).</summary>
        public Dictionary<string, string>? Txt { get; init; }
        /// <summary>A 의 주소</summary>
        public IPAddress? Address { get; init; }
    }

    /// <summary>
    /// 질의 하나. 5353 이 아닌 포트에서 보내므로 받는 쪽은 "legacy unicast" 로 보고 같은 id 로 이 포트에 바로 답한다 (RFC 6762 §6.7).
    /// </summary>
    public static byte[] Query(ushort id, params (string[] Name, ushort Type)[] questions)
    {
        var packet = new List<byte>(64);
        Span<byte> header = stackalloc byte[12];
        header.Clear();
        BinaryPrimitives.WriteUInt16BigEndian(header, id);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], (ushort)questions.Length);
        packet.AddRange(header);
        foreach (var (name, type) in questions)
        {
            foreach (var label in name)
            {
                var bytes = Encoding.UTF8.GetBytes(label);
                packet.Add((byte)bytes.Length);
                packet.AddRange(bytes);
            }
            packet.Add(0);
            packet.Add((byte)(type >> 8));
            packet.Add((byte)type);
            // class IN
            packet.Add(0);
            packet.Add(1);
        }
        return [.. packet];
    }

    /// <summary>답 메시지의 레코드 전부 (answer, authority, additional). 답이 아니거나 모양이 틀리면 null.</summary>
    public static List<Record>? Parse(byte[] packet)
    {
        try
        {
            if (packet.Length < 12) return null;
            var flags = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2));
            // 답이어야 하고(QR), 보통 질의(opcode 0)에 오류가 없어야(rcode 0) 한다
            if ((flags & 0x8000) == 0 || (flags & 0x7800) != 0 || (flags & 0x000F) != 0) return null;
            int questions = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(4));
            var records = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(6))
                + BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(8))
                + BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(10));
            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                ReadName(packet, ref offset);
                offset += 4;
            }
            var result = new List<Record>();
            for (var i = 0; i < records; i++)
            {
                var name = ReadName(packet, ref offset);
                var type = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset));
                var cls = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset + 2));
                var ttl = BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(offset + 4));
                int length = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset + 8));
                var data = offset + 10;
                offset = data + length;
                if (offset > packet.Length) return null;
                // 맨 위 비트는 mDNS 의 cache-flush 다
                if ((cls & 0x7FFF) != 1) continue;
                switch (type)
                {
                    case Ptr:
                        result.Add(new Record { Name = name, Type = type, Ttl = ttl, Target = ReadName(packet, ref data) });
                        break;
                    case Srv:
                        // 우선순위, 가중치, 포트, 호스트 이름
                        var port = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(data + 4));
                        var target = data + 6;
                        result.Add(new Record { Name = name, Type = type, Ttl = ttl, Port = port, Target = ReadName(packet, ref target) });
                        break;
                    case Txt:
                        result.Add(new Record { Name = name, Type = type, Ttl = ttl, Txt = ReadTxt(packet.AsSpan(data, length)) });
                        break;
                    case A when length == 4:
                        result.Add(new Record { Name = name, Type = type, Ttl = ttl, Address = new IPAddress(packet.AsSpan(data, 4)) });
                        break;
                }
            }
            return result;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    /// <summary>이름을 비교하고 사전 키로 쓸 모양. DNS 이름은 대소문자를 가리지 않는다.</summary>
    public static string Key(string[] name) =>
        string.Join('.', name.Select(label => label.Replace("\\", "\\\\").Replace(".", "\\."))).ToLowerInvariant();

    /// <summary>압축(RFC 1035 §4.1.4)을 따라가며 이름을 읽는다. offset 은 이름 바로 뒤로 옮긴다.</summary>
    private static string[] ReadName(byte[] packet, ref int offset)
    {
        var labels = new List<string>();
        var at = offset;
        var jumped = false;
        for (var jumps = 0; ;)
        {
            int length = packet[at];
            if (length == 0)
            {
                at += 1;
                break;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (!jumped) offset = at + 2;
                jumped = true;
                // 서로 가리키며 도는 포인터는 횟수로 끊는다
                if (++jumps > 64) throw new FormatException("이름 압축이 돈다");
                at = (length & 0x3F) << 8 | packet[at + 1];
                continue;
            }
            if ((length & 0xC0) != 0) throw new FormatException("모르는 라벨 종류");
            labels.Add(Encoding.UTF8.GetString(packet, at + 1, length));
            at += 1 + length;
        }
        if (!jumped) offset = at;
        return [.. labels];
    }

    private static Dictionary<string, string> ReadTxt(ReadOnlySpan<byte> data)
    {
        var txt = new Dictionary<string, string>();
        while (data.Length > 0)
        {
            int length = data[0];
            var entry = Encoding.UTF8.GetString(data.Slice(1, length));
            data = data[(1 + length)..];
            var equals = entry.IndexOf('=');
            var key = (equals < 0 ? entry : entry[..equals]).ToLowerInvariant();
            if (key.Length > 0) txt.TryAdd(key, equals < 0 ? "" : entry[(equals + 1)..]);
        }
        return txt;
    }
}
