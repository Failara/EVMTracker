using System.Net.Http.Json;
using EVMTracker.Notification.Application.Hyperliquid;

namespace EVMTracker.Notification.Infrastructure.Hyperliquid;

public sealed class HyperliquidClient(HttpClient httpClient)
{
    public async Task<IReadOnlyList<HyperliquidFill>> GetFillsAsync(string address, long start, long end, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient.PostAsJsonAsync(
            "info", new { type = "userFillsByTime", user = address, startTime = start, endTime = end, aggregateByTime = false }, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<HyperliquidFill[]>(cancellationToken).ConfigureAwait(false)
            ?? throw new System.Text.Json.JsonException("Hyperliquid returned null instead of a fill array.");
    }
}
