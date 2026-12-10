// libusb-1.0 로 USB 기기를 다룬다. libusb 는 실행 파일 안에 넣어 두었다가 처음 쓸 때 tools/libusb/ 에 풀어 불러온다.
// 예전 Python 도구(pyusb + libusb-package)와 같은 libusb 판, 같은 호출 순서를 쓴다.
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Tf;

sealed unsafe class LibUsbHost : IUsbHost
{
    static IntPtr Context;

    // 버전 조회(Describe)도 libusb 를 불러온 뒤에 해야 해서 만들 때 바로 불러온다.
    // (정적 필드 초기화는 정적 필드를 처음 읽을 때까지 미뤄질 수 있고, 정적 생성자에서 던지면 오류 문구가 감싸진다)
    public LibUsbHost()
    {
        if (Context == IntPtr.Zero)
            Context = Native.Init();
    }

    public string Describe()
    {
        var v = (Native.Version*)Native.libusb_get_version();
        return $"libusb {v->major}.{v->minor}.{v->micro}.{v->nano}";
    }

    public IReadOnlyList<IUsbDevice> Find(ushort vid, ushort pid)
    {
        var count = (long)Native.libusb_get_device_list(Context, out var list);
        if (count < 0)
            throw Native.Error((int)count);
        var found = new List<IUsbDevice>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                var dev = ((IntPtr*)list)[i];
                if (Native.libusb_get_device_descriptor(dev, out var d) != 0 || d.idVendor != vid || d.idProduct != pid)
                    continue;
                found.Add(new LibUsbDevice(Native.libusb_ref_device(dev), d));
            }
        }
        finally
        {
            Native.libusb_free_device_list(list, 1);
        }
        return found;
    }
}

sealed unsafe class LibUsbDevice(IntPtr dev, Native.DeviceDescriptor desc) : IUsbDevice
{
    IntPtr handle;
    int claimed = -1;

    public ushort BcdUsb => desc.bcdUSB;
    public ushort BcdDevice => desc.bcdDevice;
    public byte Bus => Native.libusb_get_bus_number(dev);
    public byte Address => Native.libusb_get_device_address(dev);

    public string Port
    {
        get
        {
            var ports = stackalloc byte[8];
            var n = Native.libusb_get_port_numbers(dev, ports, 8);
            return n <= 0 ? "" : string.Join('.', Enumerable.Range(0, n).Select(i => ports[i].ToString()));
        }
    }

    public string? Product => ReadString(desc.iProduct);
    public string? Serial => ReadString(desc.iSerialNumber);

    /// <summary>pyusb 와 같이 문자열 번호가 0 이면 기기에 묻지 않는다.</summary>
    string? ReadString(byte index)
    {
        if (index == 0)
            return null;
        try
        {
            Open();
        }
        catch (UsbException)
        {
            return null;
        }
        var buf = stackalloc byte[256];
        var n = Native.libusb_get_string_descriptor_ascii(handle, index, buf, 256);
        return n < 0 ? null : Encoding.ASCII.GetString(buf, n);
    }

    void Open()
    {
        if (handle != IntPtr.Zero)
            return;
        var r = Native.libusb_open(dev, out handle);
        if (r != 0)
        {
            handle = IntPtr.Zero;
            throw Native.Error(r);
        }
    }

    public int ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data, int timeoutMs)
    {
        Open();
        fixed (byte* p = data)
        {
            var r = Native.libusb_control_transfer(handle, requestType, request, value, index, p, (ushort)data.Length, (uint)timeoutMs);
            return r < 0 ? throw Native.Error(r) : r;
        }
    }

    public byte[] ControlIn(byte requestType, byte request, ushort value, ushort index, int length, int timeoutMs)
    {
        Open();
        var buf = new byte[length];
        fixed (byte* p = buf)
        {
            var r = Native.libusb_control_transfer(handle, requestType, request, value, index, p, (ushort)length, (uint)timeoutMs);
            return r < 0 ? throw Native.Error(r) : buf[..r];
        }
    }

    public IUsbPipe Claim(Func<byte, byte, byte, bool>? match)
    {
        Open();
        var cfg = ActiveConfig();
        try
        {
            var ifaces = (Native.Interface*)cfg->iface;
            for (var i = 0; i < cfg->bNumInterfaces; i++)
            {
                for (var a = 0; a < ifaces[i].num_altsetting; a++)
                {
                    var alt = &((Native.InterfaceDescriptor*)ifaces[i].altsetting)[a];
                    if (match is not null && !match(alt->bInterfaceClass, alt->bInterfaceSubClass, alt->bInterfaceProtocol))
                        continue;
                    var eps = (Native.EndpointDescriptor*)alt->endpoint;
                    int epOut = -1, epIn = -1, maxIn = 512;
                    for (var e = 0; e < alt->bNumEndpoints; e++)
                    {
                        var address = eps[e].bEndpointAddress;
                        if ((address & 0x80) == 0 && epOut < 0)
                            epOut = address;
                        else if ((address & 0x80) != 0 && epIn < 0)
                        {
                            epIn = address;
                            maxIn = eps[e].wMaxPacketSize;
                        }
                    }
                    if (epOut < 0 || epIn < 0)
                        throw new UsbException(-5, "인터페이스에 bulk 엔드포인트가 없습니다.");
                    var r = Native.libusb_claim_interface(handle, alt->bInterfaceNumber);
                    if (r != 0)
                        throw Native.Error(r);
                    claimed = alt->bInterfaceNumber;
                    return new Pipe(handle, (byte)epOut, (byte)epIn, maxIn);
                }
            }
        }
        finally
        {
            Native.libusb_free_config_descriptor((IntPtr)cfg);
        }
        throw new UsbException(-5, "맞는 USB 인터페이스를 찾지 못했습니다.");
    }

    /// <summary>pyusb get_active_configuration 과 같이, 구성이 안 돼 있으면 첫 구성으로 정한 뒤 다시 읽는다.</summary>
    Native.ConfigDescriptor* ActiveConfig()
    {
        if (Native.libusb_get_active_config_descriptor(dev, out var cfg) == 0)
            return (Native.ConfigDescriptor*)cfg;
        var r = Native.libusb_get_config_descriptor(dev, 0, out var first);
        if (r != 0)
            throw Native.Error(r);
        var value = ((Native.ConfigDescriptor*)first)->bConfigurationValue;
        Native.libusb_free_config_descriptor(first);
        r = Native.libusb_set_configuration(handle, value);
        if (r != 0)
            throw Native.Error(r);
        r = Native.libusb_get_active_config_descriptor(dev, out cfg);
        return r == 0 ? (Native.ConfigDescriptor*)cfg : throw Native.Error(r);
    }

    public void Dispose()
    {
        if (handle != IntPtr.Zero)
        {
            if (claimed >= 0)
                Native.libusb_release_interface(handle, claimed);
            Native.libusb_close(handle);
            handle = IntPtr.Zero;
        }
        claimed = -1;
        if (dev != IntPtr.Zero)
        {
            Native.libusb_unref_device(dev);
            dev = IntPtr.Zero;
        }
    }

    sealed class Pipe(IntPtr handle, byte epOut, byte epIn, int maxIn) : IUsbPipe
    {
        public int MaxPacketIn => maxIn;

        public void Write(ReadOnlySpan<byte> data, int timeoutMs)
        {
            fixed (byte* p = data)
            {
                var r = Native.libusb_bulk_transfer(handle, epOut, p, data.Length, out var sent, (uint)timeoutMs);
                if (r != 0)
                    throw Native.Error(r);
                if (sent != data.Length)
                    throw new UsbException(-1, $"{data.Length} 바이트 중 {sent} 바이트만 보냈습니다.");
            }
        }

        public int Read(Span<byte> buffer, int timeoutMs)
        {
            fixed (byte* p = buffer)
            {
                var r = Native.libusb_bulk_transfer(handle, epIn, p, buffer.Length, out var got, (uint)timeoutMs);
                if (r == 0 || (r == -7 && got > 0))
                    return got;
                throw Native.Error(r);
            }
        }
    }
}

static unsafe class Native
{
    const string Lib = "libusb-1.0";

    /// <summary>실행 파일에 넣은 libusb 를 풀어 불러오게 한다. 실행 파일 옆에 libusb 파일을 두면 그것을 쓴다
    /// (libusb 는 LGPL 이라 사용자가 바꿔 쓸 수 있어야 한다). 둘 다 없으면 시스템의 libusb 를 찾는다.</summary>
    internal static IntPtr Init()
    {
        var name = OperatingSystem.IsWindows() ? "libusb-1.0.dll" : "libusb-1.0.dylib";
        var own = Path.Combine(Paths.Home, name);
        using var s = typeof(Native).Assembly.GetManifestResourceStream(name);
        if (File.Exists(own))
            NativeLibrary.SetDllImportResolver(typeof(Native).Assembly,
                (lib, _, _) => lib == Lib ? NativeLibrary.Load(own) : IntPtr.Zero);
        else if (s is not null)
        {
            var bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            var dir = Path.Combine(Paths.Tools, "libusb", Common.Sha256(bytes)[..16]);
            var path = Path.Combine(dir, name);
            if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
            {
                Directory.CreateDirectory(dir);
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, path, overwrite: true);
            }
            NativeLibrary.SetDllImportResolver(typeof(Native).Assembly,
                (lib, _, _) => lib == Lib ? NativeLibrary.Load(path) : IntPtr.Zero);
        }
        IntPtr ctx;
        int r;
        try
        {
            r = libusb_init(out ctx);
        }
        catch (DllNotFoundException e)
        {
            throw new ToolExit($"libusb 를 불러오지 못했습니다: {e.Message}");
        }
        return r == 0 ? ctx : throw new ToolExit($"libusb 를 시작하지 못했습니다 ({r}).");
    }

    internal static UsbException Error(int code)
    {
        var name = Marshal.PtrToStringAnsi(libusb_error_name(code)) ?? code.ToString();
        var text = Marshal.PtrToStringAnsi(libusb_strerror(code)) ?? name;
        return new UsbException(code, $"{text} ({name})");
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceDescriptor
    {
        public byte bLength, bDescriptorType;
        public ushort bcdUSB;
        public byte bDeviceClass, bDeviceSubClass, bDeviceProtocol, bMaxPacketSize0;
        public ushort idVendor, idProduct, bcdDevice;
        public byte iManufacturer, iProduct, iSerialNumber, bNumConfigurations;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ConfigDescriptor
    {
        public byte bLength, bDescriptorType;
        public ushort wTotalLength;
        public byte bNumInterfaces, bConfigurationValue, iConfiguration, bmAttributes, MaxPower;
        public IntPtr iface, extra;
        public int extra_length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Interface
    {
        public IntPtr altsetting;
        public int num_altsetting;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct InterfaceDescriptor
    {
        public byte bLength, bDescriptorType, bInterfaceNumber, bAlternateSetting, bNumEndpoints;
        public byte bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, iInterface;
        public IntPtr endpoint, extra;
        public int extra_length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EndpointDescriptor
    {
        public byte bLength, bDescriptorType, bEndpointAddress, bmAttributes;
        public ushort wMaxPacketSize;
        public byte bInterval, bRefresh, bSynchAddress;
        public IntPtr extra;
        public int extra_length;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Version
    {
        public ushort major, minor, micro, nano;
        public IntPtr rc, describe;
    }

    [DllImport(Lib)] internal static extern int libusb_init(out IntPtr ctx);
    [DllImport(Lib)] internal static extern nint libusb_get_device_list(IntPtr ctx, out IntPtr list);
    [DllImport(Lib)] internal static extern void libusb_free_device_list(IntPtr list, int unrefDevices);
    [DllImport(Lib)] internal static extern IntPtr libusb_ref_device(IntPtr dev);
    [DllImport(Lib)] internal static extern void libusb_unref_device(IntPtr dev);
    [DllImport(Lib)] internal static extern int libusb_get_device_descriptor(IntPtr dev, out DeviceDescriptor desc);
    [DllImport(Lib)] internal static extern byte libusb_get_bus_number(IntPtr dev);
    [DllImport(Lib)] internal static extern byte libusb_get_device_address(IntPtr dev);
    [DllImport(Lib)] internal static extern int libusb_get_port_numbers(IntPtr dev, byte* ports, int length);
    [DllImport(Lib)] internal static extern int libusb_open(IntPtr dev, out IntPtr handle);
    [DllImport(Lib)] internal static extern void libusb_close(IntPtr handle);
    [DllImport(Lib)] internal static extern int libusb_get_string_descriptor_ascii(IntPtr handle, byte index, byte* data, int length);
    [DllImport(Lib)] internal static extern int libusb_get_active_config_descriptor(IntPtr dev, out IntPtr config);
    [DllImport(Lib)] internal static extern int libusb_get_config_descriptor(IntPtr dev, byte index, out IntPtr config);
    [DllImport(Lib)] internal static extern void libusb_free_config_descriptor(IntPtr config);
    [DllImport(Lib)] internal static extern int libusb_set_configuration(IntPtr handle, int configuration);
    [DllImport(Lib)] internal static extern int libusb_claim_interface(IntPtr handle, int number);
    [DllImport(Lib)] internal static extern int libusb_release_interface(IntPtr handle, int number);
    [DllImport(Lib)] internal static extern int libusb_control_transfer(IntPtr handle, byte requestType, byte request, ushort value,
                                                                       ushort index, byte* data, ushort length, uint timeout);
    [DllImport(Lib)] internal static extern int libusb_bulk_transfer(IntPtr handle, byte endpoint, byte* data, int length,
                                                                    out int transferred, uint timeout);
    [DllImport(Lib)] internal static extern IntPtr libusb_get_version();
    [DllImport(Lib)] internal static extern IntPtr libusb_error_name(int code);
    [DllImport(Lib)] internal static extern IntPtr libusb_strerror(int code);
}
