using System.Runtime.InteropServices;

namespace TFDeck.WinSystem;

/// <summary>Media Foundation 의 소스 리더(풀기)와 싱크 라이터(압축·MP4 쓰기)에 필요한 만큼 (mfapi.h, mfreadwrite.h)</summary>
internal static class MediaFoundation
{
    /// <summary>MF_VERSION</summary>
    public const uint MfVersion = 0x0002_0070;

    public const uint FirstVideoStream = 0xFFFF_FFFC;
    public const uint AllStreams = 0xFFFF_FFFE;

    // ReadSample 이 알리는 것 (MF_SOURCE_READER_FLAG)
    public const uint ReaderError = 0x1;
    public const uint ReaderEndOfStream = 0x2;
    public const uint ReaderTypeChanged = 0x20;

    /// <summary>MFVideoInterlace_Progressive</summary>
    public const uint Progressive = 2;
    /// <summary>eAVEncH264VProfile_Main</summary>
    public const uint H264ProfileMain = 77;
    /// <summary>MFVideoTransferMatrix_BT709</summary>
    public const uint MatrixBt709 = 1;
    /// <summary>MFVideoPrimaries_BT709</summary>
    public const uint PrimariesBt709 = 2;
    /// <summary>MFVideoTransFunc_709</summary>
    public const uint Transfer709 = 5;
    /// <summary>MFNominalRange_16_235</summary>
    public const uint RangeLimited = 2;

    public static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid MF_MT_VIDEO_ROTATION = new("c380465d-2271-428c-9b83-ecea3b4a85c1");
    public static readonly Guid MF_MT_MINIMUM_DISPLAY_APERTURE = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    public static readonly Guid MF_MT_YUV_MATRIX = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    public static readonly Guid MF_MT_VIDEO_PRIMARIES = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    public static readonly Guid MF_MT_TRANSFER_FUNCTION = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    public static readonly Guid MF_MT_VIDEO_NOMINAL_RANGE = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    public static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    public static readonly Guid MF_SINK_WRITER_DISABLE_THROTTLING = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
    public static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00aa00389b71");
    public static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");
    public static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    public static readonly Guid MFVideoFormat_NV12 = new("3231564e-0000-0010-8000-00aa00389b71");

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFStartup(uint version, uint flags = 0);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateAttributes(out IMFAttributes attributes, uint initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateMediaType(out IMFMediaType type);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateSample(out IMFSample sample);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateMemoryBuffer(uint maxLength, out IMFMediaBuffer buffer);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateSourceReaderFromURL(string url, IMFAttributes? attributes, out IMFSourceReader reader);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IMFAttributes? attributes, out IMFSinkWriter writer);

    /// <summary>MF 의 64비트 값 하나에 두 값(너비·높이, 분자·분모)을 담는다</summary>
    public static ulong Pack(uint high, uint low) => (ulong)high << 32 | low;
}

// 쓰지 않는 메서드는 vtable 자리만 둔다.

[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFAttributes
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
    [PreserveSig] int GetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, out ulong value);
    void GetDouble();
    void GetGUID();
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    /// <remarks>COM 인터페이스의 배열은 따로 적지 않으면 SAFEARRAY 로 넘어가므로 LPArray 로 적는다</remarks>
    [PreserveSig] int GetBlob([MarshalAs(UnmanagedType.LPStruct)] Guid key, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] buffer, int size, out int written);
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
    void SetUINT64([MarshalAs(UnmanagedType.LPStruct)] Guid key, ulong value);
    void SetDouble();
    void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPStruct)] Guid value);
}

/// <summary>넘겨주기만 한다. 값은 IMFAttributes 로 바꿔 읽고 쓴다.</summary>
[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType;

[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReader
{
    void GetStreamSelection();
    void SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
    void GetNativeMediaType(uint stream, uint index, out IMFMediaType type);
    void GetCurrentMediaType(uint stream, out IMFMediaType type);
    void SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType type);
    void SetCurrentPosition();
    void ReadSample(uint stream, uint control, out uint actualStream, out uint flags, out long timestamp, out IMFSample? sample);
}

[ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSinkWriter
{
    void AddStream(IMFMediaType type, out uint stream);
    void SetInputMediaType(uint stream, IMFMediaType type, IMFAttributes? parameters);
    void BeginWriting();
    void WriteSample(uint stream, IMFSample sample);
    void SendStreamTick();
    void PlaceMarker();
    void NotifyEndOfSegment();
    void Flush();
    /// <summary>IMFSinkWriter::Finalize. C# 의 소멸자 이름과 겹쳐 이름만 바꾼다.</summary>
    void Finish();
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    // IMFAttributes 의 30개
    void A0(); void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9();
    void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19();
    void A20(); void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29();
    void GetSampleFlags();
    void SetSampleFlags();
    void GetSampleTime();
    void SetSampleTime(long time);
    [PreserveSig] int GetSampleDuration(out long duration);
    void SetSampleDuration(long duration);
    void GetBufferCount();
    void GetBufferByIndex();
    void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    void AddBuffer(IMFMediaBuffer buffer);
}

[ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    void Lock(out IntPtr data, out uint maxLength, out uint currentLength);
    void Unlock();
    void GetCurrentLength();
    void SetCurrentLength(uint length);
}

[ComImport, Guid("7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMF2DBuffer
{
    void Lock2D(out IntPtr scanline0, out int pitch);
    void Unlock2D();
}
