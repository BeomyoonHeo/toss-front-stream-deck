using System.Numerics;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TFDeck.Session;

/// <summary>코드 페어링과 auth 의 계산. 규격(protocol/README.md)의 식을 그대로 따른다.</summary>
internal static class PairingMath
{
    public static byte[] Commitment(byte[] handlerPublic, byte[] nonce) => SHA256.HashData((byte[])[.. handlerPublic, .. nonce]);

    /// <summary>0 을 채운 6자리</summary>
    public static string Code(byte[] handlerPublic, byte[] appPublic, byte[] nonce)
    {
        var digest = SHA256.HashData((byte[])[.. "tfdeck pair code"u8, .. handlerPublic, .. appPublic, .. nonce]);
        var n = BinaryPrimitives.ReadUInt32BigEndian(digest);
        return (n % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>shared 는 ECDH 공유값(x 좌표 32바이트)이다.</summary>
    public static byte[] Key(byte[] shared, byte[] nonce, byte[] handlerPublic, byte[] appPublic) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, salt: nonce, info: [.. "tfdeck pair key"u8, .. handlerPublic, .. appPublic]);

    /// <summary>auth 의 mac. handler 는 role "handler" 에 (app nonce, handler nonce), app 은 "app" 에 (handler nonce, app nonce).</summary>
    public static byte[] Mac(byte[] key, string role, byte[] first, byte[] second) =>
        HMACSHA256.HashData(key, (byte[])[.. Encoding.UTF8.GetBytes(role), .. first, .. second]);

    /// <summary>연결 하나의 프레임 암호화 키. 방향마다 하나다.</summary>
    public static (byte[] Handler, byte[] App) FrameKeys(byte[] key, byte[] handlerNonce, byte[] appNonce) =>
        (Mac(key, "tfdeck frame handler", handlerNonce, appNonce), Mac(key, "tfdeck frame app", handlerNonce, appNonce));

    /// <summary>압축하지 않은 X9.63 공개 키 (04 + X + Y, 65바이트)</summary>
    public static byte[] PublicKey(ECDiffieHellman key)
    {
        var q = key.ExportParameters(false).Q;
        return [0x04, .. q.X!, .. q.Y!];
    }

    /// <summary>
    /// 상대의 X9.63 공개 키와의 ECDH 공유값(x 좌표). 공개 키가 곡선 위의 점이 아니면 null 이다.
    /// DeriveKeyMaterial 은 해시를 거치므로 쓰지 않는다.
    /// </summary>
    public static byte[]? SharedSecret(ECDiffieHellman mine, byte[] theirPublic)
    {
        if (theirPublic.Length != 65 || theirPublic[0] != 0x04 || !OnCurve(theirPublic[1..33], theirPublic[33..])) return null;
        try
        {
            using var theirs = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = theirPublic[1..33], Y = theirPublic[33..] },
            });
            return mine.DeriveRawSecretAgreement(theirs.PublicKey);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static readonly BigInteger P = Parse("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
    private static readonly BigInteger B = Parse("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b");

    /// <summary>
    /// P-256 위의 점인지 (y² = x³ − 3x + b mod p). Windows(CNG)는 곡선 밖의 점을 가져올 때 거르지 않을 수 있어 직접 본다.
    /// </summary>
    private static bool OnCurve(byte[] xBytes, byte[] yBytes)
    {
        var x = new BigInteger(xBytes, isUnsigned: true, isBigEndian: true);
        var y = new BigInteger(yBytes, isUnsigned: true, isBigEndian: true);
        if (x >= P || y >= P) return false;
        var right = (BigInteger.ModPow(x, 3, P) - 3 * x + B) % P;
        if (right < 0) right += P;
        return BigInteger.ModPow(y, 2, P) == right;
    }

    private static BigInteger Parse(string hex) => new(Convert.FromHexString(hex), isUnsigned: true, isBigEndian: true);
}
