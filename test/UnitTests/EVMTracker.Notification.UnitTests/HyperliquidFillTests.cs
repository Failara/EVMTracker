using EVMTracker.Notification.Application.Hyperliquid;

namespace EVMTracker.Notification.UnitTests;

public sealed class HyperliquidFillTests
{
    [Theory]
    [InlineData("Open Long", "0", "B", "Open Long", "Long 0.17")]
    [InlineData("Open Short", "-1.73", "A", "Increase Short", "Short 1.9")]
    [InlineData("Close Short", "-1.9", "B", "Partial Close Short", "Short 1.73")]
    [InlineData("Close Short", "-0.17", "B", "Close Short", "Position after fill: closed")]
    [InlineData("Long > Short", "0.1", "A", "Long &gt; Short", "Short 0.07")]
    public void PerpetualAlertUsesFillTimePosition(string direction, string start, string side, string heading, string remaining)
    {
        HyperliquidFill fill = CreateFill(direction, start, side);
        string text = fill.Render("0x1111111111111111111111111111111111111111", "Ops <wallet>");
        Assert.Contains(heading, text, StringComparison.Ordinal);
        Assert.Contains(remaining, text, StringComparison.Ordinal);
        Assert.Contains("Ops &lt;wallet&gt;", text, StringComparison.Ordinal);
        Assert.Contains("$91.93", text, StringComparison.Ordinal);
        Assert.True(fill.IsPerpetual);
    }

    [Fact]
    public void StableIdentitySeparatesUsersAndIgnoresAddressCase()
    {
        HyperliquidFill fill = CreateFill("Close Short", "-1.9", "B");
        Guid subscription = Guid.NewGuid();
        Assert.Equal(fill.Identity("0xabc", subscription), fill.Identity("0xABC", subscription));
        Assert.NotEqual(fill.Identity("0xabc", subscription), fill.Identity("0xabc", Guid.NewGuid()));
        Assert.Contains("Realized P&amp;L: $1.05 (", fill.Render("0xabc", null), StringComparison.Ordinal);
        Assert.False((fill with { Direction = "Buy" }).IsPerpetual);
    }

    [Fact]
    public void ClosingShortDerivesHistoricalEntryAndUnleveredReturn()
    {
        HyperliquidFill fill = CreateFill("Close Short", "-1.9", "B") with { Price = "540.75", ClosedPnl = "1.054" };
        string message = fill.Render("0xabc", null);
        Assert.Contains("average entry: $546.95", message, StringComparison.Ordinal);
        Assert.Contains("1.13%, before fees", message, StringComparison.Ordinal);
    }

    private static HyperliquidFill CreateFill(string direction, string start, string side) => new(
        "XMR", "540.764705882352941176", "0.17", side, direction, start, "1.05", "0.02", "USDC",
        "0xaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 123, 1763380000000);
}
