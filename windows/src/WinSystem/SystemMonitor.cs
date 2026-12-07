using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using TFDeck.Deck;

namespace TFDeck.WinSystem;

/// <summary>
/// 시스템 위젯에 보낼 PC 상태를 읽는다. 관리자 권한 없이 읽을 수 있는 것만 읽고, 이 PC 에 없는 것은 null 로 둔다.
/// 온도·팬·전력은 관리자 권한이나 제조사 드라이버 없이 읽을 방법이 없어 읽지 않는다. 프레임도 세지 않는다.
/// 1초에 한 번쯤 <see cref="Read"/> 를 부른다. 한 스레드에서만 부른다.
/// </summary>
public sealed class SystemMonitor : IDisposable
{
    private readonly Load load = new();
    private readonly GpuCounter? gpu = GpuCounter.Open();
    private (long Received, long Sent, long At)? lastNetwork;
    /// <summary>디스크는 가끔만 읽는다</summary>
    private (double? Value, long At)? lastDisk;

    public SystemMonitor()
    {
        // 사용률과 속도는 지난번과의 차이라 기준을 미리 잡아 둔다
        load.Cpu();
        gpu?.Read();
        NetworkRates();
    }

    public SystemReadings Read()
    {
        var (download, upload) = NetworkRates() ?? (null, null);
        return new SystemReadings
        {
            Cpu = load.Cpu(),
            Memory = Load.Memory(),
            Gpu = gpu?.Read(),
            Download = download,
            Upload = upload,
            Disk = Disk(),
            Battery = Battery(),
        };
    }

    public void Dispose() => gpu?.Dispose();

    /// <summary>
    /// 지난번 호출 뒤의 초당 바이트. 처음 부르면 기준만 잡고 null 이다.
    /// 기본 게이트웨이가 있는 인터페이스만 더한다. WSL·Hyper-V 의 가상 어댑터를 지나는 것까지 더하면 같은 바이트를 두 번 센다.
    /// </summary>
    private (double? Download, double? Upload)? NetworkRates()
    {
        long received = 0, sent = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (nic.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var statistics = nic.GetIPStatistics();
                received += statistics.BytesReceived;
                sent += statistics.BytesSent;
            }
        }
        catch (NetworkInformationException)
        {
            return null;
        }
        var now = Environment.TickCount64;
        var before = lastNetwork;
        lastNetwork = (received, sent, now);
        if (before is not { } last || now <= last.At) return null;
        var seconds = (now - last.At) / 1000.0;
        // 인터페이스가 빠지면 합이 줄 수 있다. 그때는 0 으로 본다.
        return (Math.Max(0, received - last.Received) / seconds, Math.Max(0, sent - last.Sent) / seconds);
    }

    /// <summary>Windows 가 깔린 드라이브에서 쓴 비율. 1분에 한 번만 다시 읽는다.</summary>
    private double? Disk()
    {
        var now = Environment.TickCount64;
        if (lastDisk is { } last && now - last.At < 60_000) return last.Value;
        double? value = null;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            if (drive.TotalSize > 0) value = (double)(drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        lastDisk = (value, now);
        return value;
    }

    /// <summary>배터리 잔량. 배터리가 없거나 모르면 null</summary>
    private static double? Battery()
    {
        if (!GetSystemPowerStatus(out var status)) return null;
        // 128: 배터리 없음, 255: 모름
        if (status.BatteryFlag is 128 or 255 || status.BatteryLifePercent > 100) return null;
        return status.BatteryLifePercent / 100.0;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    /// <summary>SYSTEM_POWER_STATUS</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }
}

/// <summary>
/// 작업 관리자의 GPU 사용률. 성능 카운터 <c>GPU Engine(*)\Utilization Percentage</c> 를 엔진마다 모든 프로세스에 걸쳐 더하고,
/// 가장 바쁜 엔진의 값을 쓴다. 인스턴스 이름은 <c>pid_1234_luid_0x…_0x…_phys_0_eng_0_engtype_3D</c> 다.
/// </summary>
internal sealed class GpuCounter : IDisposable
{
    private const uint FormatDouble = 0x200;
    private const uint FormatNoCap100 = 0x8000;
    private const uint MoreData = 0x800007D2;

    private readonly IntPtr query;
    private readonly IntPtr counter;

    private GpuCounter(IntPtr query, IntPtr counter)
    {
        this.query = query;
        this.counter = counter;
    }

    /// <summary>GPU 카운터가 없는 PC 면 null</summary>
    public static GpuCounter? Open()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out var query) != 0) return null;
        if (PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out var counter) != 0)
        {
            PdhCloseQuery(query);
            return null;
        }
        return new GpuCounter(query, counter);
    }

    /// <summary>지난번 호출 뒤의 사용률(0…1). 처음 부르면 기준만 잡고 null 이다.</summary>
    public double? Read()
    {
        if (PdhCollectQueryData(query) != 0) return null;
        uint size = 0;
        if (PdhGetFormattedCounterArray(counter, FormatDouble | FormatNoCap100, ref size, out _, IntPtr.Zero) != MoreData || size == 0) return null;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, FormatDouble | FormatNoCap100, ref size, out var count, buffer) != 0) return null;
            var engines = new Dictionary<string, double>();
            var itemSize = Marshal.SizeOf<CounterItem>();
            for (var i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(buffer + i * itemSize);
                if (item.Status != 0 || Marshal.PtrToStringUni(item.Name) is not { } name) continue;
                var at = name.IndexOf("luid_", StringComparison.Ordinal);
                if (at < 0) continue;
                var engine = name[at..];
                engines[engine] = engines.GetValueOrDefault(engine) + item.Value;
            }
            return engines.Count == 0 ? 0 : Math.Clamp(engines.Values.Max() / 100, 0, 1);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose() => PdhCloseQuery(query);

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W (값은 double)</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public IntPtr Name;
        public uint Status;
        public double Value;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
