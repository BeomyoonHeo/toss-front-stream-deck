using System.ComponentModel;
using System.Diagnostics;
using TFDeck.Deck;

namespace TFDeck.WinSystem;

/// <summary>키 동작을 이 PC 에서 실행한다.</summary>
public sealed class Computer
{
    public Audio Audio { get; } = new();
    public NowPlaying NowPlaying { get; } = new();

    /// <summary>앱 이름. 찾지 못하면 null</summary>
    public string? AppName(string appId) => Apps.DisplayName(appId);

    public void Perform(KeyAction action)
    {
        switch (action.Kind)
        {
            case ActionKind.App when action.Path is { } path:
                // 셸이 여는 대로 연다. shell:AppsFolder\… 는 시작 메뉴에서 누른 것과 같다
                try
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                }
                catch (Win32Exception)
                {
                    // 지워진 앱이다
                }
                break;
            case ActionKind.Volume: Audio.ToggleMute(); break;
            case ActionKind.VolumeUp: Audio.Step(1); break;
            case ActionKind.VolumeDown: Audio.Step(-1); break;
            case ActionKind.Mic: Audio.ToggleMic(); break;
            // 음악 위젯은 버튼마다 예약된 id 로 누르므로 위젯 id 로는 오지 않는다
            default: break;
        }
    }

    public Task Perform(MediaCommand command) => NowPlaying.Perform(command);
}
