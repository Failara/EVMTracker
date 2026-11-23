using System.Globalization;
using System.Net;
using System.Numerics;
using EVMTracker.Contracts.Transfers;
using EVMTracker.Notification.Domain.Notifications;

namespace EVMTracker.Notification.Application.Transfers;

public static class TransactionActivityRenderer
{
    public static string Render(TransferNotification notification, IReadOnlyList<Erc20TransferObservedV1> transfers,
        bool hasSwapEvent, string? explorer, IAddressLabelProvider? labels = null, bool suppressedLegs = false)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(transfers);
        string wallet = notification.MonitoredAddress;
        bool Same(string address) => string.Equals(address, wallet, StringComparison.OrdinalIgnoreCase);
        var flows = transfers.GroupBy(transfer => transfer.TokenContract, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Token = group.First(),
                Net = group.Aggregate(BigInteger.Zero, (sum, transfer) => sum +
                    (Same(transfer.ToAddress) ? BigInteger.Parse(transfer.RawValue, CultureInfo.InvariantCulture) : BigInteger.Zero) -
                    (Same(transfer.FromAddress) ? BigInteger.Parse(transfer.RawValue, CultureInfo.InvariantCulture) : BigInteger.Zero)),
            }).ToArray();
        var outgoing = flows.Where(flow => flow.Net < 0).ToArray();
        var incoming = flows.Where(flow => flow.Net > 0).ToArray();
        bool swap = hasSwapEvent && outgoing.Length == 1 && incoming.Length == 1;
        string Amount(BigInteger raw, int? decimals) => TokenAmountFormatter.Format(BigInteger.Abs(raw).ToString(CultureInfo.InvariantCulture), decimals);
        string Encode(string value) => WebUtility.HtmlEncode(value.Length <= 120 ? value : value[..120] + "…");
        string Link(string text, string address, string resource = "address") => string.IsNullOrWhiteSpace(explorer)
            ? Encode(text) : $"<a href=\"{Encode(explorer.TrimEnd('/') + "/" + resource + "/" + address)}\">{Encode(text)}</a>";
        string Name(string address) => (Same(address) ? notification.Label : labels?.Resolve(notification.ChainId, address))
            ?? (address.Length > 14 ? address[..8] + "…" + address[^6..] : address);
        var lines = new List<string>
        {
            $"<b>{Encode(Name(wallet))}</b> · {Encode(notification.NetworkName)}",
        };
        if (suppressedLegs) { lines.Add("Suspect token legs suppressed; remaining activity shown below."); }
        if (swap)
        {
            var sold = outgoing[0];
            var bought = incoming[0];
            lines.Add($"🔀 Swap <b>{Encode(Amount(sold.Net, sold.Token.TokenDecimals))} {Encode(sold.Token.TokenSymbol)}</b> for <b>{Encode(Amount(bought.Net, bought.Token.TokenDecimals))} {Encode(bought.Token.TokenSymbol)}</b>");
            if (sold.Token.TokenDecimals is not null && bought.Token.TokenDecimals is not null &&
                decimal.TryParse(Amount(sold.Net, sold.Token.TokenDecimals), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal soldAmount) &&
                decimal.TryParse(Amount(bought.Net, bought.Token.TokenDecimals), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal boughtAmount) &&
                soldAmount > 0 && boughtAmount <= decimal.MaxValue * Math.Min(soldAmount, 1m))
            {
                lines.Add($"Execution: {(boughtAmount / soldAmount).ToString("0.############", CultureInfo.InvariantCulture)} {Encode(bought.Token.TokenSymbol)} per #{Encode(sold.Token.TokenSymbol)}");
            }
        }
        else
        {
            lines.Add(transfers.Count == 1 ? "<b>ERC-20 transfer</b>" : "<b>Transaction activity</b>");
        }

        foreach (Erc20TransferObservedV1 transfer in transfers)
        {
            if (lines.Sum(line => line.Length + Environment.NewLine.Length) > 2500)
            {
                lines.Add("Additional transfer legs omitted; inspect the transaction for full details.");
                break;
            }
            string amount = TokenAmountFormatter.Format(transfer.RawValue, transfer.TokenDecimals);
            string tokenIdentity = $" · Contract: {Link(transfer.TokenContract, transfer.TokenContract, "token")}" +
                (TokenAuthenticityPolicy.IsVerified(notification.ChainId, transfer.TokenContract) ? string.Empty : " · Unverified token");
            if (Same(transfer.FromAddress))
            {
                lines.Add($"Sent: {Encode(amount)} {Encode(transfer.TokenSymbol)} · To: {Link(Name(transfer.ToAddress), transfer.ToAddress)}{tokenIdentity}");
            }
            if (Same(transfer.ToAddress))
            {
                lines.Add($"Received: {Encode(amount)} {Encode(transfer.TokenSymbol)} · From: {Link(Name(transfer.FromAddress), transfer.FromAddress)}{tokenIdentity}");
            }
        }
        lines.Add(Link("Tx hash", notification.TransactionHash, "tx") + " · Confirmed");
        return string.Join(Environment.NewLine, lines);
    }
}
