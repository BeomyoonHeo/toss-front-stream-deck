// Android sparse 이미지를 원래 크기의 이미지로 푼다(simg2img 와 같은 결과). 입력은 앞에서부터 한 번만 읽는다.
using System.Buffers.Binary;

namespace Tf;

public static class Sparse
{
    const uint Magic = 0xED26FF3A;

    static void Skip(Stream s, long n)
    {
        var buf = new byte[Math.Min(n, 1 << 20)];
        while (n > 0)
        {
            var k = (int)Math.Min(n, buf.Length);
            s.ReadExactly(buf, 0, k);
            n -= k;
        }
    }

    /// <summary>input 의 sparse 이미지를 output 파일로 푼다. 돌려주는 값은 풀어낸 크기.</summary>
    public static long Unsparse(Stream input, string output)
    {
        var head = new byte[28];
        input.ReadExactly(head);
        if (BinaryPrimitives.ReadUInt32LittleEndian(head) != Magic || BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(4)) != 1)
            throw new ToolExit("sparse 이미지가 아닙니다.");
        int fileHdr = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(8)), chunkHdr = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(10));
        long blockSize = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(12));
        long totalBlocks = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(16));
        var chunks = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(20));
        if (fileHdr < 28 || chunkHdr < 12 || blockSize == 0 || blockSize % 4 != 0)
            throw new ToolExit("sparse 머리말이 예상과 다릅니다.");
        Skip(input, fileHdr - 28);

        using var o = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        var ch = new byte[12];
        var buf = new byte[8 << 20];
        long block = 0;
        for (var i = 0; i < chunks; i++)
        {
            input.ReadExactly(ch);
            Skip(input, chunkHdr - 12);
            var type = BinaryPrimitives.ReadUInt16LittleEndian(ch);
            long count = BinaryPrimitives.ReadUInt32LittleEndian(ch.AsSpan(4));
            long body = BinaryPrimitives.ReadUInt32LittleEndian(ch.AsSpan(8)) - chunkHdr;
            var bytes = count * blockSize;
            switch (type)
            {
                case 0xCAC1:                                   // 그대로
                    if (body != bytes)
                        throw new ToolExit("sparse raw 조각 크기가 맞지 않습니다.");
                    o.Seek(block * blockSize, SeekOrigin.Begin);
                    for (var left = bytes; left > 0;)
                    {
                        var n = (int)Math.Min(left, buf.Length);
                        input.ReadExactly(buf, 0, n);
                        o.Write(buf, 0, n);
                        left -= n;
                    }
                    break;
                case 0xCAC2:                                   // 4바이트 무늬 반복
                    if (body != 4)
                        throw new ToolExit("sparse fill 조각 크기가 맞지 않습니다.");
                    var pattern = new byte[4];
                    input.ReadExactly(pattern);
                    for (var k = 0; k < Math.Min(bytes, buf.Length); k += 4)
                        pattern.CopyTo(buf, k);
                    o.Seek(block * blockSize, SeekOrigin.Begin);
                    for (var left = bytes; left > 0;)
                    {
                        var n = (int)Math.Min(left, buf.Length);
                        o.Write(buf, 0, n);
                        left -= n;
                    }
                    break;
                case 0xCAC3:                                   // 비어 있음(0)
                    if (body != 0)
                        throw new ToolExit("sparse don't care 조각 크기가 맞지 않습니다.");
                    break;
                case 0xCAC4:                                   // CRC (결과 해시를 따로 확인하므로 읽고 넘긴다)
                    if (body != 4 || count != 0)
                        throw new ToolExit("sparse crc 조각 크기가 맞지 않습니다.");
                    Skip(input, 4);
                    break;
                default:
                    throw new ToolExit($"sparse 조각 종류를 모릅니다: 0x{type:x4}");
            }
            block += count;
        }
        if (block != totalBlocks)
            throw new ToolExit("sparse 조각을 합친 크기가 머리말과 다릅니다.");
        o.SetLength(totalBlocks * blockSize);
        return totalBlocks * blockSize;
    }
}
