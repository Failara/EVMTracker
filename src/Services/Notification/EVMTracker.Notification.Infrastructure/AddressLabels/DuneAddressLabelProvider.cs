using System.Buffers;
using System.Collections.Frozen;
using System.Text.Json;
using EVMTracker.Notification.Application.Transfers;

namespace EVMTracker.Notification.Infrastructure.AddressLabels;

public sealed class DuneAddressLabelProvider : IAddressLabelProvider
{
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");
    private readonly FrozenDictionary<string, string> labels;

    public DuneAddressLabelProvider()
    {
        using Stream stream = typeof(DuneAddressLabelProvider).Assembly.GetManifestResourceStream(
            "EVMTracker.Notification.Infrastructure.AddressLabels.Data.dune-cex-addresses.json")
            ?? throw new InvalidOperationException("The bundled Dune address catalog is missing.");
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement entries = document.RootElement.GetProperty("entries");
        var loaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement entry in entries.EnumerateArray())
        {
            string address = entry.GetProperty("address").GetString() ?? string.Empty;
            string name = entry.GetProperty("name").GetString() ?? string.Empty;
            if (address.Length != 42 || !address.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                address.AsSpan(2).ContainsAnyExcept(HexDigits) ||
                string.IsNullOrWhiteSpace(name) || !loaded.TryAdd(address, name))
            {
                throw new InvalidOperationException("The bundled Dune address catalog contains an invalid or duplicate entry.");
            }
        }

        if (loaded.Count == 0 || loaded.Count != document.RootElement.GetProperty("rowCount").GetInt32())
        {
            throw new InvalidOperationException("The bundled Dune address catalog row count is invalid.");
        }

        labels = loaded.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public int Count => labels.Count;

    // cex_evms.addresses is explicitly EVM-wide and contains no chain column.
    public string? Resolve(long chainId, string address) =>
        chainId > 0 && labels.TryGetValue(address, out string? name) ? name : null;
}
