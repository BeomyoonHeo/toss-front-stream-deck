// U-Boot 이미지를 기기에 쓰기 전에, 그 기기의 초기 로더가 실행해 줄 이미지인지 오프라인으로 검사한다.
//
// 이 기기는 초기 로더(_head 안)에 든 제조사 RSA 공개키로 U-Boot 서명을 확인한다.
// 서명이 맞지 않는 U-Boot 를 쓰면 부팅하지 못한다. 확인하는 것:
//   - 후보와 현재 U-Boot 모두 Rockchip LOADER 형식이고, 2 MiB 사본 두 개가 같다.
//   - 머리말의 해시가 본문과 맞고, 서명이 이 기기의 공개키로 풀린다.
//   - 머리말의 롤백 버전이 0 이다. (eFuse 의 롤백 값은 읽을 수 없어 확인하지 못한다)
//   - 같은 하드웨어 DTB 가 둘 다에 들어 있다.
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Tf;

public static class VerifyUboot
{
    const int KeyOffset = 0x8820;   // 디스크 앞(LBA 68 부터의 초기 로더) 안에서 공개키 위치

    static ToolExit Fail(string message) => new($"실패: {message}");

    record Info(string Sha256, string Banner, string Build, bool ResetKeyWipesData, bool AvbAutolock, HashSet<string> Dtbs);

    static BigInteger Little(ReadOnlySpan<byte> b) => new(b, isUnsigned: true, isBigEndian: false);

    static bool Contains(byte[] blob, string text) => blob.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    static Info Check(byte[] blob, BigInteger n, BigInteger e, string label)
    {
        if (blob.Length != 4 * 1024 * 1024 || !blob.AsSpan(0, 0x200000).SequenceEqual(blob.AsSpan(0x200000)))
            throw Fail($"{label}: 4 MiB 안에 같은 2 MiB 사본 두 개가 아님");
        if (Encoding.ASCII.GetString(blob, 0, 8) != "LOADER  ")
            throw Fail($"{label}: Rockchip LOADER 형식이 아님");
        var h = Enumerable.Range(0, 6).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(8 + 4 * i))).ToArray();
        uint version = h[0], reserved = h[1], address = h[2], size = h[3], hashlen = h[5];
        if (version != 0 || reserved != 0 || address != 0x200000 || hashlen != 32 || size is 0 or >= 0x200000 - 2048)
            throw Fail($"{label}: 예상과 다른 머리말 (version={version}, address=0x{address:x}, size={size})");
        var digest = SHA256.HashData([.. blob.AsSpan(2048, (int)size), .. blob.AsSpan(16, 8), .. blob.AsSpan(28, 4)]);
        if (!digest.AsSpan().SequenceEqual(blob.AsSpan(32, 32)))
            throw Fail($"{label}: 본문 해시가 머리말과 다름");
        if (Encoding.ASCII.GetString(blob, 1024, 4) != "SIGN" || BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(1028)) != 256)
            throw Fail($"{label}: 서명 블록이 없음");
        var signature = Little(blob.AsSpan(1032, 256));
        if (signature >= n)
            throw Fail($"{label}: 이 기기의 공개키로 서명이 확인되지 않음");
        var plain = BigInteger.ModPow(signature, e, n).ToByteArray(isUnsigned: true, isBigEndian: true);
        var padded = new byte[256];                         // n 보다 작으므로 256 바이트를 넘지 않는다
        plain.CopyTo(padded, 256 - plain.Length);
        var expected = new byte[256];
        digest.CopyTo(expected, 224);
        if (!padded.AsSpan().SequenceEqual(expected))
            throw Fail($"{label}: 이 기기의 공개키로 서명이 확인되지 않음");

        var dtbs = new HashSet<string>();
        var body = blob.AsSpan(2048, (int)size);
        byte[] magic = [0xD0, 0x0D, 0xFE, 0xED];
        for (var from = 0; ;)
        {
            var at = body[from..].IndexOf(magic);
            if (at < 0)
                break;
            var offset = 2048 + from + at;
            var length = BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(offset + 4));
            if (length is >= 40 and <= 65536 && offset + length <= 2048 + size)
                dtbs.Add(Common.Sha256(blob.AsSpan(offset, (int)length)));
            from += at + 1;
        }
        // 바이트 단위 정규식: Latin1 은 바이트 하나를 글자 하나로 옮긴다.
        var text = Encoding.Latin1.GetString(blob);
        var banner = Regex.Match(text, "U-Boot 20[0-9][0-9]\\.[0-9][0-9]-g[0-9a-f]+[^\0]*");
        var build = Regex.Match(text, "jenkins-[^\0]*TOSS[^\0]*");
        string Utf8(Match m) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(m.Value));
        return new Info(Common.Sha256(blob), banner.Success ? Utf8(banner) : "?", build.Success ? Utf8(build) : "(빌드 표시 없음)",
                        Contains(blob, "board_run_recovery_key_wipe_data"), Contains(blob, "AVB auto-lock"), dtbs);
    }

    static string Py(bool b) => b ? "True" : "False";

    public static void Run(string backup, string candidatePath)
    {
        var head = File.ReadAllBytes(Path.Combine(backup, "_head.img"));
        var key = head.AsSpan(KeyOffset, 512);
        var n = Little(key[..256]);
        var e = Little(key[256..]);
        if (n.GetBitLength() != 2048 || e != 65537)
            throw Fail("초기 로더에서 RSA-2048 공개키를 찾지 못함");
        Console.WriteLine($"초기 로더 공개키: sha256 {Common.Sha256(key)[..16]}…");

        var current = Check(File.ReadAllBytes(Path.Combine(backup, "uboot.img")), n, e, "현재 U-Boot");
        var candidate = Check(File.ReadAllBytes(candidatePath), n, e, "후보 U-Boot");
        var common = current.Dtbs.Intersect(candidate.Dtbs).Count();
        if (common == 0)
            throw Fail("두 U-Boot 에 같은 하드웨어 DTB 가 없음");
        foreach (var (label, info) in new[] { ("현재", current), ("후보", candidate) })
        {
            Console.WriteLine($"{label}: {info.Banner} | {info.Build}");
            Console.WriteLine($"      초기화 버튼=데이터 삭제: {Py(info.ResetKeyWipesData)}, AVB 자동 잠금: {Py(info.AvbAutolock)}");
        }
        Console.WriteLine($"공통 하드웨어 DTB: {common}개");
        Console.WriteLine("통과: 후보 U-Boot 는 이 기기의 제조사 키로 서명돼 있다.");
    }
}
