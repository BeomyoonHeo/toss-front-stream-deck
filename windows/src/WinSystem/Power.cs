using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace TFDeck.WinSystem;

public static class Power
{
    /// <summary>절전에서 깨어나면 부른다. SystemEvents 의 스레드에서 부른다.</summary>
    public static void OnResume(Action resumed) =>
        // STA 에서 처음 구독하면 SystemEvents 가 그 스레드의 메시지 루프에 기댄다.
        // 스레드 풀(MTA)에서 구독해 알림 창과 메시지 루프를 SystemEvents 가 따로 만들게 한다.
        Task.Run(() => SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Resume) resumed();
        }).Wait();

    /// <summary>알림을 받는 창. 버려지지 않게 쥐고 있는다.</summary>
    private static HwndSource? screenWindow;

    /// <summary>
    /// PC 화면이 꺼지거나 켜질 때, 절전에 들어가거나 로그아웃·종료하기 직전에 부른다. 화면이 켜졌으면 true 다.
    /// 부른 스레드의 메시지 루프에서 부르므로 Dispatcher 스레드에서 부른다. 등록하면 Windows 가 지금 화면 상태를 한 번 보낸다.
    /// </summary>
    public static void WatchScreen(Action<bool> changed)
    {
        // 보이지 않는 창. 절전과 종료 알림은 최상위 창에만 오므로 메시지 전용 창으로 만들지 않는다.
        var window = new HwndSource(new HwndSourceParameters("TF Deck power") { WindowStyle = 0, Width = 0, Height = 0 });
        window.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WmPowerBroadcast && wParam == PbtPowerSettingChange)
            {
                var setting = Marshal.PtrToStructure<PowerBroadcastSetting>(lParam);
                // 0 꺼짐, 1 켜짐, 2 어두워짐
                if (setting.PowerSetting == SessionDisplayStatus) changed(setting.Data != 0);
            }
            else if (msg == WmPowerBroadcast && wParam == PbtApmSuspend)
            {
                changed(false);
            }
            else if (msg == WmEndSession && wParam != IntPtr.Zero)
            {
                changed(false);
            }
            return IntPtr.Zero;
        });
        var display = SessionDisplayStatus;
        RegisterPowerSettingNotification(window.Handle, ref display, DeviceNotifyWindowHandle);
        screenWindow = window;
    }

    private const int WmPowerBroadcast = 0x218, WmEndSession = 0x16, DeviceNotifyWindowHandle = 0;
    private static readonly IntPtr PbtApmSuspend = 0x4, PbtPowerSettingChange = 0x8013;
    /// <summary>GUID_SESSION_DISPLAY_STATUS: 이 세션의 화면이 켜졌는지</summary>
    private static readonly Guid SessionDisplayStatus = new("2b84c20e-ad23-4ddf-93db-05ffbd7efca5");

    /// <summary>POWERBROADCAST_SETTING. 화면 상태는 DWORD 하나다.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerBroadcastSetting
    {
        public Guid PowerSetting;
        public int DataLength;
        public int Data;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, int flags);
}
