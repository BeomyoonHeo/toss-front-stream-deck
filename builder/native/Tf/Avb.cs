// 검증을 끈 빈 vbmeta 를 만든다. 예전 avbtool make_vbmeta_image --algorithm SHA256_RSA4096 --flags 2
// --rollback_index 0 --padding_size 1048576 (서술자 없음)과 같은 형식이다. 키는 빌드마다 새로 만들고 개인키는 버린다.
//
//   머리말 256 B | 인증 블록 576 B (SHA-256 32 B + RSA-4096 서명 512 B) | 보조 블록 1088 B (AVB 형식 공개키 1032 B)
// 해시는 머리말 + 보조 블록에 대해, 서명은 그 해시에 PKCS#1 v1.5 로 한다. 숫자는 빅 엔디언.
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Tf;

public static class Avb
{
    const int Header = 256, Auth = 576, Aux = 1088, KeyBits = 4096, KeySize = 8 + 2 * KeyBits / 8;

    /// <summary>AVB 형식 공개키: 비트 수, n0inv = -1/n mod 2^32, n, R^2 mod n (R = 2^비트 수).</summary>
    static byte[] EncodeKey(byte[] modulus)
    {
        var n = new BigInteger(modulus, isUnsigned: true, isBigEndian: true);
        var b = BigInteger.One << 32;
        var n0inv = b - BigInteger.ModPow(n % b, (b >> 1) - 1, b);           // 홀수 n 의 역원: n^(2^31 - 1) mod 2^32
        var rr = BigInteger.ModPow(BigInteger.One << KeyBits, 2, n);
        var key = new byte[KeySize];
        BinaryPrimitives.WriteUInt32BigEndian(key, KeyBits);
        BinaryPrimitives.WriteUInt32BigEndian(key.AsSpan(4), (uint)n0inv);
        modulus.CopyTo(key, 8);
        var r = rr.ToByteArray(isUnsigned: true, isBigEndian: true);
        r.CopyTo(key, 8 + KeyBits / 8 + (KeyBits / 8 - r.Length));
        return key;
    }

    /// <summary>vbmeta 이미지(padding 크기)와 공개키 PEM.</summary>
    public static (byte[] Image, string PublicPem) MakeDisabled(uint flags, int padding, string release)
    {
        using var rsa = RSA.Create(KeyBits);
        var p = rsa.ExportParameters(false);
        if (p.Modulus!.Length != KeyBits / 8 || !p.Exponent!.AsSpan().SequenceEqual(new byte[] { 1, 0, 1 }))
            throw new InvalidOperationException("RSA 키 형식이 예상과 다릅니다.");
        var key = EncodeKey(p.Modulus);

        var image = new byte[padding];
        var h = image.AsSpan(0, Header);
        Encoding.ASCII.GetBytes("AVB0").CopyTo(h);
        BinaryPrimitives.WriteUInt32BigEndian(h[4..], 1);                    // 필요한 libavb 1.0
        BinaryPrimitives.WriteUInt64BigEndian(h[12..], Auth);
        BinaryPrimitives.WriteUInt64BigEndian(h[20..], Aux);
        BinaryPrimitives.WriteUInt32BigEndian(h[28..], 2);                   // SHA256_RSA4096
        BinaryPrimitives.WriteUInt64BigEndian(h[40..], 32);                  // 해시: 인증 블록 0 부터 32 B
        BinaryPrimitives.WriteUInt64BigEndian(h[48..], 32);                  // 서명: 32 부터 512 B
        BinaryPrimitives.WriteUInt64BigEndian(h[56..], KeyBits / 8);
        BinaryPrimitives.WriteUInt64BigEndian(h[72..], KeySize);             // 공개키: 보조 블록 0 부터
        BinaryPrimitives.WriteUInt64BigEndian(h[80..], KeySize);             // 공개키 메타데이터: 공개키 뒤, 0 B
        BinaryPrimitives.WriteUInt32BigEndian(h[120..], flags);
        var rel = Encoding.ASCII.GetBytes(release);
        rel.AsSpan(0, Math.Min(rel.Length, 47)).CopyTo(h[128..]);
        key.CopyTo(image, Header + Auth);

        var hash = HashOf(image);
        hash.CopyTo(image, Header);
        rsa.SignHash(hash, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CopyTo(image, Header + 32);
        return (image, rsa.ExportSubjectPublicKeyInfoPem() + "\n");
    }

    static byte[] HashOf(byte[] image)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(image, 0, Header);
        sha.AppendData(image, Header + Auth, Aux);
        return sha.GetHashAndReset();
    }

    /// <summary>만든 vbmeta 를 다시 읽어 확인한다: 형식, flags, 해시, 이미지 안의 공개키로 한 서명, PEM 과 같은 키.</summary>
    public static void Check(byte[] image, string publicPem, uint flags, int padding)
    {
        uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(at));
        ulong U64(int at) => BinaryPrimitives.ReadUInt64BigEndian(image.AsSpan(at));
        if (image.Length != padding || Encoding.ASCII.GetString(image, 0, 4) != "AVB0" || U32(4) != 1 || U32(8) != 0 ||
            U64(12) != Auth || U64(20) != Aux || U32(28) != 2 || U64(104) != 0 || U32(120) != flags)
            throw new ToolExit("vbmeta 머리말이 예상과 다릅니다.");
        if (image.AsSpan(Header + Auth + Aux).ContainsAnyExcept((byte)0))
            throw new ToolExit("vbmeta 끝부분이 0 이 아닙니다.");
        var hash = HashOf(image);
        if (!hash.AsSpan().SequenceEqual(image.AsSpan(Header, 32)))
            throw new ToolExit("vbmeta 해시가 맞지 않습니다.");
        var modulus = image.AsSpan(Header + Auth + 8, KeyBits / 8).ToArray();
        if (!EncodeKey(modulus).AsSpan().SequenceEqual(image.AsSpan(Header + Auth, KeySize)))
            throw new ToolExit("vbmeta 공개키 형식이 맞지 않습니다.");
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = [1, 0, 1] });
        if (!rsa.VerifyHash(hash, image.AsSpan(Header + 32, KeyBits / 8).ToArray(), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new ToolExit("vbmeta 서명이 맞지 않습니다.");
        using var pem = RSA.Create();
        pem.ImportFromPem(publicPem);
        if (!pem.ExportParameters(false).Modulus!.AsSpan().SequenceEqual(modulus))
            throw new ToolExit("vbmeta-public.pem 이 이미지의 키와 다릅니다.");
    }
}
