// tf kiosk 의 흐름(기기 확인 → 설치 → 기기 소유자 지정 → 앱 실행)을 가짜 adb 로 시험한다.
using System.Text.Json.Nodes;
using Xunit;

namespace Tf.Tests;

public class KioskTests : IDisposable
{
    readonly TestHome home = new();
    readonly string apk;
    List<(string Serial, string State)> devices = [("EMU1", "device")];
    string? owner;
    bool accounts;
    string? install;
    readonly List<string[]> calls = [];
    readonly Func<IReadOnlyList<string>, (string, string)> savedAdb = Kiosk.Adb;
    readonly List<string> savedApks = Kiosk.Apks;
    readonly Func<string> savedFetch = Kiosk.FetchReleases;
    readonly Func<string, string, string?, string> savedDownload = Kiosk.Download;

    public KioskTests()
    {
        apk = Path.Combine(home.Dir, "app-debug.apk");
        File.WriteAllText(apk, "apk");
        Kiosk.Adb = FakeAdb;
    }

    public void Dispose()
    {
        Kiosk.Adb = savedAdb;
        Kiosk.Apks = savedApks;
        Kiosk.FetchReleases = savedFetch;
        Kiosk.Download = savedDownload;
        home.Dispose();
    }

    // devices·owner·accounts 대로 답하고, 받은 명령을 calls 에 남긴다.
    (string, string) FakeAdb(IReadOnlyList<string> args)
    {
        var a = args.ToArray();
        if (a[0] == "devices")
            return ("List of devices attached\n" + string.Concat(devices.Select(d => $"{d.Serial}\t{d.State} model:Fake\n")), "");
        Assert.Equal("-s", a[0]);
        var cmd = a[2..];
        calls.Add(cmd);
        if (cmd is ["shell", "dumpsys", "device_policy"])
            return (owner is null ? "No owner\n" : $"Device Owner:\n    admin=ComponentInfo{{{owner}/.Admin}}\n", "");
        if (cmd[0] == "install")
            return (install ?? "Performing Streamed Install\nSuccess\n", "");
        if (cmd is ["shell", "dpm", ..])
        {
            if (accounts)
                return ("java.lang.IllegalStateException: Not allowed to set the device owner because there are already some accounts on the device\n", "");
            owner = "dev.tfdeck.kiosk";
            return ("Success: Device owner set to package dev.tfdeck.kiosk\n", "");
        }
        return ("", "");
    }

    void RunKiosk() => Kiosk.Run([apk], yes: true);

    [Fact]
    public void FreshDevice()
    {
        RunKiosk();
        Assert.Equal([["shell", "dumpsys"], ["install", "-t"], ["shell", "dpm"], ["shell", "am"]], calls.Select(c => c[..2]));
        Assert.Contains(Kiosk.Admin, calls[2]);
    }

    [Fact]
    public void AlreadyOwnerReinstallsWithoutDpm()
    {
        owner = "dev.tfdeck.kiosk";
        RunKiosk();
        Assert.Equal([["shell", "dumpsys"], ["install", "-t"], ["shell", "am"]], calls.Select(c => c[..2]));
    }

    [Theory]
    [InlineData("none", "adb 로 쓸 수 있는 기기가 없습니다")]
    [InlineData("unauthorized", "unauthorized")]
    [InlineData("two", "여러 대")]
    [InlineData("other-owner", "다른 앱이 이미 기기 소유자")]
    [InlineData("accounts", "계정이 있으면")]
    public void Refusals(string kind, string message)
    {
        switch (kind)
        {
            case "none": devices = []; break;
            case "unauthorized": devices = [("EMU1", "unauthorized")]; break;
            case "two": devices = [("A", "device"), ("B", "device")]; break;
            case "other-owner": owner = "com.other.mdm"; break;
            case "accounts": accounts = true; break;
        }
        Assert.Contains(message, Assert.Throws<ToolExit>(RunKiosk).Message);
        if (kind != "accounts")                              // 계정이 있으면 지정을 시도했다가 거부된다
            Assert.DoesNotContain(calls, c => c[0] == "install");
    }

    [Fact]
    public void SignatureMismatch()
    {
        owner = "dev.tfdeck.kiosk";
        install = "Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Package dev.tfdeck.kiosk signatures do not match]\n";
        Assert.Contains("서명 키가 다릅니다", Assert.Throws<ToolExit>(RunKiosk).Message);
    }

    string RunDefault()
    {
        home.Output();
        Kiosk.Run([], yes: true);
        return home.Output().Split('\n').First(l => l.StartsWith("== 설치"));
    }

    [Fact]
    public void DefaultApkPrefersRelease()
    {
        var release = Path.Combine(home.Dir, "app-release.apk");
        Kiosk.Apks = [release, apk];
        Assert.Contains("app-debug.apk", RunDefault());       // release 가 없으면 debug
        File.WriteAllText(release, "apk");
        Assert.Contains("app-release.apk", RunDefault());
    }

    [Fact]
    public void DownloadsReleaseWithoutLocalApk()
    {
        var asset = new JsonObject { ["name"] = "TFDeck.apk", ["browser_download_url"] = "https://example/deck-4.1.0", ["digest"] = "sha256:ab" };
        var releases = new JsonArray
        {
            (JsonNode)new JsonObject { ["tag_name"] = "mac-v4.3.0", ["draft"] = false, ["prerelease"] = false, ["assets"] = new JsonArray((JsonNode)new JsonObject { ["name"] = "TFDeck.dmg" }) },
            (JsonNode)new JsonObject { ["tag_name"] = "deck-v4.2.0", ["draft"] = true, ["prerelease"] = false, ["assets"] = new JsonArray(asset.DeepClone()) },
            (JsonNode)new JsonObject { ["tag_name"] = "deck-v4.1.0", ["draft"] = false, ["prerelease"] = false, ["assets"] = new JsonArray(asset.DeepClone()) },
        };
        var got = new List<(string, string, string?)>();
        Kiosk.Apks = [Path.Combine(home.Dir, "none.apk")];
        Kiosk.FetchReleases = () => releases.ToJsonString();
        Kiosk.Download = (url, dest, sha) =>
        {
            got.Add((url, Path.GetRelativePath(Paths.Home, dest).Replace('\\', '/'), sha));
            return apk;
        };
        Assert.Contains("app-debug.apk", RunDefault());       // 받은 파일을 설치한다
        Assert.Equal([("https://example/deck-4.1.0", "cache/kiosk/4.1.0/TFDeck.apk", "ab")], got);
        releases[2]!["tag_name"] = "builder-v1.0.0";
        Assert.Contains("배포된 덱 앱이 없습니다", Assert.Throws<ToolExit>(() => Kiosk.Run([], true)).Message);
    }

    [Fact]
    public void MissingApk()
    {
        File.Delete(apk);
        Assert.Contains("APK 가 없습니다", Assert.Throws<ToolExit>(RunKiosk).Message);
        Assert.Empty(calls);
    }
}
