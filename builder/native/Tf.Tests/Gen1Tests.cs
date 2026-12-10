// 1·1.5세대 백업·설치·되돌리기를 가짜 RK3399 로 시험한다.
// 가짜 기기는 MaskROM 에서 0x471·0x472 로더를 CRC 까지 확인한 뒤 usbplug 로 바뀌고,
// 그 뒤로는 CBW/CSW 명령을 eMMC 대신 메모리에 읽고 쓴다.
using System.Buffers.Binary;
using Xunit;

namespace Tf.Tests;

public sealed class FakeRk : IUsbDevice, IUsbPipe
{
    public const int Sector = 512;
    public byte[] Disk;
    public bool Loaded;
    public int Writes, Resets;
    public readonly List<(byte, byte, ushort, ushort, int, int)> ControlInCalls = [];
    public int ControlOutCalls;
    public Func<byte[]>? ControlInAnswer;               // null 이면 18 바이트
    public Exception? ControlInError, ControlOutError;
    readonly string serial;
    readonly Dictionary<ushort, List<byte>> received = new() { [0x471] = [], [0x472] = [] };
    readonly Dictionary<ushort, byte[]> expect;
    readonly Queue<byte[]> queue = new();
    (long Lba, int Size, uint Tag)? pendingWrite;

    public FakeRk(byte[] disk, string serial, bool loaded = false)
    {
        Disk = disk;
        this.serial = serial;
        Loaded = loaded;
        expect = Rk.LoaderPayloads(Paths.Rkbin).ToDictionary(p => p.Request, p => p.Data);
    }

    public ushort BcdUsb => 0x0200;
    public ushort BcdDevice => 0x0100;
    public byte Bus => 1;
    public byte Address => 2;
    public string Port => "2";
    public string? Product => Loaded ? "USB-MSC" : null;      // MaskROM 은 문자열 설명자가 없다
    public string? Serial => Loaded ? serial : null;

    public int ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data, int timeoutMs)
    {
        ControlOutCalls++;
        if (ControlOutError is not null)
            throw ControlOutError;
        Assert.False(Loaded);
        Assert.Equal((0x40, 0x0C, 0), (requestType, request, (int)value));
        Assert.True(data.Length <= 4096);
        received[index].AddRange(data.ToArray());
        if (expect.All(e => received[e.Key].Count == e.Value.Length + 2))
        {
            foreach (var (r, payload) in expect)
            {
                var crc = Rk.Crc16(payload);
                Assert.Equal([.. payload, (byte)(crc >> 8), (byte)(crc & 0xFF)], received[r].ToArray());
            }
            Loaded = true;
        }
        return data.Length;
    }

    public byte[] ControlIn(byte requestType, byte request, ushort value, ushort index, int length, int timeoutMs)
    {
        ControlInCalls.Add((requestType, request, value, index, length, timeoutMs));
        if (ControlInError is not null)
            throw ControlInError;
        return ControlInAnswer?.Invoke() ?? new byte[18];
    }

    public IUsbPipe Claim(Func<byte, byte, byte, bool>? match)
    {
        Assert.True(Loaded);
        Assert.True(match!(0xFF, 6, 5));
        return this;
    }

    public void Dispose()
    {
    }

    public int MaxPacketIn => 512;

    public void Write(ReadOnlySpan<byte> data, int timeoutMs)
    {
        if (pendingWrite is { } p)
        {
            Assert.Equal(p.Size, data.Length);
            data.CopyTo(Disk.AsSpan((int)(p.Lba * Sector)));
            Writes++;
            pendingWrite = null;
            Csw(p.Tag);
            return;
        }
        Assert.Equal(31, data.Length);
        var sign = BinaryPrimitives.ReadUInt32LittleEndian(data);
        var tag = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        var (flags, lun, cblen, op) = (data[12], data[13], data[14], data[15]);
        var lba = BinaryPrimitives.ReadUInt32BigEndian(data[17..]);
        var count = BinaryPrimitives.ReadUInt16BigEndian(data[22..]);
        Assert.Equal(0x43425355u, sign);
        Assert.Equal(0, lun);
        Assert.Equal(op is 0x14 or 0x15 ? 0x0A : 0x06, cblen);
        Assert.Equal(Rk.InOps.Contains(op) ? 0x80 : 0, flags);
        switch (op)
        {
            case 0x14:
                Assert.True(length == count * Sector && count <= 128);
                queue.Enqueue(Disk.AsSpan((int)(lba * Sector), count * Sector).ToArray());
                break;
            case 0x15:
                Assert.True(length == count * Sector && count <= 128);
                pendingWrite = (lba, length, tag);
                return;
            case 0x1A:
                var info = new byte[11];
                BinaryPrimitives.WriteUInt32LittleEndian(info, (uint)(Disk.Length / Sector));
                BinaryPrimitives.WriteUInt16LittleEndian(info.AsSpan(4), 1024);
                info[6] = 4;
                info[8] = 40;
                info[10] = 1;
                queue.Enqueue(info);
                break;
            case 0x1B:
                queue.Enqueue([.. "C033"u8, .. new byte[12]]);
                break;
            case 0xAA:
                queue.Enqueue([0x3F, 0x06, 0, 0, 0, 0, 0, 0]);
                break;
            case 0xFF:
                Resets++;
                break;
            default:
                Assert.Fail($"모르는 명령 0x{op:x}");
                break;
        }
        Csw(tag);
    }

    void Csw(uint tag)
    {
        var csw = new byte[13];
        BinaryPrimitives.WriteUInt32LittleEndian(csw, 0x53425355);
        BinaryPrimitives.WriteUInt32LittleEndian(csw.AsSpan(4), tag);
        queue.Enqueue(csw);
    }

    public int Read(Span<byte> buffer, int timeoutMs)
    {
        var item = queue.Dequeue();
        Assert.True(item.Length <= buffer.Length);
        item.CopyTo(buffer);
        return item.Length;
    }
}

public class Gen1Tests : IDisposable
{
    const int Sector = 512;
    static readonly (string Name, int Start)[] Layout =
    [
        ("security", 64), ("uboot", 128), ("trust", 192), ("misc", 256), ("dtbo", 320), ("vbmeta", 384),
        ("boot", 400), ("recovery", 500), ("backup", 600), ("cache", 700), ("metadata", 800),
        ("baseparameter", 900), ("super", 1000), ("userdata", 3000),
    ];
    const int DiskSectors = 3000 + 129 * 2048 + 2048;

    readonly TestHome home = new();
    readonly FakeHost host = new();

    public Gen1Tests()
    {
        Usb.Host = host;
        if (TestHome.HasRkbin)
            home.CopyRkbin();
    }

    public void Dispose() => home.Dispose();

    static byte[] MakeDisk(int seed)
    {
        var disk = Bytes.Random(seed, DiskSectors * Sector);
        var entries = new byte[128 * 128];
        for (var i = 0; i < Layout.Length; i++)
        {
            var (name, start) = Layout[i];
            long end = i + 1 < Layout.Length ? Layout[i + 1].Start - 1 : DiskSectors - 34;
            var e = entries.AsSpan(i * 128, 128);
            BinaryPrimitives.WriteUInt64LittleEndian(e[32..], (ulong)start);
            BinaryPrimitives.WriteUInt64LittleEndian(e[40..], (ulong)end);
            Bytes.Utf16(name, 72).CopyTo(e[56..]);
        }
        var hdr = disk.AsSpan(Sector, Sector);
        hdr.Clear();
        "EFI PART"u8.CopyTo(hdr);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[8..], 0x10000);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[12..], 92);
        BinaryPrimitives.WriteUInt64LittleEndian(hdr[24..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(hdr[32..], DiskSectors - 1);
        BinaryPrimitives.WriteUInt64LittleEndian(hdr[40..], 34);
        BinaryPrimitives.WriteUInt64LittleEndian(hdr[48..], DiskSectors - 34);
        BinaryPrimitives.WriteUInt64LittleEndian(hdr[72..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[80..], 128);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[84..], 128);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[88..], Common.Crc32(entries));
        entries.CopyTo(disk, 2 * Sector);
        return disk;
    }

    static byte[] Region(byte[] disk, string name)
    {
        var i = Array.FindIndex(Layout, l => l.Name == name);
        return disk[(Layout[i].Start * Sector)..(Layout[i + 1].Start * Sector)];
    }

    void Plug(FakeRk dev)
    {
        host.Devices.Clear();
        host.Devices.Add((Rk.Vid, Rk.Pid, dev));
    }

    static string Only(string folder) => Directory.GetDirectories(folder).Single();

    /// <summary>build 대신 out/ 을 손으로 만든다 (GSI 없이).</summary>
    static Dictionary<string, byte[]> MakeOut(string backup)
    {
        Directory.CreateDirectory(Paths.Gen1Out);
        var rows = Gen1.ReadTable(backup);
        var images = new Dictionary<string, byte[]>();
        var plan = "";
        foreach (var name in Gen1.Parts)
        {
            var (start, count, _) = rows[name];
            images[name] = Bytes.Random(name.Length * 7919 + name[0], (int)count * Sector);
            File.WriteAllBytes(Path.Combine(Paths.Gen1Out, name + ".img"), images[name]);
            plan += $"{name} {start} {count} {Common.Sha256(images[name])}\n";
        }
        File.WriteAllText(Path.Combine(Paths.Gen1Out, "plan.txt"), plan);
        File.WriteAllText(Path.Combine(Paths.Gen1Out, "manifest.txt"), $"super.img 1 x\nbackup {Path.GetFileName(backup)}\n");
        return images;
    }

    [SkippableFact]
    public void BackupInstallRestore()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다. tf setup 을 먼저 실행하세요.");
        var stock = MakeDisk(1);
        var dev = new FakeRk((byte[])stock.Clone(), "SERIAL0001");
        Plug(dev);
        Gen1.Backup(yes: true);
        Assert.True(dev.Loaded, "MaskROM 에서 로더를 올려야 한다");
        Assert.Equal(0, dev.Writes);
        var backup = Only(Paths.Gen1Backups);
        Assert.True(Gen1.IsCompleteBackup(backup));
        var rows = Gen1.ReadTable(backup);
        Assert.Equal(["_head", .. Layout[..^1].Select(l => l.Name)], rows.Keys.ToArray());
        foreach (var (name, row) in rows)
        {
            var data = File.ReadAllBytes(Path.Combine(backup, name + ".img"));
            Assert.Equal(row.Sha, Common.Sha256(data));
            if (name != "_head")
                Assert.Equal(Region(stock, name), data);
        }
        Assert.Contains("serial: SERIAL0001", File.ReadAllText(Path.Combine(backup, "device.txt")));
        Assert.Contains("Read LBA:\tenabled", File.ReadAllText(Path.Combine(backup, "rcb.txt")));
        Assert.Contains($"{Common.Cli} gen1 restore", File.ReadAllText(Path.Combine(backup, "README.md")));

        // 설치: 기기는 이미 usbplug 상태(이어서 연결)
        var images = MakeOut(backup);
        Gen1.Flash("install", backup, erase: false, yes: true);
        var disk = dev.Disk;
        foreach (var (name, data) in images)
            Assert.Equal(data, Region(disk, name));
        var ud = 3000 * Sector;
        Assert.True(disk.AsSpan(ud, 129 << 20).IndexOfAnyExcept((byte)0) < 0, "userdata 앞 129 MiB 는 0");
        Assert.True(disk.AsSpan(ud + (129 << 20)).SequenceEqual(stock.AsSpan(ud + (129 << 20))), "userdata 뒤는 그대로");
        foreach (var (name, _) in Layout[..^1])
            if (!images.ContainsKey(name))
                Assert.Equal(Region(stock, name), Region(disk, name));
        Assert.True(disk.AsSpan(0, 64 * Sector).SequenceEqual(stock.AsSpan(0, 64 * Sector)), "GPT·초기 로더는 그대로");
        Assert.Equal(1, dev.Resets);

        // 되돌리기: 네 영역이 백업과 같아진다 (다시 MaskROM 으로 들어온 기기)
        dev = new FakeRk(disk, "SERIAL0001");
        Plug(dev);
        Gen1.Flash("restore", backup, erase: false, yes: true);
        Assert.True(disk.AsSpan(0, ud).SequenceEqual(stock.AsSpan(0, ud)), "되돌린 뒤 userdata 앞은 순정과 같다");
    }

    [SkippableFact]
    public void SerialNulPaddingIsIgnored()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var padded = "SERIAL0003" + new string('\0', 17);
        var dev = new FakeRk(MakeDisk(3), padded, loaded: true);
        Plug(dev);
        Gen1.Backup(yes: true);
        var backup = Only(Paths.Gen1Backups);
        var deviceTxt = Path.Combine(backup, "device.txt");
        Assert.StartsWith("serial: SERIAL0003\n", File.ReadAllText(deviceTxt));
        MakeOut(backup);

        // 예전 Python 백업(NUL 까지 적음)도, 그전 도구의 백업(NUL 없음)도 같은 기기로 본다
        File.WriteAllText(deviceTxt, File.ReadAllText(deviceTxt).Replace("SERIAL0003", padded));
        Gen1.Flash("install", backup, erase: false, yes: true);
        Plug(dev = new FakeRk(dev.Disk, padded, loaded: true));
        File.WriteAllText(deviceTxt, File.ReadAllText(deviceTxt).Replace(padded, "SERIAL0003"));
        Gen1.Flash("restore", backup, erase: false, yes: true);
        Assert.True(dev.Writes > 0);
    }

    [SkippableFact]
    public void RefusalsWriteNothing()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var stock = MakeDisk(2);
        Plug(new FakeRk((byte[])stock.Clone(), "SERIAL0002", loaded: true));
        Gen1.Backup(yes: true);
        var backup = Only(Paths.Gen1Backups);
        MakeOut(backup);

        void Refused(FakeRk dev, string message)
        {
            Plug(dev);
            var e = Assert.Throws<ToolExit>(() => Gen1.Flash("install", backup, false, true));
            Assert.Contains(message, e.Message);
            Assert.Equal(0, dev.Writes);
        }

        Refused(new FakeRk((byte[])stock.Clone(), "OTHER", loaded: true), "이 백업의 기기가 아닙니다");
        var changed = MakeDisk(2);
        BinaryPrimitives.WriteUInt64LittleEndian(changed.AsSpan(2 * Sector + 32), 70);       // security 시작 LBA 를 바꾼 GPT
        Refused(new FakeRk(changed, "SERIAL0002", loaded: true), "파티션 표가 백업과 다릅니다");
        using (var f = File.OpenWrite(Path.Combine(Paths.Gen1Out, "boot.img")))
            f.WriteByte((byte)'X');
        Refused(new FakeRk((byte[])stock.Clone(), "SERIAL0002", loaded: true), "해시가 계획과 다릅니다");
        File.WriteAllText(Path.Combine(Paths.Gen1Out, "manifest.txt"), "backup 다른백업\n");
        Refused(new FakeRk((byte[])stock.Clone(), "SERIAL0002", loaded: true), "이 백업으로 만든 것이 아닙니다");
    }

    [SkippableFact]
    public void PipeFailureReportsStageBeforeBackup()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var dev = new FakeRk([], "SERIAL0001") { ControlOutError = new UsbException(-9, "Pipe error (LIBUSB_ERROR_PIPE)") };
        Plug(dev);
        var e = Assert.Throws<ToolExit>(() => Gen1.Backup(yes: true));
        Assert.Matches("DDR 초기화.*4096.*0 .*LIBUSB_ERROR_PIPE", e.Message);
        Assert.Equal(1, dev.ControlOutCalls);
        Assert.False(Directory.Exists(Paths.Gen1Backups));
    }

    [SkippableFact]
    public void DiagnoseChecksStandardUsbWithoutLoadingOrReadingFlash()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var dev = new FakeRk([], "SERIAL0001");
        Plug(dev);
        const string path = "PCIROOT(0)#PCI(0000)#USBROOT(0)#USB(2)";
        Common.Windows = true;
        var saved = Gen1.WindowsConnections;
        Gen1.WindowsConnections = () => [("libusb0", path)];
        try
        {
            Program.Run(["gen1", "diagnose", "--yes"]);
        }
        finally
        {
            Gen1.WindowsConnections = saved;
        }
        var output = home.Output();
        // MaskROM 이 답하지 않는 GET_CONFIGURATION·GET_STATUS 는 보내지 않는다.
        Assert.Equal([(0x80, 6, 0x0100, 0, 18, 2000)], dev.ControlInCalls.Select(c => ((int)c.Item1, (int)c.Item2, (int)c.Item3, (int)c.Item4, c.Item5, c.Item6)));
        Assert.Contains("libusb0", output);
        Assert.Contains(path, output);
        Assert.Contains("GET_DESCRIPTOR: 정상", output);
        Assert.DoesNotContain("SERIAL0001", output);
        Assert.False(dev.Loaded);
        Assert.Equal(0, dev.ControlOutCalls);
        Assert.False(Directory.Exists(Paths.Gen1Backups));
    }

    [SkippableFact]
    public void DiagnoseStopsLoaderProbeWhenWindowsRockusbBlocksControl()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var dev = new FakeRk([], "SERIAL0001") { ControlInError = new UsbException(-12, "Operation not supported (LIBUSB_ERROR_NOT_SUPPORTED)") };
        Plug(dev);
        Common.Windows = true;
        var saved = Gen1.WindowsConnections;
        Gen1.WindowsConnections = () => [("Rockusb", "")];
        try
        {
            var e = Assert.Throws<ToolExit>(() => Program.Run(["gen1", "diagnose", "--probe-loader", "--yes"]));
            Assert.Matches("Rockusb.*setup gen1.*libusb-win32", e.Message);
        }
        finally
        {
            Gen1.WindowsConnections = saved;
        }
        Assert.Single(dev.ControlInCalls);
        Assert.Equal(0, dev.ControlOutCalls);
    }

    [SkippableFact]
    public void BackupStopsBeforeLoaderWhenWindowsMaskRomHasWinUsb()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var dev = new FakeRk(MakeDisk(1), "SERIAL0001");
        Plug(dev);
        Common.Windows = true;
        var saved = Gen1.WindowsConnections;
        Gen1.WindowsConnections = () => [("WINUSB", "")];
        try
        {
            var e = Assert.Throws<ToolExit>(() => Gen1.Backup(yes: true));
            Assert.Matches("WINUSB.*setup gen1.*libusb-win32", e.Message);
        }
        finally
        {
            Gen1.WindowsConnections = saved;
        }
        Assert.False(dev.Loaded);
        Assert.Equal(0, dev.ControlOutCalls);
        Assert.False(Directory.Exists(Paths.Gen1Backups));
    }

    [SkippableFact]
    public void FailedBackupStaysPartialAndBuildRefusesIt()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        var disk = MakeDisk(3);
        disk.AsSpan(500 * Sector - 4096, 4096).Fill(0xCC);          // boot 끝이 0xCC: 로더가 읽기를 막은 것처럼
        var dev = new FakeRk(disk, "SERIAL0003", loaded: true);
        Plug(dev);
        var e = Assert.Throws<ToolExit>(() => Gen1.Backup(yes: true));
        Assert.Contains("0xCC", e.Message);
        var partial = Only(Paths.Gen1Backups);
        Assert.EndsWith(".partial", partial);
        Assert.True(File.Exists(Path.Combine(partial, "table.txt")));
        e = Assert.Throws<ToolExit>(() => Program.Run(["gen1", "build"]));
        Assert.Contains("완료된 백업 폴더", e.Message);
        var legacy = partial[..^".partial".Length];
        Directory.Move(partial, legacy);
        e = Assert.Throws<ToolExit>(() => Program.Run(["gen1", "build"]));
        Assert.Contains("완료된 백업 폴더", e.Message);
        Assert.Equal(0, dev.Writes);
    }

    [SkippableFact]
    public void SetupGen1OnlyFetchesRockchipLoaders()
    {
        Skip.IfNot(TestHome.HasRkbin, "rkbin 파일이 없습니다.");
        // 받아 둔 로더가 맞으면 내려받지 않는다. gen1 은 Firehose·adb 를 찾지 않는다.
        Assert.Equal(0, Program.Run(["setup", "gen1"]));
        Assert.False(File.Exists(Paths.Firehose));
        Assert.False(Directory.Exists(Path.Combine(Paths.Tools, "platform-tools")));
        Assert.Contains("준비 완료", home.Output());
    }
}

public class RockusbTests
{
    [Fact]
    public void CapabilityTextMatchesRkdeveloptool() =>
        Assert.Equal("Capability:3F 06 00 00 00 00 00 00 \nDirect LBA:\tenabled\nVendor Storage:\tenabled\n" +
                     "First 4m Access:\tenabled\nRead LBA:\tenabled\nRead Com Log:\tenabled\n" +
                     "Read IDB Config:\tenabled\nRead Secure Mode:\tenabled\n",
                     Rk.CapabilityText([0x3F, 0x06, 0, 0, 0, 0, 0, 0]));

    [Fact]
    public void PptRoundtripWithRkdeveloptoolFormat()
    {
        const string old = "**********Partition Info(GPT)**********\r\nNO  LBA       Name                \r\n" +
                           "00  00002000  security\r\n12  001E5000  super\r\n13  005E5000  userdata\r\n";
        var parts = Rk.ParsePpt(old);
        Assert.Equal([(0, 0x2000L, "security"), (12, 0x1E5000L, "super"), (13, 0x5E5000L, "userdata")], parts);
        Assert.Equal(parts, Rk.ParsePpt(Rk.PptText(parts)));
    }

    [Fact]
    public void CrcMatchesRkdeveloptoolCrcCcitt()
    {
        static ushort CrcCcitt(byte[] data)                 // crc.cpp CRC_Calculate 를 그대로 옮긴 것
        {
            var crc = 0xFFFF;
            foreach (var ch in data)
                for (var i = 0x80; i != 0; i >>= 1)
                {
                    crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) & 0xFFFF : (crc << 1) & 0xFFFF;
                    if ((ch & i) != 0)
                        crc ^= 0x1021;
                }
            return (ushort)crc;
        }
        var data = Bytes.Random(3, 5000);
        Assert.Equal(CrcCcitt(data), Rk.Crc16(data));
    }

    [Fact]
    public void Crc32MatchesZlib() =>
        Assert.Equal(0xCBF43926u, Common.Crc32("123456789"u8));
}

public class UsbTraceTests
{
    static UsbTrace.Record Event(int version, string device, (byte, byte, ushort, ushort, ushort) setup, uint status, uint completed)
    {
        var raw = new byte[136];
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4), status);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(36), completed);
        raw[128] = setup.Item1;
        raw[129] = setup.Item2;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(130), setup.Item3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(132), setup.Item4);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(134), setup.Item5);
        return new UsbTrace.Record(device, "03:00:00.000", version, Convert.ToHexStringLower(raw));
    }

    [Fact]
    public void UcxVersion1KeepsOnlyRequestsForTheLoaderDevice()
    {
        var getStatus = ((byte)0x80, (byte)0, (ushort)0, (ushort)0, (ushort)2);
        var (scoped, transfers) = UsbTrace.Summarize([
            Event(1, "other", getStatus, 0, 2),
            Event(1, "rockchip", getStatus, 0xC0000011, 0),
            Event(1, "rockchip", (0x40, 0x0C, 0, 0x0471, 4096), 0xC0000011, 0),
        ]);
        Assert.True(scoped);
        Assert.Equal([("GET_STATUS", 2, 0u, 0xC0000011u), ("DDR loader", 4096, 0u, 0xC0000011u)],
                     transfers.Select(t => (t.Request, t.Requested, t.Completed, t.Status)));
    }

    [Fact]
    public void StandardOnlyTraceIsReportedAsUnscoped()
    {
        var (scoped, transfers) = UsbTrace.Summarize([Event(0, "unknown", (0x80, 8, 0, 0, 1), 0, 1)]);
        Assert.False(scoped);
        Assert.Equal(("GET_CONFIGURATION", 1, 1u, 0u), (transfers[0].Request, transfers[0].Requested, transfers[0].Completed, transfers[0].Status));
    }
}
