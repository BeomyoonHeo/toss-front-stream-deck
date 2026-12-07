using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TFDeck.Control;

namespace TFDeck.App;

/// <summary>설정 창의 탭</summary>
public enum SettingsTab { General, Connection, Diagnostics }

/// <summary>
/// 설정 앱. 덱과의 연결은 늘 떠 있는 에이전트가 맡고, 이 앱은 켤 때만 뜬다. 창을 닫으면 끝난다.
/// 앱 전체가 함께 쓰는 것(Editor, Background, Library)은 여기 둔다 (Mac 의 environment 자리).
/// </summary>
public partial class App : Application
{
    /// <summary>저장소의 설치 안내 (README)</summary>
    public const string InstallUrl = "https://github.com/BeomyoonHeo/toss-front-stream-deck#readme";

    public static Editor Editor { get; private set; } = null!;
    public static BackgroundAgent Background { get; private set; } = null!;
    public static AppLibrary Library { get; private set; } = null!;

    /// <summary>덱에 보이는 이 PC 의 이름 (설정 → 시스템 → 정보의 장치 이름)</summary>
    public static string PcName => Dns.GetHostName();

    /// <summary>처음 설정 안내가 떠 있는지. 떠 있으면 페어링 숫자는 안내 안에 보이므로 연결 팝업을 열지 않는다.</summary>
    public static bool OnboardingVisible { get; private set; }

    private static Mutex? instance;
    private static EventWaitHandle? showRequest;
    private static EventWaitHandle? quitRequest;
    private static SettingsWindow? settings;
    private static HelpWindow? help;
    private static OnboardingWindow? onboarding;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!FirstInstance())
        {
            Shutdown();
            return;
        }
        Editor = new Editor();
        Background = new BackgroundAgent();
        Library = new AppLibrary();
        MainWindow = new MainWindow();
        MainWindow.Show();
        Background.EnableOnFirstLaunch();
        Background.StartIfStopped();
        Editor.Connect();
        Library.Load();
        ScheduleSnapshot();
    }

    // MARK: - 한 번만 띄우기

    /// <summary>
    /// 사용자마다 하나만 띄운다 (Mac 앱처럼). 이미 떠 있으면 그쪽에 창을 앞으로 내라고 알리고 false 를 돌려준다.
    /// 신호를 먼저 만들어 두므로, 첫 번째가 기다리기 전에 보낸 신호도 남는다.
    /// </summary>
    private bool FirstInstance()
    {
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, $"dev.tfdeck.win.app.show.{sid}");
        instance = new Mutex(true, $"dev.tfdeck.win.app.{sid}", out var first);
        if (!first)
        {
            // 앞으로 나올 권한은 사용자가 막 띄운 이 프로세스에 있다. 첫 번째에게 넘긴다.
            AllowSetForegroundWindow(-1);
            showRequest.Set();
            return false;
        }
        ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) => Dispatcher.BeginInvoke(BringToFront), null, Timeout.Infinite, executeOnlyOnce: false);
        // 알림 영역 아이콘에서 TF Deck 을 끝내면 이 앱도 닫는다
        quitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ControlPipe.AppQuitEventName);
        ThreadPool.RegisterWaitForSingleObject(quitRequest, (_, _) => Dispatcher.BeginInvoke(() => Shutdown()), null, Timeout.Infinite, executeOnlyOnce: true);
        return true;
    }

    /// <summary>메인 창을 앞으로. 처음 설정 안내가 떠 있으면 그것을.</summary>
    private static void BringToFront()
    {
        if (Current.MainWindow is not { } main) return;
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Show();
        ((Window?)onboarding ?? main).Activate();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr window, bool enable);

    // MARK: - 설정 창, 도움말 창, 처음 설정 안내

    /// <summary>설정 창을 그 탭으로 연다 (Mac 의 openSettings + settingsTab). tab 이 없으면 마지막에 본 탭이다. 하나만 띄운다.</summary>
    public static void OpenSettings(SettingsTab? tab = null)
    {
        if (tab is { } t) AppSettings.SetString("settingsTab", t.ToString().ToLowerInvariant());
        // 메인 창에 딸린 창이라 메인 창이 내려가 있으면 보이지 않는다
        if (Current.MainWindow.WindowState == WindowState.Minimized) Current.MainWindow.WindowState = WindowState.Normal;
        if (settings is null)
        {
            settings = new SettingsWindow { Owner = Current.MainWindow };
            settings.Closed += (_, _) => settings = null;
            settings.Show();
        }
        else if (tab is { } shown)
        {
            settings.Select(shown);
        }
        if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
        settings.Activate();
    }

    /// <summary>도움말 창을 그 글로 연다 (Mac 의 guide.show + openWindow("help")). 메인 창과 따로 움직이는 창이다.</summary>
    public static void ShowHelp(string article = "intro")
    {
        if (help is null)
        {
            help = new HelpWindow();
            help.Closed += (_, _) => help = null;
        }
        help.Open(article);
    }

    /// <summary>
    /// 메인 창 위에 처음 설정 안내를 띄운다 (Mac 의 guide.onboarding = true, 시트).
    /// 떠 있는 동안 메인 창만 막는다. ShowDialog 는 도움말·설정 창까지 막아 안내 안의 링크를 따라갈 수 없다.
    /// </summary>
    public static void ShowOnboarding()
    {
        if (onboarding is not null)
        {
            onboarding.Activate();
            return;
        }
        var main = Current.MainWindow;
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        var handle = new WindowInteropHelper(main).Handle;
        onboarding = new OnboardingWindow { Owner = main };
        OnboardingVisible = true;
        EnableWindow(handle, false);
        // 닫히기 전에 메인 창을 풀어야 Windows 가 메인 창을 앞으로 돌려준다
        onboarding.Closing += (_, _) => EnableWindow(handle, true);
        onboarding.Closed += (_, _) =>
        {
            onboarding = null;
            OnboardingVisible = false;
            AppSettings.SetBool("onboarded", true);
        };
        onboarding.Show();
    }

    /// <summary>
    /// 앱 안의 링크를 여는 단 하나의 입구 (Mac 의 guideLinks). <c>help:글</c> 은 도움말, <c>tfdeck:onboarding</c> 은 처음 설정 안내,
    /// <c>tfdeck:settings</c> 는 설정 창의 연결 탭(<c>tfdeck:settings?general</c> 처럼 탭을 고를 수 있다)이고,
    /// 나머지(https:, ms-settings: 등)는 Windows 에 맡긴다.
    /// </summary>
    public static void OpenLink(Uri uri)
    {
        var text = uri.OriginalString;
        switch (uri.Scheme)
        {
            case "help":
                ShowHelp(text["help:".Length..]);
                break;
            case "tfdeck" when text == "tfdeck:onboarding":
                ShowOnboarding();
                break;
            case "tfdeck" when text.Split('?') is ["tfdeck:settings", ..] parts:
                OpenSettings(parts is [_, var name] && Enum.TryParse<SettingsTab>(name, ignoreCase: true, out var tab) ? tab : SettingsTab.Connection);
                break;
            case "tfdeck":
                break;
            default:
                try
                {
                    Process.Start(new ProcessStartInfo(text) { UseShellExecute = true });
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Debug.WriteLine($"링크를 열지 못함: {text} {e.Message}");
                }
                break;
        }
    }

    // MARK: - 개발용 그림 남기기

    /// <summary>
    /// 개발용: TFDECK_SNAPSHOT=파일.png 로 띄우면 몇 초(TFDECK_SNAPSHOT_AFTER, 기본 4) 뒤 떠 있는 창을 그림으로 남긴다.
    /// 팝업도 하나씩 남긴다: 파일.png, 파일-1.png, …
    /// </summary>
    private static void ScheduleSnapshot()
    {
        if (Environment.GetEnvironmentVariable("TFDECK_SNAPSHOT") is not { Length: > 0 } path) return;
        var delay = double.TryParse(Environment.GetEnvironmentVariable("TFDECK_SNAPSHOT_AFTER"), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : 4;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Snapshot(path);
        };
        timer.Start();
    }

    private static void Snapshot(string path)
    {
        var background = Current.TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? Brushes.White;
        var i = 0;
        foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>().ToList())
        {
            if (source.RootVisual is not FrameworkElement root || !root.IsVisible || root.ActualWidth < 1 || root.ActualHeight < 1) continue;
            var dpi = VisualTreeHelper.GetDpi(root);
            var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                // Windows 11 의 창 바탕(Mica)은 그림에 남지 않아 바탕을 깐다. 팝업은 둥근 모서리 밖이 비어 있어 그대로 둔다.
                if (root is Window) context.DrawRectangle(background, null, size);
                context.DrawRectangle(new VisualBrush(root), null, size);
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * dpi.DpiScaleX), (int)Math.Ceiling(size.Height * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var file = i == 0 ? path : path.Replace(".png", $"-{i}.png");
            using var stream = File.Create(file);
            encoder.Save(stream);
            i++;
        }
    }
}
