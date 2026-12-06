using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace TFDeck.Transport;

public enum TransportError
{
    /// <summary>규격의 한도(1 MiB)를 넘는 프레임. Detail 은 그 길이다.</summary>
    TooLarge,
    /// <summary>인증 태그가 맞지 않는 프레임이 왔다. 누군가 끼워 넣었거나 바꿨거나 다시 보냈다.</summary>
    BadTag,
    /// <summary>상대가 끊었거나 이쪽에서 닫았다</summary>
    Closed,
    /// <summary>정해진 시간 안에 연결되지 않았다</summary>
    Timeout,
    /// <summary>네트워크 오류. Detail 은 운영체제가 알려 준 설명이다.</summary>
    Failed,
}

public sealed class TransportException(TransportError error, string? detail = null)
    : Exception(detail is null ? Describe(error) : $"{Describe(error)}: {detail}")
{
    public TransportError Error { get; } = error;
    public string? Detail { get; } = detail;

    private static string Describe(TransportError error) => error switch
    {
        TransportError.TooLarge => "프레임이 규격의 한도(1 MiB)를 넘는다",
        TransportError.BadTag => "풀 수 없는 프레임이 왔다",
        TransportError.Closed => "연결이 닫혔다",
        TransportError.Timeout => "정해진 시간 안에 연결되지 않았다",
        _ => "네트워크 오류",
    };
}

/// <summary>4바이트 길이(BE) 다음에 본문이 오는 프레임</summary>
public static class Frame
{
    public const int MaxLength = 1 << 20;

    public static byte[] Encode(byte[] body)
    {
        if (body.Length > MaxLength) throw TooLarge(body.Length);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    internal static TransportException TooLarge(long length) =>
        new(TransportError.TooLarge, length.ToString(CultureInfo.InvariantCulture));
}

/// <summary>
/// 한 방향의 프레임 암호화 (규격의 "프레임 암호화", AES-256-GCM).
/// 순번이 프레임마다 1 씩 늘므로 보내는 순서대로, 받은 순서대로 쓴다. 여러 스레드에서 같이 쓰지 않는다.
/// </summary>
public sealed class FrameCipher(byte[] key)
{
    public const int TagLength = 16;
    private readonly AesGcm aes = new(key, TagLength);
    private ulong sequence;

    /// <summary>암호문 뒤에 태그를 붙인다.</summary>
    public byte[] Seal(byte[] body)
    {
        var frame = new byte[body.Length + TagLength];
        aes.Encrypt(NextNonce(), body, frame.AsSpan(0, body.Length), frame.AsSpan(body.Length));
        return frame;
    }

    /// <summary>태그를 확인하고 푼 본문. 틀리면 null 이다.</summary>
    public byte[]? Open(byte[] frame)
    {
        var nonce = NextNonce();
        if (frame.Length < TagLength) return null;
        var body = new byte[frame.Length - TagLength];
        try
        {
            aes.Decrypt(nonce, frame.AsSpan(0, body.Length), frame.AsSpan(body.Length), body);
            return body;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    /// <summary>IV 는 0 네 바이트 다음에 순번 8바이트(빅엔디언)다.</summary>
    private byte[] NextNonce()
    {
        var iv = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(iv.AsSpan(4), sequence);
        sequence += 1;
        return iv;
    }
}

/// <summary>받은 바이트를 모아 프레임 본문으로 자른다.</summary>
public sealed class FrameReader
{
    private byte[] buffer = new byte[64 * 1024];
    private int count;

    public List<byte[]> Push(ReadOnlySpan<byte> data)
    {
        if (count + data.Length > buffer.Length) Array.Resize(ref buffer, Math.Max(buffer.Length * 2, count + data.Length));
        data.CopyTo(buffer.AsSpan(count));
        count += data.Length;

        var frames = new List<byte[]>();
        var start = 0;
        while (count - start >= 4)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(start));
            if (length > Frame.MaxLength) throw Frame.TooLarge(length);
            if (count - start - 4 < length) break;
            frames.Add(buffer.AsSpan(start + 4, (int)length).ToArray());
            start += 4 + (int)length;
        }
        // 남은 조각을 앞으로 옮긴다
        if (start > 0)
        {
            Buffer.BlockCopy(buffer, start, buffer, 0, count - start);
            count -= start;
        }
        return frames;
    }
}
