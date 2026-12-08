using System.IO;
using System.Security.Cryptography;
using TFDeck.Session;

namespace TFDeck.Agent;

/// <summary>
/// 설치 파일에 함께 든 덱 앱. Setup.csproj 가 설치 폴더의 DeckApp 에 APK 와 VERSION 을 넣는다.
/// </summary>
internal sealed class BundledDeckApp
{
    private readonly string path;

    public DeckApp App { get; }

    private BundledDeckApp(string path, DeckApp app)
    {
        this.path = path;
        App = app;
    }

    /// <summary>넣지 않고 만들었거나 읽지 못하면 null</summary>
    public static BundledDeckApp? Load(string? folder = null)
    {
        folder ??= Path.Combine(AppContext.BaseDirectory, "DeckApp");
        try
        {
            var version = File.ReadAllText(Path.Combine(folder, "VERSION")).Trim();
            var path = Path.Combine(folder, "TFDeck.apk");
            using var file = File.OpenRead(path);
            if (version.Length == 0 || file.Length == 0) return null;
            var hash = Convert.ToHexStringLower(SHA256.HashData(file));
            return new BundledDeckApp(path, new DeckApp(version, hash, (int)file.Length));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>offset 부터 length 바이트</summary>
    public byte[]? Chunk(int offset, int length)
    {
        try
        {
            using var file = File.OpenRead(path);
            file.Seek(offset, SeekOrigin.Begin);
            var data = new byte[length];
            var read = 0;
            while (read < length && file.Read(data, read, length - read) is var n and > 0) read += n;
            return read == length ? data : data[..read];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>덱에 보낼 수 있으면 보낼 덱 앱. 덱의 것보다 새것이고, 앞자리가 이 PC 프로그램의 통신 규격과 같아야 한다.</summary>
    public DeckApp? NewerThan(DeviceHello device) =>
        Protocol.Major(App.Version) == Protocol.Version && Protocol.IsNewer(App.Version, device.AppVersion) ? App : null;
}
