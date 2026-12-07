using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace TFDeck.App;

/// <summary>
/// 덱의 키를 받는 백그라운드 에이전트 (시작 프로그램). Mac 의 로그인 항목(SMAppService) 자리다.
/// HKCU\…\Run 의 "TF Deck" 값으로 로그인할 때 TFDeckAgent.exe 를 띄운다.
/// 사용자가 설정 → 앱 → 시작 프로그램에서 끄면 StartupApproved 에 꺼짐이 남는다. 그 선택은 덮지 않고 NeedsApproval 로 알린다.
/// </summary>
public sealed class BackgroundAgent : Observable
{
    public enum Status { On, Off, NeedsApproval }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "TF Deck";

    private Status state = Status.Off;
    private string? error;

    public BackgroundAgent() => Refresh();

    public Status State { get => state; private set => Set(ref state, value); }
    public string? Error { get => error; private set => Set(ref error, value); }

    /// <summary>설정 앱과 같은 폴더의 에이전트</summary>
    public static string AgentPath => Path.Combine(AppContext.BaseDirectory, "TFDeckAgent.exe");

    private static string Sid => WindowsIdentity.GetCurrent().User!.Value;

    /// <summary>에이전트가 떠 있는지. 떠 있는 에이전트는 이 이름의 뮤텍스를 쥐고 있다.</summary>
    public static bool Running
    {
        get
        {
            if (!Mutex.TryOpenExisting($"dev.tfdeck.win.agent.{Sid}", out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
    }

    /// <summary>처음 열었을 때 한 번 켠다. 사용자가 끈 뒤에는 다시 켜지 않는다.</summary>
    public void EnableOnFirstLaunch()
    {
        const string key = "backgroundEnabledOnce";
        if (AppSettings.GetBool(key)) return;
        AppSettings.SetBool(key, true);
        if (State != Status.On) Enable();
    }

    public void Enable()
    {
        Error = null;
        try
        {
            if (!File.Exists(AgentPath)) throw new FileNotFoundException("TFDeckAgent.exe 를 찾지 못했어요");
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey)) run.SetValue(ValueName, $"\"{AgentPath}\"");
            Refresh();
            StartIfStopped();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        {
            Debug.WriteLine($"에이전트를 켜지 못함: {e}");
            Error = $"켜지 못했어요: {e.Message}";
            Refresh();
        }
    }

    /// <summary>
    /// 켜 둔 에이전트가 떠 있지 않으면 띄운다. 알림 영역 아이콘에서 끝낸 뒤 설정 앱을 열면 다시 켜진다
    /// (Mac 은 설정 앱이 XPC 로 연결할 때 launchd 가 띄운다).
    /// 사용자가 시작 프로그램에서 끈 것이면 띄우지 않는다 (Mac 의 '승인 필요'와 같다).
    /// </summary>
    public void StartIfStopped()
    {
        if (State != Status.On || Running) return;
        try
        {
            Process.Start(new ProcessStartInfo(AgentPath) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Debug.WriteLine($"에이전트를 띄우지 못함: {e}");
            Error = $"켜지 못했어요: {e.Message}";
        }
    }

    public void Disable()
    {
        Error = null;
        try
        {
            using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)) run?.DeleteValue(ValueName, throwOnMissingValue: false);
            // 떠 있는 에이전트에 끝내라고 알린다
            if (EventWaitHandle.TryOpenExisting($"dev.tfdeck.win.agent.stop.{Sid}", out var stop))
            {
                using (stop) stop.Set();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Error = $"끄지 못했어요: {e.Message}";
        }
        Refresh();
    }

    /// <summary>레지스트리를 다시 읽는다. 사용자가 Windows 설정에서 바꿨을 수 있다.</summary>
    public void Refresh()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey);
        if (run?.GetValue(ValueName) is null)
        {
            State = Status.Off;
            return;
        }
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        // 첫 바이트가 홀수(보통 03)면 사용자가 시작 프로그램에서 끈 것이다
        State = approved?.GetValue(ValueName) is byte[] { Length: > 0 } flags && (flags[0] & 1) == 1 ? Status.NeedsApproval : Status.On;
    }

    /// <summary>Windows 설정 → 앱 → 시작 프로그램</summary>
    public static void OpenStartupSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
}

/// <summary>설정 앱이 기억하는 작은 값들 (Mac 의 UserDefaults). HKCU\Software\TFDeck 에 둔다.</summary>
public static class AppSettings
{
    private const string Key = @"Software\TFDeck";

    public static bool GetBool(string name) => GetString(name) == "1";
    public static void SetBool(string name, bool value) => SetString(name, value ? "1" : "0");

    public static string? GetString(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(name) as string;
    }

    public static void SetString(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(name, value);
    }
}
