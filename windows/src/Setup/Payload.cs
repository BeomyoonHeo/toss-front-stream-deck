using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TFDeck.Setup;

/// <summary>
/// 이 프로그램 뒤에 붙은 묶음 (Setup.csproj 의 AppendPayload 가 붙인다).
/// 파일은 [이 프로그램][zip][zip 길이 8바이트][TFDKPACK] 이다.
/// </summary>
internal sealed class Payload
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("TFDKPACK");
    private const int TrailerLength = 16;

    private readonly string path;
    private readonly long zipStart;
    private readonly long zipLength;

    private Payload(string path, long zipStart, long zipLength)
    {
        this.path = path;
        this.zipStart = zipStart;
        this.zipLength = zipLength;
    }

    /// <summary>이 프로그램에 붙은 묶음. 없으면(설치 폴더의 Uninstall.exe 면) null</summary>
    public static Payload? Find()
    {
        var path = Application.ExecutablePath;
        using var stream = File.OpenRead(path);
        if (stream.Length < TrailerLength) return null;
        var trailer = new byte[TrailerLength];
        stream.Seek(-TrailerLength, SeekOrigin.End);
        ReadExactly(stream, trailer);
        if (!trailer.Skip(8).SequenceEqual(Magic)) return null;
        var length = BitConverter.ToInt64(trailer, 0);
        var start = stream.Length - TrailerLength - length;
        return length > 0 && start > 0 ? new Payload(path, start, length) : null;
    }

    /// <summary>묶음을 [directory] 에 푼다. 푼 크기(바이트)를 돌려준다.</summary>
    public long ExtractTo(string directory)
    {
        using var zip = new ZipArchive(new MemoryStream(Read(zipStart, zipLength)), ZipArchiveMode.Read);
        zip.ExtractToDirectory(directory);
        return zip.Entries.Sum(entry => entry.Length);
    }

    /// <summary>묶음을 뺀 이 프로그램을 쓴다. 설치 폴더에 제거 프로그램으로 둔다.</summary>
    public void WriteProgram(string to) => File.WriteAllBytes(to, Read(0, zipStart));

    private byte[] Read(long offset, long count)
    {
        using var stream = File.OpenRead(path);
        stream.Seek(offset, SeekOrigin.Begin);
        var bytes = new byte[count];
        ReadExactly(stream, bytes);
        return bytes;
    }

    private static void ReadExactly(Stream stream, byte[] buffer)
    {
        for (var read = 0; read < buffer.Length;)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) throw new EndOfStreamException("설치 파일이 잘려 있어요. 다시 받아 주세요.");
            read += n;
        }
    }
}
