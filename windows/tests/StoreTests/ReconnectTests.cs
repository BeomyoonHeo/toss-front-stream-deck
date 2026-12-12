using TFDeck.Agent;
using TFDeck.Store;
using TFDeck.Transport;
using Xunit;

namespace TFDeck.Tests;

public class ReconnectTests
{
    private static readonly PairedDeck Paired = new("deck", "my deck", new byte[32]);
    private static readonly DeckEndpoint Old = new("192.168.1.10", 47800, false);
    private static readonly FoundDeck Moved = new("deck", "my deck", new("192.168.1.11", 47800, true));
    private static readonly PairedDeck Saved = Paired with { LastEndpoint = new(Old.Host, Old.Port) };

    [Fact]
    public void RestartWithoutDiscoveryUsesLastAuthenticatedAddress()
    {
        var dir = Directory.CreateTempSubdirectory("tfdeck-reconnect-");
        try
        {
            var store = new Store.Store(dir.FullName);
            store.Save(Reconnect.Authenticated(Paired, "192.168.1.10", 47800));
            var saved = Assert.IsType<PairedDeck>(new Store.Store(dir.FullName).Pairing());
            Assert.Equal(Old, Assert.Single(Reconnect.Targets(saved, [], null)));
            store.Save((PairedDeck?)null);
            Assert.Null(store.Pairing());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ChangedAddressReplacesPreviousAddressOnlyAfterAuthentication()
    {
        Assert.Equal(Moved.Endpoint, Assert.Single(Reconnect.Targets(Saved, [Moved], null)));
        Assert.Equal(Old, Assert.Single(Reconnect.Targets(Saved, [], null)));
        var updated = Reconnect.Authenticated(Saved, "192.168.1.11", 47901);
        Assert.Equal(new DeckEndpoint("192.168.1.11", 47901, false), Assert.Single(Reconnect.Targets(updated, [], null)));
        Assert.Equal(Saved.Key, updated.Key);
        Assert.Equal(Saved.DeviceId, updated.DeviceId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void UsbAndUnknownAddressesDoNotOverwriteLastNetworkAddress(string? ip)
    {
        Assert.Equal(Saved, Reconnect.Authenticated(Saved, ip, 47801));
    }

    [Fact]
    public void IgnoreOtherDecksAndPreferFreshDiscoveryWithoutDuplicates()
    {
        var other = Moved with { Id = "other" };
        Assert.Empty(Reconnect.Targets(Paired, [other], null));
        Assert.Equal(Old, Assert.Single(Reconnect.Targets(Saved, [other], null)));
        Assert.Equal(Moved.Endpoint, Assert.Single(Reconnect.Targets(Saved, [other, Moved], null)));
        var same = Moved with { Endpoint = Old with { Discovered = true } };
        Assert.Equal(same.Endpoint, Assert.Single(Reconnect.Targets(Saved, [same], null)));
    }

    [Fact]
    public void ManualAddressOverridesBothDiscoveryAndSavedAddress()
    {
        var direct = new DeckEndpoint("deck.local", 47900, false);
        Assert.Equal(direct, Assert.Single(Reconnect.Targets(Saved, [Moved], direct)));
    }

    [Fact]
    public void InvalidSavedAddressCannotReplaceDiscovery()
    {
        var invalid = Paired with { LastEndpoint = new("not-an-ip", 47800) };
        Assert.Empty(Reconnect.Targets(invalid, [], null));
        Assert.Equal(Moved.Endpoint, Assert.Single(Reconnect.Targets(invalid, [Moved], null)));
    }
}
