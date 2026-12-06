using System.Security.Cryptography;
using System.Text;
using TFDeck.Deck;
using TFDeck.Store;
using Xunit;

namespace TFDeck.Tests;

// TFDeck.Store 이름공간과 겹치므로 이름공간 안에서 별칭을 둔다
using Store = TFDeck.Store.Store;

public class StoreTests
{
    private static Store TemporaryStore() => new(Path.Combine(Path.GetTempPath(), $"tfdeck-store-{Guid.NewGuid()}"));

    private static void Remove(Store store)
    {
        if (Directory.Exists(store.Directory)) Directory.Delete(store.Directory, recursive: true);
    }

    [Fact(DisplayName = "host_id 는 처음에 만들고 그 뒤로는 같다")]
    public void HostIdIsStable()
    {
        var store = TemporaryStore();
        try
        {
            var id = store.HostId();
            Assert.True(Guid.TryParse(id, out _));
            Assert.Equal(id, store.HostId());
            Assert.Equal(id, new Store(store.Directory).HostId());
        }
        finally
        {
            Remove(store);
        }
    }

    [Fact(DisplayName = "프로필을 저장하고 다시 읽는다")]
    public void ProfileRoundTrip()
    {
        var store = TemporaryStore();
        try
        {
            Assert.Null(store.Profile());
            store.Save(StarterProfile.Value);
            Assert.Equal(StarterProfile.Value, store.Profile());
        }
        finally
        {
            Remove(store);
        }
    }

    [Fact(DisplayName = "페어링은 나만 읽을 수 있는 파일에 두고, 지울 수 있다")]
    public void PairingIsPrivate()
    {
        var store = TemporaryStore();
        try
        {
            var paired = new PairedDeck("3a90", "tfdeck-3a90", Enumerable.Repeat((byte)7, 32).ToArray());
            store.Save(paired);
            Assert.Equal(paired, store.Pairing());

            // Windows 에서는 %LOCALAPPDATA% 의 사용자별 권한이 지킨다
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(store.Directory, "pairing.json")));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(store.Directory));
            }

            store.Save((PairedDeck?)null);
            Assert.Null(store.Pairing());
        }
        finally
        {
            Remove(store);
        }
    }

    [Fact(DisplayName = "처음 배치는 칸 안에 겹치지 않고 음악 위젯이 하나다")]
    public void StarterIsValid()
    {
        var keys = StarterProfile.Value.Pages[0].Keys;
        Assert.All(keys, key => Assert.True(key.Inside(3, 5)));
        Assert.True(keys.Select((key, i) => !keys.Take(i).Any(other => other.Overlaps(key))).All(ok => ok));
        Assert.Single(keys, key => key.Action == KeyAction.Media);
    }

    [Fact(DisplayName = "대기 화면 파일은 하나만 두고, 위치부터 나눠 읽는다")]
    public void IdleFile()
    {
        var store = TemporaryStore();
        try
        {
            var old = store.SaveIdle(Encoding.UTF8.GetBytes("old"), IdleKind.Image);
            var data = Enumerable.Range(0, 1000).Select(i => (byte)(i % 251)).ToArray();
            var file = store.SaveIdle(data, IdleKind.Video);

            Assert.Equal(new IdleFile(Convert.ToHexStringLower(SHA256.HashData(data)), IdleKind.Video, 1000), file);
            Assert.Null(store.IdleChunk(old.Hash, 0, 10));
            Assert.Equal(data[..600], store.IdleChunk(file.Hash, 0, 600));
            Assert.Equal(data[600..], store.IdleChunk(file.Hash, 600, 600));
            Assert.Null(store.IdleChunk("../profile.json", 0, 10));

            store.ClearIdle();
            Assert.Null(store.IdleChunk(file.Hash, 0, 10));
        }
        finally
        {
            Remove(store);
        }
    }

    [Fact(DisplayName = "덱을 찾는 방법은 저장한 적이 없으면 자동이고 알림은 꺼져 있다")]
    public void ConnectionSettings()
    {
        var store = TemporaryStore();
        try
        {
            Assert.Equal(new ConnectionSettings(null, false), store.ConnectionSettings());
            var typed = new ConnectionSettings("192.168.0.23", true);
            store.Save(typed);
            Assert.Equal(typed, store.ConnectionSettings());
        }
        finally
        {
            Remove(store);
        }
    }

    [Fact(DisplayName = "페어링한 때가 없는 pairing.json 도 읽는다")]
    public void PairingWithoutDate()
    {
        var store = TemporaryStore();
        try
        {
            Directory.CreateDirectory(store.Directory);
            var key = Enumerable.Repeat((byte)7, 32).ToArray();
            File.WriteAllText(Path.Combine(store.Directory, "pairing.json"),
                $$"""{"deviceId":"3a90","name":"tfdeck-3a90","key":"{{Convert.ToBase64String(key)}}"}""");
            Assert.Equal(new PairedDeck("3a90", "tfdeck-3a90", key), store.Pairing());
        }
        finally
        {
            Remove(store);
        }
    }
}
