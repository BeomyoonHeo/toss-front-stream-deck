using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TFDeck.Setup;

/// <summary>
/// 설치와 제거. 이 사용자의 폴더와 HKCU 에만 쓴다 (windows/scripts/install.ps1 과 같은 자리).
/// 키 배치와 페어링(%LOCALAPPDATA%\TFDeck)은 건드리지 않는다.
/// </summary>
internal static class Installer
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TFDeck");
    public static string App => Path.Combine(Dir, "TFDeck.exe");
    private static string Agent => Path.Combine(Dir, "TFDeckAgent.exe");
    private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "TF Deck.lnk");

    // 설정 앱(BackgroundAgent.cs)과 백그라운드 프로그램(Alerts.cs, Control/Pipe.cs)이 쓰는 이름
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string RunValue = "TF Deck";
    private const string AlertsKey = @"Software\Classes\AppUserModelId\dev.tfdeck.win";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TFDeck";
    private const string SettingsKey = @"Software\TFDeck";
    private static string StopEvent => "dev.tfdeck.win.agent.stop." + WindowsIdentity.GetCurrent().User!.Value;

    public static bool Installed => File.Exists(App);

    /// <summary>
    /// 새로 넣거나 바꾼다. 떠 있던 것은 끄고 바꾼 뒤, 백그라운드 프로그램이 떠 있었으면 다시 띄운다.
    /// 처음 설치면 백그라운드 프로그램은 설정 앱을 처음 열 때 켜진다.
    /// </summary>
    public static void Install(Payload payload)
    {
        var wasRunning = Stop();
        var staging = Dir + ".new";
        Delete(staging);
        var size = payload.ExtractTo(staging);
        payload.WriteProgram(Path.Combine(staging, "Uninstall.exe"));
        Delete(Dir);
        Directory.Move(staging, Dir);

        CreateShortcut();
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", "TF Deck");
            // 설치 파일과 안에 든 프로그램은 같은 windows/VERSION 으로 빌드한다
            key.SetValue("DisplayVersion", typeof(Installer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "");
            key.SetValue("DisplayIcon", App);
            key.SetValue("InstallLocation", Dir);
            key.SetValue("UninstallString", $"\"{Path.Combine(Dir, "Uninstall.exe")}\"");
            key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        // 시작 프로그램에 등록돼 있으면 새 위치를 가리키게 한다
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            if (run?.GetValue(RunValue) is not null) run.SetValue(RunValue, $"\"{Agent}\"");
        }
        if (wasRunning) Start(Agent);
    }

    /// <summary>프로그램과 등록한 것을 지운다. 이 프로그램이 설치 폴더 안에 있으면 끝난 뒤 폴더를 지우게 맡긴다.</summary>
    public static void Uninstall()
    {
        Stop();
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)) run?.DeleteValue(RunValue, throwOnMissingValue: false);
        using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true)) approved?.DeleteValue(RunValue, throwOnMissingValue: false);
        Registry.CurrentUser.DeleteSubKeyTree(AlertsKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        // 설정 앱의 기억(처음 안내를 봤는지, 백그라운드 프로그램을 처음 켰는지 등). 지워야 다시 설치했을 때 처음처럼 켠다.
        Registry.CurrentUser.DeleteSubKeyTree(SettingsKey, throwOnMissingSubKey: false);
        File.Delete(Shortcut);
        if (!Directory.Exists(Dir)) return;

        var self = Path.GetFullPath(Application.ExecutablePath);
        foreach (var directory in Directory.GetDirectories(Dir)) Delete(directory);
        foreach (var file in Directory.GetFiles(Dir).Where(f => !string.Equals(Path.GetFullPath(f), self, StringComparison.OrdinalIgnoreCase)))
            Retry(() => File.Delete(file));
        // 돌고 있는 Uninstall.exe 는 스스로 지울 수 없다. 이 프로그램이 끝나고 몇 초 뒤 cmd 가 폴더째 지운다.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c ping -n 3 127.0.0.1 > nul & rmdir /s /q \"{Dir}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        });
    }

    public static void Start(string program) =>
        Process.Start(new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Dir })?.Dispose();

    /// <summary>이 세션에 떠 있는 설정 앱과 백그라운드 프로그램을 끈다. 백그라운드 프로그램이 떠 있었는지 돌려준다.</summary>
    private static bool Stop()
    {
        var session = Process.GetCurrentProcess().SessionId;
        Process[] Running(string name) => Process.GetProcessesByName(name).Where(p => p.SessionId == session).ToArray();
        var agents = Running("TFDeckAgent");
        // 백그라운드 프로그램은 이 신호를 받으면 스스로 끝난다 (지키는 프로세스도 다시 띄우지 않는다)
        if (EventWaitHandle.TryOpenExisting(StopEvent, out var stop))
        {
            using (stop) stop.Set();
        }
        foreach (var app in Running("TFDeck")) End(app, wait: 0);
        foreach (var agent in agents) End(agent, wait: 5000);
        return agents.Length > 0;
    }

    private static void End(Process process, int wait)
    {
        using (process)
        {
            try
            {
                if (process.WaitForExit(wait)) return;
                process.Kill();
                process.WaitForExit(5000);
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception)
            {
                // 그새 끝났다
            }
        }
    }

    private static void CreateShortcut()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Shortcut)!);
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        try
        {
            dynamic link = ((dynamic)shell).CreateShortcut(Shortcut);
            link.TargetPath = App;
            link.WorkingDirectory = Dir;
            link.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    /// <summary>방금 끈 프로그램이 파일을 잠깐 쥐고 있을 수 있어 몇 번 다시 해 본다.</summary>
    private static void Delete(string directory) => Retry(() =>
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    });

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 10)
            {
                Thread.Sleep(500);
            }
        }
    }
}
