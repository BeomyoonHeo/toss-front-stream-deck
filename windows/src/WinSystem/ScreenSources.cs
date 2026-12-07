using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TFDeck.WinSystem;

/// <summary>덱에 띄울 수 있는 화면 전체와 창 (규격의 "화면 미러링")</summary>
public static class ScreenSources
{
    /// <param name="Id"><c>display:&lt;번호&gt;</c>(\\.\DISPLAY 뒤의 번호) 또는 <c>window:&lt;창 핸들&gt;</c></param>
    /// <param name="App">창을 띄운 앱의 이름 (창만)</param>
    /// <param name="AppPath">그 앱의 실행 파일 (창만). 아이콘은 부른 쪽이 Icons.Png(IconSource.App(경로)) 로 만든다.</param>
    /// <param name="Width">크기(px). 덱은 비율만 쓴다.</param>
    /// <param name="Thumb">미리보기 JPEG (화면 전체만)</param>
    public sealed record Source(string Id, bool Display, string Name, string? App, string? AppPath, int Width, int Height, byte[]? Thumb);

    /// <summary>우리 앱(설정 앱, 에이전트)의 창은 고를 것에서 뺀다</summary>
    private static readonly string[] Own = ["TFDeck", "TFDeckAgent"];

    /// <summary>화면 전체를 먼저(주 화면부터), 그다음 앞에 있는 창부터 20개까지</summary>
    public static IReadOnlyList<Source> List()
    {
        // 화면마다 배율이 달라도 실제 화소로 재고 찍는다
        var before = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        try
        {
            var sources = new List<Source>();
            var names = MonitorNames();
            var displays = Monitors();
            for (var i = 0; i < displays.Count; i++)
            {
                var (_, number, device, area, _) = displays[i];
                sources.Add(new Source(
                    $"display:{number}", true, names.GetValueOrDefault(device) ?? $"디스플레이 {i + 1}", null, null,
                    area.Width, area.Height, Thumbnail(area)));
            }
            foreach (var (window, title, path, area) in Windows().Take(20))
            {
                sources.Add(new Source(
                    $"window:{window}", false, title, path is null ? null : Apps.DisplayName(path) ?? Path.GetFileNameWithoutExtension(path), path,
                    area.Width, area.Height, null));
            }
            return sources;
        }
        finally
        {
            if (before != IntPtr.Zero) SetThreadDpiAwarenessContext(before);
        }
    }

    /// <summary>[number] 번 화면(\\.\DISPLAY 뒤의 번호). 없으면 null</summary>
    internal static IntPtr? Monitor(int number) =>
        Monitors().FirstOrDefault(m => m.Number == number) is { Handle: not 0 } found ? found.Handle : null;

    /// <summary>켜져 있는 화면. 주 화면이 먼저다.</summary>
    private static List<(IntPtr Handle, int Number, string Device, Area Area, bool Primary)> Monitors()
    {
        var monitors = new List<(IntPtr, int, string, Area, bool)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info) && int.TryParse(info.Device.AsSpan(@"\\.\DISPLAY".Length), out var number))
            {
                monitors.Add((handle, number, info.Device, info.Monitor, (info.Flags & PrimaryMonitor) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return monitors.OrderByDescending(m => m.Item5).ThenBy(m => m.Item2).ToList();
    }

    /// <summary>
    /// Alt+Tab 에 나오는 것과 비슷한 창: 보이고, 제목이 있고, 최소화·숨김(cloak)되지 않았고, 도구 창이 아니고, 120×80 이상이다.
    /// 최소화한 창은 기록할 수 없어 뺀다. EnumWindows 는 앞에 있는 창부터 준다.
    /// </summary>
    private static IEnumerable<(IntPtr Window, string Title, string? Path, Area Area)> Windows()
    {
        var windows = new List<IntPtr>();
        EnumWindows((window, _) =>
        {
            windows.Add(window);
            return true;
        }, IntPtr.Zero);
        var desktop = GetShellWindow();
        foreach (var window in windows)
        {
            if (window == desktop || !IsWindowVisible(window) || IsIconic(window)) continue;
            var style = (long)GetWindowLongPtr(window, ExtendedStyle);
            var appWindow = (style & AppWindow) != 0;
            if (!appWindow && ((style & ToolWindow) != 0 || GetWindow(window, Owner) != IntPtr.Zero)) continue;
            if (DwmGetWindowAttribute(window, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (DwmGetWindowAttribute(window, FrameBounds, out Area area, Marshal.SizeOf<Area>()) != 0) continue;
            if (area.Width < 120 || area.Height < 80) continue;
            var title = Title(window);
            if (title.Length == 0) continue;
            var path = ProcessPath(window);
            if (path is not null && Own.Contains(Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
            yield return (window, title, path, area);
        }
    }

    private static string Title(IntPtr window)
    {
        var length = GetWindowTextLength(window);
        if (length == 0) return "";
        var text = new StringBuilder(length + 1);
        GetWindowText(window, text, text.Capacity);
        return text.ToString().Trim();
    }

    /// <summary>창을 띄운 프로세스의 실행 파일. UWP 앱의 창은 그 틀(ApplicationFrameHost) 안에 든 앱의 것이다.</summary>
    private static string? ProcessPath(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var process);
        var path = ImagePath(process);
        if (path is null || !Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return path;
        uint inner = 0;
        EnumChildWindows(window, (child, _) =>
        {
            var name = new StringBuilder(64);
            GetClassName(child, name, name.Capacity);
            if (name.ToString() != "Windows.UI.Core.CoreWindow") return true;
            GetWindowThreadProcessId(child, out inner);
            return false;
        }, IntPtr.Zero);
        return inner != 0 && inner != process ? ImagePath(inner) ?? path : path;
    }

    /// <summary>관리자 권한으로 도는 프로세스도 경로는 읽을 수 있다</summary>
    private static string? ImagePath(uint process)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, process);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>모니터 이름(예: "DELL U2720Q"). 노트북 내장 화면처럼 이름이 없으면 빠진다. 키는 \\.\DISPLAY1 같은 GDI 이름이다.</summary>
    private static Dictionary<string, string> MonitorNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (GetDisplayConfigBufferSizes(OnlyActivePaths, out var pathCount, out var modeCount) != 0) return names;
        var paths = new PathInfo[pathCount];
        var modes = new ModeInfo[modeCount];
        if (QueryDisplayConfig(OnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0) return names;
        foreach (var path in paths.Take((int)pathCount))
        {
            var source = new SourceName { Header = new DeviceInfoHeader { Type = GetSourceName, Size = Marshal.SizeOf<SourceName>(), Adapter = path.SourceAdapter, Id = path.SourceId } };
            var target = new TargetName { Header = new DeviceInfoHeader { Type = GetTargetName, Size = Marshal.SizeOf<TargetName>(), Adapter = path.TargetAdapter, Id = path.TargetId } };
            if (DisplayConfigGetDeviceInfo(ref source) != 0 || DisplayConfigGetDeviceInfo(ref target) != 0) continue;
            // 화면 복제로 한 화면에 모니터가 둘이면 앞의 이름을 쓴다
            if (target.FriendlyName.Length > 0) names.TryAdd(source.GdiName, target.FriendlyName);
        }
        return names;
    }

    /// <summary>긴 변 320 px 의 JPEG. 규격의 한도(64 KiB)를 넘거나 찍지 못하면 null</summary>
    private static byte[]? Thumbnail(Area area)
    {
        var scale = 320.0 / Math.Max(Math.Max(area.Width, area.Height), 1);
        var (width, height) = (Math.Max(2, (int)(area.Width * scale)), Math.Max(2, (int)(area.Height * scale)));
        var pixels = new byte[width * height * 4];
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (bitmap == IntPtr.Zero) return null;
            var old = SelectObject(memory, bitmap);
            // HALFTONE 은 여러 화소를 섞어 줄인다
            SetStretchBltMode(memory, Halftone);
            SetBrushOrgEx(memory, 0, 0, IntPtr.Zero);
            var copied = StretchBlt(memory, 0, 0, width, height, screen, area.Left, area.Top, area.Width, area.Height, SourceCopy);
            SelectObject(memory, old);
            if (!copied) return null;
            GdiFlush();
            Marshal.Copy(bits, pixels, 0, pixels.Length);
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
        var jpeg = Sta.Run(() =>
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = 60 };
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        });
        return jpeg.Length <= 64 * 1024 ? jpeg : null;
    }

    // MARK: - Win32

    private static readonly IntPtr PerMonitorAwareV2 = new(-4);
    private const int ExtendedStyle = -20; // GWL_EXSTYLE
    private const long ToolWindow = 0x80; // WS_EX_TOOLWINDOW
    private const long AppWindow = 0x40000; // WS_EX_APPWINDOW
    private const uint Owner = 4; // GW_OWNER
    private const int FrameBounds = 9; // DWMWA_EXTENDED_FRAME_BOUNDS
    private const int Cloaked = 14; // DWMWA_CLOAKED
    private const uint PrimaryMonitor = 1; // MONITORINFOF_PRIMARY
    private const uint QueryLimitedInformation = 0x1000; // PROCESS_QUERY_LIMITED_INFORMATION
    private const uint OnlyActivePaths = 2; // QDC_ONLY_ACTIVE_PATHS
    private const uint GetSourceName = 1; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
    private const uint GetTargetName = 2; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
    private const int Halftone = 4;
    private const uint SourceCopy = 0x00CC0020; // SRCCOPY

    /// <summary>RECT</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Area
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    /// <summary>MONITORINFOEXW</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Area Monitor;
        public Area Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    /// <summary>LUID</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint Low;
        public int High;
    }

    /// <summary>DISPLAYCONFIG_PATH_INFO. 쓰지 않는 값은 자리만 둔다.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public Luid SourceAdapter;
        public uint SourceId;
        private readonly uint sourceMode, sourceStatus;
        public Luid TargetAdapter;
        public uint TargetId;
        private readonly uint targetMode, technology, rotation, scaling, refreshNumerator, refreshDenominator, scanLine, available, targetStatus;
        private readonly uint flags;
    }

    /// <summary>DISPLAYCONFIG_MODE_INFO. 읽지 않고 자리만 맞춘다.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo
    {
        private readonly uint type;
    }

    /// <summary>DISPLAYCONFIG_DEVICE_INFO_HEADER</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public uint Type;
        public int Size;
        public Luid Adapter;
        public uint Id;
    }

    /// <summary>DISPLAYCONFIG_SOURCE_DEVICE_NAME</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }

    /// <summary>DISPLAYCONFIG_TARGET_DEVICE_NAME</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public DeviceInfoHeader Header;
        private readonly uint flags, technology;
        private readonly ushort manufacturer, product;
        private readonly uint connector;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    /// <summary>BITMAPINFOHEADER. 32비트 BI_RGB 는 색 표가 없어 BITMAPINFO 대신 넘긴다.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        private readonly uint compression, imageSize;
        private readonly int xPerMeter, yPerMeter;
        private readonly uint used, important;
    }

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr area, IntPtr data);
    private delegate bool WindowProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowProc callback, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, WindowProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextLengthW")]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Area value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceName request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetName request);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr dc, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr previous);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();
}
