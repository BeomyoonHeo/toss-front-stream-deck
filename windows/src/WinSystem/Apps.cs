using System.Diagnostics;
using System.IO;

namespace TFDeck.WinSystem;

public static class Apps
{
    /// <summary>앱 이름. 찾지 못하면 null</summary>
    /// <param name="appUserModelIdOrPath">AUMID(재생 중인 곡의 앱), <c>shell:AppsFolder\…</c>, 또는 exe·lnk 경로</param>
    public static string? DisplayName(string appUserModelIdOrPath)
    {
        var id = appUserModelIdOrPath;
        if (Path.IsPathFullyQualified(id))
        {
            if (!File.Exists(id)) return null;
            if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return FileVersionInfo.GetVersionInfo(id).FileDescription is { Length: > 0 } description ? description : Path.GetFileNameWithoutExtension(id);
            }
            return Sta.Run(() => Shell.DisplayName(id)) ?? Path.GetFileNameWithoutExtension(id);
        }
        var target = id.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? id : @"shell:AppsFolder\" + id;
        return Sta.Run(() => Shell.DisplayName(target))
            // 시작 메뉴에 없는 데스크톱 앱은 실행 파일 이름(Spotify.exe 등)으로 온다
            ?? (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(id) : null);
    }
}
