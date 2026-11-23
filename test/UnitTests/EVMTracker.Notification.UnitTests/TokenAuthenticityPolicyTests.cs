using EVMTracker.Notification.Application.Transfers;

namespace EVMTracker.Notification.UnitTests;

public sealed class TokenAuthenticityPolicyTests
{
    [Theory]
    [InlineData("0x38f06e14fdc2014fde8f7a53c0000ccbb6d672a0")]
    [InlineData("0x11ef45694dcc5def3378f65f00259cbc0b4e8211")]
    public void KnownFraudsAreBlockedEvenWhenRenamed(string address) =>
        Assert.True(TokenAuthenticityPolicy.IsBlocked(56, address.ToUpperInvariant(), "Sue", "Other name"));

    [Theory]
    [InlineData("usdt", null)]
    [InlineData(" U S D T ", null)]
    [InlineData("US\u200bDT", null)]
    [InlineData("ＵＳＤＴ", null)]
    [InlineData("Sue", "Tether USD")]
    [InlineData("USDC", null)]
    [InlineData("Sue", "USD Coin")]
    [InlineData("WBNB", null)]
    public void ReservedClaimsRequireCanonicalContract(string symbol, string? name) =>
        Assert.True(TokenAuthenticityPolicy.IsBlocked(56, "0x1111111111111111111111111111111111111111", symbol, name));

    [Theory]
    [InlineData("0x55d398326f99059ff775485246999027b3197955", "USDT", "Tether USD")]
    [InlineData("0x8ac76a51cc950d9822d68b83fe1ad97b32cd580d", "USDC", "USD Coin")]
    [InlineData("0xbb4cdb9cbd36b01bd1cbaebf2de08d9173bc095c", "WBNB", "Wrapped BNB")]
    public void CanonicalContractsAreAccepted(string contract, string symbol, string name)
    {
        Assert.False(TokenAuthenticityPolicy.IsBlocked(56, contract, symbol, name));
        Assert.True(TokenAuthenticityPolicy.IsVerified(56, contract));
    }

    [Fact]
    public void UnknownSueIsRetainedAndRulesAreChainScoped()
    {
        const string address = "0x1111111111111111111111111111111111111111";
        Assert.False(TokenAuthenticityPolicy.IsBlocked(56, address, "Sue", "Sue"));
        Assert.False(TokenAuthenticityPolicy.IsVerified(56, address));
        Assert.False(TokenAuthenticityPolicy.IsBlocked(1, address, "USDT", "Tether USD"));
        Assert.False(TokenAuthenticityPolicy.IsVerified(1, "0x55d398326f99059ff775485246999027b3197955"));
    }
}
