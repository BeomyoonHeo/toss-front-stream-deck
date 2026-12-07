using System.Runtime.InteropServices;

namespace TFDeck.WinSystem;

/// <param name="Volume">0…1. 출력 장치가 없으면 null</param>
/// <param name="MicOn">입력 장치가 없으면 null</param>
public sealed record AudioState(double? Volume, bool Muted, bool? MicOn);

/// <summary>
/// 기본 출력 장치의 볼륨·음소거와 기본 입력 장치(마이크)의 음소거. Core Audio 를 쓴다.
/// Core Audio 객체는 MTA 에서만 만들고 부른다. STA(에이전트 스레드)에서 만들면 다른 스레드에서 부를 때 그 스레드를 거쳐야 해서다.
/// </summary>
public sealed class Audio : IDisposable
{
    /// <summary>Mac 의 볼륨 키 한 칸과 같다</summary>
    public const double StepSize = 1.0 / 16;

    // 출력은 볼륨 키가 다루는 장치, 입력은 소리 설정의 기본 입력 장치다
    private const ERole OutputRole = ERole.Multimedia;
    private const ERole InputRole = ERole.Console;

    private readonly Lock gate = new();
    private readonly IMMDeviceEnumerator devices;
    private readonly Listener listener;
    private volatile Action? changed;
    // 아래는 gate 안에서만 만진다. 지금 기본 장치의 볼륨 조절
    private IAudioEndpointVolume? output;
    private IAudioEndpointVolume? input;
    private bool disposed;

    public Audio()
    {
        listener = new Listener(this);
        devices = Mta(() => (IMMDeviceEnumerator)new MMDeviceEnumerator());
        // 장치가 바뀌었다는 소식은 devices 가 생긴 뒤에 받는다
        Mta(() =>
        {
            Bind();
            devices.RegisterEndpointNotificationCallback(listener);
        });
    }

    /// <summary>기본 장치가 바뀌거나 볼륨·음소거가 바뀌면 [changed] 를 부른다. 스레드 풀에서 부른다.</summary>
    public void Watch(Action changed) => this.changed = changed;

    public AudioState Read() => Mta(() =>
    {
        lock (gate)
        {
            double? volume = null;
            var muted = false;
            bool? micOn = null;
            try
            {
                if (output is { } o)
                {
                    o.GetMasterVolumeLevelScalar(out var level);
                    o.GetMute(out muted);
                    volume = level;
                }
                if (input is { } i) micOn = MicOn(i);
            }
            catch (COMException)
            {
                // 장치가 막 빠졌다. 기본 장치가 바뀌었다는 소식이 곧 온다
            }
            return new AudioState(volume, muted, micOn);
        }
    });

    public void ToggleMute() => Change(output: true, o =>
    {
        o.GetMute(out var muted);
        o.SetMute(!muted, Guid.Empty);
    });

    /// <summary>한 칸 올리거나(direction &gt; 0) 내린다. 볼륨 키처럼 소리를 바꾸면 음소거가 풀린다.</summary>
    public void Step(int direction) => Change(output: true, o =>
    {
        o.GetMasterVolumeLevelScalar(out var now);
        var steps = Math.Round(now / StepSize, MidpointRounding.AwayFromZero) + (direction > 0 ? 1 : -1);
        o.SetMasterVolumeLevelScalar((float)Math.Clamp(steps * StepSize, 0, 1), Guid.Empty);
        o.SetMute(false, Guid.Empty);
    });

    /// <summary>소리 크기를 level(0~1)로 맞춘다. 볼륨 키처럼 소리를 바꾸면 음소거가 풀린다.</summary>
    public void Set(double level) => Change(output: true, o =>
    {
        o.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), Guid.Empty);
        o.SetMute(false, Guid.Empty);
    });

    /// <summary>마이크를 끄고 켠다. Windows 는 모든 입력 장치에 음소거가 있어(하드웨어에 없으면 소프트웨어로 한다) 음소거만 바꾼다.</summary>
    public void ToggleMic() => Change(output: false, i => i.SetMute(MicOn(i), Guid.Empty));

    public void Dispose() => Mta(() =>
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            Unbind();
        }
        devices.UnregisterEndpointNotificationCallback(listener);
        Marshal.ReleaseComObject(devices);
    });

    /// <summary>지금 장치에 [change] 를 한다. 장치가 막 빠져 실패하면 그만둔다.</summary>
    private void Change(bool output, Action<IAudioEndpointVolume> change) => Mta(() =>
    {
        lock (gate)
        {
            if ((output ? this.output : input) is not { } device) return;
            try
            {
                change(device);
            }
            catch (COMException)
            {
                // 기본 장치가 바뀌었다는 소식이 곧 온다
            }
        }
    });

    /// <summary>지금 기본 장치에 다시 붙는다</summary>
    private void Bind()
    {
        lock (gate)
        {
            Unbind();
            if (disposed) return;
            output = Open(EDataFlow.Render, OutputRole);
            input = Open(EDataFlow.Capture, InputRole);
        }
    }

    private IAudioEndpointVolume? Open(EDataFlow flow, ERole role)
    {
        // 장치가 하나도 없으면 실패한다
        if (devices.GetDefaultAudioEndpoint(flow, role, out var device) != 0) return null;
        try
        {
            device.Activate(typeof(IAudioEndpointVolume).GUID, ClsctxAll, IntPtr.Zero, out var made);
            var volume = (IAudioEndpointVolume)made;
            volume.RegisterControlChangeNotify(listener);
            return volume;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    private void Unbind()
    {
        foreach (var volume in new[] { output, input })
        {
            if (volume is null) continue;
            try
            {
                volume.UnregisterControlChangeNotify(listener);
            }
            catch (COMException)
            {
                // 빠진 장치다
            }
            Marshal.ReleaseComObject(volume);
        }
        output = null;
        input = null;
    }

    private static bool MicOn(IAudioEndpointVolume input)
    {
        input.GetMute(out var muted);
        input.GetMasterVolumeLevelScalar(out var level);
        return !muted && level != 0;
    }

    private static void Mta(Action work) => Mta(() =>
    {
        work();
        return 0;
    });

    private static T Mta<T>(Func<T> work) =>
        Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? Task.Run(work).GetAwaiter().GetResult() : work();

    private const uint ClsctxAll = 0x17;

    /// <summary>Core Audio 가 부르는 쪽. 오디오 서비스의 스레드에서 오므로 일은 스레드 풀로 넘긴다.</summary>
    private sealed class Listener(Audio audio) : IMMNotificationClient, IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr data)
        {
            ThreadPool.QueueUserWorkItem(_ => audio.changed?.Invoke());
            return 0;
        }

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? id)
        {
            // 역할마다 한 번씩 오므로 쓰는 역할의 것만 본다. 이 안에서는 알림 등록을 바꿀 수 없어 밖에서 다시 붙는다.
            if (role == (flow == EDataFlow.Render ? OutputRole : InputRole))
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    audio.Bind();
                    audio.changed?.Invoke();
                });
            }
            return 0;
        }

        public int OnDeviceStateChanged(string id, uint state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnPropertyValueChanged(string id, PropertyKey key) => 0;
    }
}

// Core Audio (mmdeviceapi.h, endpointvolume.h). 쓰지 않는 메서드는 자리만 둔다.

internal enum EDataFlow { Render, Capture, All }

internal enum ERole { Console, Multimedia, Communications }

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid Format;
    public uint Id;
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints();
    [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
    void GetDevice();
    void RegisterEndpointNotificationCallback(IMMNotificationClient client);
    void UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate([MarshalAs(UnmanagedType.LPStruct)] Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    void GetChannelCount();
    void SetMasterVolumeLevel();
    void SetMasterVolumeLevelScalar(float level, [MarshalAs(UnmanagedType.LPStruct)] Guid context);
    void GetMasterVolumeLevel();
    void GetMasterVolumeLevelScalar(out float level);
    void SetChannelVolumeLevel();
    void SetChannelVolumeLevelScalar();
    void GetChannelVolumeLevel();
    void GetChannelVolumeLevelScalar();
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, [MarshalAs(UnmanagedType.LPStruct)] Guid context);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(IntPtr data);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, uint state);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
    [PreserveSig] int OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
}
