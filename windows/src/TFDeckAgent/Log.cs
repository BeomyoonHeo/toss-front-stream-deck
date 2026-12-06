using System.Diagnostics;
using System.IO;
using System.Text;

namespace TFDeck.Agent;

/// <summary>
/// 에이전트 기록. 창이 없는 프로그램이라 <c>%LOCALAPPDATA%\TFDeck\agent.log</c> 에 남긴다(1 MB 를 넘으면 agent.old.log 로 돌린다).
/// 개발 중에는 디버거 출력에도 나온다.
/// </summary>
internal static class Log
{
    private static readonly Lock Gate = new();
    private static string? path;

    public static void Start(string directory)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "agent.log");
    }

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{Environment.ProcessId}] {message}";
        Debug.WriteLine(line);
        if (path is null) return;
        lock (Gate)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 1 << 20)
                {
                    File.Move(path, Path.ChangeExtension(path, ".old.log"), overwrite: true);
                }
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException)
            {
                // 기록을 못 남겨도 덱은 계속 다룬다
            }
        }
    }
}
