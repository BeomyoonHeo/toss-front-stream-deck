// 2세대(PLF20WH, Qualcomm) UFS 전체 백업. 기기 저장소에는 아무것도 쓰지 않는다.
//
// 기기는 EDL(05c6:9008)로 연결돼 있어야 한다. 같은 프로세스 안에서 Sahara 로 gen2/cache/firehose.elf 를
// 기기 RAM 에 올린 뒤 바로 읽는다. Firehose 가 올라간 뒤에는 전송 계층에서 read / configure / nop /
// getstorageinfo 외의 모든 명령을 막아 쓰기 명령이 나가지 않도록 한다.
//
// 검증(독립적):
//   - 각 LUN 의 주 GPT 와 백업 GPT 를 둘 다 읽어 헤더 CRC·엔트리 CRC·상호 일치를 확인한다.
//   - super·userdata 를 뺀(≤256 MiB) 모든 파티션을 전체 LUN 과 별개로 다시 읽어
//     전체 LUN 덤프의 같은 구간과 바이트 단위로 같은지 확인한다.
//   - table.txt 에 "이름 LUN 시작섹터 섹터수 SHA-256" 을 남긴다(해시는 10진 섹터 = 4096 B).
// 기기 시리얼은 로컬 manifest.json 에만 기록하고 화면에는 출력하지 않는다.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tf;

public record Gen2Part(string Name, long Start, long Sectors, string Attrs);

public record Gen2Lun(int Lun, long Sectors, List<Gen2Part> Partitions)
{
    public virtual bool Equals(Gen2Lun? other) =>
        other is not null && Lun == other.Lun && Sectors == other.Sectors && Partitions.SequenceEqual(other.Partitions);

    public override int GetHashCode() => HashCode.Combine(Lun, Sectors, Partitions.Count);
}

public record Gen2Row(string Name, int Lun, long Start, long Count, string Sha)
{
    public string Line => $"{Name} {Lun} {Start} {Count} {Sha}\n";
}

public static class Gen2
{
    public const int Sector = Edl.Sector;
    const long Chunk = 64L << 20;            // 한 번의 read 명령으로 요청할 최대 바이트
    const long RereadMax = 256L << 20;       // 독립 재검증 대상 파티션의 최대 크기 (super·userdata 제외)
    static readonly string[] VerifyNames = ["abl_a", "abl_b", "boot_b", "misc", "vbmeta_b"];   // 설치 경로가 꼭 쓰는 영역
    public const string FirehoseSha = "5f37d7a49275728f4d58c8b972e1e273efad9178e6c49e20cac49114a0b7a217";

    // ----------------------------------------------------------------------- JSON·표 (예전 Python 도구와 같은 형식)

    static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonObject ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    public static void WriteJson(string path, JsonNode node) => Common.WriteText(path, node.ToJsonString(JsonOut) + "\n");

    public static double UnixTime() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    public static JsonArray LunsJson(IEnumerable<Gen2Lun> luns) =>
        new(luns.Select(l => (JsonNode)new JsonObject
        {
            ["lun"] = l.Lun,
            ["sectors"] = l.Sectors,
            ["partitions"] = new JsonArray(l.Partitions.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name, ["start"] = p.Start, ["sectors"] = p.Sectors, ["attrs"] = p.Attrs,
            }).ToArray()),
        }).ToArray());

    public static List<Gen2Lun> ParseLuns(JsonNode? node) =>
        node!.AsArray().Select(l => new Gen2Lun(
            (int)l!["lun"]!, (long)l["sectors"]!,
            l["partitions"]!.AsArray().Select(p => new Gen2Part((string)p!["name"]!, (long)p["start"]!, (long)p["sectors"]!,
                                                                (string)p["attrs"]!)).ToList())).ToList();

    public static Gen2Part Part(JsonObject manifest, int lun, string name) =>
        ParseLuns(manifest["luns"]).First(l => l.Lun == lun).Partitions.First(p => p.Name == name);

    public static List<Gen2Row> ParseTable(string path) =>
        File.ReadAllText(path).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            var c = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            return new Gen2Row(c[0], int.Parse(c[1]), long.Parse(c[2]), long.Parse(c[3]), c[4]);
        }).ToList();

    static void AppendTable(string table, Gen2Row row) => Common.AppendText(table, row.Line);

    // ----------------------------------------------------------------------- 저장된 파일로 다시 확인

    public static void Verify(string output)
    {
        var rows = ParseTable(Path.Combine(output, "table.txt"));
        var luns = new Dictionary<int, string>();
        foreach (var r in rows)
        {
            var p = Path.Combine(output, r.Name);
            if (new FileInfo(p).Length != r.Count * Sector)
                throw new ToolExit($"{r.Name}: 크기가 table 과 다름");
            if (Common.Sha256File(p) != r.Sha)
                throw new ToolExit($"{r.Name}: SHA 가 table 과 다름");
            var m = Regex.Match(r.Name, @"^lun(\d+)\.raw$");
            if (m.Success)
                luns[int.Parse(m.Groups[1].Value)] = p;
            Console.WriteLine($"VERIFIED {r.Name}");
        }
        // 독립 재읽기 파일을 다시 전체 LUN 과 대조한다.
        foreach (var r in rows)
        {
            if (Regex.IsMatch(r.Name, @"^lun\d+\.raw$") || r.Name.EndsWith(".gpt"))
                continue;
            using var f = File.OpenRead(luns[r.Lun]);
            f.Seek(r.Start * Sector, SeekOrigin.Begin);
            if (Common.Sha256Stream(f, r.Count * Sector) != r.Sha)
                throw new ToolExit($"{r.Name}: 전체 LUN{r.Lun} 의 같은 구간과 다릅니다");
        }
        if (luns.Count != 6)
            throw new ToolExit($"전체 LUN 이 6개가 아닙니다: [{string.Join(", ", luns.Keys.Order())}]");
        Console.WriteLine("ALL_BACKUP_FILES_VERIFIED");
    }

    // ----------------------------------------------------------------------- 기기에서 읽기

    public static Edl Connect(List<(int, long, long)>? writes = null) => Edl.Connect(Paths.Firehose, FirehoseSha, writes);

    /// <summary>start 섹터부터 sectors 만큼 dest 로 읽으며 SHA 를 계산한다.
    /// dest 가 이미 있으면(앞 실행이 USB 끊김으로 멈춘 경우) 마지막으로 끝까지 받은 CHUNK 경계까지만 남기고,
    /// 그 마지막 CHUNK 를 기기에서 다시 읽어 파일과 같으면 이어서 읽고, 다르면 그 파일을 처음부터 다시 읽는다.</summary>
    static string ReadRange(Edl edl, int lun, long start, long sectors, string dest)
    {
        var name = Path.GetFileName(dest);
        var total = sectors * Sector;
        long have = 0;
        var existed = File.Exists(dest);
        if (existed)
        {
            have = Math.Min(new FileInfo(dest).Length / Chunk * Chunk, total);
            using (var f = new FileStream(dest, FileMode.Open, FileAccess.Write))
                f.SetLength(have);
            if (have > 0)
            {
                var n = Math.Min(Chunk, have);
                var again = edl.ReadBytes(lun, start + (have - n) / Sector, n / Sector);
                bool same;
                using (var f = File.OpenRead(dest))
                {
                    f.Seek(have - n, SeekOrigin.Begin);
                    var old = new byte[n];
                    f.ReadExactly(old);
                    same = old.AsSpan().SequenceEqual(again);
                }
                if (same)
                    Console.WriteLine($"  {name}: {have / (1 << 20)} MiB 부터 이어 읽기 (직전 64 MiB 재대조 일치)");
                else
                {
                    // 기기 확인(칩 시리얼·GPT)은 이미 통과했다. 그 사이 기기가 고쳐 쓴 영역일 수 있으니 이 파일만 처음부터 다시 읽는다.
                    Console.WriteLine($"  {name}: 직전 64 MiB 가 지금 기기와 달라 이 파일을 처음부터 다시 읽습니다.");
                    using (var f = new FileStream(dest, FileMode.Open, FileAccess.Write))
                        f.SetLength(0);
                    have = 0;
                }
            }
        }
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (have > 0)
            using (var prev = File.OpenRead(dest))
                Common.HashInto(h, prev, have);
        using (var f = new FileStream(dest, existed ? FileMode.Append : FileMode.CreateNew, FileAccess.Write))
        {
            var done = have / Sector;
            while (done < sectors)
            {
                var n = Math.Min(Chunk / Sector, sectors - done);
                edl.Read(lun, start + done, n, data =>
                {
                    f.Write(data);
                    h.AppendData(data);
                });
                done += n;
                f.Flush(flushToDisk: true);
                if (total >= 1L << 30 && done * Sector % (1L << 30) == 0)
                    Console.WriteLine($"  {name}: {done * Sector >> 30}/{total / (double)(1L << 30):F1} GiB");
            }
            if (f.Position != total)
                throw new ToolExit($"{name}: 크기 불일치");
        }
        return Common.Hex(h.GetHashAndReset());
    }

    record GptHeader(long Current, long Other, long First, long Last, byte[] Guid, long TableLba, int Count, int EntrySize, uint EntryCrc);

    static GptHeader ParseGpt(ReadOnlySpan<byte> data, long expectedLba)
    {
        var hdr = data[..Sector];
        var size = BinaryPrimitives.ReadUInt32LittleEndian(hdr[12..]);
        var crc = BinaryPrimitives.ReadUInt32LittleEndian(hdr[16..]);
        var cur = (long)BinaryPrimitives.ReadUInt64LittleEndian(hdr[24..]);
        if (!hdr[..8].SequenceEqual("EFI PART"u8) || cur != expectedLba || size is < 92 or > Sector)
            throw new EdlException("GPT 헤더가 올바르지 않음");
        var check = hdr[..(int)size].ToArray();
        check.AsSpan(16, 4).Clear();
        if (Common.Crc32(check) != crc)
            throw new EdlException("GPT 헤더 CRC 불일치");
        return new GptHeader(cur, (long)BinaryPrimitives.ReadUInt64LittleEndian(hdr[32..]),
                             (long)BinaryPrimitives.ReadUInt64LittleEndian(hdr[40..]), (long)BinaryPrimitives.ReadUInt64LittleEndian(hdr[48..]),
                             hdr.Slice(56, 16).ToArray(), (long)BinaryPrimitives.ReadUInt64LittleEndian(hdr[72..]),
                             (int)BinaryPrimitives.ReadUInt32LittleEndian(hdr[80..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(hdr[84..]),
                             BinaryPrimitives.ReadUInt32LittleEndian(hdr[88..]));
    }

    /// <summary>(LUN 섹터 수, 파티션 목록). 주 GPT 와 백업 GPT 가 같아야 한다.</summary>
    public static Gen2Lun ReadGpt(Edl edl, int lun)
    {
        var head = edl.ReadBytes(lun, 0, 32);
        var g = ParseGpt(head.AsSpan(Sector), 1);
        if (g.Count > 4096 || g.EntrySize < 128)
            throw new EdlException("GPT 엔트리 수/크기가 이상함");
        var tbytes = g.Count * g.EntrySize;
        var entries = edl.ReadBytes(lun, g.TableLba, (tbytes + Sector - 1) / Sector)[..tbytes];
        if (Common.Crc32(entries) != g.EntryCrc)
            throw new EdlException("주 GPT 엔트리 CRC 불일치");
        var end = g.Other;
        var gb = ParseGpt(edl.ReadBytes(lun, end, 1), end);
        var eb = edl.ReadBytes(lun, gb.TableLba, (tbytes + Sector - 1) / Sector)[..tbytes];
        if (!eb.AsSpan().SequenceEqual(entries) || gb.Other != 1 || !gb.Guid.AsSpan().SequenceEqual(g.Guid) || Common.Crc32(eb) != gb.EntryCrc)
            throw new EdlException("주 GPT 와 백업 GPT 가 다름");
        var parts = new List<Gen2Part>();
        for (var i = 0; i < g.Count; i++)
        {
            var raw = entries.AsSpan(i * g.EntrySize, g.EntrySize);
            if (!raw[..16].ContainsAnyExcept((byte)0))
                continue;
            var start = (long)BinaryPrimitives.ReadUInt64LittleEndian(raw[32..]);
            var last = (long)BinaryPrimitives.ReadUInt64LittleEndian(raw[40..]);
            var attrs = BinaryPrimitives.ReadUInt64LittleEndian(raw[48..]);
            var name = Encoding.Unicode.GetString(raw[56..128]).Split('\0')[0];
            if (!(g.First <= start && start <= last && last <= g.Last))
                throw new EdlException($"파티션이 GPT 범위 밖: {name}");
            parts.Add(new Gen2Part(name, start, last - start + 1, $"0x{attrs:x}"));
        }
        return new Gen2Lun(lun, end + 1, parts);
    }

    static long FreeSpace(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
            return new DriveInfo(Path.GetPathRoot(full)!).AvailableFreeSpace;
        var drive = DriveInfo.GetDrives().Where(d => full.StartsWith(d.RootDirectory.FullName))
                             .MaxBy(d => d.RootDirectory.FullName.Length);
        return drive?.AvailableFreeSpace ?? long.MaxValue;
    }

    /// <summary>resume 이면 같은 폴더의 manifest·table 을 이어받아 끝나지 않은 파일만 읽는다.</summary>
    static void BackupDevice(string output, bool resume)
    {
        using var edl = Connect();
        var table = Path.Combine(output, "table.txt");
        try
        {
            var luns = new List<Gen2Lun>();
            for (var lun = 0; lun < 6; lun++)
            {
                var entry = ReadGpt(edl, lun);
                luns.Add(entry);
                Console.WriteLine($"GPT LUN{lun}: {entry.Sectors} 섹터, 파티션 {entry.Partitions.Count}개");
            }

            JsonObject manifest;
            HashSet<string> done;
            if (resume)
            {
                manifest = ReadJson(Path.Combine(output, "manifest.json"));
                if ((string?)manifest["chip_serial"] != edl.Chip)
                    throw new EdlException("이 폴더는 다른 기기의 백업입니다. 이어서 쓸 수 없습니다.");
                if (!ParseLuns(manifest["luns"]).SequenceEqual(luns))
                    throw new EdlException("GPT 가 이 폴더를 만들 때와 다릅니다. 이어서 쓸 수 없습니다.");
                done = File.Exists(table) ? ParseTable(table).Select(r => r.Name).ToHashSet() : [];
                Console.WriteLine($"이어서 백업: 끝난 파일 {done.Count}개");
            }
            else
            {
                if (File.Exists(table))
                    throw new ToolExit($"이미 table.txt 가 있습니다: {table}");
                manifest = new JsonObject
                {
                    ["model"] = "PLF20WH", ["chip_serial"] = edl.Chip, ["storage_writes"] = false,
                    ["sector_size"] = Sector, ["luns"] = LunsJson(luns), ["time"] = UnixTime(),
                };
                try
                {
                    var info = edl.StorageInfo();
                    manifest["storage_info"] = info is null ? null : new JsonArray(info.Select(s => (JsonNode)s).ToArray());
                }
                catch (Exception e) when (e is EdlException or UsbException)   // 정보 조회 실패는 백업을 막지 않는다
                {
                    manifest["storage_info_error"] = e.Message;
                }
                WriteJson(Path.Combine(output, "manifest.json"), manifest);
                done = [];
            }
            var lunSectors = luns.ToDictionary(e => e.Lun, e => e.Sectors);

            string Raw(int lun) => Path.Combine(output, $"lun{lun}.raw");
            var need = lunSectors.Values.Sum() * Sector - Enumerable.Range(0, 6).Where(l => File.Exists(Raw(l))).Sum(l => new FileInfo(Raw(l)).Length);
            if (FreeSpace(output) < need + (2L << 30))
                throw new ToolExit("디스크 여유 공간이 부족합니다.");

            var dumpedNow = new HashSet<int>();
            void DumpLun(int lun)
            {
                var name = $"lun{lun}.raw";
                Console.WriteLine($"{Common.Now()} {name} 읽기 ({lunSectors[lun] * Sector / 1024 / 1024} MiB)");
                // 앞 진입에서 받은 앞부분을 이어 읽었다면 이번 진입에서 다 읽은 것이 아니다.
                var resumed = File.Exists(Raw(lun)) && new FileInfo(Raw(lun)).Length >= Chunk;
                var digest = ReadRange(edl, lun, 0, lunSectors[lun], Raw(lun));
                AppendTable(table, new Gen2Row(name, lun, 0, lunSectors[lun], digest));
                if (!resumed)
                    dumpedNow.Add(lun);
            }

            // 작은 LUN 먼저, userdata 가 든 LUN0 을 마지막에.
            foreach (var lun in new[] { 1, 2, 3, 5, 4, 0 })
                if (!done.Contains($"lun{lun}.raw"))
                    DumpLun(lun);

            // 독립 재읽기: 작은 파티션을 전체 LUN 과 별개로 다시 읽어 대조한다.
            // LUN 덤프가 앞 실행(앞선 EDL 진입)에서 만들어졌으면, 그 사이 부트 펌웨어가 고쳐 쓴 파티션
            // (예: uefivarstore)이 다를 수 있다. 그때는 그 LUN 을 이번 실행에서 다시 덤프하고 다시 대조한다.
            // 이번 실행에서 덤프한 LUN 과도 다르면 읽기 문제로 보고 멈춘다.
            Console.WriteLine($"{Common.Now()} 파티션 독립 재읽기");
            static string Stem(string n)
            {
                var parts = n.Split('.');
                return string.Join('.', parts[..^2]);
            }
            var verified = done.Where(n => n.EndsWith(".bin")).Select(Stem).ToHashSet();
            foreach (var entry in luns)
            {
                var lun = entry.Lun;
                var pending = entry.Partitions.Where(p => p.Sectors * Sector <= RereadMax).ToList();
                var i = 0;
                while (i < pending.Count)
                {
                    var part = pending[i];
                    var fname = $"{part.Name}.{lun}.bin";
                    i++;
                    if (done.Contains(fname))
                        continue;
                    var path = Path.Combine(output, fname);
                    File.Delete(path);                  // 대조를 통과하지 못한 이전 재읽기는 버린다
                    var digest = ReadRange(edl, lun, part.Start, part.Sectors, path);
                    var old = new byte[part.Sectors * Sector];
                    using (var f = File.OpenRead(Raw(lun)))
                    {
                        f.Seek(part.Start * Sector, SeekOrigin.Begin);
                        f.ReadExactly(old);
                    }
                    if (Common.Sha256(old) != digest)
                    {
                        var fresh = File.ReadAllBytes(path);
                        var changed = 0;
                        for (var k = 0; k < old.Length; k += Sector)
                            if (!old.AsSpan(k, Sector).SequenceEqual(fresh.AsSpan(k, Math.Min(Sector, fresh.Length - k))))
                                changed++;
                        if (dumpedNow.Contains(lun))
                            throw new EdlException($"{part.Name}: 이번 실행에서 읽은 LUN{lun} 과도 다릅니다 ({changed} 섹터). 읽기 문제로 보고 멈춥니다.");
                        Console.WriteLine($"  {part.Name}: 앞 진입 때 덤프한 LUN{lun} 과 {changed} 섹터 다름. " +
                                          $"그 사이 기기에서 바뀐 것으로 보고 LUN{lun} 을 다시 읽습니다.");
                        if (manifest["refreshed_luns"] is not JsonArray refreshed)
                            manifest["refreshed_luns"] = refreshed = [];
                        refreshed.Add((JsonNode)new JsonObject
                        {
                            ["lun"] = lun, ["partition"] = part.Name, ["changed_sectors"] = changed, ["time"] = UnixTime(),
                        });
                        WriteJson(Path.Combine(output, "manifest.json"), manifest);
                        var keep = ParseTable(table).Where(r => r.Lun != lun);
                        Common.WriteText(table, string.Concat(keep.Select(r => r.Line)));
                        done.RemoveWhere(n => n == $"lun{lun}.raw" || n.EndsWith($".{lun}.bin"));
                        File.Delete(Raw(lun));
                        DumpLun(lun);
                        i = 0;                          // 이 LUN 의 재읽기를 처음부터 다시
                        continue;
                    }
                    AppendTable(table, new Gen2Row(fname, lun, part.Start, part.Sectors, digest));
                    verified.Add(part.Name);
                }
            }
            var missing = VerifyNames.Where(n => !verified.Contains(n)).ToList();
            if (missing.Count > 0)
                throw new EdlException("설치에 필요한 파티션을 찾지 못했습니다: " + string.Join(", ", missing));

            manifest["full_backup_complete"] = true;
            manifest["independent_reread_ok"] = true;
            WriteJson(Path.Combine(output, "manifest.json"), manifest);
            File.Delete(Path.Combine(output, "error.json"));
            Console.WriteLine("FULL_BACKUP_COMPLETE");
        }
        catch (Exception e)
        {
            WriteJson(Path.Combine(output, "error.json"), new JsonObject { ["type"] = e.GetType().Name, ["message"] = e.Message });
            throw;
        }
    }

    /// <summary>tf gen2 backup: 백업 → 저장된 파일로 다시 검증 → 폴더 안내문.</summary>
    public static void Backup(string output, bool resume)
    {
        if (resume)
        {
            if (!File.Exists(Path.Combine(output, "manifest.json")))
                throw new ToolExit($"이어서 쓸 백업 폴더가 아닙니다: {output}");
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            if (Directory.Exists(output))
                throw new ToolExit($"이미 백업 폴더가 있습니다: {output}");
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(output);
            else
                Directory.CreateDirectory(output, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        BackupDevice(output, resume);
        Console.WriteLine("== 저장된 파일로 다시 검증");
        Verify(output);
        WriteReadme(output);
    }

    /// <summary>어느 기기의 백업인지, 되돌리는 방법을 남긴다. 시리얼은 파일에만 쓰고 화면에는 출력하지 않는다.</summary>
    static void WriteReadme(string output)
    {
        var m = ReadJson(Path.Combine(output, "manifest.json"));
        var cli = Common.Cli;
        Common.WriteText(Path.Combine(output, "README.md"), $"""
            # 토스 프론트 2세대(PLF20WH) 순정 UFS 백업

            - 모델: {m["model"]}
            - 기기 칩 시리얼: {m["chip_serial"]}
            - 백업 시각: {Path.GetFileName(output)}
            - 섹터 크기: {m["sector_size"]} B, LUN 6개

            이 백업은 위 칩 시리얼의 기기 한 대에만 쓴다. 다른 2세대 기기에 쓰지 않는다
            (시리얼·보정값 같은 기기 고유 데이터가 들어 있다). 같은 이유로 공유·업로드하지 않는다.

            ## 들어 있는 것

            - table.txt: 영역마다 "이름 LUN 시작섹터 섹터수 SHA-256" (10진수, 1섹터 = {m["sector_size"]} B).
            - lunN.raw: LUN N 전체를 그대로 읽은 것 (N = 0~5). userdata·super 포함.
            - <이름>.N.bin: 그 파티션을 전체 LUN 과 별개로 다시 읽어 대조한 사본(≤256 MiB 파티션).
            - manifest.json: GPT 파티션 표와 저장장치 정보. error.json 이 있으면 백업이 중간에 실패한 것.

            ## 되돌리는 방법

            설치 때 쓴 범위(super·vbmeta_b·smraw 첫 섹터·metadata·userdata 앞부분)를 이 백업에서 꺼내 다시 쓴다.
            칩 시리얼·GPT 가 이 백업과 같을 때만 쓰고, 16 MiB 마다 다시 읽어 대조한다.
            가짜 기기로만 시험했고 실기에서 되돌려 본 적은 아직 없다.

                {cli} gen2 restore gen2/out/<설치 시각>                   userdata 는 앞 64 MiB 만 지움
                {cli} gen2 restore gen2/out/<설치 시각> --with-userdata   userdata 전체도 되돌림(오래 걸림)

            """.Replace("\r", ""));
    }
}
