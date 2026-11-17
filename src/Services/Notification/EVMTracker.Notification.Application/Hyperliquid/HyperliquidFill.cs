using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace EVMTracker.Notification.Application.Hyperliquid;

public sealed record HyperliquidFill(
    [property: JsonPropertyName("coin")] string Coin,
    [property: JsonPropertyName("px")] string Price,
    [property: JsonPropertyName("sz")] string Size,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("dir")] string Direction,
    [property: JsonPropertyName("startPosition")] string StartPosition,
    [property: JsonPropertyName("closedPnl")] string ClosedPnl,
    [property: JsonPropertyName("fee")] string Fee,
    [property: JsonPropertyName("feeToken")] string FeeToken,
    [property: JsonPropertyName("hash")] string Hash,
    [property: JsonPropertyName("tid")] long TradeId,
    [property: JsonPropertyName("time")] long Time)
{
    public bool IsPerpetual => Direction is "Open Long" or "Open Short" or "Close Long" or "Close Short" or "Long > Short" or "Short > Long";

    public Guid Identity(string address, Guid subscriptionId) => new(SHA256.HashData(
        Encoding.UTF8.GetBytes($"hyperliquid:{address.ToLowerInvariant()}:{Coin}:{TradeId}:{subscriptionId:D}"))[..16]);

    public string Render(string address, string? label)
    {
        decimal price = Parse(Price);
        decimal size = Parse(Size);
        if (Side is not ("B" or "A") || price <= 0 || size <= 0 || string.IsNullOrWhiteSpace(Coin) ||
            Hash.Length != 66 || !Hash.StartsWith("0x", StringComparison.Ordinal) || Time < 0 || TradeId < 0)
        {
            throw new InvalidOperationException("Hyperliquid returned invalid perpetual fill data.");
        }
        decimal start = Parse(StartPosition);
        decimal end = start + (Side == "B" ? size : -size);
        decimal pnl = Parse(ClosedPnl);
        string title = Direction switch
        {
            "Open Long" => start == 0 ? "🟢 Open Long" : "🟢 Increase Long",
            "Open Short" => start == 0 ? "🔴 Open Short" : "🔴 Increase Short",
            "Close Long" => end == 0 ? "🔴 Close Long" : "🔴 Partial Close Long",
            "Close Short" => end == 0 ? "🟢 Close Short" : "🟢 Partial Close Short",
            _ => $"🔄 {Direction}",
        };
        string wallet = string.IsNullOrWhiteSpace(label) ? address : label;
        var lines = new List<string>
        {
            $"<b>{Encode(wallet)} · Hyperliquid PERP</b>",
            $"{Encode(title)} {Format(size)} {Encode(Coin)} for ${Format(checked(size * price))} · ${Format(price)} per {Encode(Coin)}",
        };
        if (Direction.StartsWith("Close", StringComparison.Ordinal) || Direction.Contains('>'))
        {
            decimal closedSize = Math.Min(size, Math.Abs(start));
            decimal? entry = closedSize > 0 ? price - ((start > 0 ? 1 : -1) * pnl / closedSize) : null;
            if (entry > 0)
            {
                decimal realizedReturn = pnl / (entry.Value * closedSize) * 100;
                lines.Add($"Realized P&amp;L: ${Format(pnl)} ({realizedReturn.ToString("0.##", CultureInfo.InvariantCulture)}%, before fees)");
                lines.Add($"Closed position average entry: ${Format(entry.Value)} (derived from reported P&amp;L)");
            }
            else
            {
                lines.Add($"Realized P&amp;L: ${Format(pnl)} (before fees)");
            }
        }
        lines.Add($"Fee: {Encode(Fee)} {Encode(FeeToken)}");
        lines.Add(end == 0 ? "Position after fill: closed" : $"Position after fill: {(end > 0 ? "Long" : "Short")} {Format(Math.Abs(end))} {Encode(Coin)}");
        lines.Add($"<a href=\"https://app.hyperliquid.xyz/explorer/tx/{Encode(Hash)}\">Tx hash</a>");
        return string.Join(Environment.NewLine, lines);
    }

    private static decimal Parse(string value) => decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static string Format(decimal value) => value.ToString("0.##################", CultureInfo.InvariantCulture);
    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
