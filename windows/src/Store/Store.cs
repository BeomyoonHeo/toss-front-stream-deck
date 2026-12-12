using System.Security.Cryptography;
using System.Text.Json;
using TFDeck.Deck;

namespace TFDeck.Store;

/// <summary>페어링과 함께 기억하는 마지막 인증 주소. 직접 입력한 연결 설정과는 별개다.</summary>
public sealed record SavedEndpoint(string Ip, int Port);

/// <summary>페어링된 덱. 키는 이 파일에만 있다.</summary>
/// <param name="PairedAt">페어링한 때. 이 값을 넣기 전에 페어링했으면 null</param>
public sealed record PairedDeck(string DeviceId, string Name, byte[] Key, DateTimeOffset? PairedAt = null,
    SavedEndpoint? LastEndpoint = null)
{
    /// <summary>키는 바이트로 비교한다</summary>
    public bool Equals(PairedDeck? other) =>
        other is not null && DeviceId == other.DeviceId && Name == other.Name && Key.AsSpan().SequenceEqual(other.Key)
        && PairedAt == other.PairedAt && LastEndpoint == other.LastEndpoint;

    public override int GetHashCode() => HashCode.Combine(DeviceId, Name, Key.Length, PairedAt, LastEndpoint);
}

/// <summary>
/// 에이전트가 저장하는 것. 설정 앱은 이 파일들을 직접 읽지 않고 에이전트에 묻는다.
/// 폴더는 사용자마다 따로인 %LOCALAPPDATA% 아래라서 Windows 에서는 그 권한이 지킨다.
/// 다른 운영체제(시험)에서는 폴더를 나만 열 수 있게(0700), 파일을 나만 읽게(0600) 만든다.
/// </summary>
public sealed class Store
{
    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TFDeck");

    public Store(string? directory = null)
    {
        Directory = directory ?? DefaultDirectory;
    }

    public string Directory { get; }

    /// <summary>이 PC 의 host_id. 처음 부를 때 만든다.</summary>
    public string HostId()
    {
        if (Read<Host>("host.json") is { } host) return host.Id;
        var made = new Host(Guid.NewGuid().ToString());
        Write(made, "host.json");
        return made.Id;
    }

    /// <summary>예전의 CPU·메모리 키는 시스템 위젯 하나로 바꿔 읽는다. 저장은 다음에 바꿀 때 한다.</summary>
    public Profile? Profile() => Read<Profile>("profile.json")?.MergingSystem();

    public void Save(Profile profile) => Write(profile, "profile.json");

    public PairedDeck? Pairing() => Read<PairedDeck>("pairing.json");

    /// <summary>null 이면 페어링을 지운다.</summary>
    public void Save(PairedDeck? pairing)
    {
        if (pairing is null)
        {
            try
            {
                File.Delete(Path.Combine(Directory, "pairing.json"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            return;
        }
        Write(pairing, "pairing.json");
    }

    /// <summary>덱을 찾는 방법과 알림. 저장한 적이 없으면 기본값이다.</summary>
    public ConnectionSettings ConnectionSettings() => Read<ConnectionSettings>("connection.json") ?? new ConnectionSettings();

    public void Save(ConnectionSettings settings) => Write(settings, "connection.json");

    /// <summary>덱에 맞게 바꾼 대기 화면 파일을 저장한다. 이전 파일은 지운다.</summary>
    public IdleFile SaveIdle(byte[] data, IdleKind kind)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(data));
        ClearIdle();
        CreateFolder(IdleDirectory);
        WriteAtomically(Path.Combine(IdleDirectory, hash), data);
        return new IdleFile(hash, kind, data.Length);
    }

    /// <summary>대기 화면 파일을 모두 지운다.</summary>
    public void ClearIdle()
    {
        if (System.IO.Directory.Exists(IdleDirectory)) System.IO.Directory.Delete(IdleDirectory, recursive: true);
    }

    /// <summary>저장한 대기 화면 파일의 offset 부터 length 바이트까지. 없거나 파일 끝이면 null.</summary>
    public byte[]? IdleChunk(string hash, int offset, int length)
    {
        // 덱이 보낸 값이 경로가 되므로 해시 모양만 받는다
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower) || offset < 0 || length < 0) return null;
        try
        {
            using var file = File.OpenHandle(IdlePath(hash));
            var count = (int)Math.Clamp(RandomAccess.GetLength(file) - offset, 0, length);
            if (count == 0) return null;
            var data = new byte[count];
            var read = RandomAccess.Read(file, data, offset);
            return read == count ? data : data[..read];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>저장한 대기 화면 파일의 자리</summary>
    public string IdlePath(string hash) => Path.Combine(IdleDirectory, hash);

    private string IdleDirectory => Path.Combine(Directory, "idle");

    private sealed record Host(string Id);

    private T? Read<T>(string name) where T : class
    {
        var path = Path.Combine(Directory, name);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), DeckJson.Options);
    }

    private void Write<T>(T value, string name)
    {
        CreateFolder(Directory);
        WriteAtomically(Path.Combine(Directory, name), JsonSerializer.SerializeToUtf8Bytes(value, DeckJson.Options));
    }

    /// <summary>같은 폴더의 임시 파일에 다 쓴 뒤 바꿔 넣는다. 쓰다 꺼져도 이전 파일이 남는다.</summary>
    private static void WriteAtomically(string path, byte[] data)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static void CreateFolder(string path)
    {
        if (OperatingSystem.IsWindows()) System.IO.Directory.CreateDirectory(path);
        else System.IO.Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}

public static class StarterProfile
{
    /// <summary>처음 실행했을 때의 배치. 내가 정한 기본값이다 (Mac 의 Profile.starter 와 같은 자리, 셋째 줄은 Windows 앱).</summary>
    public static Profile Value { get; } = new([new Page([
        new Key("volume", KeyAction.Volume, 0, 0, W: 3),
        new Key("mic", KeyAction.Mic, 0, 1),
        new Key("system", KeyAction.System, 1, 1, W: 2),
        new Key("edge", KeyAction.App(@"shell:AppsFolder\MSEdge"), 0, 2, Label: "Edge"),
        new Key("explorer", KeyAction.App(@"shell:AppsFolder\Microsoft.Windows.Explorer"), 1, 2, Label: "파일 탐색기"),
        new Key("settings", KeyAction.App(@"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"), 2, 2, Label: "설정"),
        new Key("music", KeyAction.Media, 0, 3, W: 3, H: 2),
    ])]);
}
