using System.Globalization;
using System.Text;

namespace EVMTracker.Notification.Application.Transfers;

public static class TokenAuthenticityPolicy
{
    private static readonly Dictionary<string, string> BscReservedNames = new(StringComparer.Ordinal)
    {
        ["USDT"] = "0x55d398326f99059ff775485246999027b3197955",
        ["TETHER"] = "0x55d398326f99059ff775485246999027b3197955",
        ["TETHERUSD"] = "0x55d398326f99059ff775485246999027b3197955",
        ["BINANCEPEGTETHERUSD"] = "0x55d398326f99059ff775485246999027b3197955",
        ["USDC"] = "0x8ac76a51cc950d9822d68b83fe1ad97b32cd580d",
        ["USDCOIN"] = "0x8ac76a51cc950d9822d68b83fe1ad97b32cd580d",
        ["BINANCEPEGUSDCOIN"] = "0x8ac76a51cc950d9822d68b83fe1ad97b32cd580d",
        ["WBNB"] = "0xbb4cdb9cbd36b01bd1cbaebf2de08d9173bc095c",
        ["WRAPPEDBNB"] = "0xbb4cdb9cbd36b01bd1cbaebf2de08d9173bc095c",
    };

    public static bool IsBlocked(long chainId, string contract, string? symbol, string? name)
    {
        if (chainId != 56) { return false; }
        if (IsKnownBlockedContract(chainId, contract)) { return true; }
        return Conflicts(symbol, contract) || Conflicts(name, contract);
    }

    public static bool IsKnownBlockedContract(long chainId, string contract) => chainId == 56 &&
        (string.Equals(contract, "0x38f06e14fdc2014fde8f7a53c0000ccbb6d672a0", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(contract, "0x11ef45694dcc5def3378f65f00259cbc0b4e8211", StringComparison.OrdinalIgnoreCase));

    public static bool IsVerified(long chainId, string contract) => chainId == 56 &&
        BscReservedNames.Values.Contains(contract, StringComparer.OrdinalIgnoreCase);

    private static bool Conflicts(string? claim, string contract) =>
        BscReservedNames.TryGetValue(Normalize(claim), out string? expected) &&
        !string.Equals(contract, expected, StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value)) { return string.Empty; }
        var normalized = new StringBuilder();
        foreach (Rune character in value.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            if (!Rune.IsWhiteSpace(character) && Rune.GetUnicodeCategory(character) != UnicodeCategory.Format)
            {
                normalized.Append(Rune.ToUpperInvariant(character).ToString());
            }
        }
        return normalized.ToString();
    }
}
