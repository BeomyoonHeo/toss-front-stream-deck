// 시험마다 빈 데이터 폴더(Paths.Home)를 만들고, 전역 상태(USB·Windows 여부·대기 시간)를 되돌린다.
// 실제 기기와 네트워크는 쓰지 않는다. 로더·Firehose 는 이 저장소 builder/ 에 받아 둔 것을 복사해 쓴다.
using System.Runtime.CompilerServices;
using System.Text;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace Tf.Tests;

public sealed class TestHome : IDisposable
{
    /// <summary>builder 폴더 (이 파일 기준).</summary>
    public static string Builder { get; } = Path.GetFullPath(Path.Combine(Here(), "..", ".."));

    static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    public string Dir { get; }
    readonly TextWriter savedOut;
    readonly StringWriter output = new();
    readonly string savedHome = Paths.Home;
    readonly bool savedWindows = Common.Windows;

    public TestHome()
    {
        Dir = Path.Combine(Path.GetTempPath(), "tf-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Dir);
        Paths.Home = Dir;
        Common.SteadySeconds = 0;
        savedOut = Console.Out;
        Console.SetOut(output);
    }

    /// <summary>지금까지 화면에 찍힌 것을 돌려주고 비운다.</summary>
    public string Output()
    {
        var text = output.ToString();
        output.GetStringBuilder().Clear();
        return text;
    }

    public static bool HasRkbin => File.Exists(Path.Combine(Builder, "tools/src/rkbin/bin/rk33", Rk.Loader[0].Name));
    public static bool HasFirehose => File.Exists(Path.Combine(Builder, "gen2/cache/firehose.elf"));

    public void CopyRkbin()
    {
        Directory.CreateDirectory(Paths.Rkbin);
        foreach (var l in Rk.Loader)
            File.Copy(Path.Combine(Builder, "tools/src/rkbin/bin/rk33", l.Name), Path.Combine(Paths.Rkbin, l.Name));
    }

    public void CopyFirehose()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.Firehose)!);
        File.Copy(Path.Combine(Builder, "gen2/cache/firehose.elf"), Paths.Firehose);
    }

    public void Dispose()
    {
        Console.SetOut(savedOut);
        Paths.Home = savedHome;
        Common.Windows = savedWindows;
        Common.SteadySeconds = 30;
        Usb.Host = new FakeHost();
        Directory.Delete(Dir, true);
    }
}

/// <summary>가짜 기기 목록을 돌려주는 USB.</summary>
public sealed class FakeHost : IUsbHost
{
    public List<(ushort Vid, ushort Pid, IUsbDevice Dev)> Devices { get; } = [];

    public IReadOnlyList<IUsbDevice> Find(ushort vid, ushort pid) =>
        Devices.Where(d => d.Vid == vid && d.Pid == pid).Select(d => d.Dev).ToList();

    public string Describe() => "가짜 USB";
}

public static class Bytes
{
    public static byte[] Random(int seed, int length)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    public static byte[] Utf16(string s, int width)
    {
        var b = new byte[width];
        Encoding.Unicode.GetBytes(s).CopyTo(b, 0);
        return b;
    }
}
