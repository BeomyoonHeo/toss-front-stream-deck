// 명령들이 같이 쓰는 것: 경로, 해시, 내려받기, adb, 확인 질문. Windows·macOS 공용.
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Tf;

/// <summary>사용자에게 문구를 보여 주고 멈춘다(Python 도구의 SystemExit(문구)). 문구는 표준 오류로 나간다.</summary>
public sealed class ToolExit(string message) : Exception(message);

/// <summary>기기 백업·결과물·내려받은 파일을 두는 곳. 실행 파일이 있는 폴더 기준이다(예전 builder 폴더와 같은 배치).</summary>
public static class Paths
{
    public static string Home { get; set; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, '/');

    public static string Tools => Path.Combine(Home, "tools");
    public static string Rkbin => Path.Combine(Home, "tools", "src", "rkbin", "bin", "rk33");
    public static string Gen1Backups => Path.Combine(Home, "backups");
    public static string Gen1Out => Path.Combine(Home, "out");
    public static string Gen1Cache => Path.Combine(Home, "cache");
    public static string Gen1Work => Path.Combine(Home, "work");
    public static string Gen2 => Path.Combine(Home, "gen2");
    public static string Gen2Backups => Path.Combine(Gen2, "backups");
    public static string Gen2Out => Path.Combine(Gen2, "out");
    public static string Firehose => Path.Combine(Gen2, "cache", "firehose.elf");

    /// <summary>현재 폴더 기준으로 없으면 도구 폴더 기준으로 찾는다.</summary>
    public static string Arg(string text)
    {
        var path = text;
        if (!Path.Exists(path) && Path.Exists(Path.Combine(Home, text)))
            path = Path.Combine(Home, text);
        if (!Path.Exists(path))
            throw new ToolExit($"폴더가 없습니다: {text}");
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>folder 안에서 accept 를 통과하는 폴더 중 이름이 가장 뒤인 것(시각 이름이라 가장 최근).</summary>
    public static string Latest(string folder, Func<string, bool> accept, string what)
    {
        var candidates = Directory.Exists(folder)
            ? Directory.GetDirectories(folder).Where(accept).OrderBy(p => p, StringComparer.Ordinal).ToList()
            : [];
        if (candidates.Count == 0)
            throw new ToolExit($"{what} 이(가) 없습니다: {folder}");
        Console.WriteLine($"(가장 최근 {what}: {Path.GetRelativePath(Home, candidates[^1]).Replace('\\', '/')})");
        return candidates[^1];
    }
}

public static class Common
{
    public static bool Windows { get; set; } = OperatingSystem.IsWindows();

    /// <summary>도움말·안내 문구에 쓰는 실행 방법. PowerShell 은 현재 폴더의 실행 파일에 .\ 가 필요하다.</summary>
    public static string Cli => Windows ? @".\tf.exe" : "./tf";

    public static string Version =>
        typeof(Common).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static string DriverHint =>
        $"Windows 라면 기기를 연결한 채로 setup 을 다시 실행해 USB 드라이버를 붙이세요 (1·1.5세대는 {Cli} setup gen1, 2세대는 {Cli} setup). " +
        "docs/install.md 의 \"USB 드라이버 설치\" 를 보세요.";

    public static string Hex(byte[] digest) => Convert.ToHexStringLower(digest);

    public static string Sha256(ReadOnlySpan<byte> data) => Hex(SHA256.HashData(data));

    public static string Sha256File(string path, long? length = null)
    {
        using var f = File.OpenRead(path);
        return Sha256Stream(f, length);
    }

    /// <summary>스트림의 현재 위치부터 length 바이트(없으면 끝까지)의 SHA-256. length 보다 짧으면 실패한다.</summary>
    public static string Sha256Stream(Stream f, long? length)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        HashInto(h, f, length);
        return Hex(h.GetHashAndReset());
    }

    public static void HashInto(IncrementalHash h, Stream f, long? length)
    {
        var buf = new byte[8 << 20];
        var left = length;
        while (left is null || left > 0)
        {
            var n = f.Read(buf, 0, left is null ? buf.Length : (int)Math.Min(buf.Length, left.Value));
            if (n == 0)
            {
                if (left is not null)
                    throw new IOException($"파일이 예상보다 짧습니다 ({left} 바이트 모자람)");
                break;
            }
            h.AppendData(buf, 0, n);
            if (left is not null)
                left -= n;
        }
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    /// <summary>zlib.crc32 와 같은 CRC-32 (GPT 가 쓴다).</summary>
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    public static string Md5File(string path)
    {
        using var f = File.OpenRead(path);
        return Hex(MD5.HashData(f));
    }

    static bool Matches(string path, string? sha256, string? md5) =>
        (sha256 is null || Sha256File(path) == sha256) && (md5 is null || Md5File(path) == md5);

    /// <summary>url 을 dest 로 받는다. 이미 있고 해시가 맞으면 건너뛴다. 해시가 다르면 지우고 멈춘다.</summary>
    public static string Download(string url, string dest, string? sha256 = null, string? md5 = null)
    {
        if (File.Exists(dest) && Matches(dest, sha256, md5))
            return dest;
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var part = dest + ".part";
        Console.WriteLine($"  내려받는 중: {Path.GetFileName(dest)}");
        using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
        {
            // SourceForge 는 브라우저가 아닌 클라이언트에만 파일을 바로 준다.
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Wget/1.21.4");
            using var connect = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using var response = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, connect.Token).GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            using var body = response.Content.ReadAsStream();
            using var f = File.Create(part);
            var buf = new byte[1 << 20];
            long done = 0;
            var shown = Stopwatch.StartNew();
            while (true)
            {
                // 60초 동안 한 바이트도 오지 않으면 멈춘다.
                using var stall = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var n = body.ReadAsync(buf, stall.Token).AsTask().GetAwaiter().GetResult();
                if (n == 0)
                    break;
                f.Write(buf, 0, n);
                done += n;
                if (shown.Elapsed.TotalSeconds > 10)
                {
                    Console.WriteLine($"    {done >> 20} MiB" + (total > 0 ? $" / {total >> 20} MiB" : ""));
                    shown.Restart();
                }
            }
        }
        if (!Matches(part, sha256, md5))
        {
            File.Delete(part);
            throw new ToolExit($"{Path.GetFileName(dest)} 의 해시가 고정한 값과 다릅니다. 내려받은 파일을 지웠습니다: {url}");
        }
        File.Move(part, dest, overwrite: true);
        return dest;
    }

    /// <summary>WaitSteady 가 기다리는 초. 시험에서는 0 으로 둔다.</summary>
    public static int SteadySeconds { get; set; } = 30;

    /// <summary>기기가 SteadySeconds 초 동안 끊기지 않고 USB 에 붙어 있을 때까지 기다린다.
    /// 2세대는 버튼으로 EDL 에 들어간 직후 15~22초에 USB 를 저절로 끊었다 다시 붙는 일이 있었다.</summary>
    public static void WaitSteady(ushort vid, ushort pid, string label, int limit = 180)
    {
        var seconds = SteadySeconds;
        List<(byte, byte)> Ids()
        {
            var found = Usb.Host.Find(vid, pid);
            var ids = found.Select(d => (d.Bus, d.Address)).ToList();
            foreach (var d in found)
                d.Dispose();
            return ids;
        }

        var current = Ids();
        if (current.Count == 0)
            throw new ToolExit($"{label} 기기가 없습니다. docs/install.md 의 \"기기 연결\" 을 보세요.");
        if (current.Count > 1)
            throw new ToolExit($"{label} 기기가 여러 대 연결돼 있습니다. 한 대만 연결하세요.");
        Console.WriteLine($"== 기기가 {seconds}초 동안 USB 에 그대로 있는지 확인 (버튼은 놓아 두세요)");
        var steady = 0;
        var start = Stopwatch.StartNew();
        while (steady < seconds * 2)
        {
            Thread.Sleep(500);
            var now = Ids();
            if (now.SequenceEqual(current) && now.Count == 1)
            {
                steady++;
                continue;
            }
            if (!now.SequenceEqual(current))
                Console.WriteLine($"  {DateTime.Now:HH:mm:ss} USB 연결이 바뀌었습니다({(now.Count > 0 ? "다시 연결" : "끊김")}). 처음부터 다시 셉니다.");
            current = now;
            steady = 0;
            if (start.Elapsed.TotalSeconds > limit)
                throw new ToolExit("3분 안에 안정되지 않았습니다. 버튼을 놓은 채 다시 연결해 주세요.");
        }
    }

    /// <summary>프로그램을 실행하고 끝날 때까지 기다린다. capture 면 표준 출력·오류를 모아 돌려준다.</summary>
    public static (int Code, string Out, string Err) Run(string file, IEnumerable<string> args, bool capture = true,
                                                        string? input = null, IDictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture,
            RedirectStandardInput = input is not null,
        };
        if (capture)
        {
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
        }
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        foreach (var (k, v) in env ?? new Dictionary<string, string>())
            psi.Environment[k] = v;
        using var p = Process.Start(psi) ?? throw new ToolExit($"{file} 을 실행하지 못했습니다.");
        Task<string>? err = capture ? p.StandardError.ReadToEndAsync() : null;
        Task<string>? output = capture ? p.StandardOutput.ReadToEndAsync() : null;
        if (input is not null)
        {
            p.StandardInput.Write(input);
            p.StandardInput.Close();
        }
        p.WaitForExit();
        return (p.ExitCode, output?.GetAwaiter().GetResult() ?? "", err?.GetAwaiter().GetResult() ?? "");
    }

    /// <summary>PATH 에서 실행 파일을 찾는다.</summary>
    public static string? Which(string name)
    {
        var names = Windows ? new[] { name + ".exe", name } : [name];
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var n in names)
            {
                if (dir.Length == 0)
                    continue;
                var p = Path.Combine(dir, n);
                if (File.Exists(p))
                    return p;
            }
        return null;
    }

    public static string AdbPath()
    {
        var bundled = Path.Combine(Paths.Tools, "platform-tools", Windows ? "adb.exe" : "adb");
        if (File.Exists(bundled))
            return bundled;
        return Which("adb") ?? throw new ToolExit($"adb 가 없습니다. 먼저 {Cli} setup 을 실행하세요.");
    }

    /// <summary>되돌리기 어려운 작업 전에 무엇을 하는지 보여 주고 yes 를 입력받는다.</summary>
    public static void Confirm(IEnumerable<string> lines, bool yes)
    {
        Console.WriteLine();
        foreach (var line in lines)
            Console.WriteLine(line);
        if (yes)
        {
            Console.WriteLine("(--yes 로 확인을 건너뜁니다)");
            return;
        }
        Console.Write("계속하려면 yes 를 입력하세요: ");
        if ((Console.ReadLine() ?? "").Trim().ToLowerInvariant() != "yes")
            throw new ToolExit("취소했습니다. 기기에는 아무것도 쓰지 않았습니다.");
    }

    public static string Timestamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    public static string Now() => DateTime.Now.ToString("HH:mm:ss");

    /// <summary>실행 파일 안에 넣어 둔 파일.</summary>
    public static byte[] Resource(string name)
    {
        using var s = typeof(Common).Assembly.GetManifestResourceStream(name)
                      ?? throw new InvalidOperationException($"실행 파일 안에 {name} 이 없습니다.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>텍스트 파일을 UTF-8(BOM 없음)·LF 줄바꿈 그대로 쓴다.</summary>
    public static void WriteText(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));

    public static void AppendText(string path, string text) => File.AppendAllText(path, text, new UTF8Encoding(false));
}
