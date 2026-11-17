using System.Text.Json;
using EVMTracker.Contracts.Notifications;
using EVMTracker.Notification.Application.Hyperliquid;
using EVMTracker.Notification.Application.Watchlists;
using EVMTracker.Notification.Infrastructure.Persistence;
using EVMTracker.Notification.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EVMTracker.Notification.Infrastructure.Hyperliquid;

internal sealed partial class HyperliquidMonitoringWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<HyperliquidMonitoringOptions> options,
    ILogger<HyperliquidMonitoringWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                IReadOnlyList<ProjectedWatchlistEntry> subscriptions = await scope.ServiceProvider
                    .GetRequiredService<IWatchlistProjectionStore>().ListAsync(stoppingToken).ConfigureAwait(false);
                foreach (ProjectedWatchlistEntry subscription in subscriptions.Where(entry => entry.ChainId == 1337))
                {
                    try
                    {
                        await PollSubscriptionAsync(subscription, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                    {
                        LogSubscriptionFailure(logger, exception);
                    }
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogPollFailure(logger, exception);
            }
            await Task.Delay(options.Value.PollInterval, stoppingToken).ConfigureAwait(false);
        }
    }

    internal async Task PollSubscriptionAsync(ProjectedWatchlistEntry subscription, CancellationToken cancellationToken)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        NotificationDbContext context = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        HyperliquidClient client = scope.ServiceProvider.GetRequiredService<HyperliquidClient>();
        HyperliquidCursor? cursor = await context.Set<HyperliquidCursor>()
            .SingleOrDefaultAsync(record => record.SubscriptionId == subscription.TrackedAddressId, cancellationToken).ConfigureAwait(false);
        long end = DateTimeOffset.UtcNow.AddSeconds(-2).ToUnixTimeMilliseconds();
        long start = cursor?.NextTime ?? end - (long)options.Value.InitialLookback.TotalMilliseconds;
        if (start < DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeMilliseconds())
        {
            throw new InvalidOperationException("Hyperliquid cursor exceeds retained deduplication history. Reconcile the account before resuming.");
        }
        if (cursor is null)
        {
            cursor = new HyperliquidCursor { SubscriptionId = subscription.TrackedAddressId, NextTime = start };
            context.Set<HyperliquidCursor>().Add(cursor);
        }
        for (int page = 0; page < options.Value.MaximumPagesPerPoll && start <= end; page++)
        {
            IReadOnlyList<HyperliquidFill> fills = await client.GetFillsAsync(subscription.Address, start, end, cancellationToken).ConfigureAwait(false);
            if (fills.Any(fill => fill.Time < start || fill.Time > end))
            {
                throw new InvalidOperationException("Hyperliquid returned a fill outside the requested range.");
            }
            // 500 is the documented general time-range response boundary. Keep the last
            // timestamp inclusive so fills sharing it are never skipped.
            long next = fills.Count >= 500 ? fills.Max(fill => fill.Time) : end + 1;
            if (fills.Count >= 500 && next <= start)
            {
                throw new InvalidOperationException("Hyperliquid timestamp saturation: refusing to skip potentially missing fills. Operator reconciliation is required.");
            }
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var pageIdentities = new HashSet<Guid>();
            foreach (HyperliquidFill fill in fills.Where(fill => fill.IsPerpetual).OrderBy(fill => fill.Time).ThenBy(fill => fill.TradeId))
            {
                Guid identity = fill.Identity(subscription.Address, subscription.TrackedAddressId);
                if (!pageIdentities.Add(identity)) { continue; }
                if (await context.Set<HyperliquidProcessedFill>().AnyAsync(record => record.Id == identity, cancellationToken).ConfigureAwait(false)) { continue; }
                var request = new TelegramDeliveryRequestedV1(identity, DateTimeOffset.FromUnixTimeMilliseconds(fill.Time), identity,
                    subscription.TelegramChatId, fill.Render(subscription.Address, subscription.Label), "HTML");
                context.Set<HyperliquidProcessedFill>().Add(new HyperliquidProcessedFill { Id = identity, Time = fill.Time });
                context.OutboxMessages.Add(new OutboxMessage
                {
                    Id = identity, EventType = request.EventType, EventVersion = request.EventVersion,
                    OccurredAtUtc = request.OccurredAtUtc, CorrelationId = identity,
                    Payload = JsonSerializer.Serialize(request, SerializerOptions),
                });
            }
            cursor.NextTime = next;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            start = next;
        }
        long cutoff = DateTimeOffset.UtcNow.AddDays(-30).ToUnixTimeMilliseconds();
        await context.Set<HyperliquidProcessedFill>().Where(fill => fill.Time < cutoff)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hyperliquid subscription polling failed; durable cursor retained.")]
    private static partial void LogSubscriptionFailure(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hyperliquid monitoring poll failed.")]
    private static partial void LogPollFailure(ILogger logger, Exception exception);
}
