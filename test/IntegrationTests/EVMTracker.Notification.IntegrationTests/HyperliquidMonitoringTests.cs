using System.Net;
using System.Text;
using EVMTracker.Notification.Application.Watchlists;
using EVMTracker.Notification.Infrastructure.Hyperliquid;
using EVMTracker.Notification.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EVMTracker.Notification.IntegrationTests;

public sealed class HyperliquidMonitoringTests
{
    [Fact]
    public async Task RepeatedFillCommitsOnceAndRestartRetainsCursor()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var handler = new FillHandler();
        var services = new ServiceCollection();
        services.AddDbContext<NotificationDbContext>(options => options.UseSqlite(connection));
        services.AddSingleton(new HyperliquidClient(new HttpClient(handler) { BaseAddress = new Uri("https://api.hyperliquid.xyz/") }));
        using ServiceProvider provider = services.BuildServiceProvider();
        using (IServiceScope scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.EnsureCreatedAsync();
        }
        var subscription = new ProjectedWatchlistEntry(Guid.NewGuid(), 1337, 1, 2,
            "0x1111111111111111111111111111111111111111", "Trader", DateTimeOffset.UtcNow);
        var options = Options.Create(new HyperliquidMonitoringOptions());
        var worker = new HyperliquidMonitoringWorker(provider.GetRequiredService<IServiceScopeFactory>(), options,
            NullLogger<HyperliquidMonitoringWorker>.Instance);
        await worker.PollSubscriptionAsync(subscription, CancellationToken.None);
        // Simulate inclusive replay of the same timestamp after a process restart.
        using (IServiceScope scope = provider.CreateScope())
        {
            NotificationDbContext context = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            var cursor = await context.Set<HyperliquidCursor>().SingleAsync();
            cursor.NextTime = handler.Time;
            await context.SaveChangesAsync();
        }
        var restarted = new HyperliquidMonitoringWorker(provider.GetRequiredService<IServiceScopeFactory>(), options,
            NullLogger<HyperliquidMonitoringWorker>.Instance);
        await restarted.PollSubscriptionAsync(subscription, CancellationToken.None);
        using (IServiceScope scope = provider.CreateScope())
        {
            NotificationDbContext context = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            Assert.Single(await context.Set<HyperliquidProcessedFill>().ToListAsync());
            var delivery = await context.OutboxMessages.SingleAsync();
            Assert.Contains("Partial Close Short", delivery.Payload, StringComparison.Ordinal);
            Assert.True((await context.Set<HyperliquidCursor>().SingleAsync()).NextTime > handler.Time);
        }
    }

    [Fact]
    public async Task InvalidFillRollsBackEntirePageIncludingCursor()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddDbContext<NotificationDbContext>(options => options.UseSqlite(connection));
        services.AddSingleton(new HyperliquidClient(new HttpClient(new FillHandler(invalidSecondFill: true)) { BaseAddress = new Uri("https://api.hyperliquid.xyz/") }));
        using ServiceProvider provider = services.BuildServiceProvider();
        using (IServiceScope scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().Database.EnsureCreatedAsync();
        }
        var subscription = new ProjectedWatchlistEntry(Guid.NewGuid(), 1337, 1, 2,
            "0x1111111111111111111111111111111111111111", null, DateTimeOffset.UtcNow);
        var worker = new HyperliquidMonitoringWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new HyperliquidMonitoringOptions()), NullLogger<HyperliquidMonitoringWorker>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => worker.PollSubscriptionAsync(subscription, CancellationToken.None));

        using IServiceScope checkScope = provider.CreateScope();
        NotificationDbContext context = checkScope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        Assert.Empty(await context.Set<HyperliquidProcessedFill>().ToListAsync());
        Assert.Empty(await context.Set<HyperliquidCursor>().ToListAsync());
        Assert.Empty(await context.OutboxMessages.ToListAsync());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task ProviderFailureKeepsCommittedCursorAndCreatesNoDelivery(HttpStatusCode status)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        services.AddDbContext<NotificationDbContext>(options => options.UseSqlite(connection));
        services.AddSingleton(new HyperliquidClient(new HttpClient(new ErrorHandler(status)) { BaseAddress = new Uri("https://api.hyperliquid.xyz/") }));
        using ServiceProvider provider = services.BuildServiceProvider();
        Guid subscriptionId = Guid.NewGuid();
        long nextTime = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds();
        using (IServiceScope setup = provider.CreateScope())
        {
            NotificationDbContext context = setup.ServiceProvider.GetRequiredService<NotificationDbContext>();
            await context.Database.EnsureCreatedAsync();
            context.Set<HyperliquidCursor>().Add(new HyperliquidCursor { SubscriptionId = subscriptionId, NextTime = nextTime });
            await context.SaveChangesAsync();
        }
        var subscription = new ProjectedWatchlistEntry(subscriptionId, 1337, 1, 2,
            "0x1111111111111111111111111111111111111111", null, DateTimeOffset.UtcNow);
        var worker = new HyperliquidMonitoringWorker(provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new HyperliquidMonitoringOptions()), NullLogger<HyperliquidMonitoringWorker>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() => worker.PollSubscriptionAsync(subscription, CancellationToken.None));

        using IServiceScope check = provider.CreateScope();
        NotificationDbContext stored = check.ServiceProvider.GetRequiredService<NotificationDbContext>();
        Assert.Equal(nextTime, (await stored.Set<HyperliquidCursor>().SingleAsync()).NextTime);
        Assert.Empty(await stored.OutboxMessages.ToListAsync());
    }

    private sealed class ErrorHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }

    private sealed class FillHandler(bool invalidSecondFill = false) : HttpMessageHandler
    {
        public long Time { get; } = DateTimeOffset.UtcNow.AddSeconds(-10).ToUnixTimeMilliseconds();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Assert.Contains("userFillsByTime", body, StringComparison.Ordinal);
            string json = $$"""
                [{"coin":"XMR","px":"540.75","sz":"0.17","side":"B","dir":"Close Short","startPosition":"-1.9","closedPnl":"1.05","fee":"0.02","feeToken":"USDC","hash":"0xaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","tid":123,"time":{{Time}}}]
                """;
            if (invalidSecondFill)
            {
                string invalid = json[1..^1].Replace("\"sz\":\"0.17\"", "\"sz\":\"-1\"", StringComparison.Ordinal)
                    .Replace("\"tid\":123", "\"tid\":124", StringComparison.Ordinal);
                json = json[..^1] + "," + invalid + "]";
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
