using System.Globalization;
using System.Numerics;
using System.Text.Json;
using EVMTracker.Contracts.Transfers;
using EVMTracker.Notification.Application.Transfers;
using EVMTracker.Notification.Domain.Notifications;

namespace EVMTracker.Notification.UnitTests;

public sealed class TransactionActivityTests
{
    [Theory]
    [InlineData("0xc752fbc26b79787108a98a94602ab571dfb6ee32581f388cc203c49d9ca617a7", "15144.705791171883405602", "10.930773638090860783")]
    [InlineData("0x94e8e8525ba6c9b6265f566c22285ae0a53882837440f046ed66f610e77cdf27", "160", "216932.467111875104762524")]
    public void RealSwapIncludesFeeAndTradeLegsInNetAmount(string hash, string spent, string received)
    {
        using JsonDocument fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", hash + ".json")));
        JsonElement receipt = fixture.RootElement.GetProperty("receipt");
        string wallet = receipt.GetProperty("from").GetString()!;
        var transfers = new List<Erc20TransferObservedV1>();
        foreach (JsonElement log in receipt.GetProperty("logs").EnumerateArray())
        {
            JsonElement topics = log.GetProperty("topics");
            if (topics.GetArrayLength() != 3 || topics[0].GetString() != "0xddf252ad1be2c89b69c2b068fc378daa952ba7f163c4a11628f55a4df523b3ef") { continue; }
            string from = "0x" + topics[1].GetString()![^40..];
            string to = "0x" + topics[2].GetString()![^40..];
            if (from != wallet && to != wallet) { continue; }
            string raw = BigInteger.Parse("0" + log.GetProperty("data").GetString()![2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            transfers.Add(new Erc20TransferObservedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, 56,
                log.GetProperty("address").GetString()!, from, to, raw, "TOKEN", null, 18,
                hash, 1, receipt.GetProperty("blockHash").GetString()!, transfers.Count));
        }
        Erc20TransferObservedV1 first = transfers[0];
        TransferNotification notification = TransferNotification.Create(Guid.NewGuid(), Guid.NewGuid(), 1, 1,
            56, "BNB", wallet, "Wallet", TransferDirection.Outgoing, first.TokenContract, first.TokenSymbol,
            null, 18, first.RawValue, first.FromAddress, first.ToAddress, hash, 1, first.BlockHash, 0, DateTimeOffset.UtcNow);
        string rendered = TransactionActivityRenderer.Render(notification, transfers, true, "https://bscscan.com");
        Assert.Contains("🔀 Swap", rendered, StringComparison.Ordinal);
        Assert.Contains(spent + " TOKEN", rendered, StringComparison.Ordinal);
        Assert.Contains(received + " TOKEN", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("🔀 Swap", TransactionActivityRenderer.Render(notification, transfers, false, null), StringComparison.Ordinal);
    }
}
