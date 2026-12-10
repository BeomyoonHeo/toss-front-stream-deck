// build 가 쓰는 이미지 형식 코드(sparse, super, boot, vbmeta, ext4)를 시험한다.
// RefTools 를 쓰는 시험은 예전 도구(lpmake, avbtool, mke2fs·e2fsck·debugfs)의 결과와 맞춰 본다.
// 예전 도구는 Docker 안에서 돌리고, Docker 가 없으면 그 시험만 건너뛴다. 설치 도구 자체는 Docker 를 쓰지 않는다.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Tf.Tests;

public static class RefTools
{
    const string Image = "toss-front-builder";
    // 예전 Python 도구가 같은 이름으로 쓰는 이미지라 내용도 같게 둔다.
    const string Dockerfile = "FROM alpine:3.22\nRUN apk add --no-cache android-tools e2fsprogs e2fsprogs-extra xz openssl 7zip\n";

    static readonly Lazy<bool> ready = new(() =>
        Common.Which("docker") is not null && Common.Run("docker", ["version"]).Code == 0 &&
        Common.Run("docker", ["build", "-q", "-t", Image, "-"], input: Dockerfile).Code == 0);

    public static bool Ready => ready.Value;
    public const string Missing = "Docker 가 없어 예전 도구와 맞춰 보는 시험을 건너뜁니다.";

    /// <summary>dir 을 /w 로 붙여 컨테이너 안에서 cmd 를 실행하고 표준 출력을 돌려준다.</summary>
    public static string Sh(string dir, string cmd)
    {
        var r = Common.Run("docker", ["run", "--rm", "-v", $"{dir}:/w", "-w", "/w", Image, "sh", "-euc", cmd]);
        if (r.Code != 0)
            throw new InvalidOperationException($"예전 도구 실패: {cmd}\n{r.Err}");
        return r.Out;
    }
}

public class SparseTests : IDisposable
{
    readonly TestHome home = new();

    public void Dispose() => home.Dispose();

    static byte[] Chunk(ushort type, uint blocks, byte[] body)
    {
        var c = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(c, type);
        BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(4), blocks);
        BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(8), (uint)c.Length);
        body.CopyTo(c, 12);
        return c;
    }

    static byte[] Sparse(int totalBlocks, params byte[][] chunks)
    {
        var head = new byte[28];
        BinaryPrimitives.WriteUInt32LittleEndian(head, 0xED26FF3A);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(8), 28);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10), 12);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12), 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(16), (uint)totalBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(20), (uint)chunks.Length);
        return [.. head, .. chunks.SelectMany(c => c)];
    }

    [Fact]
    public void RawFillSkipCrc()
    {
        const int bs = 4096;
        var raw = Bytes.Random(1, 2 * bs);
        var image = Sparse(10, Chunk(0xCAC1, 2, raw), Chunk(0xCAC2, 3, [1, 2, 3, 4]), Chunk(0xCAC3, 4, []),
                           Chunk(0xCAC1, 1, raw[..bs]), Chunk(0xCAC4, 0, [9, 9, 9, 9]));
        var output = Path.Combine(home.Dir, "out.img");
        Assert.Equal(10L * bs, Tf.Sparse.Unsparse(new MemoryStream(image), output));
        var want = new byte[10 * bs];
        raw.CopyTo(want, 0);
        for (var i = 2 * bs; i < 5 * bs; i += 4)
            new byte[] { 1, 2, 3, 4 }.CopyTo(want, i);
        raw[..bs].CopyTo(want, 9 * bs);
        Assert.Equal(want, File.ReadAllBytes(output));
    }

    [Fact]
    public void BrokenRefused()
    {
        Assert.Throws<ToolExit>(() => Tf.Sparse.Unsparse(new MemoryStream(new byte[64]), Path.Combine(home.Dir, "a")));
        var shortTotal = Sparse(3, Chunk(0xCAC3, 2, []));
        Assert.Contains("머리말과 다릅니다", Assert.Throws<ToolExit>(() => Tf.Sparse.Unsparse(new MemoryStream(shortTotal), Path.Combine(home.Dir, "b"))).Message);
    }
}

public class LpTests : IDisposable
{
    readonly TestHome home = new();

    public void Dispose() => home.Dispose();

    List<(string Name, string Path)> Images(params int[] blocks)
    {
        var list = new List<(string, string)>();
        for (var i = 0; i < blocks.Length; i++)
        {
            var name = ((char)('a' + i)).ToString();
            var path = Path.Combine(home.Dir, name + ".img");
            File.WriteAllBytes(path, Bytes.Random(i, blocks[i] * 4096));
            list.Add((name, path));
        }
        return list;
    }

    string Super => Path.Combine(home.Dir, "super.img");

    [Fact]
    public void WriteThenCheck()
    {
        var images = Images(256, 5, 1);
        var layout = Lp.Write(Super, 8 << 20, 1 << 20, 2, "g", 7 << 20, false, images);
        // 첫 파티션: (4 KiB + (4 KiB + 64 KiB × 2) × 2) 를 1 MiB 로 올린 섹터 2048. 다음 것도 1 MiB 경계에서 시작한다.
        Assert.Equal([("a", 2048L, 2048L), ("b", 4096L, 40L), ("c", 6144L, 8L)], layout);
        Assert.Equal(8L << 20, new FileInfo(Super).Length);
        Lp.Check(Super, layout, images);
        using var f = File.OpenRead(Super);
        var header = new byte[12];
        f.Seek(12288, SeekOrigin.Begin);
        f.ReadExactly(header);
        Assert.Equal((10, 0, 128u), (BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4)), BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6)),
                                    BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8))));
    }

    [Fact]
    public void VirtualAbHeader()
    {
        var images = Images(3, 2);
        var layout = Lp.Write(Super, 4 << 20, 524288, 3, "g_b", 3 << 20, true, images);
        Assert.Equal(1024L, layout[0].Start);
        Lp.Check(Super, layout, images);
        using var f = File.OpenRead(Super);
        var header = new byte[256];
        f.Seek(12288, SeekOrigin.Begin);
        f.ReadExactly(header);
        Assert.Equal((10, 2, 256u, 1u), (BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4)), BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6)),
                                        BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8)), BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(128))));
    }

    [Fact]
    public void Refusals()
    {
        var odd = Path.Combine(home.Dir, "odd.img");
        File.WriteAllBytes(odd, new byte[5000]);
        Assert.Contains("4096 의 배수", Assert.Throws<ToolExit>(() => Lp.Write(Super, 8 << 20, 1 << 20, 2, "g", 7 << 20, false, [("odd", odd)])).Message);
        Assert.Contains("들어가지 않습니다", Assert.Throws<ToolExit>(() => Lp.Write(Super + "2", 8 << 20, 1 << 20, 2, "g", 1 << 20, false, Images(300))).Message);
        var images = Images(2);
        var layout = Lp.Write(Super + "3", 4 << 20, 1 << 20, 2, "g", 3 << 20, false, images);
        File.WriteAllBytes(images[0].Path, new byte[8192]);
        Assert.Contains("입력과 다릅니다", Assert.Throws<ToolExit>(() => Lp.Check(Super + "3", layout, images)).Message);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameAsLpmake(bool virtualAb)
    {
        Skip.IfNot(RefTools.Ready, RefTools.Missing);
        var images = Images(300, 7, 1);
        var (alignment, slots, group) = virtualAb ? (524288, 3, "g_b") : (1 << 20, 2, "g");
        Lp.Write(Super, 16 << 20, alignment, slots, group, 15 << 20, virtualAb, images);
        var args = $"lpmake --metadata-size 65536 --metadata-slots {slots} {(virtualAb ? "--virtual-ab" : "")} --super-name super " +
                   $"--device super:{16 << 20}{(virtualAb ? $":{alignment}:0" : "")} --group {group}:{15 << 20} --output ref.img";
        foreach (var (name, path) in images)
            args += $" --partition {name}:readonly:{new FileInfo(path).Length}:{group} --image {name}={name}.img";
        RefTools.Sh(home.Dir, args + " >/dev/null 2>&1");
        Assert.Equal(Common.Sha256File(Path.Combine(home.Dir, "ref.img")), Common.Sha256File(Super));
    }
}

public class AvbTests : IDisposable
{
    readonly TestHome home = new();

    public void Dispose() => home.Dispose();

    [Fact]
    public void MakeCheckTamper()
    {
        var (image, pem) = Avb.MakeDisabled(2, 1 << 20, "tf test");
        Avb.Check(image, pem, 2, 1 << 20);
        Assert.Throws<ToolExit>(() => Avb.Check(image, pem, 0, 1 << 20));
        var flags = (byte[])image.Clone();
        flags[123] = 0;                                           // flags 를 0 으로 (해시가 맞지 않게 된다)
        Assert.Throws<ToolExit>(() => Avb.Check(flags, pem, 0, 1 << 20));
        var signature = (byte[])image.Clone();
        signature[256 + 32 + 100] ^= 1;
        Assert.Contains("서명", Assert.Throws<ToolExit>(() => Avb.Check(signature, pem, 2, 1 << 20)).Message);
        var other = Avb.MakeDisabled(2, 1 << 20, "tf test").PublicPem;
        Assert.Contains("pem", Assert.Throws<ToolExit>(() => Avb.Check(image, other, 2, 1 << 20)).Message);
    }

    [SkippableFact]
    public void AvbtoolVerifies()
    {
        Skip.IfNot(RefTools.Ready, RefTools.Missing);
        var (image, pem) = Avb.MakeDisabled(2, 1 << 20, "tf test");
        File.WriteAllBytes(Path.Combine(home.Dir, "v.img"), image);
        File.WriteAllText(Path.Combine(home.Dir, "k.pem"), pem);
        var info = RefTools.Sh(home.Dir, "avbtool verify_image --image v.img --key k.pem >/dev/null && avbtool info_image --image v.img");
        Assert.Matches(@"Flags:\s+2\n", info);
        Assert.Matches(@"Algorithm:\s+SHA256_RSA4096\n", info);
        Assert.Matches(@"Minimum libavb version:\s+1\.0\n", info);
    }
}

public class BootImageTests
{
    const int Page = 2048;

    static byte[] Cpio(params (string Name, byte[] Body)[] files)
    {
        using var o = new MemoryStream();
        void Pad(int unit) => o.Write(new byte[(unit - o.Length % unit) % unit]);
        var ino = 1;
        foreach (var (name, body) in files.Append(("TRAILER!!!", Array.Empty<byte>())))
        {
            var nameBytes = Encoding.ASCII.GetBytes(name + "\0");
            var fields = new[] { ino++, name == "TRAILER!!!" ? 0 : 0x81A4, 0, 0, 1, 0, body.Length, 0, 0, 0, 0, nameBytes.Length, 0 };
            o.Write(Encoding.ASCII.GetBytes("070701" + string.Concat(fields.Select(x => x.ToString("x8")))));
            o.Write(nameBytes);
            Pad(4);
            o.Write(body);
            Pad(4);
        }
        Pad(512);
        return o.ToArray();
    }

    static byte[] Gzip(byte[] data)
    {
        using var o = new MemoryStream();
        using (var z = new GZipStream(o, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(data);
        return o.ToArray();
    }

    /// <summary>머리말 v2 boot 이미지. 이미지 ID 는 mkbootimg 처럼 (내용, 크기) 를 차례로 넣은 SHA-1.</summary>
    static byte[] Boot(byte[] kernel, byte[] ramdisk, byte[] second, byte[] dtb, int total = 1 << 20)
    {
        var header = new byte[1660];
        var h = header.AsSpan();
        Encoding.ASCII.GetBytes("ANDROID!").CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], (uint)kernel.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..], 0x10008000);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], (uint)ramdisk.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], (uint)second.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[36..], Page);
        BinaryPrimitives.WriteUInt32LittleEndian(h[40..], 2);
        Encoding.ASCII.GetBytes("console=ttyFIQ0").CopyTo(h[64..]);
        BinaryPrimitives.WriteUInt32LittleEndian(h[1644..], 1660);
        BinaryPrimitives.WriteUInt32LittleEndian(h[1648..], (uint)dtb.Length);
        var id = new List<byte>();
        foreach (var part in new[] { kernel, ramdisk, second, [], dtb })
            id.AddRange([.. part, .. BitConverter.GetBytes(part.Length)]);
        SHA1.HashData(id.ToArray()).CopyTo(h[576..]);
        var image = new List<byte>();
        foreach (var part in new[] { header, kernel, ramdisk, second, dtb })
            image.AddRange([.. part, .. new byte[(Page - part.Length % Page) % Page]]);
        image.AddRange(new byte[total - image.Count]);
        return image.ToArray();
    }

    static readonly byte[] Init = Bytes.Random(11, 3000), OldFstab = Encoding.ASCII.GetBytes(new string('o', 2382));
    static readonly byte[] NewFstab = Encoding.ASCII.GetBytes("/dev/block/by-name/system /system ext4 ro wait,logical,first_stage_mount\n");

    static byte[] Stock(params (string, byte[])[] files) =>
        Boot(Bytes.Random(1, 10000), Gzip(Cpio(files)), Bytes.Random(2, 5000), Bytes.Random(3, 700));

    [Fact]
    public void RepackKeepsStock()
    {
        var stock = Stock(("init", Init), ("fstab.rk30board", OldFstab));
        var again = BootImage.Repack(stock);
        Assert.Equal(stock.AsSpan(0, again.Length).ToArray(), again);
    }

    [Fact]
    public void OnlyFstabChanges()
    {
        var stock = Stock(("init", Init), ("fstab.rk30board", OldFstab));
        var result = BootImage.PatchFstab(stock, NewFstab);
        Assert.Equal(stock.Length, result.Length);
        Assert.Equal(stock.AsSpan(Page, 10000).ToArray(), result.AsSpan(Page, 10000).ToArray());          // 커널
        var ramdiskSize = BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(16));
        var ramdisk = result.AsSpan(Page + 10240, (int)ramdiskSize).ToArray();
        using var z = new GZipStream(new MemoryStream(ramdisk), CompressionMode.Decompress);
        using var o = new MemoryStream();
        z.CopyTo(o);
        Assert.Equal(Cpio(("init", Init), ("fstab.rk30board", NewFstab)), o.ToArray());
        Assert.Equal(BootImage.Repack(result), result.AsSpan(0, BootImage.Repack(result).Length).ToArray());   // ID 가 다시 계산돼 있다
    }

    [Fact]
    public void Refusals()
    {
        Assert.Contains("정확히 하나", Assert.Throws<ToolExit>(() => BootImage.PatchFstab(Stock(("init", Init)), NewFstab)).Message);
        Assert.Contains("정확히 하나", Assert.Throws<ToolExit>(() =>
            BootImage.PatchFstab(Stock(("fstab.rk30board", OldFstab), ("fstab.rk30board", OldFstab)), NewFstab)).Message);
        var v1 = Stock(("fstab.rk30board", OldFstab));
        v1[40] = 1;
        Assert.Contains("v2", Assert.Throws<ToolExit>(() => BootImage.PatchFstab(v1, NewFstab)).Message);
        var small = Stock(("fstab.rk30board", OldFstab));
        Assert.Contains("파티션보다 큽니다", Assert.Throws<ToolExit>(() =>
            BootImage.PatchFstab(small.AsSpan(0, small.Length - (1 << 20) + 30000).ToArray(), Bytes.Random(5, 200000))).Message);
    }
}

/// <summary>mke2fs 로 만든 작은 ext4 이미지로 읽기, 1세대 fstab 교체, 2세대 공유 블록 확인을 시험한다 (Docker 필요).</summary>
public class Ext4Tests : IDisposable
{
    readonly TestHome home = new();
    readonly byte[] fstab = Encoding.ASCII.GetBytes(new string('f', 2382));
    readonly byte[] rc = Bytes.Random(7, 6000);
    const string Label = "u:object_r:vendor_configs_file:s0";

    public void Dispose() => home.Dispose();

    string Img => Path.Combine(home.Dir, "fs.img");

    void Make(string features = "^metadata_csum")
    {
        Skip.IfNot(RefTools.Ready, RefTools.Missing);
        var src = Path.Combine(home.Dir, "src");
        Directory.CreateDirectory(Path.Combine(src, "etc"));
        Directory.CreateDirectory(Path.Combine(src, "lib"));
        File.WriteAllBytes(Path.Combine(src, "etc", "fstab.rk30board"), fstab);
        File.WriteAllBytes(Path.Combine(src, "etc", "a.rc"), rc);
        File.WriteAllBytes(Path.Combine(src, "lib", "other.bin"), Bytes.Random(8, 9000));
        RefTools.Sh(home.Dir, "ln -s ../etc/a.rc src/lib/link && ln src/etc/a.rc src/lib/hard.rc && " +
                              $"mke2fs -q -t ext4 -b 4096 -I 256 -O {features} -d src fs.img 8M && " +
                              "debugfs -w -f - fs.img >/dev/null 2>&1 <<'EOF'\n" +
                              "sif /etc/fstab.rk30board uid 0\nsif /etc/fstab.rk30board gid 0\nsif /etc/fstab.rk30board mode 0100644\n" +
                              $"ea_set /etc/fstab.rk30board security.selinux {Label}\nEOF");
        Directory.Delete(src, true);
    }

    List<long> DebugfsBlocks(string path) =>
        RefTools.Sh(home.Dir, $"debugfs -R \"blocks /{path}\" fs.img 2>/dev/null").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(long.Parse).ToList();

    [SkippableFact]
    public void ReadsLikeDebugfs()
    {
        Make();
        using var fs = new Ext4(Img);
        Assert.Equal(4096, fs.BlockSize);
        Assert.Equal(2048L, fs.BlocksCount);
        Assert.Equal(rc, fs.ReadFile("etc/a.rc"));
        Assert.Equal(rc, fs.ReadFile("/lib/hard.rc"));
        var inode = fs.Find("etc/fstab.rk30board");
        Assert.Equal((0x81A4, 0u, 0u, Label), (inode.Mode, inode.Uid, inode.Gid, fs.SelinuxLabel(inode)));
        Assert.Equal(DebugfsBlocks("etc/a.rc"), fs.Blocks(fs.Find("etc/a.rc")));
        Assert.Equal(["etc", "etc/a.rc", "etc/fstab.rk30board", "lib", "lib/hard.rc", "lib/link", "lib/other.bin", "lost+found"],
                     fs.Walk().Select(w => w.Path).Order(StringComparer.Ordinal));
        Assert.Contains("없습니다", Assert.Throws<ToolExit>(() => fs.Find("etc/none")).Message);
    }

    [SkippableFact]
    public void ReplaceFstabInPlace()
    {
        Make();
        var fresh = Encoding.ASCII.GetBytes("/dev/block/by-name/system /system ext4 ro wait\n");
        Gen1.ReplaceFstab(Img, fresh);
        Assert.Contains("inode", home.Output());
        RefTools.Sh(home.Dir, "e2fsck -fn fs.img >/dev/null 2>&1");
        Assert.Equal(Encoding.ASCII.GetString(fresh), RefTools.Sh(home.Dir, "debugfs -R \"cat /etc/fstab.rk30board\" fs.img 2>/dev/null"));
        using var fs = new Ext4(Img);
        Assert.Equal(rc, fs.ReadFile("etc/a.rc"));
    }

    [SkippableFact]
    public void ReplaceFstabRefusals()
    {
        Make();
        Assert.Contains("블록 수", Assert.Throws<ToolExit>(() => Gen1.ReplaceFstab(Img, new byte[5000])).Message);
        File.Delete(Img);
        Make("metadata_csum,^metadata_csum_seed");
        Assert.Contains("metadata_csum", Assert.Throws<ToolExit>(() => Gen1.ReplaceFstab(Img, new byte[100])).Message);
    }

    [SkippableFact]
    public void SharedBlocks()
    {
        Make();
        Dictionary<string, List<long>> Target(Ext4 fs) => new() { ["etc/a.rc"] = fs.Blocks(fs.Find("etc/a.rc")) };
        long shared;
        using (var fs = new Ext4(Img))
        {
            Gen2Build.CheckShared(fs, Target(fs));                    // 하드 링크·심볼릭 링크만 있으면 통과
            shared = fs.Blocks(fs.Find("etc/a.rc"))[1];
            var other = fs.Find("lib/other.bin");
            using var w = new FileStream(Img, FileMode.Open, FileAccess.Write);
            w.Seek(other.Offset + 40 + 12 + 8, SeekOrigin.Begin);   // 첫 extent 의 물리 블록을 a.rc 의 두 번째 블록으로
            w.Write(BitConverter.GetBytes((uint)shared));
        }
        using (var fs = new Ext4(Img))
            Assert.Equal($"etc/a.rc 의 블록 {shared} 을 lib/other.bin 도 쓰고 있어 고칠 수 없습니다.",
                         Assert.Throws<ToolExit>(() => Gen2Build.CheckShared(fs, Target(fs))).Message);
    }
}
