using System.Windows.Threading;

namespace TFDeck.WinSystem;

/// <summary>
/// WPF 로 그리는 일과 셸 호출은 STA 스레드에서 한다.
/// 부른 스레드가 STA(에이전트 스레드, 설정 앱의 화면 스레드)면 그 자리에서 하고, 아니면 이 일만 하는 스레드에 맡기고 기다린다.
/// </summary>
internal static class Sta
{
    private static readonly Lazy<Dispatcher> Shared = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "TFDeck STA" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    });

    public static T Run<T>(Func<T> work) =>
        Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? work() : Shared.Value.Invoke(work);

    /// <summary>오래 걸리는 일(대기 화면 동영상 만들기)은 새 STA 스레드에서 하고, 끝나면 그 스레드의 Dispatcher 를 닫는다.</summary>
    public static Task<T> Alone<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
            finally
            {
                Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
            }
        })
        { IsBackground = true, Name = "TFDeck idle media" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }
}
