using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using TFDeck.Control;
using TFDeck.Transport;
using DeckStore = TFDeck.Store.Store;

namespace TFDeck.Agent;

// 실행 방식
//   TFDeckAgent.exe              지키는 쪽. 로그인할 때 시작 프로그램(Run)으로 뜬다. 일하는 쪽을 띄우고, 죽으면 다시 띄운다
//                                (Mac 의 launchd KeepAlive 와 같은 일). 설정 앱이나 알림 영역 아이콘이 끄라고 하면 둘 다 끝낸다.
//   TFDeckAgent.exe --work       일하는 쪽. 덱과 연결을 맡고, 알림 영역 아이콘을 띄운다.
// 개발용 환경 변수
//   TFDECK_DECK=127.0.0.1:47801  mDNS 대신 이 주소의 덱에 접속한다 (에뮬레이터)
//   TFDECK_STORE=C:\…            저장 위치를 바꾼다
// 개발용 인자 (일하는 쪽에 그대로 넘긴다)
//   --idle <파일|off>             대기 화면을 사진·GIF·동영상으로 바꾸거나 끈다
//   --idle-after <초>             대기 화면까지 기다리는 시간 (10 이상)
//   --update-deck                 연결되면 설치 폴더의 덱 앱을 덱에 보낸다 (설정 앱의 덱 앱 업데이트와 같음)
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var store = Environment.GetEnvironmentVariable("TFDECK_STORE") is { Length: > 0 } dir ? new DeckStore(dir) : new DeckStore();
        Log.Start(store.Directory);
        return args.Contains("--work") ? Work(args, store) : Guard(args);
    }

    /// <summary>일하는 쪽을 띄우고 지킨다. 이미 떠 있으면 바로 끝낸다.</summary>
    private static int Guard(string[] args)
    {
        using var running = new Mutex(true, ControlPipe.MutexName, out var first);
        if (!first)
        {
            Log.Write("이미 떠 있어 끝냄");
            return 0;
        }
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, ControlPipe.StopEventName);
        // 지난번에 끄라고 한 신호가 남아 있을 수 있다
        stop.Reset();
        var self = Environment.ProcessPath!;
        var started = new List<long>();
        while (true)
        {
            var start = new ProcessStartInfo(self) { ArgumentList = { "--work" }, UseShellExecute = false };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var worker = Process.Start(start)!;
            started.Add(Environment.TickCount64);
            var exited = new ManualResetEvent(false);
            worker.EnableRaisingEvents = true;
            worker.Exited += (_, _) => exited.Set();
            if (worker.HasExited) exited.Set();
            if (WaitHandle.WaitAny([stop, exited]) == 0)
            {
                // 일하는 쪽도 같은 신호를 보고 끝난다. 끝나지 않으면 끝낸다.
                if (!worker.WaitForExit(3000)) worker.Kill();
                Log.Write("끄라는 신호를 받아 끝냄");
                return 0;
            }
            Log.Write($"일하는 쪽이 끝남 (코드 {worker.ExitCode}). 다시 띄움");
            // 10초 안에 잇달아 죽으면 늦게 띄운다 (launchd 처럼)
            started.RemoveAll(t => Environment.TickCount64 - t > 10_000);
            if (started.Count > 1 && stop.WaitOne(TimeSpan.FromSeconds(10)))
            {
                Log.Write("끄라는 신호를 받아 끝냄");
                return 0;
            }
        }
    }

    private static int Work(string[] args, DeckStore store)
    {
        var fixedDeck = Environment.GetEnvironmentVariable("TFDECK_DECK") is { } text && text.Split(':') is [var h, var p] && int.TryParse(p, out var port)
            ? new DeckEndpoint(h, port, Discovered: false)
            : null;
        // 지키는 쪽이 먼저 죽어 남은 일하는 쪽이 있으면 그것이 끝날 때까지 기다린다. 둘이 같은 덱을 두고 다투지 않게 한다.
        var single = new Mutex(false, ControlPipe.MutexName + ".work");
        try
        {
            single.WaitOne();
        }
        catch (AbandonedMutexException)
        {
            // 앞의 것이 죽으며 놓았다. 이제 이쪽 것이다.
        }
        var thread = Dispatcher.CurrentDispatcher;
        // 설정 앱이나 알림 영역 아이콘이 끄라고 하면 끝낸다
        var stop = new EventWaitHandle(false, EventResetMode.ManualReset, ControlPipe.StopEventName);
        ThreadPool.RegisterWaitForSingleObject(stop, (_, _) => Environment.Exit(0), null, Timeout.Infinite, executeOnlyOnce: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"멈춤: {e.ExceptionObject}");
        thread.UnhandledException += (_, e) => Log.Write($"처리하지 못한 오류: {e.Exception}");

        Agent agent;
        try
        {
            agent = new Agent(thread, store, fixedDeck);
        }
        catch (Exception e)
        {
            Log.Write($"시작하지 못함: {e}");
            return 1;
        }
        // 끝내기는 떠 있는 설정 앱도 닫고, 지키는 쪽과 이쪽을 끈다. 시작 프로그램(Run)은 그대로라 다음 로그인 때 다시 뜬다.
        var tray = new Tray(
            open: () =>
            {
                // 설정 앱은 하나만 뜨고, 이미 떠 있으면 그 창이 앞으로 나온다
                try
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "TFDeck.exe")) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
                }
                catch (System.ComponentModel.Win32Exception e)
                {
                    Log.Write($"설정 앱을 열지 못함: {e.Message}");
                }
            },
            quit: () =>
            {
                Log.Write("알림 영역 아이콘에서 끝냄");
                if (EventWaitHandle.TryOpenExisting(ControlPipe.AppQuitEventName, out var app))
                {
                    using (app) app.Set();
                }
                stop.Set();
            });
        AppDomain.CurrentDomain.ProcessExit += (_, _) => tray.Remove();
        thread.InvokeAsync(async () =>
        {
            agent.Start();
            agent.UpdateDeckOnConnect = args.Contains("--update-deck");
            var idleSource = Argument(args, "--idle");
            var idleAfter = int.TryParse(Argument(args, "--idle-after"), out var seconds) ? seconds : (int?)null;
            if (idleSource is not null || idleAfter is not null)
            {
                try
                {
                    await agent.ChangeIdle(idleSource, idleAfter);
                }
                catch (Exception e)
                {
                    Log.Write($"대기 화면을 바꾸지 못함: {e.Message}");
                }
            }
            await agent.KeepConnected();
        });
        // 타이머, 시스템 알림, 다른 스레드에서 넘긴 일이 이 스레드에서 돈다
        Dispatcher.Run();
        GC.KeepAlive(single);
        GC.KeepAlive(stop);
        return 0;
    }

    /// <summary><c>--이름 값</c> 의 값</summary>
    private static string? Argument(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
