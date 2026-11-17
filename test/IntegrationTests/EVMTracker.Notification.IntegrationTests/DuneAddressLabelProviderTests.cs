using EVMTracker.Notification.Infrastructure.AddressLabels;

namespace EVMTracker.Notification.IntegrationTests;

public sealed class DuneAddressLabelProviderTests
{
    [Fact]
    public void BundledCatalogContainsTheCompletePinnedSource()
    {
        var provider = new DuneAddressLabelProvider();
        Assert.Equal(4957, provider.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(56)]
    [InlineData(42161)]
    public void EvmWideLabelsMatchRegardlessOfAddressCase(long chainId)
    {
        var provider = new DuneAddressLabelProvider();
        Assert.Equal("Binance Withdrawals 1", provider.Resolve(chainId, "0xEB2D2F1B8C558A40207669291FDA468E50C8A0BB"));
    }

    [Fact]
    public void UnknownAddressAndInvalidChainHaveNoLabel()
    {
        var provider = new DuneAddressLabelProvider();
        Assert.Null(provider.Resolve(56, "0x1111111111111111111111111111111111111111"));
        Assert.Null(provider.Resolve(0, "0xeb2d2f1b8c558a40207669291fda468e50c8a0bb"));
    }
}
