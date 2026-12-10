// USB 접근. 실제로는 실행 파일에 넣은 libusb 를 쓰고(LibUsb.cs), 시험에서는 가짜 기기로 바꾼다.
namespace Tf;

/// <summary>libusb 오류. Code 는 libusb 오류 번호(-7 시간 초과, -9 PIPE, -3 권한, -12 지원 안 함 등).</summary>
public class UsbException(int code, string message) : IOException(message)
{
    public int Code { get; } = code;
    public bool IsTimeout => Code == -7;
}

public interface IUsbHost
{
    /// <summary>vid:pid 로 연결된 기기들. 쓴 뒤 Dispose 한다.</summary>
    IReadOnlyList<IUsbDevice> Find(ushort vid, ushort pid);

    string Describe();
}

public interface IUsbDevice : IDisposable
{
    ushort BcdUsb { get; }
    ushort BcdDevice { get; }
    byte Bus { get; }
    byte Address { get; }
    /// <summary>"1.2" 처럼 허브 포트 번호. 모르면 "".</summary>
    string Port { get; }
    /// <summary>제품 문자열. 문자열이 없거나 읽지 못하면 null. (읽을 때 기기에 GET_DESCRIPTOR 를 보낸다)</summary>
    string? Product { get; }
    string? Serial { get; }

    int ControlOut(byte requestType, byte request, ushort value, ushort index, ReadOnlySpan<byte> data, int timeoutMs);
    byte[] ControlIn(byte requestType, byte request, ushort value, ushort index, int length, int timeoutMs);

    /// <summary>(class, subclass, protocol) 가 맞는 첫 인터페이스를(match 가 null 이면 첫 인터페이스를) 잡고
    /// 그 인터페이스의 첫 bulk OUT·IN 엔드포인트를 돌려준다.</summary>
    IUsbPipe Claim(Func<byte, byte, byte, bool>? match);
}

public interface IUsbPipe
{
    int MaxPacketIn { get; }
    /// <summary>data 를 한 번의 bulk 전송으로 모두 보낸다. 빈 data 는 길이 0 패킷이다.</summary>
    void Write(ReadOnlySpan<byte> data, int timeoutMs);
    /// <summary>한 번의 bulk 전송으로 buffer 길이까지 읽어 받은 바이트 수를 돌려준다.
    /// 시간 안에 아무것도 오지 않으면 UsbException(-7).</summary>
    int Read(Span<byte> buffer, int timeoutMs);
}

public static class Usb
{
    static IUsbHost? host;

    /// <summary>처음 쓸 때 libusb 를 불러온다. 시험은 가짜로 바꿔 둔다.</summary>
    public static IUsbHost Host
    {
        get => host ??= new LibUsbHost();
        set => host = value;
    }
}
