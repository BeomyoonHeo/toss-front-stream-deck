// 2세대 백업·설치·되돌리기를 가짜 EDL 기기로 시험한다.
// 가짜 기기는 Sahara(hello → 명령 모드 → 프로그래머 받기)와 Firehose XML(read·program·configure·nop)을
// 바이트 단위로 흉내 낸다. 전송 가드·다시 읽기 대조는 실제 코드를 그대로 탄다.
using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Xunit;

namespace Tf.Tests;

public sealed class FakeEdl : IUsbDevice, IUsbPipe
{
    public const int S = 4096;
    public const string ChipDefault = "deadbeef";
    // LUN 마다 (이름, 섹터 수). 앞 6 섹터는 주 GPT, 뒤 5 섹터는 백업 GPT, 그 사이 32 섹터는 빈 곳.
    public static readonly Dictionary<int, (string Name, int Sectors)[]> Layout = new()
    {
        [0] = [("misc", 2), ("metadata", 8), ("super", 24), ("smraw", 2), ("userdata", 40)],
        [1] = [("xbl_a", 2)], [2] = [("xbl_b", 2)], [3] = [("persist", 2)],
        [4] = [("abl_a", 2), ("abl_b", 2), ("boot_b", 4), ("vbmeta_b", 2)], [5] = [("modemst", 2)],
    };

    public readonly Dictionary<int, byte[]> Luns;
    public string Chip = ChipDefault;
    public int Programs;
    public int? FailAfter;                 // program 몇 번 뒤 USB 가 끊기는지
    public bool KeepFirehose;              // 연결을 닫아도 Firehose 가 남아 있는 기기
    readonly byte[] programmer;
    readonly Queue<byte[]> queue = new();
    enum State { Sahara, Image, Firehose }
    State state = State.Sahara;
    bool claimed;
    int imageRequests;
    (long Offset, int Length)? imageWant;
    (int Lun, long Offset, long Left)? prog;

    public FakeEdl(byte[] programmer)
    {
        this.programmer = programmer;
        Luns = Layout.ToDictionary(p => p.Key, p => MakeLun(p.Key, p.Value));
    }

    public (int Start, int Sectors) Offset(int lun, string name)
    {
        var start = 6;
        foreach (var (n, size) in Layout[lun])
        {
            if (n == name)
                return (start, size);
            start += size;
        }
        throw new KeyNotFoundException(name);
    }

    static byte[] MakeLun(int lun, (string Name, int Sectors)[] parts)
    {
        var total = 6 + parts.Sum(p => p.Sectors) + 32 + 5;      // 실제 도구가 앞 32 섹터를 한 번에 읽는다
        var disk = Bytes.Random(100 + lun, total * S);
        var entries = new byte[128 * 128];
        long start = 6;
        for (var i = 0; i < parts.Length; i++)
        {
            var e = entries.AsSpan(i * 128, 128);
            Guid.NewGuid().ToByteArray().CopyTo(e);
            Guid.NewGuid().ToByteArray().CopyTo(e[16..]);
            BinaryPrimitives.WriteUInt64LittleEndian(e[32..], (ulong)start);
            BinaryPrimitives.WriteUInt64LittleEndian(e[40..], (ulong)(start + parts[i].Sectors - 1));
            Bytes.Utf16(parts[i].Name, 72).CopyTo(e[56..]);
            start += parts[i].Sectors;
        }
        var guid = Guid.NewGuid().ToByteArray();
        byte[] Header(long cur, long other, long table)
        {
            var h = new byte[S];
            "EFI PART"u8.CopyTo(h);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), 0x10000);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(12), 92);
            BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(24), (ulong)cur);
            BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(32), (ulong)other);
            BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(40), 6);
            BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(48), (ulong)(total - 6));
            guid.CopyTo(h, 56);
            BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(72), (ulong)table);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(80), 128);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(84), 128);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(88), Common.Crc32(entries));
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(16), Common.Crc32(h.AsSpan(0, 92)));
            return h;
        }
        Header(1, total - 1, 2).CopyTo(disk, S);
        entries.CopyTo(disk, 2 * S);
        entries.CopyTo(disk, (total - 5) * S);
        Header(total - 1, 1, total - 5).CopyTo(disk, (total - 1) * S);
        return disk;
    }

    public ushort BcdUsb => 0x0200;
    public ushort BcdDevice => 0;
    public byte Bus => 1;
    public byte Address => 9;
    public string Port => "3";
    public string? Product => $"QUSB__BULK_CID:0000_SN:{Chip.ToUpperInvariant()}";
    public string? Serial => null;

    public int ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data, int timeoutMs) =>
        throw new InvalidOperationException("EDL 은 제어 전송을 쓰지 않는다");

    public byte[] ControlIn(byte requestType, byte request, ushort value, ushort index, int length, int timeoutMs) =>
        throw new InvalidOperationException("EDL 은 제어 전송을 쓰지 않는다");

    public IUsbPipe Claim(Func<byte, byte, byte, bool>? match)
    {
        Assert.False(claimed, "이미 열린 기기");
        claimed = true;
        if (state == State.Sahara)
            queue.Enqueue(Pack(0x01, 0x30, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0));      // hello (모드 0)
        return this;
    }

    /// <summary>도구가 끝나면 기기가 USB 에서 사라진다. 사용자가 다시 EDL 로 넣은 상태로 되돌린다.</summary>
    public void Dispose()
    {
        if (!claimed)
            return;
        claimed = false;
        queue.Clear();
        prog = null;
        if (!KeepFirehose)
            state = State.Sahara;
    }

    static byte[] Pack(params uint[] values)
    {
        var b = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), values[i]);
        return b;
    }

    void Xml(string body) => queue.Enqueue(Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"UTF-8\" ?><data>{body}</data>"));

    void RequestImage()
    {
        // 프로그래머 앞 두 조각을 요청한 뒤 끝낸다 (실제 기기는 ELF 머리·세그먼트 단위로 요청한다).
        if (imageRequests < 2)
        {
            imageWant = (imageRequests * 4096L, 4096);
            var r = new byte[32];
            BinaryPrimitives.WriteUInt32LittleEndian(r, 0x12);
            BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(4), 0x20);
            BinaryPrimitives.WriteUInt64LittleEndian(r.AsSpan(8), 0x0D);
            BinaryPrimitives.WriteUInt64LittleEndian(r.AsSpan(16), (ulong)imageWant.Value.Offset);
            BinaryPrimitives.WriteUInt64LittleEndian(r.AsSpan(24), (ulong)imageWant.Value.Length);
            queue.Enqueue(r);
            imageRequests++;
        }
        else
        {
            imageWant = null;
            queue.Enqueue(Pack(0x04, 0x10, 0x0D, 0));                               // END_TRANSFER, 상태 0
        }
    }

    public int MaxPacketIn => 512;

    public void Write(ReadOnlySpan<byte> data, int timeoutMs)
    {
        Assert.True(claimed);
        switch (state)
        {
            case State.Sahara:
                Sahara(data);
                break;
            case State.Image:
                if (imageWant is { } want)
                {
                    Assert.Equal(want.Length, data.Length);
                    Assert.True(data.SequenceEqual(programmer.AsSpan((int)want.Offset, want.Length)), "프로그래머 바이트가 다르다");
                    RequestImage();
                    break;
                }
                Assert.Equal(0x05u, BinaryPrimitives.ReadUInt32LittleEndian(data));        // DONE_REQ
                queue.Enqueue(Pack(0x06, 0x0C, 1));                                         // DONE_RSP
                state = State.Firehose;
                Xml("<log value=\"INFO: Binary build date: fake\" />");
                break;
            case State.Firehose:
                Firehose(data);
                break;
        }
    }

    void Sahara(ReadOnlySpan<byte> data)
    {
        var words = new uint[data.Length / 4];
        for (var i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..]);
        var cmd = words[0];
        uint Arg(int i) => words[i];
        switch (cmd)
        {
            case 0x02:                                         // HELLO_RSP
                Assert.Equal(48, data.Length);
                if (Arg(5) == 3)
                    queue.Enqueue(Pack(0x0B, 8));             // CMD_READY
                else
                {
                    Assert.Equal(0u, Arg(5));
                    state = State.Image;
                    imageRequests = 0;
                    RequestImage();
                }
                break;
            case 0x0D:                                         // EXECUTE_REQ
                queue.Enqueue(Pack(0x0E, 0x10, Arg(2), Arg(2) switch { 1 => 4, 2 => 8, _ => 32 }));
                break;
            case 0x0F:                                         // EXECUTE_DATA
                queue.Enqueue(Arg(2) switch { 1 => Pack(Convert.ToUInt32(Chip, 16)), 2 => new byte[8], _ => new byte[32] });
                break;
            case 0x0C:                                         // SWITCH_MODE → 다시 hello
                queue.Enqueue(Pack(0x01, 0x30, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0));
                break;
            default:
                Assert.Fail($"Sahara 에서 모르는 명령 0x{cmd:x}");
                break;
        }
    }

    void Firehose(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
            return;                                            // 데이터 끝 표시
        if (prog is { } p)
        {
            Assert.True(data.Length <= p.Left);
            data.CopyTo(Luns[p.Lun].AsSpan((int)p.Offset));
            prog = p.Left == data.Length ? null : (p.Lun, p.Offset + data.Length, p.Left - data.Length);
            if (prog is null)
                Xml("<response value=\"ACK\" rawmode=\"false\" />");
            return;
        }
        var cmd = XDocument.Parse(Encoding.UTF8.GetString(data)).Root!.Elements().Single();
        int Num(string name) => int.Parse((string)cmd.Attribute(name)!);
        switch (cmd.Name.LocalName)
        {
            case "nop":
                Xml("<response value=\"ACK\" />");
                break;
            case "configure":
                Assert.Equal("ufs", (string?)cmd.Attribute("MemoryName"));
                Xml("<response value=\"ACK\" MemoryName=\"ufs\" MaxPayloadSizeToTargetInBytes=\"12288\" MaxXMLSizeInBytes=\"4096\" />");
                break;
            case "getstorageinfo":
                Xml("<response value=\"NAK\" />");
                break;
            case "read":
            {
                var (lun, start, n) = (Num("physical_partition_number"), Num("start_sector"), Num("num_partition_sectors"));
                Xml("<response value=\"ACK\" rawmode=\"true\" />");
                var bytes = Luns[lun].AsSpan(start * S, n * S);
                for (var pos = 0; pos < bytes.Length; pos += 5 * S)            // 여러 전송으로 나눠 보낸다
                    queue.Enqueue(bytes.Slice(pos, Math.Min(5 * S, bytes.Length - pos)).ToArray());
                Xml("<response value=\"ACK\" rawmode=\"false\" />");
                break;
            }
            case "program":
                Programs++;
                if (FailAfter is { } limit && Programs > limit)
                    throw new UsbException(-1, "Input/Output Error (LIBUSB_ERROR_IO)");
                Assert.Equal("4096", (string?)cmd.Attribute("SECTOR_SIZE_IN_BYTES"));
                prog = (Num("physical_partition_number"), (long)Num("start_sector") * S, (long)Num("num_partition_sectors") * S);
                Xml("<response value=\"ACK\" rawmode=\"true\" />");
                break;
            default:
                Assert.Fail($"Firehose 에서 모르는 명령 {cmd.Name}");
                break;
        }
    }

    public int Read(Span<byte> buffer, int timeoutMs)
    {
        Assert.True(claimed);
        if (queue.Count == 0)
            throw new UsbException(-7, "Operation timed out (LIBUSB_ERROR_TIMEOUT)");
        var item = queue.Peek();
        var n = Math.Min(item.Length, buffer.Length);
        item.AsSpan(0, n).CopyTo(buffer);
        if (n == item.Length)
            queue.Dequeue();
        else
        {
            queue.Dequeue();
            var rest = new Queue<byte[]>([item[n..], .. queue]);
            queue.Clear();
            foreach (var r in rest)
                queue.Enqueue(r);
        }
        return n;
    }
}

public class Gen2Tests : IDisposable
{
    const int S = FakeEdl.S;
    readonly TestHome home = new();
    readonly FakeHost host = new();
    readonly FakeEdl? device;

    public Gen2Tests()
    {
        Usb.Host = host;
        if (!TestHome.HasFirehose)
            return;
        home.CopyFirehose();
        device = new FakeEdl(File.ReadAllBytes(Paths.Firehose));
        host.Devices.Add((Edl.Vid, Edl.Pid, device));
    }

    public void Dispose() => home.Dispose();

    string RunTf(params string[] args)
    {
        Assert.Equal(0, Program.Run(["gen2", .. args, "--yes"]));
        return home.Output();
    }

    /// <summary>build 대신 설치 폴더를 손으로 만든다 (GSI 없이). 실제 build 와 같은 plan.json 모양.</summary>
    (string Out, Dictionary<string, byte[]> Images) MakeInstall(string backup)
    {
        var dev = device!;
        var output = Path.Combine(Paths.Gen2Out, "install");
        Directory.CreateDirectory(output);
        var writes = new JsonArray();
        var images = new Dictionary<string, byte[]>();
        foreach (var (name, lun) in new[] { ("smraw", 0), ("vbmeta_b", 4), ("super", 0) })
        {
            var (start, n) = dev.Offset(lun, name);
            var size = name == "smraw" ? 1 : n;
            var stock = dev.Luns[lun].AsSpan(start * S, size * S);
            images[name] = Bytes.Random(name.Length, size * S);
            File.WriteAllBytes(Path.Combine(output, name + ".img"), images[name]);
            writes.Add((JsonNode)new JsonObject
            {
                ["file"] = name + ".img", ["partition"] = name, ["lun"] = lun, ["start"] = start, ["sectors"] = size,
                ["sha256"] = Common.Sha256(images[name]), ["stock_sha256"] = name == "super" ? null : Common.Sha256(stock),
            });
        }
        foreach (var name in new[] { "metadata", "userdata" })
        {
            var (start, n) = dev.Offset(0, name);
            writes.Add((JsonNode)new JsonObject { ["erase"] = name, ["lun"] = 0, ["start"] = start, ["sectors"] = Math.Min(n, 16) });
        }
        Gen2.WriteJson(Path.Combine(output, "plan.json"), new JsonObject { ["model"] = "PLF20WH", ["backup"] = backup, ["writes"] = writes });
        return (output, images);
    }

    Dictionary<int, byte[]> Snapshot() => device!.Luns.ToDictionary(p => p.Key, p => (byte[])p.Value.Clone());

    [SkippableFact]
    public void BackupInstallResumeRestore()
    {
        Skip.If(device is null, "firehose.elf 가 없습니다. tf setup 을 먼저 실행하세요.");
        var stock = Snapshot();
        var text = RunTf("backup");
        Assert.Contains("ALL_BACKUP_FILES_VERIFIED", text);
        Assert.Contains("Firehose 적재 완료", text);
        Assert.DoesNotContain(FakeEdl.ChipDefault, text, StringComparison.OrdinalIgnoreCase);    // 칩 시리얼은 화면에 찍지 않는다
        Assert.Equal(0, device!.Programs);
        var backup = Directory.GetDirectories(Paths.Gen2Backups).Single();
        var manifest = Gen2.ReadJson(Path.Combine(backup, "manifest.json"));
        Assert.True((bool)manifest["full_backup_complete"]!);
        Assert.Equal(FakeEdl.ChipDefault, (string?)manifest["chip_serial"]);
        Assert.Contains($"{Common.Cli} gen2 restore", File.ReadAllText(Path.Combine(backup, "README.md")));
        foreach (var lun in Enumerable.Range(0, 6))
            Assert.Equal(stock[lun], File.ReadAllBytes(Path.Combine(backup, $"lun{lun}.raw")));

        var (output, images) = MakeInstall(backup);
        device.FailAfter = 3;                                // 쓰는 도중 USB 가 끊긴다
        device.KeepFirehose = true;                          // 끊긴 뒤에도 Firehose 가 남은 채로 다시 연결된다
        Assert.Throws<UsbException>(() => Program.Run(["gen2", "install", output, "--yes"]));
        device.FailAfter = null;
        device.KeepFirehose = false;
        Assert.Contains("이미 올라가 있는 Firehose", RunTf("install", output));      // 이어서 쓴다
        var programs = device.Programs;
        text = RunTf("install", output);
        Assert.Contains("ALL_WRITES_VERIFIED", text);
        Assert.Equal(programs, device.Programs);              // 이미 같은 내용이면 다시 쓰지 않는다
        Assert.Contains("vbmeta_b: 이미 기록됨", text);
        var luns = device.Luns;
        foreach (var (name, lun) in new[] { ("smraw", 0), ("vbmeta_b", 4), ("super", 0) })
        {
            var (start, _) = device.Offset(lun, name);
            Assert.Equal(images[name], luns[lun].AsSpan(start * S, images[name].Length).ToArray());
        }
        foreach (var name in new[] { "metadata", "userdata" })
        {
            var (start, n) = device.Offset(0, name);
            Assert.True(luns[0].AsSpan(start * S, Math.Min(n, 16) * S).IndexOfAnyExcept((byte)0) < 0, name);
        }
        foreach (var lun in new[] { 1, 2, 3, 5 })
            Assert.Equal(stock[lun], luns[lun]);
        Assert.True(File.Exists(Path.Combine(output, "flashed.json")));

        RunTf("restore", output, "--with-userdata");
        foreach (var lun in Enumerable.Range(0, 6))
            Assert.Equal(stock[lun], luns[lun]);
    }

    [SkippableFact]
    public void RestoreWithoutUserdataErasesItsHead()
    {
        Skip.If(device is null, "firehose.elf 가 없습니다.");
        var stock = Snapshot();
        RunTf("backup");
        var backup = Directory.GetDirectories(Paths.Gen2Backups).Single();
        var (output, _) = MakeInstall(backup);
        RunTf("install", output);
        RunTf("restore", output);
        var restore = Directory.GetDirectories(Paths.Gen2Out, "restore-*").Single();
        var plan = Gen2Flash.Writes(Gen2.ReadJson(Path.Combine(restore, "plan.json")));
        Assert.Equal(["smraw", "vbmeta_b", "super", "metadata", "userdata"], plan.Select(w => w.Name));
        Assert.Equal("userdata", plan[^1].Erase);
        var (ud, _) = device!.Offset(0, "userdata");
        var (meta, metaSectors) = device.Offset(0, "metadata");
        Assert.Equal(metaSectors, plan[3].Sectors);           // metadata 는 백업 전체로 되돌린다
        Assert.True(device.Luns[0].AsSpan(ud * S, 16 * S).IndexOfAnyExcept((byte)0) < 0, "userdata 앞은 0");
        Assert.Equal(stock[0][(meta * S)..(ud * S)], device.Luns[0][(meta * S)..(ud * S)]);
        Assert.Equal(stock[4], device.Luns[4]);
    }

    [SkippableFact]
    public void RefusalsAndGuard()
    {
        Skip.If(device is null, "firehose.elf 가 없습니다.");
        RunTf("backup");
        var backup = Directory.GetDirectories(Paths.Gen2Backups).Single();
        var (output, _) = MakeInstall(backup);
        var before = Snapshot();

        device!.Chip = "feedface";
        var e = Assert.Throws<ToolExit>(() => Program.Run(["gen2", "install", output, "--yes"]));
        Assert.Contains("백업한 기기가 아닙니다", e.Message);
        device.Chip = FakeEdl.ChipDefault;
        var (start, _) = device.Offset(0, "smraw");
        device.Luns[0][start * S] ^= 0xFF;                   // smraw 가 순정도 목표도 아닌 상태
        e = Assert.Throws<ToolExit>(() => Program.Run(["gen2", "install", output, "--yes"]));
        Assert.Contains("쓰기 전 값도 목표 값도 아닙니다", e.Message);
        device.Luns[0][start * S] ^= 0xFF;
        Assert.Equal(0, device.Programs);
        foreach (var (lun, data) in before)
            Assert.Equal(data, device.Luns[lun]);

        using (var edl = Gen2.Connect([(0, start, 1)]))
        {
            string[] blocked =
            [
                "<?xml version=\"1.0\" ?><data><program SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"2\" " +
                $"physical_partition_number=\"0\" start_sector=\"{start}\" /></data>",          // 범위를 넘는 program
                "<?xml version=\"1.0\" ?><data><erase SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"1\" " +
                "physical_partition_number=\"0\" start_sector=\"0\" /></data>",
                "<?xml version=\"1.0\" ?><data><power value=\"reset\" /></data>",
                "<?xml version=\"1.0\" ?><data><read SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"1\" " +
                "physical_partition_number=\"0\" start_sector=\"0\" /><power value=\"reset\" /></data>",   // 명령 두 개
            ];
            foreach (var cmd in blocked)
                Assert.Contains("허용되지 않은 명령", Assert.Throws<EdlException>(() => edl.Write(cmd)).Message);
            Assert.Throws<EdlException>(() => edl.Write(new byte[4096]));             // XML 이 아닌 데이터
            edl.Write("<?xml version=\"1.0\" ?><data><program SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"1\" " +
                      $"physical_partition_number=\"0\" start_sector=\"{start}\" /></data>");
            Assert.Contains("선언한 것보다 많은", Assert.Throws<EdlException>(() => edl.Write(new byte[S + 1])).Message);
        }
        using (var edl = Gen2.Connect())                     // 백업은 program 도 막는다
            Assert.Throws<EdlException>(() => edl.Write("<?xml version=\"1.0\" ?><data><program SECTOR_SIZE_IN_BYTES=\"4096\" " +
                                                        $"num_partition_sectors=\"1\" physical_partition_number=\"0\" start_sector=\"{start}\" /></data>"));
        Assert.Equal(1, device.Programs);                    // 가드를 통과한 program 하나만 기기에 갔다
    }

    [SkippableFact]
    public void BackupResumesAfterUsbDrop()
    {
        Skip.If(device is null, "firehose.elf 가 없습니다.");
        // 백업 폴더를 만들고 LUN 몇 개만 받은 상태를 흉내 낸다: 한 번 끝까지 받은 뒤 table 의 뒷부분과 파일을 지운다.
        RunTf("backup");
        var backup = Directory.GetDirectories(Paths.Gen2Backups).Single();
        var table = Path.Combine(backup, "table.txt");
        var keep = Gen2.ParseTable(table).Where(r => r.Name is "lun1.raw" or "lun2.raw").ToList();
        Common.WriteText(table, string.Concat(keep.Select(r => r.Line)));
        foreach (var f in Directory.GetFiles(backup).Where(f => f.EndsWith(".bin") || f.EndsWith("lun0.raw")))
            File.Delete(f);
        var manifest = Gen2.ReadJson(Path.Combine(backup, "manifest.json"));
        manifest.Remove("full_backup_complete");
        Gen2.WriteJson(Path.Combine(backup, "manifest.json"), manifest);
        var text = RunTf("backup", "--resume");
        Assert.Contains("이어서 백업: 끝난 파일 2개", text);
        Assert.Contains("ALL_BACKUP_FILES_VERIFIED", text);
        Assert.True((bool)Gen2.ReadJson(Path.Combine(backup, "manifest.json"))["full_backup_complete"]!);
    }
}
