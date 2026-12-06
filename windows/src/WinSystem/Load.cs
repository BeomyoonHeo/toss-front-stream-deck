using System.Runtime.InteropServices;

namespace TFDeck.WinSystem;

/// <summary>CPU 와 메모리 사용률</summary>
public sealed class Load
{
    private (ulong Idle, ulong Total)? previous;

    /// <summary>지난번 호출 뒤의 CPU 사용률(0…1). 처음 부르면 기준만 잡고 null 이다.</summary>
    public double? Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        // 커널 시간에 유휴 시간이 들어 있다
        var now = (Idle: idle, Total: kernel + user);
        var before = previous;
        previous = now;
        if (before is not { } last) return null;
        double total = now.Total - last.Total;
        if (total <= 0) return null;
        return (total - (now.Idle - last.Idle)) / total;
    }

    /// <summary>작업 관리자의 "사용 중" 메모리(전체 − 사용 가능)를 전체 메모리로 나눈 값</summary>
    public static double? Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhys == 0) return null;
        return Math.Clamp((double)(status.TotalPhys - status.AvailPhys) / status.TotalPhys, 0, 1);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// <summary>MEMORYSTATUSEX</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }
}
