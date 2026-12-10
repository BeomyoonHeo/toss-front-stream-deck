// tf kiosk: 덱 앱 설치 → 기기 소유자 지정 → 앱 실행 (adb).
using System.Text.Json.Nodes;

namespace Tf;

public static class Kiosk
{
    public const string Admin = "dev.tfdeck.kiosk/.lockdown.AdminReceiver";
    // 직접 만든 APK 가 없으면 여기에 배포된 덱 앱(태그 deck-v…)을 받는다
    const string ReleasesUrl = "https://api.github.com/repos/BeomyoonHeo/toss-front-stream-deck/releases?per_page=50";

    /// <summary>경로를 주지 않으면 배포용(release)을 쓰고, 서명 키가 없어 release 를 못 만든 PC 에서는 debug 를 쓴다.</summary>
    public static List<string> Apks { get; set; } =
    [
        Path.Combine(Paths.Home, "..", "kiosk", "app", "build", "outputs", "apk", "release", "app-release.apk"),
        Path.Combine(Paths.Home, "..", "kiosk", "app", "build", "outputs", "apk", "debug", "app-debug.apk"),
    ];

    /// <summary>adb 를 실행해 (표준 출력, 표준 오류) 를 돌려준다. 시험에서는 가짜로 바꾼다.</summary>
    public static Func<IReadOnlyList<string>, (string Out, string Err)> Adb { get; set; } = args =>
    {
        var r = Common.Run(Common.AdbPath(), args);
        return (r.Out, r.Err);
    };

    /// <summary>GitHub 배포 목록(JSON). 시험에서는 가짜로 바꾼다.</summary>
    public static Func<string> FetchReleases { get; set; } = () =>
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"tf/{Common.Version}");
        return http.GetStringAsync(ReleasesUrl).GetAwaiter().GetResult();
    };

    public static Func<string, string, string?, string> Download { get; set; } = (url, dest, sha) => Common.Download(url, dest, sha);

    /// <summary>[(시리얼, 상태, 모델)]</summary>
    public static List<(string Serial, string State, string Model)> Devices()
    {
        var result = new List<(string, string, string)>();
        foreach (var line in Adb(["devices", "-l"]).Out.Replace("\r", "").Split('\n').Skip(1))
        {
            var cols = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 2)
                result.Add((cols[0], cols[1], cols.FirstOrDefault(c => c.StartsWith("model:"))?[6..] ?? "?"));
        }
        return result;
    }

    const string ApkHint = "Android Studio 로 kiosk 폴더를 열고 APK 를 만드세요 (docs/install.md 의 \"APK 만들기\").";

    public static void Run(IReadOnlyList<string> args, bool yes)
    {
        string? apk = args.Count > 0 ? args[0] : Apks.FirstOrDefault(File.Exists);
        if (args.Count > 0 && !File.Exists(apk) && File.Exists(Path.Combine(Paths.Home, args[0])))
            apk = Path.Combine(Paths.Home, args[0]);
        if (apk is not null && !File.Exists(apk))
            throw new ToolExit($"APK 가 없습니다: {apk}\n{ApkHint}");
        var devices = Devices();
        var ready = devices.Where(d => d.State == "device").ToList();
        if (ready.Count == 0)
        {
            var states = devices.Count > 0 ? string.Join(", ", devices.Select(d => d.State)) : "없음";
            throw new ToolExit($"adb 로 쓸 수 있는 기기가 없습니다 (현재: {states}).\n" +
                               "기기에서 설정 > 휴대전화 정보 > 빌드 번호를 7번 눌러 개발자 옵션을 켜고, " +
                               "개발자 옵션에서 USB 디버깅을 켠 뒤 허용 창에서 허용하세요.");
        }
        if (ready.Count > 1)
            throw new ToolExit("adb 기기가 여러 대입니다. 한 대만 연결하세요.");
        var serial = ready[0].Serial;

        string Shell(params string[] cmd)
        {
            var (o, e) = Adb(["-s", serial, .. cmd]);
            return (o + e).Trim();
        }

        var policy = Shell("shell", "dumpsys", "device_policy");
        var at = policy.IndexOf("Device Owner", StringComparison.Ordinal);
        var owner = at >= 0 ? policy[at..Math.Min(policy.Length, at + 400)] : "";
        var already = owner.Contains("dev.tfdeck.kiosk");
        if (owner.Length > 0 && !already)
            throw new ToolExit("다른 앱이 이미 기기 소유자입니다. 덱 앱을 기기 소유자로 지정할 수 없습니다.");
        apk ??= ReleasedApk();
        if (!already)
            Common.Confirm([
                "덱 앱을 설치하고 기기 소유자(Device Owner)로 지정합니다.",
                "  - 지정하면 홈·최근 앱 버튼이 막히고 덱 앱만 화면에 뜹니다.",
                "  - Google 계정이 있으면 지정이 거부됩니다. 계정은 지정한 뒤에 추가하세요.",
                $"  - 되돌리기: debug 빌드는 adb shell dpm remove-active-admin {Admin}",
                "    release 빌드는 공장 초기화로만 풀립니다.",
            ], yes);
        Console.WriteLine($"== 설치 ({Path.GetFileName(apk)})");
        var result = Shell("install", "-t", "-r", apk);
        if (!result.Contains("Success"))
        {
            var hint = result.Contains("INSTALL_FAILED_UPDATE_INCOMPATIBLE")
                ? "\n덱에 깔린 덱 앱과 서명 키가 다릅니다. 같은 키로 서명한 APK 를 쓰세요 (docs/install.md 의 \"APK 만들기\")."
                : "";
            throw new ToolExit($"설치 실패:\n{result}{hint}");
        }
        if (!already)
        {
            Console.WriteLine("== 기기 소유자 지정");
            result = Shell("shell", "dpm", "set-device-owner", Admin);
            if (!result.Contains("Success"))
                throw new ToolExit($"기기 소유자 지정 실패:\n{result}\n설정 > 계정 에 계정이 있으면 모두 지운 뒤 다시 실행하세요.");
        }
        // 다시 설치하면 그 순간 잠금이 풀린다. 앱을 띄우면 앱이 스스로 홈 지정과 화면 고정을 다시 한다.
        Shell("shell", "am", "start", "-n", "dev.tfdeck.kiosk/.MainActivity");
        Console.WriteLine("완료. 기기 화면에 덱 앱이 떠 있어야 합니다. PC 쪽 연결은 docs/pc.md 를 보세요.");
    }

    /// <summary>GitHub 에 배포된 가장 최근 덱 앱(태그 deck-v…)을 cache/kiosk/&lt;버전&gt;/ 에 받는다. 받아 둔 것이 있으면 그대로 쓴다.</summary>
    static string ReleasedApk()
    {
        JsonArray releases;
        try
        {
            releases = JsonNode.Parse(FetchReleases())!.AsArray();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            throw new ToolExit($"배포된 덱 앱을 찾지 못했습니다 ({e.Message}).\n" +
                               $"인터넷 연결을 확인하거나, APK 경로를 주세요: {Common.Cli} kiosk <APK 경로>");
        }
        foreach (var release in releases)
        {
            var tag = (string?)release!["tag_name"] ?? "";
            if ((bool?)release["draft"] == true || (bool?)release["prerelease"] == true || !tag.StartsWith("deck-v"))
                continue;
            var asset = release["assets"]!.AsArray().FirstOrDefault(a => ((string?)a!["name"] ?? "").EndsWith(".apk"));
            if (asset is null)
                continue;
            var version = tag["deck-v".Length..];
            var digest = (string?)asset["digest"] ?? "";
            Console.WriteLine($"== 배포된 덱 앱 {version}");
            return Download((string)asset["browser_download_url"]!,
                            Path.Combine(Paths.Gen1Cache, "kiosk", version, (string)asset["name"]!),
                            digest.StartsWith("sha256:") ? digest["sha256:".Length..] : null);
        }
        throw new ToolExit($"배포된 덱 앱이 없습니다.\n{ApkHint}");
    }
}
