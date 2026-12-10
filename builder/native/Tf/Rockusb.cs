// 1·1.5세대(RK3399) USB 통신. MaskROM 에 로더를 올리고, 로더가 뜬 기기에서 eMMC 를 읽고 쓴다.
//
// rkdeveloptool(커밋 304f073, builder 가 쓰던 패치 포함)이 보내던 것과 같은 바이트를 보낸다.
//   - 로더 적재(db): 제어 전송 0x40/0x0C, wIndex 0x471(DDR 초기화)·0x472(usbplug), 4096 B 씩, 끝에 CRC-16
//   - 로더가 뜬 뒤: 31 B CBW → 데이터 → 13 B CSW (주소·길이는 big-endian)
// 읽기·쓰기는 rkdeveloptool 과 같이 한 번에 128 섹터(64 KiB)씩 한다.
using System.Buffers.Binary;
using System.Text;

namespace Tf;

public sealed class RockusbException(string message, Exception? inner = null) : Exception(message, inner);

public static class Rk
{
    public const ushort Vid = 0x2207, Pid = 0x330C;
    public const int Sector = 512;
    public const int Chunk = 128;
    public const int TimeoutMs = 30000;

    static readonly byte[] Rc4Key = [124, 78, 3, 4, 85, 5, 9, 7, 45, 44, 123, 56, 23, 13, 23, 17];

    /// <summary>(요청, rkbin 파일, 파일 sha256, 보낸 뒤 대기 ms, 보내는 데이터 sha256)
    /// 보내는 데이터 = 파일을 2048 B 배수로 0 을 채운 뒤 통째로 RC4 한 것. 마지막 해시는 1세대·1.5세대
    /// 실기에 올려 쓴 로더(rkdeveloptool pack + 패치, rk3399_loader_v1.30.130.bin)의 같은 엔트리 값이다.
    /// v1.30 을 쓰는 이유: v1.27.126 은 Read LBA 가 꺼져 32 MiB 이후를 0xCC 로 채워 "성공"으로 돌려준다.</summary>
    public static readonly (ushort Request, string Name, string FileSha, int DelayMs, string PayloadSha)[] Loader =
    [
        (0x471, "rk3399_ddr_800MHz_v1.30.bin", "2c74f7c0a2f7b1a49225fd0dca2fd88f574177e2b87dd4c526d569a94a9bcd92", 1,
         "59e0b548763dfcd9c35ce71a3be1ac364ff68a1a60c2bb08338ac8a7be760dd3"),
        (0x472, "rk3399_usbplug_v1.30.bin", "ac4babf95a79822936236a7c0f8ef4db16582e109a1c5e23c7ded62509cfdff5", 0,
         "2a33d951495a0b865f1694fc060f93a3724e543a01430975289cb185ef81eb61"),
    ];

    static readonly string[] Manufacturers = ["SAMSUNG", "TOSHIBA", "HYNIX", "INFINEON", "MICRON", "RENESAS", "ST", "INTEL"];

    public const byte ReadFlashId = 0x01, ReadLba = 0x14, WriteLba = 0x15;
    public const byte ReadFlashInfo = 0x1A, ReadChipInfo = 0x1B, ReadCapability = 0xAA, DeviceReset = 0xFF;
    public static readonly HashSet<byte> InOps = [0x00, ReadFlashId, ReadLba, ReadFlashInfo, ReadChipInfo, ReadCapability];

    public static byte[] Rc4(byte[] data)
    {
        var s = new byte[256];
        for (var i = 0; i < 256; i++)
            s[i] = (byte)i;
        var j = 0;
        for (var i = 0; i < 256; i++)
        {
            j = (j + s[i] + Rc4Key[i % 16]) % 256;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var output = (byte[])data.Clone();
        int x = 0, y = 0;
        for (var k = 0; k < output.Length; k++)
        {
            x = (x + 1) % 256;
            y = (y + s[x]) % 256;
            (s[x], s[y]) = (s[y], s[x]);
            output[k] ^= s[(s[x] + s[y]) % 256];
        }
        return output;
    }

    /// <summary>rkdeveloptool CRC_CCITT 와 같은 CRC-16/CCITT-FALSE (Python binascii.crc_hqx(data, 0xFFFF)).</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
        {
            crc ^= (ushort)(b << 8);
            for (var i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
        }
        return crc;
    }

    /// <summary>MaskROM 에 보낼 [(요청, 데이터, 대기 ms)]. 원본 파일과 결과 둘 다 해시로 확인한다.</summary>
    public static List<(ushort Request, byte[] Data, int DelayMs)> LoaderPayloads(string rkbinDir)
    {
        var result = new List<(ushort, byte[], int)>();
        foreach (var (request, name, fileSha, delay, payloadSha) in Loader)
        {
            var blob = File.ReadAllBytes(Path.Combine(rkbinDir, name));
            if (Common.Sha256(blob) != fileSha)
                throw new RockusbException($"{name} 이 고정한 rkbin 파일과 다릅니다. {Common.Cli} setup 을 다시 실행하세요.");
            var padded = new byte[blob.Length + (2048 - blob.Length % 2048) % 2048];
            blob.CopyTo(padded, 0);
            var data = Rc4(padded);
            if (Common.Sha256(data) != payloadSha)
                throw new RockusbException($"{name} 로 만든 로더가 검증된 로더와 다릅니다.");
            result.Add((request, data, delay));
        }
        return result;
    }

    /// <summary>USB 에서 찾은 RK3399 들. 쓴 뒤 Dispose 한다.</summary>
    public static List<RkFound> Find() => Usb.Host.Find(Vid, Pid).Select(d => new RkFound(d)).ToList();

    /// <summary>MaskROM 에 DDR 초기화 코드와 usbplug 를 올린다. RAM 에만 올리고 eMMC 에는 쓰지 않는다.</summary>
    public static void DownloadBoot(IUsbDevice dev, List<(ushort Request, byte[] Data, int DelayMs)> payloads)
    {
        foreach (var (request, data, delay) in payloads)
        {
            var stage = request == 0x471 ? "DDR 초기화" : "USB 로더";
            if (data.Length % 2048 != 0)               // rkdeveloptool 의 4094·4095 B 예외 경로를 타지 않는다
                throw new RockusbException($"{stage} 데이터 길이가 2048 의 배수가 아닙니다.");
            var crc = Crc16(data);
            var buf = new byte[data.Length + 2];
            data.CopyTo(buf, 0);
            buf[^2] = (byte)(crc >> 8);
            buf[^1] = (byte)(crc & 0xFF);
            for (var pos = 0; pos < buf.Length; pos += 4096)
            {
                var part = buf.AsSpan(pos, Math.Min(4096, buf.Length - pos));
                int sent;
                try
                {
                    sent = dev.ControlOut(0x40, 0x0C, 0, request, part, 10000);
                }
                catch (UsbException e)
                {
                    throw new RockusbException($"{stage} 전송 실패 ({part.Length} 바이트 요청, 이 단계 완료 {pos} 바이트): {e.Message}", e);
                }
                if (sent != part.Length)
                    throw new RockusbException($"{stage} 전송 실패 ({part.Length} 바이트 요청, {sent} 바이트 전송)");
            }
            if (delay > 0)
                Thread.Sleep(delay);
        }
    }

    /// <summary>rkdeveloptool rcb 와 같은 형식. 비트 판정은 rkdeveloptool 의 10진수 오타(20·40·80)를 그대로 따른다.</summary>
    public static string CapabilityText(byte[] cap)
    {
        var lines = new List<string> { "Capability:" + string.Concat(cap.Select(b => $"{b:X2} ")) };
        foreach (var (bit, name) in new[] { (1, "Direct LBA"), (2, "Vendor Storage"), (4, "First 4m Access"), (8, "Read LBA"),
                                            (20, "Read Com Log"), (40, "Read IDB Config"), (80, "Read Secure Mode") })
            if ((cap[0] & bit) != 0)
                lines.Add($"{name}:\tenabled");
        if ((cap[1] & 1) != 0)
            lines.Add("New IDB:\tenabled");
        return string.Join('\n', lines) + "\n";
    }

    public static string FlashText(FlashInfo info)
    {
        var manuf = info.Manufacturer <= 7 ? Manufacturers[info.Manufacturer] : "Unknown";
        var cs = string.Concat(Enumerable.Range(0, 8).Where(i => (info.Cs & (1 << i)) != 0).Select(i => $"Flash<{i}> "));
        return $"Flash Info:\n\tManufacturer: {manuf}, value={info.Manufacturer:X2}\n" +
               $"\tFlash Size: {info.Sectors / 2 / 1024} MB\n\tFlash Size: {info.Sectors} Sectors\n" +
               $"\tBlock Size: {info.Block / 2} KB\n\tPage Size: {info.Page / 2} KB\n" +
               $"\tECC Bits: {info.Ecc}\n\tAccess Time: {info.Access}\n\tFlash CS: {cs}\n";
    }

    /// <summary>[(번호, 시작 LBA, 이름)]. rkdeveloptool ppt 와 같이 LBA 0~33 을 읽어 빈 엔트리 전까지 센다.</summary>
    public static List<(int No, long Start, string Name)> ReadGpt(Rockusb rk)
    {
        var head = rk.Read(0, 34);
        if (Encoding.ASCII.GetString(head, 512, 8) != "EFI PART")
            throw new RockusbException("GPT 를 읽지 못했습니다.");
        var count = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(512 + 0x50));
        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(512 + 0x54));
        var result = new List<(int, long, string)>();
        for (var i = 0; i < count; i++)
        {
            long from = 1024L + (long)i * size;
            if (size < 128 || from + 128 > head.Length)
                break;
            var entry = head.AsSpan((int)from, (int)Math.Min(size, head.Length - from));
            if (!entry.ContainsAnyExcept((byte)0))
                break;
            var start = BinaryPrimitives.ReadUInt64LittleEndian(entry[32..]) & 0xFFFFFFFF;
            var name = Encoding.Unicode.GetString(entry[56..128]).Split('\0')[0];
            result.Add((i, (long)start, name));
        }
        return result;
    }

    public static string PptText(IEnumerable<(int No, long Start, string Name)> parts)
    {
        var lines = new List<string> { "**********Partition Info(GPT)**********", "NO  LBA       Name                " };
        lines.AddRange(parts.Select(p => $"{p.No:D2}  {p.Start:X8}  {p.Name}"));
        return string.Join('\n', lines) + "\n";
    }

    /// <summary>ppt.txt(rkdeveloptool 출력이든 PptText 든)를 [(번호, 시작 LBA, 이름)] 으로 읽는다.</summary>
    public static List<(int No, long Start, string Name)> ParsePpt(string text)
    {
        var result = new List<(int, long, string)>();
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var cols = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length == 3 && cols[0].All(char.IsAsciiDigit))
                result.Add((int.Parse(cols[0]), Convert.ToInt64(cols[1], 16), cols[2]));
        }
        return result;
    }
}

public record FlashInfo(long Sectors, int Block, int Page, int Ecc, int Access, int Manufacturer, int Cs);

/// <summary>USB 에서 찾은 RK3399. Mode: "maskrom" 또는 "loader". UsbPlug: MaskROM 에 로더가 이미 올라간 상태.</summary>
public sealed class RkFound : IDisposable
{
    public IUsbDevice Dev { get; }
    public string Mode { get; }
    public bool UsbPlug { get; }

    public RkFound(IUsbDevice dev)
    {
        Dev = dev;
        Mode = (dev.BcdUsb & 1) != 0 ? "loader" : "maskrom";      // rkdeveloptool RKScan 과 같은 판정
        // 로더(usbplug)가 뜨면 USB 이름이 USB-MSC 로 바뀐다. bcdUSB 는 그대로라 rkdeveloptool 은 Maskrom 으로 보인다.
        string? product;
        try
        {
            product = dev.Product;
        }
        catch (Exception)                                         // 문자열이 없거나(MaskROM) 드라이버가 없을 때
        {
            product = null;
        }
        UsbPlug = product == "USB-MSC";
    }

    public bool Ready => Mode == "loader" || UsbPlug;

    public string Describe() => Mode == "loader" ? "Loader 모드" : UsbPlug ? "MaskROM (로더 올라감)" : "MaskROM";

    public void Dispose() => Dev.Dispose();
}

/// <summary>로더가 뜬 기기(usbplug 또는 Loader 모드)와 CBW/CSW 로 통신한다.</summary>
public sealed class Rockusb : IDisposable
{
    readonly IUsbDevice dev;
    readonly IUsbPipe pipe;

    public Rockusb(IUsbDevice dev)
    {
        this.dev = dev;
        try
        {
            pipe = dev.Claim((c, s, p) => (c, s, p) == (0xFF, 6, 5));
        }
        catch (UsbException e) when (e.Code == -5)
        {
            throw new RockusbException("rockusb 인터페이스(0xff/6/5)를 찾지 못했습니다.", e);
        }
    }

    public void Dispose() => dev.Dispose();

    uint Command(byte op, int length = 0, long lba = 0, int count = 0, byte sub = 0)
    {
        var tag = (uint)Random.Shared.NextInt64(0, 1L << 32);
        var cbw = new byte[31];
        BinaryPrimitives.WriteUInt32LittleEndian(cbw, 0x43425355);
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(4), tag);
        BinaryPrimitives.WriteUInt32LittleEndian(cbw.AsSpan(8), (uint)length);
        cbw[12] = Rk.InOps.Contains(op) ? (byte)0x80 : (byte)0;
        cbw[13] = 0;
        cbw[14] = op is Rk.ReadLba or Rk.WriteLba ? (byte)0x0A : (byte)0x06;
        cbw[15] = op;
        cbw[16] = sub;
        BinaryPrimitives.WriteUInt32BigEndian(cbw.AsSpan(17), (uint)lba);
        cbw[21] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(cbw.AsSpan(22), (ushort)count);
        pipe.Write(cbw, Rk.TimeoutMs);
        return tag;
    }

    int Status(uint tag)
    {
        var raw = new byte[13];
        var n = pipe.Read(raw, Rk.TimeoutMs);
        if (n != 13)
            throw new RockusbException($"CSW 길이가 이상합니다 ({n} B)");
        var sign = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        var got = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4));
        if (sign != 0x53425355 || got != tag)
            throw new RockusbException("CSW 가 명령과 맞지 않습니다.");
        return raw[12];
    }

    byte[] ReadData(int n, bool exact = true)
    {
        var buf = new byte[n];
        var got = pipe.Read(buf, Rk.TimeoutMs);
        if (exact && got != n)
            throw new RockusbException($"{n} B 를 기대했는데 {got} B 를 받았습니다.");
        return buf[..got];
    }

    public byte[] ChipInfo()
    {
        var tag = Command(Rk.ReadChipInfo, 16);
        var data = ReadData(16);
        Status(tag);
        return data;
    }

    public FlashInfo FlashInfo()
    {
        var tag = Command(Rk.ReadFlashInfo, 11);
        var d = ReadData(512, exact: false);
        if (d.Length is < 11 or > 512)
            throw new RockusbException("저장장치 정보를 읽지 못했습니다.");
        Status(tag);
        return new FlashInfo(BinaryPrimitives.ReadUInt32LittleEndian(d), BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(4)),
                             d[6], d[7], d[8], d[9], d[10]);
    }

    public byte[] Capability()
    {
        var tag = Command(Rk.ReadCapability, 8);
        var data = ReadData(13, exact: false);
        if (data.Length != 8)
            throw new RockusbException("기능 정보를 읽지 못했습니다.");
        Status(tag);
        return data;
    }

    /// <summary>lba 부터 count 섹터를 읽어 64 KiB 마다 sink 에 넘긴다.</summary>
    public void Read(long lba, long count, Action<byte[]> sink)
    {
        long done = 0;
        while (done < count)
        {
            var n = (int)Math.Min(Rk.Chunk, count - done);
            var tag = Command(Rk.ReadLba, n * Rk.Sector, lba + done, n);
            var data = ReadData(n * Rk.Sector);
            if (Status(tag) != 0)
                throw new RockusbException($"읽기 실패 (섹터 {lba + done})");
            sink(data);
            done += n;
        }
    }

    public byte[] Read(long lba, int count)
    {
        var m = new MemoryStream();
        Read(lba, count, d => m.Write(d));
        return m.ToArray();
    }

    public void Write(long lba, ReadOnlySpan<byte> data)
    {
        if (data.Length % Rk.Sector != 0)
            throw new RockusbException("쓰는 데이터는 512 B 배수여야 합니다.");
        const int step = Rk.Chunk * Rk.Sector;
        for (var pos = 0; pos < data.Length; pos += step)
        {
            var part = data.Slice(pos, Math.Min(step, data.Length - pos));
            var n = part.Length / Rk.Sector;
            var tag = Command(Rk.WriteLba, part.Length, lba + pos / Rk.Sector, n);
            pipe.Write(part, Rk.TimeoutMs);
            if (Status(tag) != 0)
                throw new RockusbException($"쓰기 실패 (섹터 {lba + pos / Rk.Sector})");
        }
    }

    /// <summary>기기를 다시 시작한다. sub=3 이면 MaskROM 으로 다시 시작한다. 응답 전에 USB 가 끊길 수 있다.</summary>
    public void Reset(byte sub = 0)
    {
        var tag = Command(Rk.DeviceReset, sub: sub);
        try
        {
            Status(tag);
        }
        catch (Exception e) when (e is UsbException or RockusbException)
        {
        }
    }
}
