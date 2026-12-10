// 2세대 설치 이미지(또는 되돌리기 폴더)를 EDL 로 기록한다. 기기에 쓰는 유일한 부분이다.
//
// plan.json 에 적힌 범위에만 쓴다(전송 계층에서 그 밖의 program·erase·patch·power 를 막는다).
// 순서: 기기 확인 → super(5 GiB) → vbmeta_b → smraw 첫 섹터 → metadata·userdata 앞 64 MiB 를 0 으로.
// 모든 쓰기는 16 MiB 단위로 쓰고 곧바로 다시 읽어 같은지 확인한다. USB 가 끊기면 EDL 로 다시
// 들어간 뒤 같은 명령을 다시 실행하면, 이미 같은 내용인 구간은 건너뛰고 이어서 쓴다.
//
// 쓰기 전에 확인하는 것:
//   - 칩 시리얼이 백업과 같다(다른 기기에 쓰지 않는다).
//   - LUN0·LUN4 의 GPT 가 백업과 같다.
//   - vbmeta_b·smraw 첫 섹터가 plan 의 쓰기 전 값(stock_sha256)이거나 이미 목표 값이다. 그 밖이면 멈춘다.
// 되돌리기: MakeRestore 로 백업에서 같은 범위를 꺼낸 폴더를 만든 뒤 이 도구로 쓴다.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Tf;

public static class Gen2Flash
{
    const int Sector = Gen2.Sector;
    const int Step = 16 * 1024 * 1024 / Sector;                 // 한 번에 쓰고 다시 읽는 섹터 수 (16 MiB)

    public record PlanWrite(string? File, string? Partition, string? Erase, int Lun, long Start, long Sectors, string? Sha256, string? StockSha256)
    {
        public string Name => Partition ?? Erase!;
    }

    public static List<PlanWrite> Writes(JsonObject plan) =>
        plan["writes"]!.AsArray().Select(w => new PlanWrite((string?)w!["file"], (string?)w["partition"], (string?)w["erase"],
                                                        (int)w["lun"]!, (long)w["start"]!, (long)w["sectors"]!,
                                                        (string?)w["sha256"], (string?)w["stock_sha256"])).ToList();

    static (JsonObject Plan, JsonObject Manifest) Load(string output)
    {
        var plan = Gen2.ReadJson(Path.Combine(output, "plan.json"));
        var manifest = Gen2.ReadJson(Path.Combine((string)plan["backup"]!, "manifest.json"));
        foreach (var w in Writes(plan).Where(w => w.File is not null))
        {
            var path = Path.Combine(output, w.File!);
            if (new FileInfo(path).Length != w.Sectors * Sector || Common.Sha256File(path) != w.Sha256)
                throw new ToolExit($"{w.File} 이 plan.json 과 다릅니다.");
        }
        return (plan, manifest);
    }

    /// <summary>chunk(오프셋 섹터, 섹터 수) 가 돌려주는 내용을 STEP 단위로 쓰고 다시 읽어 대조한다.
    /// 이미 같은 구간은 건너뛴다. (super 5 GiB 를 한 번에 메모리에 올리지 않는다)</summary>
    static void WriteVerified(Edl edl, int lun, long start, long total, Func<long, int, byte[]> chunk, string label)
    {
        long done = 0, skipped = 0;
        var clock = Stopwatch.StartNew();
        while (done < total)
        {
            var n = (int)Math.Min(Step, total - done);
            var want = chunk(done, n);
            if (want.Length != n * Sector)
                throw new ToolExit($"{label}: 파일이 계획보다 짧습니다.");
            if (edl.ReadBytes(lun, start + done, n).AsSpan().SequenceEqual(want))
                skipped += n;
            else
            {
                edl.Program(lun, start + done, want);
                if (!edl.ReadBytes(lun, start + done, n).AsSpan().SequenceEqual(want))
                    throw new EdlException($"{label}: 쓴 뒤 다시 읽은 내용이 다릅니다 (섹터 {start + done})");
            }
            done += n;
            if (total >= Step * 16 && done % (Step * 16) == 0)
                Console.WriteLine($"  {label}: {(done * Sector) >> 20}/{(total * Sector) >> 20} MiB");
        }
        Console.WriteLine($"  {label}: 완료 ({(total * Sector) >> 20} MiB, 이미 같던 구간 {(skipped * Sector) >> 20} MiB, " +
                          $"{clock.Elapsed.TotalSeconds:F0}초)");
    }

    public static void Flash(string output)
    {
        var (plan, manifest) = Load(output);
        var writes = Writes(plan);
        var ranges = writes.Select(w => (w.Lun, w.Start, w.Sectors)).ToList();

        using var edl = Gen2.Connect(ranges);
        Console.WriteLine("== 기기 확인");
        if (edl.Chip != (string?)manifest["chip_serial"])
            throw new ToolExit("백업한 기기가 아닙니다. 아무것도 쓰지 않았습니다.");
        var luns = Gen2.ParseLuns(manifest["luns"]);
        foreach (var lun in new[] { 0, 4 })
            if (!Gen2.ReadGpt(edl, lun).Equals(luns.First(e => e.Lun == lun)))
                throw new ToolExit($"LUN{lun} GPT 가 백업과 다릅니다. 아무것도 쓰지 않았습니다.");
        foreach (var w in writes.Where(w => w.StockSha256 is not null && w.Sectors <= Step))
        {
            var now = Common.Sha256(edl.ReadBytes(w.Lun, w.Start, w.Sectors));
            var state = now == w.StockSha256 ? "쓰기 전 값" : now == w.Sha256 ? "이미 기록됨" : null;
            if (state is null)
                throw new ToolExit($"{w.Partition} 가 예상한 쓰기 전 값도 목표 값도 아닙니다. 아무것도 쓰지 않았습니다.");
            Console.WriteLine($"  {w.Partition}: {state}");
        }
        Console.WriteLine("  칩 시리얼·GPT 일치");

        int Rank(PlanWrite w) => w.Partition switch { "super" => 0, "vbmeta_b" => 1, "smraw" => 2, _ => 3 };
        foreach (var w in writes.OrderBy(Rank))              // OrderBy 는 같은 순위의 원래 순서를 지킨다
        {
            if (w.File is not null)
            {
                Console.WriteLine($"== {w.Partition} 쓰기");
                using var f = File.OpenRead(Path.Combine(output, w.File));
                WriteVerified(edl, w.Lun, w.Start, w.Sectors, (off, n) =>
                {
                    var buf = new byte[n * Sector];
                    f.Seek(off * Sector, SeekOrigin.Begin);
                    var got = f.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
                    return got == buf.Length ? buf : buf[..got];
                }, w.Partition!);
            }
            else
            {
                Console.WriteLine($"== {w.Erase} 앞 {(w.Sectors * Sector) >> 20} MiB 지우기(0 으로 쓰기)");
                WriteVerified(edl, w.Lun, w.Start, w.Sectors, (_, n) => new byte[n * Sector], w.Erase!);
            }
        }
        Gen2.WriteJson(Path.Combine(output, "flashed.json"), new JsonObject { ["time"] = Gen2.UnixTime(), ["writes"] = plan["writes"]!.DeepClone() });
        Console.WriteLine("ALL_WRITES_VERIFIED");
        Console.WriteLine("USB-C 전원을 뺐다가 버튼을 누르지 말고 다시 꽂으면 기기가 새로 쓴 시스템으로 부팅합니다.");
    }

    // ----------------------------------------------------------------------- 되돌리기 폴더

    static string CopyRange(string src, long start, long sectors, string dest)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var f = File.OpenRead(src);
        using var o = File.Create(dest);
        f.Seek(start * Sector, SeekOrigin.Begin);
        var buf = new byte[64 << 20];
        var left = sectors * Sector;
        while (left > 0)
        {
            var n = f.Read(buf, 0, (int)Math.Min(left, buf.Length));
            if (n == 0)
                throw new ToolExit($"{src} 가 짧습니다.");
            o.Write(buf, 0, n);
            h.AppendData(buf, 0, n);
            left -= n;
        }
        return Common.Hex(h.GetHashAndReset());
    }

    /// <summary>설치 때 기록한 범위를 백업의 원래 내용으로 되돌리는 폴더(gen2/out/restore-&lt;시각&gt;)를 만든다.
    /// smraw 첫 섹터·vbmeta_b·super·metadata 를 백업 값으로 쓴다. userdata 는 기본으로 앞 64 MiB 만 0 으로 지워
    /// 순정 시스템이 새로 초기화하게 한다. withUserdata 면 백업의 userdata 전체(약 19.6 GiB)를 되돌린다.</summary>
    public static string MakeRestore(string install, bool withUserdata)
    {
        var plan = Gen2.ReadJson(Path.Combine(install, "plan.json"));
        var backup = (string)plan["backup"]!;
        var manifest = Gen2.ReadJson(Path.Combine(backup, "manifest.json"));
        var rows = Gen2.ParseTable(Path.Combine(backup, "table.txt")).ToDictionary(r => r.Name, r => r.Sha);
        var output = Path.Combine(Paths.Gen2Out, $"restore-{Common.Timestamp()}");
        if (Directory.Exists(output))
            throw new ToolExit($"이미 있는 폴더입니다: {output}");
        Directory.CreateDirectory(output);

        var writes = new JsonArray();
        var used = new SortedSet<int>();
        foreach (var w in Writes(plan))
        {
            var name = w.Name;
            used.Add(w.Lun);
            if (name == "userdata" && !withUserdata)
            {
                writes.Add((JsonNode)new JsonObject { ["erase"] = "userdata", ["lun"] = w.Lun, ["start"] = w.Start, ["sectors"] = w.Sectors });
                continue;
            }
            var sectors = name is "userdata" or "metadata" ? Gen2.Part(manifest, w.Lun, name).Sectors : w.Sectors;
            var fname = $"{name}.img";
            var digest = CopyRange(Path.Combine(backup, $"lun{w.Lun}.raw"), w.Start, sectors, Path.Combine(output, fname));
            writes.Add((JsonNode)new JsonObject
            {
                ["file"] = fname, ["partition"] = name, ["lun"] = w.Lun, ["start"] = w.Start, ["sectors"] = sectors, ["sha256"] = digest,
                ["stock_sha256"] = w.Sha256,                     // 기기에 지금 있어야 할 값 = 설치한 값
            });
            Console.WriteLine($"  {fname}: {(sectors * Sector) >> 20} MiB");
        }
        // 백업 파일 자체가 table.txt 와 같은지(되돌릴 원본이 온전한지) 확인
        foreach (var lun in used)
        {
            Console.WriteLine($"  lun{lun}.raw 해시 확인 중…");
            if (Common.Sha256File(Path.Combine(backup, $"lun{lun}.raw")) != rows[$"lun{lun}.raw"])
                throw new ToolExit($"백업 lun{lun}.raw 가 table.txt 와 다릅니다.");
        }
        Gen2.WriteJson(Path.Combine(output, "plan.json"), new JsonObject
        {
            ["model"] = "PLF20WH", ["backup"] = backup, ["restore_of"] = Path.GetFullPath(install), ["writes"] = writes,
        });
        Console.WriteLine($"되돌리기 파일 준비: {output}");
        return output;
    }
}
