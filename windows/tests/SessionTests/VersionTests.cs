using System.Reflection;
using TFDeck.Session;
using Xunit;

namespace TFDeck.Tests;

public class VersionTests
{
    /// <summary>빌드가 windows/VERSION 을 쓰고, 그 앞자리가 통신 규격 번호와 같다</summary>
    [Fact]
    public void VersionMatchesProtocol()
    {
        // protocol/fixtures 의 두 단계 위가 저장소다
        var version = File.ReadAllText(Path.Combine(Fixture.Root, "..", "..", "windows", "VERSION")).Trim();
        var built = typeof(Protocol).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.Equal(version, built);
        Assert.True(int.Parse(version.Split('.')[0]) == Protocol.Version, $"windows/VERSION({version})의 앞자리를 규격 번호에 맞추세요");
    }
}
