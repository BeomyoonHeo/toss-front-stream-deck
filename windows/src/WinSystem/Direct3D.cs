using System.Runtime.InteropServices;

namespace TFDeck.WinSystem;

/// <summary>
/// 화면 기록(Windows.Graphics.Capture)이 넘겨준 장면을 CPU 로 읽는 데 필요한 만큼의 Direct3D 11
/// (d3d11.h, windows.graphics.capture.interop.h, windows.graphics.directx.direct3d11.interop.h)
/// </summary>
internal static class Direct3D
{
    /// <summary>D3D_DRIVER_TYPE_HARDWARE</summary>
    public const int DriverHardware = 1;
    /// <summary>D3D_DRIVER_TYPE_WARP: 그래픽 드라이버가 없을 때 쓰는 소프트웨어 장치</summary>
    public const int DriverWarp = 5;
    /// <summary>D3D11_CREATE_DEVICE_BGRA_SUPPORT. 화면 기록에 필요하다.</summary>
    public const uint BgraSupport = 0x20;
    public const uint SdkVersion = 7;
    /// <summary>DXGI_FORMAT_B8G8R8A8_UNORM</summary>
    public const uint FormatBgra = 87;
    /// <summary>D3D11_USAGE_STAGING</summary>
    public const uint UsageStaging = 3;
    /// <summary>D3D11_CPU_ACCESS_READ</summary>
    public const uint CpuRead = 0x20000;
    /// <summary>D3D11_MAP_READ</summary>
    public const uint MapRead = 1;

    public static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    public static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    public static readonly Guid IID_IGraphicsCaptureItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");

    [DllImport("d3d11.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void D3D11CreateDevice(
        IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels, uint featureLevelCount, uint sdkVersion,
        out ID3D11Device device, out int featureLevel, out ID3D11DeviceContext context);

    /// <summary>WinRT 의 IDirect3DDevice 를 IInspectable 로 돌려준다</summary>
    [DllImport("d3d11.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}

// 쓰지 않는 메서드는 vtable 자리만 둔다. 반환형이 void 인 메서드는 PreserveSig 로 적는다.

[ComImport, Guid("db6f6ddb-ac77-4e88-8253-819df9bbf140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ID3D11Device
{
    void CreateBuffer();
    void CreateTexture1D();
    void CreateTexture2D(ref TextureDescription description, IntPtr initialData, out IntPtr texture);
}

[ComImport, Guid("c0bfa96c-e089-44fb-8eaf-26f8796190da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ID3D11DeviceContext
{
    // ID3D11DeviceChild 의 4개, VSSetConstantBuffers … Draw
    void C3(); void C4(); void C5(); void C6(); void C7(); void C8(); void C9(); void C10(); void C11(); void C12(); void C13();
    void Map(IntPtr resource, uint subresource, uint mapType, uint mapFlags, out MappedSubresource mapped);
    [PreserveSig] void Unmap(IntPtr resource, uint subresource);
    // PSSetConstantBuffers … CopySubresourceRegion
    void C16(); void C17(); void C18(); void C19(); void C20(); void C21(); void C22(); void C23(); void C24(); void C25();
    void C26(); void C27(); void C28(); void C29(); void C30(); void C31(); void C32(); void C33(); void C34(); void C35();
    void C36(); void C37(); void C38(); void C39(); void C40(); void C41(); void C42(); void C43(); void C44(); void C45(); void C46();
    [PreserveSig] void CopyResource(IntPtr destination, IntPtr source);
}

/// <summary>D3D11_TEXTURE2D_DESC</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct TextureDescription
{
    public uint Width;
    public uint Height;
    public uint MipLevels;
    public uint ArraySize;
    public uint Format;
    public uint SampleCount;
    public uint SampleQuality;
    public uint Usage;
    public uint BindFlags;
    public uint CpuAccessFlags;
    public uint MiscFlags;
}

/// <summary>D3D11_MAPPED_SUBRESOURCE</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MappedSubresource
{
    public IntPtr Data;
    public uint RowPitch;
    public uint DepthPitch;
}

/// <summary>GraphicsCaptureItem 의 활성화 팩터리에 있다</summary>
[ComImport, Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGraphicsCaptureItemInterop
{
    IntPtr CreateForWindow(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid iid);
    IntPtr CreateForMonitor(IntPtr monitor, [MarshalAs(UnmanagedType.LPStruct)] Guid iid);
}

/// <summary>WinRT 의 IDirect3DSurface 뒤에 있는 DXGI 개체(텍스처)를 꺼낸다</summary>
[ComImport, Guid("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDirect3DDxgiInterfaceAccess
{
    IntPtr GetInterface([MarshalAs(UnmanagedType.LPStruct)] Guid iid);
}

/// <summary>
/// GraphicsCaptureSession.IsBorderRequired (Windows 11·Server 2022 부터). 앱이 기준으로 삼는 Windows SDK(19041)의 projection 에 없어 직접 부른다.
/// IInspectable 의 세 메서드 자리를 앞에 둔다.
/// </summary>
[ComImport, Guid("f2cdd966-22ae-5ea1-9596-3a289344c3be"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IGraphicsCaptureSession3
{
    void GetIids();
    void GetRuntimeClassName();
    void GetTrustLevel();
    [PreserveSig] int GetIsBorderRequired(out byte required);
    [PreserveSig] int SetIsBorderRequired(byte required);
}
