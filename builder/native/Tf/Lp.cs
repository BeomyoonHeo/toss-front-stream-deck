// super 파티션(동적 파티션, AOSP liblp 형식)을 읽고 만든다. 예전 도구가 쓰던 lpunpack·lpmake 대신 쓴다.
//
// 만드는 이미지는 lpmake 가 만든 것과 바이트까지 같게 둔다(빈 super 에 파티션을 순서대로 하나씩, extent 하나씩).
//   0 ~ 4 KiB       비움
//   4 KiB, 8 KiB    geometry 두 벌
//   12 KiB ~        메타데이터 슬롯 수만큼, 이어서 같은 것을 한 벌 더(백업). 모든 슬롯 내용이 같다
//   첫 논리 섹터 ~  파티션 이미지. 시작은 정렬 단위로 올림
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Tf;

public static class Lp
{
    const uint GeometryMagic = 0x616C4467, HeaderMagic = 0x414C5030;
    const int Reserved = 4096, GeometrySize = 4096, MetaMax = 65536, BlockSize = 4096;

    public record Slot(uint MetaMax, uint Slots, Dictionary<string, List<(ulong Sectors, uint Type, ulong Data)>> Parts);

    /// <summary>super 의 LP 메타데이터 한 슬롯을 읽고 체크섬을 확인한다. baseOffset 은 super 가 시작하는 바이트.</summary>
    public static Slot Read(Stream f, long baseOffset, int slot)
    {
        var geo = new byte[4096];
        f.Seek(baseOffset + Reserved, SeekOrigin.Begin);
        f.ReadExactly(geo);
        if (BinaryPrimitives.ReadUInt32LittleEndian(geo) != GeometryMagic)
            throw new ToolExit("super geometry 가 없습니다.");
        var metaMax = BinaryPrimitives.ReadUInt32LittleEndian(geo.AsSpan(40));
        var slots = BinaryPrimitives.ReadUInt32LittleEndian(geo.AsSpan(44));
        var h = new byte[metaMax];
        f.Seek(baseOffset + Reserved + 2 * GeometrySize + slot * metaMax, SeekOrigin.Begin);
        f.ReadExactly(h);
        if (BinaryPrimitives.ReadUInt32LittleEndian(h) != HeaderMagic)
            throw new ToolExit($"LP 메타데이터 슬롯 {slot} 이 없습니다.");
        var hsize = (int)BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(8));
        var hdr = h[..hsize];
        var want = hdr[12..44];
        hdr.AsSpan(12, 32).Clear();
        if (!SHA256.HashData(hdr).AsSpan().SequenceEqual(want))
            throw new ToolExit("LP 헤더 체크섬 불일치");
        var tsize = (int)BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(44));
        var tables = h.AsSpan(hsize, tsize).ToArray();
        if (!SHA256.HashData(tables).AsSpan().SequenceEqual(h.AsSpan(48, 32)))
            throw new ToolExit("LP 테이블 체크섬 불일치");
        var desc = Enumerable.Range(0, 4).Select(i => (Off: (int)BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(80 + 12 * i)),
                                                        N: (int)BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(84 + 12 * i)),
                                                        Size: (int)BinaryPrimitives.ReadUInt32LittleEndian(h.AsSpan(88 + 12 * i)))).ToArray();
        IEnumerable<byte[]> Entries(int i) => Enumerable.Range(0, desc[i].N).Select(k => tables.AsSpan(desc[i].Off + k * desc[i].Size, desc[i].Size).ToArray());
        var extents = Entries(1).Select(e => (BinaryPrimitives.ReadUInt64LittleEndian(e), BinaryPrimitives.ReadUInt32LittleEndian(e.AsSpan(8)),
                                              BinaryPrimitives.ReadUInt64LittleEndian(e.AsSpan(12)))).ToList();
        var parts = new Dictionary<string, List<(ulong, uint, ulong)>>();
        foreach (var e in Entries(0))
        {
            var name = Encoding.ASCII.GetString(e, 0, 36).Split('\0')[0];
            var first = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.AsSpan(40));
            var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(e.AsSpan(44));
            parts[name] = extents.GetRange(first, count);
        }
        return new Slot(metaMax, slots, parts);
    }

    /// <summary>파티션 name 의 내용을 차례로 돌려준다(lpunpack 과 같은 내용). 선형 extent 만 받는다.</summary>
    public static IEnumerable<(byte[] Buf, int Count)> Chunks(Stream f, long baseOffset, Slot lp, string name)
    {
        var buf = new byte[8 << 20];
        foreach (var (nsec, type, data) in lp.Parts[name])
        {
            if (type != 0)
                throw new ToolExit($"{name}: 선형이 아닌 extent");
            f.Seek(baseOffset + (long)data * 512, SeekOrigin.Begin);
            var left = (long)nsec * 512;
            while (left > 0)
            {
                var n = (int)Math.Min(left, buf.Length);
                f.ReadExactly(buf, 0, n);
                yield return (buf, n);
                left -= n;
            }
        }
    }

    public static void Extract(Stream f, long baseOffset, Slot lp, string name, string dest)
    {
        using var o = File.Create(dest);
        foreach (var (buf, n) in Chunks(f, baseOffset, lp, name))
            o.Write(buf, 0, n);
    }

    public static string Sha256(Stream f, long baseOffset, Slot lp, string name)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (buf, n) in Chunks(f, baseOffset, lp, name))
            h.AppendData(buf, 0, n);
        return Common.Hex(h.GetHashAndReset());
    }

    static long AlignUp(long value, long unit) => (value + unit - 1) / unit * unit;

    static void Name(Span<byte> field, string name)
    {
        var bytes = Encoding.ASCII.GetBytes(name);
        if (bytes.Length > 36)
            throw new ToolExit($"이름이 너무 깁니다: {name}");
        bytes.CopyTo(field);
    }

    /// <summary>images 를 이 순서대로 담은 super 이미지를 output 에 만든다. 모든 파티션은 읽기 전용, 그룹 group 에 둔다.
    /// lpmake --metadata-size 65536 --metadata-slots slots [--virtual-ab] --super-name super
    ///        --device super:deviceSize:alignment:0 --group group:groupMax --partition 이름:readonly:크기:group --image ... 와 같다.
    /// 돌려주는 값: 이름마다 (시작 섹터, 섹터 수).</summary>
    public static List<(string Name, long Start, long Sectors)> Write(string output, long deviceSize, int alignment, int slots, string group,
                                                                    long groupMax, bool virtualAb, IReadOnlyList<(string Name, string Path)> images)
    {
        var first = AlignUp(Reserved + (GeometrySize + (long)MetaMax * slots) * 2, alignment) / 512;
        var layout = new List<(string Name, long Start, long Sectors)>();
        long next = first, total = 0;
        foreach (var (name, path) in images)
        {
            var size = new FileInfo(path).Length;
            if (size % BlockSize != 0)
                throw new ToolExit($"{name}: 크기가 4096 의 배수가 아닙니다.");
            var start = AlignUp(next * 512, alignment) / 512;
            layout.Add((name, start, size / 512));
            next = start + size / 512;
            total += size;
        }
        if (total > groupMax || next * 512 > deviceSize)
            throw new ToolExit($"super 에 들어가지 않습니다: {total} 바이트");

        // 표 네 개: 파티션(52 B), extent(24 B), 그룹(48 B), 블록 장치(64 B)
        var tables = new byte[layout.Count * 52 + layout.Count * 24 + 2 * 48 + 64];
        var t = tables.AsSpan();
        var extOff = layout.Count * 52;
        var groupOff = extOff + layout.Count * 24;
        var devOff = groupOff + 2 * 48;
        for (var i = 0; i < layout.Count; i++)
        {
            var p = t.Slice(i * 52, 52);
            Name(p, layout[i].Name);
            BinaryPrimitives.WriteUInt32LittleEndian(p[36..], 1);                 // LP_PARTITION_ATTR_READONLY
            BinaryPrimitives.WriteUInt32LittleEndian(p[40..], (uint)i);           // 첫 extent 번호
            BinaryPrimitives.WriteUInt32LittleEndian(p[44..], 1);                 // extent 수
            BinaryPrimitives.WriteUInt32LittleEndian(p[48..], 1);                 // 그룹 번호 (0 은 default)
            var e = t.Slice(extOff + i * 24, 24);
            BinaryPrimitives.WriteUInt64LittleEndian(e, (ulong)layout[i].Sectors);
            BinaryPrimitives.WriteUInt64LittleEndian(e[12..], (ulong)layout[i].Start);   // 종류 0(선형), 장치 0
        }
        Name(t.Slice(groupOff, 48), "default");
        Name(t.Slice(groupOff + 48, 48), group);
        BinaryPrimitives.WriteUInt64LittleEndian(t[(groupOff + 48 + 40)..], (ulong)groupMax);
        var dev = t.Slice(devOff, 64);
        BinaryPrimitives.WriteUInt64LittleEndian(dev, (ulong)first);
        BinaryPrimitives.WriteUInt32LittleEndian(dev[8..], (uint)alignment);
        BinaryPrimitives.WriteUInt64LittleEndian(dev[16..], (ulong)deviceSize);
        Name(dev[24..], "super");

        // 머리말: 10.0(128 B). virtual A/B 기기 표시가 있으면 10.2(256 B)
        var header = new byte[virtualAb ? 256 : 128];
        var hs = header.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(hs, HeaderMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(hs[4..], 10);
        BinaryPrimitives.WriteUInt16LittleEndian(hs[6..], (ushort)(virtualAb ? 2 : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(hs[8..], (uint)header.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(hs[44..], (uint)tables.Length);
        SHA256.HashData(tables).CopyTo(hs[48..]);
        var descs = new[] { (0, layout.Count, 52), (extOff, layout.Count, 24), (groupOff, 2, 48), (devOff, 1, 64) };
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(hs[(80 + 12 * i)..], (uint)descs[i].Item1);
            BinaryPrimitives.WriteUInt32LittleEndian(hs[(84 + 12 * i)..], (uint)descs[i].Item2);
            BinaryPrimitives.WriteUInt32LittleEndian(hs[(88 + 12 * i)..], (uint)descs[i].Item3);
        }
        if (virtualAb)
            BinaryPrimitives.WriteUInt32LittleEndian(hs[128..], 1);              // LP_HEADER_FLAG_VIRTUAL_AB_DEVICE
        SHA256.HashData(header).CopyTo(hs[12..]);
        var metadata = new byte[MetaMax];
        header.CopyTo(metadata, 0);
        tables.CopyTo(metadata, header.Length);

        var geometry = new byte[GeometrySize];
        var g = geometry.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(g, GeometryMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(g[4..], 52);
        BinaryPrimitives.WriteUInt32LittleEndian(g[40..], MetaMax);
        BinaryPrimitives.WriteUInt32LittleEndian(g[44..], (uint)slots);
        BinaryPrimitives.WriteUInt32LittleEndian(g[48..], BlockSize);
        SHA256.HashData(geometry.AsSpan(0, 52)).CopyTo(g[8..]);

        using var o = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        o.SetLength(deviceSize);
        o.Seek(Reserved, SeekOrigin.Begin);
        o.Write(geometry);
        o.Write(geometry);
        for (var i = 0; i < slots * 2; i++)
            o.Write(metadata);
        var buf = new byte[8 << 20];
        for (var i = 0; i < images.Count; i++)
        {
            o.Seek(layout[i].Start * 512, SeekOrigin.Begin);
            using var src = File.OpenRead(images[i].Path);
            int n;
            while ((n = src.Read(buf)) > 0)
                o.Write(buf, 0, n);
        }
        return layout;
    }

    /// <summary>만든 super 를 다시 읽어, 파티션 배치가 layout 과 같고 내용이 입력 파일과 같은지 본다.</summary>
    public static void Check(string super, List<(string Name, long Start, long Sectors)> layout, IReadOnlyList<(string Name, string Path)> images)
    {
        using var f = File.OpenRead(super);
        var lp = Read(f, 0, 0);
        for (var s = 1; s < lp.Slots; s++)
            if (!Read(f, 0, s).Parts.SelectMany(p => p.Value.Select(e => (p.Key, e))).SequenceEqual(lp.Parts.SelectMany(p => p.Value.Select(e => (p.Key, e)))))
                throw new ToolExit($"super 메타데이터 슬롯 {s} 이 슬롯 0 과 다릅니다.");
        if (!lp.Parts.Keys.SequenceEqual(layout.Select(l => l.Name)))
            throw new ToolExit("super 안의 파티션 목록이 예상과 다릅니다.");
        foreach (var (name, start, sectors) in layout)
            if (!lp.Parts[name].SequenceEqual([((ulong)sectors, 0u, (ulong)start)]))
                throw new ToolExit($"super 안의 {name} 위치가 예상과 다릅니다.");
        foreach (var (name, path) in images)
            if (Sha256(f, 0, lp, name) != Common.Sha256File(path))
                throw new ToolExit($"super.img 안의 {name} 이 입력과 다릅니다.");
    }
}
