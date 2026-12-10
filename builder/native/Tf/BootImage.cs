// 순정 boot 이미지(머리말 v2)의 ramdisk 안 fstab.rk30board 한 파일만 바꾼 boot 이미지를 만들고 검사한다.
// 예전 patch_boot.py(unpack_bootimg·mkbootimg 사용)와 같은 일을 한다.
//
// 부팅 초기에 system/vendor/odm 을 올리는 단계는 vendor 가 아니라 boot ramdisk 의 fstab 을 읽는다.
// 그래서 vendor 와 같은 fstab 으로 바꾼다. 커널, second, DTB, 다른 ramdisk 파일은 그대로 둔다.
// 머리말은 ramdisk 크기, 이미지 ID(mkbootimg 가 계산하는 SHA-1), recovery_dtbo 위치만 바뀐다.
// ramdisk 는 gzip 으로 다시 압축하므로 압축된 바이트는 예전 도구(Python zlib)와 다르다.
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Tf;

public static class BootImage
{
    const string Fstab = "fstab.rk30board";
    const int HeaderSize = 1660;

    record Parts(byte[] Header, int Page, byte[] Kernel, byte[] Ramdisk, byte[] Second, byte[] RecoveryDtbo, byte[] Dtb);

    static int Pages(long size, int page) => (int)((size + page - 1) / page);

    static Parts Unpack(byte[] image)
    {
        if (image.Length < HeaderSize || Encoding.ASCII.GetString(image, 0, 8) != "ANDROID!")
            throw new ToolExit("boot 이미지가 아닙니다.");
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(at));
        var page = (int)U32(36);
        if (U32(40) != 2 || U32(1644) != HeaderSize || page < HeaderSize || (page & (page - 1)) != 0)
            throw new ToolExit("boot 머리말이 v2 가 아닙니다.");
        var pos = (long)page;
        byte[] Take(long size)
        {
            if (pos + size > image.Length)
                throw new ToolExit("boot 이미지가 머리말보다 짧습니다.");
            var data = image.AsSpan((int)pos, (int)size).ToArray();
            pos += (long)Pages(size, page) * page;
            return data;
        }
        var kernel = Take(U32(8));
        var ramdisk = Take(U32(16));
        var second = Take(U32(24));
        var dtbo = Take(U32(1632));
        var dtb = Take(U32(1648));
        return new Parts(image[..HeaderSize], page, kernel, ramdisk, second, dtbo, dtb);
    }

    /// <summary>mkbootimg 와 같은 배치로 묶는다. 이미지 ID 와 recovery_dtbo 위치는 다시 계산한다.</summary>
    static byte[] Pack(Parts p)
    {
        var header = (byte[])p.Header.Clone();
        var h = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], (uint)p.Kernel.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..], (uint)p.Ramdisk.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..], (uint)p.Second.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(h[1632..], (uint)p.RecoveryDtbo.Length);
        var dtboOffset = p.RecoveryDtbo.Length == 0 ? 0
            : (long)p.Page * (1 + Pages(p.Kernel.Length, p.Page) + Pages(p.Ramdisk.Length, p.Page) + Pages(p.Second.Length, p.Page));
        BinaryPrimitives.WriteUInt64LittleEndian(h[1636..], (ulong)dtboOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(h[1648..], (uint)p.Dtb.Length);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var size = new byte[4];
        foreach (var part in new[] { p.Kernel, p.Ramdisk, p.Second, p.RecoveryDtbo, p.Dtb })
        {
            sha.AppendData(part);
            BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)part.Length);
            sha.AppendData(size);
        }
        h.Slice(576, 32).Clear();
        sha.GetHashAndReset().CopyTo(h[576..]);

        using var o = new MemoryStream();
        foreach (var part in new[] { header, p.Kernel, p.Ramdisk, p.Second, p.RecoveryDtbo, p.Dtb })
        {
            o.Write(part);
            o.Write(new byte[(p.Page - part.Length % p.Page) % p.Page]);
        }
        return o.ToArray();
    }

    record Entry(string Name, byte[] Header, byte[] NameBytes, byte[] Body);

    /// <summary>newc cpio 를 읽는다.</summary>
    static List<Entry> ReadCpio(byte[] data)
    {
        var entries = new List<Entry>();
        var pos = 0;
        while (true)
        {
            if (pos + 110 > data.Length || Encoding.ASCII.GetString(data, pos, 6) != "070701")
                throw new ToolExit("ramdisk 가 newc cpio 가 아닙니다.");
            var header = data[pos..(pos + 110)];
            int Field(int i) => Convert.ToInt32(Encoding.ASCII.GetString(header, 6 + i * 8, 8), 16);
            var nameBytes = data[(pos + 110)..(pos + 110 + Field(11))];
            var name = Encoding.UTF8.GetString(nameBytes, 0, nameBytes.Length - 1);
            pos = (pos + 110 + Field(11) + 3) & ~3;
            var body = data[pos..(pos + Field(6))];
            pos = (pos + Field(6) + 3) & ~3;
            entries.Add(new Entry(name, header, nameBytes, body));
            if (name == "TRAILER!!!")
            {
                if (data.AsSpan(Math.Min(pos, data.Length)).ContainsAnyExcept((byte)0))
                    throw new ToolExit("cpio 끝에 0 이 아닌 데이터가 있습니다.");
                return entries;
            }
        }
    }

    static byte[] WriteCpio(IEnumerable<Entry> entries)
    {
        using var o = new MemoryStream();
        void Pad(int unit) => o.Write(new byte[(unit - o.Length % unit) % unit]);
        foreach (var e in entries)
        {
            o.Write(e.Header);
            o.Write(e.NameBytes);
            Pad(4);
            o.Write(e.Body);
            Pad(4);
        }
        Pad(512);
        return o.ToArray();
    }

    static byte[] Gunzip(byte[] data)
    {
        using var z = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var o = new MemoryStream();
        z.CopyTo(o);
        return o.ToArray();
    }

    static byte[] Gzip(byte[] data)
    {
        using var o = new MemoryStream();
        using (var z = new GZipStream(o, CompressionLevel.SmallestSize, leaveOpen: true))
            z.Write(data);
        return o.ToArray();
    }

    /// <summary>stock 의 ramdisk 에서 fstab.rk30board 만 fstab 으로 바꾼 boot 이미지. 결과는 stock 과 같은 크기로 0 을 채운다.</summary>
    public static byte[] PatchFstab(byte[] stock, byte[] fstab)
    {
        var parts = Unpack(stock);
        var entries = ReadCpio(Gunzip(parts.Ramdisk));
        if (entries.Count(e => e.Name == Fstab) != 1)
            throw new ToolExit($"ramdisk 에 {Fstab} 이 정확히 하나가 아닙니다.");
        var patched = entries.Select(e =>
        {
            if (e.Name != Fstab)
                return e;
            var header = (byte[])e.Header.Clone();
            Encoding.ASCII.GetBytes($"{fstab.Length:x8}").CopyTo(header, 54);      // filesize 칸만 바꾼다
            return e with { Header = header, Body = fstab };
        }).ToList();
        var result = Pack(parts with { Ramdisk = Gzip(WriteCpio(patched)) });
        if (result.Length > stock.Length)
            throw new ToolExit("새 boot 가 파티션보다 큽니다.");
        Array.Resize(ref result, stock.Length);

        // 검사: 다시 풀어서 바뀐 것이 fstab 하나뿐인지 본다.
        var again = Unpack(result);
        foreach (var (name, a, b) in new[] { ("kernel", parts.Kernel, again.Kernel), ("second", parts.Second, again.Second),
                                             ("dtb", parts.Dtb, again.Dtb), ("recovery_dtbo", parts.RecoveryDtbo, again.RecoveryDtbo) })
            if (!a.AsSpan().SequenceEqual(b))
                throw new ToolExit($"boot 의 {name} 내용이 바뀌었습니다.");
        var after = ReadCpio(Gunzip(again.Ramdisk));
        if (after.Count != entries.Count)
            throw new ToolExit("ramdisk 파일 수가 바뀌었습니다.");
        foreach (var (x, y) in entries.Zip(after))
        {
            bool Same(byte[] p, byte[] q) => p.AsSpan().SequenceEqual(q);
            var ok = x.Name == Fstab
                ? y.Name == Fstab && Same(y.Body, fstab) && Same(x.Header[..54], y.Header[..54]) && Same(x.Header[62..], y.Header[62..])
                : x.Name == y.Name && Same(x.Header, y.Header) && Same(x.NameBytes, y.NameBytes) && Same(x.Body, y.Body);
            if (!ok)
                throw new ToolExit($"ramdisk 의 다른 파일이 바뀌었습니다: {x.Name}");
        }
        // 머리말(v2): ramdisk 크기(16), 이미지 ID(576), recovery_dtbo 위치(1632~) 외에는 같아야 한다.
        foreach (var (start, end) in new[] { (0, 16), (20, 576), (608, 1632), (1640, HeaderSize) })
            if (!stock.AsSpan(start, end - start).SequenceEqual(result.AsSpan(start, end - start)))
                throw new ToolExit($"boot 머리말 {start}~{end} 이 바뀌었습니다.");
        return result;
    }

    /// <summary>시험용: 풀었다가 그대로 다시 묶는다. 순정과 같아야 Pack 이 mkbootimg 와 같은 배치임을 보인다.</summary>
    internal static byte[] Repack(byte[] image) => Pack(Unpack(image));
}
