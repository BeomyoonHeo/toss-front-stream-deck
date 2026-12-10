// 2세대(PLF20WH) LineageOS 23.2 GAPPS 설치 이미지를 오프라인으로 만든다. 기기에는 연결하지 않는다.
//
// 결과는 gen2/out/<시각>/ 에 남는다. GSI(약 1.3 GB)는 처음 한 번 내려받아 gen2/cache/gsi/ 에 둔다.
//   super.img     LUN0 super 전체(5 GiB, raw). system_b = GAPPS GSI,
//                 vendor_b = 순정 + 세 파일 수정, odm_b·vendor_dlkm_b·system_dlkm_b = 순정
//   vbmeta_b.img  순정 vbmeta_b 에서 flags 만 0 → 3 (AVB 검증·hashtree 끔, 서명은 그대로)
//   smraw-0.img   순정 smraw 첫 4096 B 에 SYSDEBUGMODE=true(0x300)·APPDEBUGMODE=true(0x400)
//   plan.json     파일별 LUN·시작 섹터·섹터 수·sha256. 기록 도구가 이 파일만 읽는다.
//
// smraw 를 쓰는 이유: 이 기기 ABL(abl_a = abl_b, 빌드 날짜 May 9 2025)은 smraw 0x300 의
// SYSDEBUGMODE=true 를 읽으면 IsUnlocked·IsUnlockCritical 을 참으로 돌려 기기를 잠금 해제 상태로
// 다룬다. 빌드 475 ABL 처럼 읽은 직후 false 로 덮어쓰는 코드는 이 ABL 에 없다(역어셈블로 확인).
// 그래서 ABL 해시를 고정해 두고, 다르면 멈춘다.
//
// vendor 수정(공개 사례 gugu9999gu/toss-front-custom docs/lineage-second-device.md 와 같은 세 곳):
//   etc/vintf/manifest/qfp-daemon.xml  응답하지 않는 AIDL 지문 HAL 선언 제거 (부팅 중 system_server 대기 해소)
//   bin/init.qcom.usb.sh               초기 USB 조합 diag,adb,serial_cdev,acm_tty → adb
//   build.prop                         vendor.usb.use_gadget_hal=1 → 0
// 파일 크기를 바꾸지 않고 이미지 안 데이터 블록만 고친다. vendor 는 shared_blocks(중복 블록 공유)
// 파일시스템이라, 고치는 블록이 다른 파일과 공유되지 않는지 먼저 확인한다.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using SharpCompress.Archives.SevenZip;

namespace Tf;

public static class Gen2Build
{
    const int Sector = Gen2.Sector;
    static string GsiDir => Path.Combine(Paths.Gen2, "cache", "gsi");
    const string Gsi7z = "LineageOS-23.2-20260524-GAPPS-EXT4-GSI.7z";
    const string GsiUrl = "https://sourceforge.net/projects/misterztr-gsi/files/LineageOS/Android%2016/" +
                          "LineageOS-23.2-20260524-GAPPS-EXT4-GSI.7z/download";
    const string Gsi7zMd5 = "8d5a503a0793c1498e23fde4528db62f";          // SourceForge RSS 공개값
    const string GsiImg = "LineageOS-23.2-20260524-GAPPS-EXT4-GSI.img";
    const string GsiImgSha = "321ff2fc3a498109bec94a38b515f3c709cc1534320c897cddb587f6aa4303d4";
    const string AblSha = "c0c7df80786ce25c94d5c96ed37952e371f873c28eb61a2d490e62b0503c7edd";   // 분석한 ABL (A·B 같음)

    const long SuperSize = 5L << 30;
    const string Group = "qti_dynamic_partitions_b";
    const long GroupMax = 5364514816;                                     // 순정 super 메타데이터 값
    static readonly string[] StockParts = ["vendor_b", "odm_b", "vendor_dlkm_b", "system_dlkm_b"];

    const string UsbOld = "diag,adb,serial_cdev,acm_tty";
    static readonly (string Rel, string Kind)[] VendorEdits =
    [
        ("etc/vintf/manifest/qfp-daemon.xml", "qfp"),
        ("bin/init.qcom.usb.sh", "usb"),
        ("build.prop", "prop"),
    ];

    public static Dictionary<string, Gen2Row> Table(string backup) =>
        Gen2.ParseTable(Path.Combine(backup, "table.txt")).ToDictionary(r => r.Name);

    /// <summary>백업의 파티션 파일을 table.txt 해시와 대조한 뒤 내용을 돌려준다.</summary>
    static byte[] CheckedBin(string backup, Dictionary<string, Gen2Row> rows, string name)
    {
        var data = File.ReadAllBytes(Path.Combine(backup, name));
        if (Common.Sha256(data) != rows[name].Sha)
            throw new ToolExit($"{name} 이 table.txt 해시와 다릅니다.");
        return data;
    }

    static Dictionary<string, string> ExtractStock(string backup, JsonObject manifest, string work)
    {
        var sp = Gen2.Part(manifest, 0, "super");
        var baseOffset = sp.Start * Sector;
        var output = new Dictionary<string, string>();
        using var f = File.OpenRead(Path.Combine(backup, "lun0.raw"));
        var lp = Lp.Read(f, baseOffset, 1);                    // 활성 슬롯 B 의 메타데이터
        if ((lp.MetaMax, lp.Slots) != (65536u, 3u))
            throw new ToolExit($"super 메타데이터 형식이 예상과 다릅니다: {lp.MetaMax}, {lp.Slots}");
        foreach (var name in StockParts)
        {
            var dest = Path.Combine(work, name + ".img");
            Lp.Extract(f, baseOffset, lp, name, dest);
            output[name] = dest;
            Console.WriteLine($"  {name}: {new FileInfo(dest).Length / 1024 / 1024} MiB");
        }
        return output;
    }

    static int IndexOf(byte[] data, string text, int from = 0)
    {
        var at = data.AsSpan(from).IndexOf(Encoding.ASCII.GetBytes(text));
        return at < 0 ? -1 : from + at;
    }

    static List<XElement> FingerprintHals(byte[] data) =>
        XDocument.Parse(Encoding.UTF8.GetString(data)).Root!.Elements("hal")
                 .Where(h => h.Element("name")?.Value == "android.hardware.biometrics.fingerprint").ToList();

    public static byte[] EditQfp(byte[] data)
    {
        var hals = FingerprintHals(data);
        if (hals.Count != 1 || (string?)hals[0].Attribute("format") != "aidl")
            throw new ToolExit("qfp-daemon.xml 의 AIDL 지문 HAL 선언이 예상과 다릅니다.");
        var start = IndexOf(data, "<hal format=\"aidl\">");
        var end = start < 0 ? -1 : IndexOf(data, "</hal>", start);
        if (start < 0 || end < 0)
            throw new ToolExit("qfp-daemon.xml 블록 위치가 예상과 다릅니다.");
        end += "</hal>".Length;
        if (IndexOf(data[start..end], "biometrics.fingerprint") < 0)
            throw new ToolExit("qfp-daemon.xml 블록 위치가 예상과 다릅니다.");
        var result = (byte[])data.Clone();
        for (var i = start; i < end; i++)
            if (result[i] != 0x0A)
                result[i] = 0x20;
        if (FingerprintHals(result).Count > 0)               // 여전히 올바른 XML 인지 함께 본다
            throw new ToolExit("지문 HAL 선언이 남았습니다.");
        return result;
    }

    public static byte[] EditUsb(byte[] data)
    {
        var lines = Encoding.Latin1.GetString(data).Split('\n');
        var hits = 0;
        for (var i = 0; i < lines.Length; i++)
            foreach (var key in new[] { "setprop persist.sys.usb.config ", "setprop persist.vendor.usb.config " })
                if (lines[i] == key + UsbOld)                  // 들여쓰기 없는 무조건 실행 줄만
                {
                    lines[i] = (key + "adb").PadRight(lines[i].Length, ' ');
                    hits++;
                }
        if (hits != 2)
            throw new ToolExit($"init.qcom.usb.sh 에서 바꿀 줄이 2개가 아니라 {hits}개입니다.");
        return Encoding.Latin1.GetBytes(string.Join('\n', lines));
    }

    public static byte[] EditProp(byte[] data)
    {
        var text = Encoding.Latin1.GetString(data);
        const string old = "\nvendor.usb.use_gadget_hal=1\n", fresh = "\nvendor.usb.use_gadget_hal=0\n";
        var count = 0;
        for (var at = text.IndexOf(old, StringComparison.Ordinal); at >= 0; at = text.IndexOf(old, at + 1, StringComparison.Ordinal))
            count++;
        if (count != 1)
            throw new ToolExit("build.prop 에 vendor.usb.use_gadget_hal=1 이 한 번 있어야 합니다.");
        return Encoding.Latin1.GetBytes(text.Replace(old, fresh));
    }

    /// <summary>shared_blocks: 고칠 파일의 물리 블록을 다른 파일(또는 같은 파일의 다른 위치)이 함께 쓰면 멈춘다.
    /// 폴더 트리 전체를 돌며 모든 inode 의 extent 를 본다. 하드 링크는 inode 하나로 센다.</summary>
    public static void CheckShared(Ext4 fs, Dictionary<string, List<long>> blocks)
    {
        var owner = new Dictionary<long, string>();
        foreach (var (rel, list) in blocks)
            foreach (var b in list)
                owner[b] = rel;
        var target = blocks.Keys.ToDictionary(rel => rel, rel => fs.Find(rel).Number);
        var refs = owner.Keys.ToDictionary(b => b, _ => 0);
        var seen = new HashSet<uint>();
        foreach (var (path, inode) in fs.Walk())
        {
            if (!seen.Add(inode.Number))
                continue;
            var meta = new List<long>();
            var extents = fs.Map(inode, meta);
            foreach (var b in meta)
                if (owner.TryGetValue(b, out var rel))
                    throw new ToolExit($"{rel} 의 블록 {b} 을 {path} 도 쓰고 있어 고칠 수 없습니다.");
            foreach (var (_, physical, length, _) in extents)
                foreach (var (b, rel) in owner)
                    if (b >= physical && b < physical + length && (inode.Number != target[rel] || ++refs[b] > 1))
                        throw new ToolExit($"{rel} 의 블록 {b} 을 {path} 도 쓰고 있어 고칠 수 없습니다.");
        }
    }

    static long PatchVendor(string vendor)
    {
        var blocks = new Dictionary<string, List<long>>();
        var sizes = new Dictionary<string, long>();
        using (var fs = new Ext4(vendor))
        {
            if (fs.BlockSize != Sector)
                throw new ToolExit("vendor 블록 크기가 4096 이 아닙니다.");
            foreach (var (rel, _) in VendorEdits)
            {
                var inode = fs.Find(rel);
                if (!inode.IsFile || inode.Size <= 0)
                    throw new ToolExit($"{rel}: 크기를 읽지 못했습니다.");
                blocks[rel] = fs.Blocks(inode);
                sizes[rel] = inode.Size;
            }
            CheckShared(fs, blocks);
        }

        long changed = 0;
        using (var img = new FileStream(vendor, FileMode.Open, FileAccess.ReadWrite))
            foreach (var (rel, kind) in VendorEdits)
            {
                var bl = blocks[rel];
                var data = new byte[bl.Count * Sector];
                for (var i = 0; i < bl.Count; i++)
                {
                    img.Seek(bl[i] * Sector, SeekOrigin.Begin);
                    img.ReadExactly(data.AsSpan(i * Sector, Sector));
                }
                data = data[..(int)sizes[rel]];
                var edited = kind switch { "qfp" => EditQfp(data), "usb" => EditUsb(data), _ => EditProp(data) };
                if (edited.Length != data.Length)
                    throw new ToolExit($"{rel}: 고친 뒤 크기가 달라졌습니다.");
                var diff = data.Zip(edited).Count(p => p.First != p.Second);
                changed += diff;
                for (var i = 0; i < bl.Count; i++)
                {
                    var from = i * Sector;
                    img.Seek(bl[i] * Sector, SeekOrigin.Begin);
                    img.Write(edited, from, Math.Min(Sector, edited.Length - from));
                }
                Console.WriteLine($"  {rel}: {diff} 바이트 변경");
            }
        // 고친 내용을 파일시스템을 거쳐 다시 읽어 확인한다.
        using (var fs = new Ext4(vendor))
            foreach (var (rel, kind) in VendorEdits)
            {
                var got = Encoding.Latin1.GetString(fs.ReadFile(rel));
                var ok = kind switch
                {
                    "qfp" => !got.Contains("biometrics.fingerprint"),
                    "usb" => got.Contains("setprop persist.sys.usb.config adb "),
                    _ => got.Contains("vendor.usb.use_gadget_hal=0"),
                };
                if (!ok)
                    throw new ToolExit($"{rel}: 고친 내용이 파일시스템에서 보이지 않습니다.");
            }
        return changed;
    }

    static long BuildSuper(List<(string Name, string Path)> images, string output)
    {
        var total = images.Sum(i => new FileInfo(i.Path).Length);
        if (total > GroupMax - (64L << 20))
            throw new ToolExit($"super 에 들어가지 않습니다: {total} > {GroupMax}");
        Console.WriteLine($"  합계 {total / (double)(1L << 30):F2} GiB / 그룹 한도 {GroupMax / (double)(1L << 30):F2} GiB");
        var super = Path.Combine(output, "super.img");
        var layout = Lp.Write(super, SuperSize, 524288, 3, Group, GroupMax, virtualAb: true, images);   // 순정과 같은 정렬
        // 다시 읽어 각 파티션이 입력과 같은지 확인한다.
        Lp.Check(super, layout, images);
        Common.WriteText(Path.Combine(output, "super.txt"),
                         string.Concat(layout.Select(l => $"{l.Name} {l.Start} {l.Sectors}\n")));
        return total;
    }

    public static byte[] MakeVbmeta(byte[] data)
    {
        if (Encoding.ASCII.GetString(data, 0, 4) != "AVB0")
            throw new ToolExit("vbmeta_b 가 AVB 이미지가 아닙니다.");
        var flags = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(120));
        if (flags != 0)
            throw new ToolExit($"vbmeta_b flags 가 이미 {flags} 입니다.");
        var result = (byte[])data.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(120), 3);
        return result;
    }

    public static byte[] MakeSmraw(byte[] data)
    {
        var sector = data[..Sector];
        foreach (var (off, text) in new[] { (0x300, "SYSDEBUGMODE=true"), (0x400, "APPDEBUGMODE=true") })
        {
            if (sector.AsSpan(off, 0x40).ContainsAnyExcept((byte)0))
                throw new ToolExit($"smraw 0x{off:x} 필드가 비어 있지 않습니다.");
            Encoding.ASCII.GetBytes(text).CopyTo(sector, off);
        }
        return sector;
    }

    public static string Build(string backup)
    {
        var manifest = Gen2.ReadJson(Path.Combine(backup, "manifest.json"));
        if (manifest["full_backup_complete"]?.GetValue<bool>() != true)
            throw new ToolExit("완료된 전체 백업이 아닙니다.");
        var rows = Table(backup);

        Console.WriteLine("== 입력 확인");
        foreach (var name in new[] { "abl_a.4.bin", "abl_b.4.bin" })
        {
            CheckedBin(backup, rows, name);
            if (rows[name].Sha != AblSha)
                throw new ToolExit($"{name} 이 분석한 ABL 과 다릅니다. smraw 경로가 맞는지 다시 분석해야 합니다.");
        }
        var gsiImg = Path.Combine(GsiDir, "x", GsiImg);
        if (!File.Exists(gsiImg) || Common.Sha256File(gsiImg) != GsiImgSha)
        {
            Common.Download(GsiUrl, Path.Combine(GsiDir, Gsi7z), md5: Gsi7zMd5);
            Console.WriteLine("  GSI 압축 풀기 (몇 분 걸립니다)");
            var x = Path.Combine(GsiDir, "x");
            if (Directory.Exists(x))
                Directory.Delete(x, true);
            Directory.CreateDirectory(x);
            using (var archive = SevenZipArchive.OpenArchive(Path.Combine(GsiDir, Gsi7z)))
            {
                var entries = archive.Entries.ToList();
                if (entries.Count != 1 || entries[0].Key != GsiImg)
                    throw new ToolExit($"GSI 압축 파일 안에 {GsiImg} 하나만 있어야 합니다.");
                using var src = entries[0].OpenEntryStream();
                using var dst = File.Create(gsiImg);
                src.CopyTo(dst, 8 << 20);
            }
            if (Common.Sha256File(gsiImg) != GsiImgSha)
                throw new ToolExit("풀어낸 GSI 이미지 해시가 다릅니다.");
        }
        Console.WriteLine("  ABL·GSI 해시 일치");

        var output = Path.Combine(Paths.Gen2Out, Common.Timestamp());
        var work = Path.Combine(output, "work");
        if (Directory.Exists(output))
            throw new ToolExit($"이미 있는 폴더입니다: {output}");
        Directory.CreateDirectory(work);

        Console.WriteLine("== 순정 동적 파티션 꺼내기 (슬롯 B)");
        var stock = ExtractStock(backup, manifest, work);

        Console.WriteLine("== vendor 세 파일 수정");
        var changed = PatchVendor(stock["vendor_b"]);

        Console.WriteLine("== super 조립");
        File.Copy(gsiImg, Path.Combine(work, "system_b.img"));
        var images = new List<(string, string)> { ("system_b", Path.Combine(work, "system_b.img")) };
        images.AddRange(StockParts.Select(n => (n, stock[n])));
        var used = BuildSuper(images, output);

        Console.WriteLine("== vbmeta_b·smraw");
        File.WriteAllBytes(Path.Combine(output, "vbmeta_b.img"), MakeVbmeta(CheckedBin(backup, rows, "vbmeta_b.4.bin")));
        File.WriteAllBytes(Path.Combine(output, "smraw-0.img"), MakeSmraw(CheckedBin(backup, rows, "smraw.0.bin")));

        var plan = new JsonArray();
        foreach (var (fname, lun, pname) in new[] { ("smraw-0.img", 0, "smraw"), ("vbmeta_b.img", 4, "vbmeta_b"), ("super.img", 0, "super") })
        {
            var p = Gen2.Part(manifest, lun, pname);
            var size = new FileInfo(Path.Combine(output, fname)).Length;
            if (size % Sector != 0 || size / Sector > p.Sectors)
                throw new ToolExit($"{fname} 이 {pname} 파티션보다 큽니다.");
            if (pname != "smraw" && size / Sector != p.Sectors)
                throw new ToolExit($"{fname} 크기가 {pname} 파티션과 다릅니다.");
            var stockBin = Path.Combine(backup, $"{pname}.{lun}.bin");
            plan.Add((JsonNode)new JsonObject
            {
                ["file"] = fname, ["partition"] = pname, ["lun"] = lun, ["start"] = p.Start, ["sectors"] = size / Sector,
                ["sha256"] = Common.Sha256File(Path.Combine(output, fname)),
                ["stock_sha256"] = File.Exists(stockBin) ? Common.Sha256File(stockBin, size) : null,
            });
        }
        foreach (var pname in new[] { "metadata", "userdata" })
        {
            var p = Gen2.Part(manifest, 0, pname);
            plan.Add((JsonNode)new JsonObject { ["erase"] = pname, ["lun"] = 0, ["start"] = p.Start, ["sectors"] = Math.Min(p.Sectors, 16384) });
        }
        Gen2.WriteJson(Path.Combine(output, "plan.json"), new JsonObject
        {
            ["model"] = "PLF20WH", ["backup"] = Path.GetFullPath(backup), ["gsi"] = GsiImg, ["gsi_sha256"] = GsiImgSha,
            ["abl_sha256"] = AblSha, ["vendor_bytes_changed"] = changed, ["super_used"] = used, ["writes"] = plan,
        });
        Directory.Delete(work, true);
        Console.WriteLine($"완료: {output}");
        return output;
    }
}
