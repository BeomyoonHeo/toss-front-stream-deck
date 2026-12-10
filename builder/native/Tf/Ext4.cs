// ext4 이미지를 읽는다(예전 도구가 쓰던 debugfs·dumpe2fs 대신). 쓰기는 하지 않는다. 고치는 쪽은 부르는 곳에서
// 이 읽기로 찾은 위치에 같은 크기만큼 덮어쓴다.
//
// 읽는 범위: extent 를 쓰는 파일·폴더, 짧은 심볼릭 링크, inode 안 확장 속성(security.selinux).
// 블록 맵(ext3 방식)이나 inline_data 파일을 만나면 멈춘다. Android 가 만드는 이미지는 extent 를 쓴다.
using System.Buffers.Binary;
using System.Text;

namespace Tf;

public sealed class Ext4 : IDisposable
{
    public record Inode(uint Number, long Offset, byte[] Raw)
    {
        public int Mode => BinaryPrimitives.ReadUInt16LittleEndian(Raw);
        public bool IsDir => (Mode & 0xF000) == 0x4000;
        public bool IsFile => (Mode & 0xF000) == 0x8000;
        public bool IsLink => (Mode & 0xF000) == 0xA000;
        public uint Uid => BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(2)) | (uint)BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(120)) << 16;
        public uint Gid => BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(24)) | (uint)BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(122)) << 16;
        public long Size => BinaryPrimitives.ReadUInt32LittleEndian(Raw.AsSpan(4)) | (long)BinaryPrimitives.ReadUInt32LittleEndian(Raw.AsSpan(108)) << 32;
        public uint Flags => BinaryPrimitives.ReadUInt32LittleEndian(Raw.AsSpan(32));
    }

    // 지원하는 incompat 기능: filetype, extents, 64bit, flex_bg
    const uint KnownIncompat = 0x2 | 0x40 | 0x80 | 0x200;
    const uint ExtentsFlag = 0x80000, InlineDataFlag = 0x10000000;

    readonly FileStream f;
    public int BlockSize { get; }
    public long BlocksCount { get; }
    public bool MetadataCsum { get; }
    readonly uint inodesPerGroup;
    readonly int inodeSize;
    readonly long[] inodeTable;

    public Ext4(string path)
    {
        f = File.OpenRead(path);
        var sb = new byte[1024];
        f.Seek(1024, SeekOrigin.Begin);
        f.ReadExactly(sb);
        if (BinaryPrimitives.ReadUInt16LittleEndian(sb.AsSpan(56)) != 0xEF53)
            throw new ToolExit($"ext4 이미지가 아닙니다: {Path.GetFileName(path)}");
        var incompat = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(96));
        if ((incompat & ~KnownIncompat) != 0)
            throw new ToolExit($"{Path.GetFileName(path)}: 이 도구가 읽지 못하는 ext4 기능이 켜져 있습니다 (incompat 0x{incompat:x}).");
        var is64 = (incompat & 0x80) != 0;
        MetadataCsum = (BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(100)) & 0x400) != 0;
        BlockSize = 1024 << (int)BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(24));
        BlocksCount = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(4)) | (is64 ? (long)BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(336)) << 32 : 0);
        var firstDataBlock = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(20));
        var blocksPerGroup = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(32));
        inodesPerGroup = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(40));
        inodeSize = BinaryPrimitives.ReadUInt32LittleEndian(sb.AsSpan(76)) == 0 ? 128 : BinaryPrimitives.ReadUInt16LittleEndian(sb.AsSpan(88));
        var descSize = is64 ? BinaryPrimitives.ReadUInt16LittleEndian(sb.AsSpan(254)) : 32;
        var groups = (int)((BlocksCount - firstDataBlock + blocksPerGroup - 1) / blocksPerGroup);
        var gdt = new byte[groups * descSize];
        f.Seek((firstDataBlock + 1) * (long)BlockSize, SeekOrigin.Begin);
        f.ReadExactly(gdt);
        inodeTable = Enumerable.Range(0, groups).Select(g =>
            BinaryPrimitives.ReadUInt32LittleEndian(gdt.AsSpan(g * descSize + 8)) |
            (is64 && descSize >= 64 ? (long)BinaryPrimitives.ReadUInt32LittleEndian(gdt.AsSpan(g * descSize + 0x28)) << 32 : 0)).ToArray();
    }

    public void Dispose() => f.Dispose();

    byte[] ReadAt(long offset, int length)
    {
        var buf = new byte[length];
        f.Seek(offset, SeekOrigin.Begin);
        f.ReadExactly(buf);
        return buf;
    }

    public Inode ReadInode(uint number)
    {
        var group = (number - 1) / inodesPerGroup;
        var offset = inodeTable[group] * BlockSize + (number - 1) % inodesPerGroup * (long)inodeSize;
        return new Inode(number, offset, ReadAt(offset, inodeSize));
    }

    /// <summary>extent 트리를 따라 (논리 블록, 물리 블록, 길이, 초기화 안 됨) 을 돌려준다. 색인 블록은 meta 에 넣는다.</summary>
    IEnumerable<(long Logical, long Physical, int Length, bool Uninit)> Extents(byte[] node, int offset, List<long>? meta)
    {
        if (BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(offset)) != 0xF30A)
            throw new ToolExit("ext4 extent 머리말이 깨져 있습니다.");
        int entries = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(offset + 2));
        int depth = BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(offset + 6));
        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(node.AsSpan(at));
        int U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(node.AsSpan(at));
        for (var i = 0; i < entries; i++)
        {
            var e = offset + 12 + 12 * i;
            if (depth == 0)
            {
                var len = U16(e + 4);
                var physical = (long)U16(e + 6) << 32 | U32(e + 8);
                yield return (U32(e), physical, len > 32768 ? len - 32768 : len, len > 32768);
            }
            else
            {
                var child = (long)U16(e + 8) << 32 | U32(e + 4);
                meta?.Add(child);
                foreach (var x in Extents(ReadAt(child * BlockSize, BlockSize), 0, meta))
                    yield return x;
            }
        }
    }

    /// <summary>inode 가 디스크에서 차지하는 블록(데이터와 extent 색인). 블록이 없는 종류면 비어 있다.</summary>
    public List<(long Logical, long Physical, int Length, bool Uninit)> Map(Inode inode, List<long>? meta = null)
    {
        if ((inode.Flags & InlineDataFlag) != 0)
            throw new ToolExit($"inline_data 파일은 읽지 못합니다 (inode {inode.Number}).");
        if ((inode.Flags & ExtentsFlag) != 0)
            return Extents(inode.Raw, 40, meta).ToList();
        var noBlocks = inode.IsLink && inode.Size < 60 || !(inode.IsFile || inode.IsDir || inode.IsLink);
        if (noBlocks || inode.Size == 0)
            return [];
        throw new ToolExit($"블록 맵(ext3 방식) 파일은 읽지 못합니다 (inode {inode.Number}).");
    }

    /// <summary>파일의 논리 블록마다 물리 블록 번호. 빈 곳(구멍)이나 초기화 안 된 extent 가 있으면 멈춘다.</summary>
    public List<long> Blocks(Inode inode)
    {
        var blocks = new List<long>();
        foreach (var (logical, physical, length, uninit) in Map(inode).OrderBy(e => e.Logical))
        {
            if (uninit || logical != blocks.Count)
                throw new ToolExit($"inode {inode.Number} 에 빈 곳이 있어 그 자리에서 고칠 수 없습니다.");
            for (var i = 0; i < length; i++)
                blocks.Add(physical + i);
        }
        if (blocks.Count != (inode.Size + BlockSize - 1) / BlockSize)
            throw new ToolExit($"inode {inode.Number} 의 블록 수가 크기와 맞지 않습니다.");
        return blocks;
    }

    public byte[] Read(Inode inode)
    {
        var data = new byte[inode.Size];
        foreach (var (logical, physical, length, uninit) in Map(inode))
        {
            var from = logical * BlockSize;
            if (uninit || from >= data.Length)
                continue;
            var n = (int)Math.Min((long)length * BlockSize, data.Length - from);
            f.Seek(physical * BlockSize, SeekOrigin.Begin);
            f.ReadExactly(data, (int)from, n);
        }
        return data;
    }

    /// <summary>폴더 안의 (이름, inode 번호). "." 과 ".." 은 뺀다.</summary>
    public IEnumerable<(string Name, uint Number)> List(Inode dir)
    {
        var data = Read(dir);
        for (var pos = 0; pos + 8 <= data.Length;)
        {
            var number = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            int recLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 4));
            int nameLen = data[pos + 6];
            if (recLen < 8 || pos + recLen > data.Length)
                throw new ToolExit($"폴더 항목이 깨져 있습니다 (inode {dir.Number}).");
            var name = Encoding.UTF8.GetString(data, pos + 8, nameLen);
            if (number != 0 && name != "." && name != "..")
                yield return (name, number);
            pos += recLen;
        }
    }

    /// <summary>"etc/fstab.rk30board" 처럼 뿌리 기준 경로의 inode. 없으면 멈춘다.</summary>
    public Inode Find(string path)
    {
        var node = ReadInode(2);
        foreach (var part in path.Trim('/').Split('/'))
        {
            if (!node.IsDir)
                throw new ToolExit($"이미지에 {path} 가 없습니다.");
            var hit = List(node).Where(e => e.Name == part).Select(e => e.Number).FirstOrDefault();
            if (hit == 0)
                throw new ToolExit($"이미지에 {path} 가 없습니다.");
            node = ReadInode(hit);
        }
        return node;
    }

    public byte[] ReadFile(string path) => Read(Find(path));

    /// <summary>모든 파일·폴더를 (경로, inode) 로 돌려준다. 하드 링크는 경로마다 나온다.</summary>
    public IEnumerable<(string Path, Inode Inode)> Walk()
    {
        var stack = new Stack<(string, Inode)>();
        stack.Push(("", ReadInode(2)));
        while (stack.Count > 0)
        {
            var (prefix, dir) = stack.Pop();
            foreach (var (name, number) in List(dir))
            {
                var node = ReadInode(number);
                var path = prefix + name;
                yield return (path, node);
                if (node.IsDir)
                    stack.Push((path + "/", node));
            }
        }
    }

    /// <summary>inode 안에 적힌 security.selinux 값. 없으면 null.</summary>
    public string? SelinuxLabel(Inode inode)
    {
        if (BinaryPrimitives.ReadUInt32LittleEndian(inode.Raw.AsSpan(104)) != 0)
            throw new ToolExit($"inode {inode.Number} 의 확장 속성이 따로 떨어진 블록에 있어 읽지 못합니다.");
        if (inode.Raw.Length <= 128)
            return null;
        var start = 128 + BinaryPrimitives.ReadUInt16LittleEndian(inode.Raw.AsSpan(128));
        if (start + 4 > inode.Raw.Length || BinaryPrimitives.ReadUInt32LittleEndian(inode.Raw.AsSpan(start)) != 0xEA020000)
            return null;
        var first = start + 4;
        for (var pos = first; pos + 16 <= inode.Raw.Length && BinaryPrimitives.ReadUInt32LittleEndian(inode.Raw.AsSpan(pos)) != 0;)
        {
            int nameLen = inode.Raw[pos], index = inode.Raw[pos + 1];
            int valueOffset = BinaryPrimitives.ReadUInt16LittleEndian(inode.Raw.AsSpan(pos + 2));
            var valueSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(inode.Raw.AsSpan(pos + 8));
            if (index == 6 && Encoding.ASCII.GetString(inode.Raw, pos + 16, nameLen) == "selinux")
                return Encoding.ASCII.GetString(inode.Raw, first + valueOffset, valueSize).TrimEnd('\0');
            pos += (16 + nameLen + 3) & ~3;
        }
        return null;
    }
}
