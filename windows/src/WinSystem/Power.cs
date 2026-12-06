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
}
