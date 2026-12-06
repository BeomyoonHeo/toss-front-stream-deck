using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TFDeck.App;

/// <summary>
/// 셸(탐색기)에서 앱 목록·이름·아이콘을 얻는다. 키의 앱 경로는 셸로 여는 대상
/// (<c>shell:AppsFolder\…</c>, exe·lnk 경로)이고, 같은 대상으로 셸 항목을 만들어 이름과 아이콘을 얻는다.
/// </summary>
public static class Shell
{
    /// <summary>시작 메뉴의 '모든 앱'</summary>
    public const string AppsFolder = @"shell:AppsFolder\";

    private static readonly BlockingCollection<Action> Queue = [];
    private static readonly ConcurrentDictionary<(string Target, int Size), BitmapSource?> Icons = new();
    private static readonly ConcurrentDictionary<string, string?> Names = new(StringComparer.OrdinalIgnoreCase);

    static Shell()
    {
        // 셸 개체는 STA 에서 다룬다. 화면 스레드를 막지 않게 따로 하나 둔다.
        var thread = new Thread(() =>
        {
            foreach (var work in Queue.GetConsumingEnumerable()) work();
        })
        {
            IsBackground = true,
            Name = "셸",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>셸 스레드에서 한다</summary>
    public static Task<T> RunAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        return done.Task;
    }

    /// <summary>대상의 아이콘 (size 픽셀 정사각형). 없으면 null. 얼려 두므로 어느 스레드에서나 쓸 수 있다.</summary>
    public static BitmapSource? Icon(string target, int size) =>
        Icons.GetOrAdd((target, size), k => Image(k.Target, k.Size, IconOnly));

    /// <summary>화면 스레드를 막지 않고 아이콘을 얻는다 (목록에 쓴다)</summary>
    public static Task<BitmapSource?> IconAsync(string target, int size) =>
        Icons.TryGetValue((target, size), out var cached) ? Task.FromResult(cached) : RunAsync(() => Icon(target, size));

    /// <summary>파일의 미리 보기 그림 (동영상이면 한 장면). 탐색기의 미리 보기와 같다.</summary>
    public static Task<BitmapSource?> ThumbnailAsync(string path, int size) => RunAsync(() => Image(path, size, 0));

    /// <summary>탐색기·시작 메뉴에 보이는 이름. 대상을 찾지 못하면 null.</summary>
    public static string? DisplayName(string target) => Names.GetOrAdd(target, t =>
    {
        if (!Exists(t) || Create<IShellItem>(t) is not { } item) return null;
        try
        {
            return Name(item, Sigdn.NormalDisplay);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    });

    /// <summary>시작 메뉴의 모든 앱: 보이는 이름과 여는 대상(<c>shell:AppsFolder\…</c>)</summary>
    public static List<(string Target, string Name)> StartMenuApps()
    {
        var result = new List<(string, string)>();
        if (Create<IShellItem>("shell:AppsFolder") is not { } folder) return result;
        try
        {
            var handler = EnumItemsHandler;
            var riid = typeof(IEnumShellItems).GUID;
            if (folder.BindToHandler(IntPtr.Zero, ref handler, ref riid, out var found) != 0 || found is not IEnumShellItems items) return result;
            while (items.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
            {
                var name = Name(item, Sigdn.NormalDisplay);
                var parsing = Name(item, Sigdn.ParentRelativeParsing);
                if (name is { Length: > 0 } && parsing is { Length: > 0 }) result.Add((AppsFolder + parsing, name));
                Marshal.ReleaseComObject(item);
            }
            Marshal.ReleaseComObject(items);
        }
        finally
        {
            Marshal.ReleaseComObject(folder);
        }
        return result;
    }

    /// <summary>
    /// 창이 떠 있는 앱 (Alt+Tab 에 보이는 것과 비슷하다). 실행 파일 경로와, 패키지 앱이면 AUMID 를 준다.
    /// 이 앱과 UWP 창을 감싸는 ApplicationFrameHost 는 뺀다.
    /// </summary>
    public static List<(string Path, string? Aumid)> RunningApps()
    {
        var pids = new HashSet<uint>();
        EnumWindowsProc visit = (window, _) =>
        {
            if (IsWindowVisible(window) && GetWindow(window, GwOwner) == IntPtr.Zero && GetWindowTextLength(window) > 0 &&
                !(DwmGetWindowAttribute(window, DwmCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                GetWindowThreadProcessId(window, out var pid);
                pids.Add(pid);
            }
            return true;
        };
        EnumWindows(visit, IntPtr.Zero);
        GC.KeepAlive(visit);

        var self = (uint)Environment.ProcessId;
        var result = new List<(string, string?)>();
        foreach (var pid in pids)
        {
            if (pid == self) continue;
            var process = OpenProcess(QueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) continue;
            try
            {
                var path = new StringBuilder(1024);
                var length = (uint)path.Capacity;
                if (!QueryFullProcessImageName(process, 0, path, ref length)) continue;
                var file = path.ToString();
                var name = System.IO.Path.GetFileName(file);
                if (name.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("TFDeck.exe", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("TFDeckAgent.exe", StringComparison.OrdinalIgnoreCase)) continue;
                var aumid = new StringBuilder(256);
                var aumidLength = (uint)aumid.Capacity;
                result.Add((file, GetApplicationUserModelId(process, ref aumidLength, aumid) == 0 ? aumid.ToString() : null));
            }
            finally
            {
                CloseHandle(process);
            }
        }
        return result;
    }

    /// <summary>지금 앞에 있는 창이 이 앱의 것인지 (다른 앱으로 넘어갔으면 false)</summary>
    public static bool ForegroundIsOurs()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>실행 파일의 사람이 읽을 이름 (파일 설명 → 제품 이름 → 파일 이름)</summary>
    public static string ProgramName(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileDescription?.Trim() is { Length: > 0 } description) return description;
            if (info.ProductName?.Trim() is { Length: > 0 } product) return product;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }

    private static bool Exists(string target) =>
        target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || File.Exists(target) || Directory.Exists(target);

    private static T? Create<T>(string target) where T : class
    {
        var riid = typeof(T).GUID;
        return SHCreateItemFromParsingName(target, IntPtr.Zero, ref riid, out var item) == 0 ? item as T : null;
    }

    private static string? Name(IShellItem item, Sigdn form)
    {
        if (item.GetDisplayName(form, out var text) != 0 || text == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static BitmapSource? Image(string target, int size, int flags)
    {
        if (!Exists(target) || Create<IShellItemImageFactory>(target) is not { } factory) return null;
        try
        {
            if (factory.GetImage(new NativeSize { Width = size, Height = size }, flags, out var bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            try
            {
                return ToBitmapSource(bitmap);
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// 셸이 준 32비트 DIB 를 알파를 살려 옮긴다. Imaging.CreateBitmapSourceFromHBitmap 은 알파를 버려 배경이 검게 된다.
    /// DIB 는 아래에서 위로 쌓였을 수 있어 그러면 뒤집는다.
    /// </summary>
    private static BitmapSource? ToBitmapSource(IntPtr bitmap)
    {
        BitmapSource source;
        if (GetObject(bitmap, Marshal.SizeOf<DibSection>(), out var dib) != 0 && dib.Bitmap.Bits != IntPtr.Zero && dib.Bitmap.BitsPixel == 32)
        {
            var (width, height, stride) = (dib.Bitmap.Width, dib.Bitmap.Height, dib.Bitmap.WidthBytes);
            var pixels = new byte[stride * height];
            Marshal.Copy(dib.Bitmap.Bits, pixels, 0, pixels.Length);
            if (dib.Header.Height > 0)
            {
                var row = new byte[stride];
                for (var y = 0; y < height / 2; y++)
                {
                    Buffer.BlockCopy(pixels, y * stride, row, 0, stride);
                    Buffer.BlockCopy(pixels, (height - 1 - y) * stride, pixels, y * stride, stride);
                    Buffer.BlockCopy(row, 0, pixels, (height - 1 - y) * stride, stride);
                }
            }
            // 알파가 모두 0 이면 알파가 없는 그림이다
            var hasAlpha = false;
            for (var i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
            source = BitmapSource.Create(width, height, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, stride);
        }
        else
        {
            source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        source.Freeze();
        return source;
    }

    // MARK: - Win32

    private const int IconOnly = 0x4; // SIIGBF_ICONONLY
    private const uint GwOwner = 4;
    private const int DwmCloaked = 14;
    private const uint QueryLimitedInformation = 0x1000;
    private static readonly Guid EnumItemsHandler = new("94f60519-2850-4924-aa5a-d15e84868039"); // BHID_EnumItems

    private enum Sigdn : uint
    {
        NormalDisplay = 0,
        ParentRelativeParsing = 0x80018001,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DibSection
    {
        public NativeBitmap Bitmap;
        public BitmapInfoHeader Header;
        public uint Bitfield0;
        public uint Bitfield1;
        public uint Bitfield2;
        public IntPtr Section;
        public uint Offset;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? result);
        [PreserveSig] int GetParent([MarshalAs(UnmanagedType.Interface)] out IShellItem? parent);
        [PreserveSig] int GetDisplayName(Sigdn form, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare([MarshalAs(UnmanagedType.Interface)] IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item, out uint fetched);
        [PreserveSig] int Skip(uint count);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone([MarshalAs(UnmanagedType.Interface)] out IEnumShellItems? copy);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object? item);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(IntPtr handle, int size, out DibSection result);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc visit, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static extern int GetWindowTextLength(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder aumid);
}
