using System.Text.Json;
using EVMTracker.Contracts;
using EVMTracker.Contracts.Notifications;
using EVMTracker.Contracts.Transfers;
using EVMTracker.Contracts.Watchlists;
using EVMTracker.Messaging.Publishing;
using EVMTracker.Notification.Application.Transfers;
using EVMTracker.Notification.Domain.Notifications;
using EVMTracker.Notification.Infrastructure.AddressLabels;
using EVMTracker.Notification.Infrastructure.Persistence;
using EVMTracker.Notification.Infrastructure.Persistence.Configurations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace EVMTracker.Notification.IntegrationTests;

public sealed class TransferMatchingTests
{
    private static readonly JsonSerializerOptions SerializerOptions =
        new(JsonSerializerDefaults.Web);

    private const string MonitoredAddress =
        "0x2222222222222222222222222222222222222222";
    private const string OtherAddress =
        "0x1111111111111111111111111111111111111111";
    private static readonly DateTimeOffset OccurredAt =
        new(2026, 8, 27, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(OtherAddress, MonitoredAddress, TransferDirection.Incoming)]
    [InlineData(MonitoredAddress, OtherAddress, TransferDirection.Outgoing)]
    [InlineData(MonitoredAddress, MonitoredAddress, TransferDirection.Self)]
    public async Task ParticipantMatchCreatesNotificationWithCorrectDirection(
        string fromAddress,
        string toAddress,
        TransferDirection expectedDirection)
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        TransferEventProcessor processor = CreateProcessor(database.Context);

        TransferProcessingResult result = await processor.ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), fromAddress, toAddress),
            CancellationToken.None);

        Assert.Equal(new TransferProcessingResult(1, 1), result);
        var notification = await database.Context.TransferNotifications.SingleAsync();
        Assert.Equal(expectedDirection, notification.Direction);
        Assert.Equal("1.2345", notification.DisplayAmount);
        Assert.Equal("Ethereum", notification.NetworkName);
        var outbox = await database.Context.OutboxMessages.SingleAsync();
        Assert.Equal("notifications.telegram-delivery-requested.v1", outbox.EventType);
        Assert.Equal(notification.SourceEventId, outbox.CausationId);
        TelegramDeliveryRequestedV1 delivery = JsonSerializer.Deserialize<
            TelegramDeliveryRequestedV1>(
                outbox.Payload,
                SerializerOptions)!;
        Assert.Equal("HTML", delivery.ParseMode);
        Assert.Contains(
            "https://etherscan.io/tx/",
            delivery.Message,
            StringComparison.Ordinal);
        Assert.Contains("Confirmed", delivery.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnrelatedTransferIsIgnoredButMarkedAsConsumed()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        TransferEventProcessor processor = CreateProcessor(database.Context);

        TransferProcessingResult result = await processor.ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, TokenAddress),
            CancellationToken.None);

        Assert.Equal(new TransferProcessingResult(0, 0), result);
        Assert.Equal(0, await database.Context.TransferNotifications.CountAsync());
        Assert.Equal(0, await database.Context.OutboxMessages.CountAsync());
        Assert.Equal(2, await database.Context.InboxMessages.CountAsync());
    }

    [Fact]
    public async Task MultipleSubscriptionsCreateSeparateUserNotifications()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 43, 85);
        TransferEventProcessor processor = CreateProcessor(database.Context);

        TransferProcessingResult result = await processor.ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress),
            CancellationToken.None);

        Assert.Equal(new TransferProcessingResult(2, 2), result);
        Assert.Equal(2, await database.Context.TransferNotifications.CountAsync());
        Assert.Equal(2, await database.Context.OutboxMessages.CountAsync());
        Assert.Equal(
            [84L, 85L],
            await database.Context.TransferNotifications
                .OrderBy(record => record.TelegramChatId)
                .Select(record => record.TelegramChatId)
                .ToArrayAsync());
    }

    [Fact]
    public async Task DuplicateBrokerDeliveryDoesNotDuplicateLogicalNotification()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        TransferEventProcessor processor = CreateProcessor(database.Context);
        TransferIntegrationEventEnvelope envelope = CreateTransferEnvelope(
            Guid.NewGuid(),
            OtherAddress,
            MonitoredAddress);

        TransferProcessingResult first = await processor.ProcessAsync(
            envelope,
            CancellationToken.None);
        TransferProcessingResult duplicate = await processor.ProcessAsync(
            envelope,
            CancellationToken.None);
        TransferProcessingResult alternateEventIdentity = await processor.ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress),
            CancellationToken.None);

        Assert.Equal(1, first.CreatedNotifications);
        Assert.Equal(0, duplicate.CreatedNotifications);
        Assert.Equal(0, alternateEventIdentity.CreatedNotifications);
        Assert.Equal(1, await database.Context.TransferNotifications.CountAsync());
        Assert.Equal(1, await database.Context.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task ModelDefinesStableLogicalNotificationConstraint()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        string[] indexNames = database.Context.Model
            .FindEntityType(
                "EVMTracker.Notification.Infrastructure.Persistence.Entities.TransferNotificationRecord")!
            .GetIndexes()
            .Select(index => index.GetDatabaseName())
            .OfType<string>()
            .ToArray();

        Assert.Contains(
            TransferNotificationRecordConfiguration.UniqueLogicalNotificationConstraintName,
            indexNames);
    }

    [Fact]
    public async Task PublishedNotificationBecomesOrphanedAndCreatesOneCorrection()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        TransferEventProcessor processor = CreateProcessor(database.Context);
        TransferIntegrationEventEnvelope observed = CreateTransferEnvelope(
            Guid.NewGuid(),
            OtherAddress,
            MonitoredAddress);
        await processor.ProcessAsync(observed, CancellationToken.None);
        var originalOutbox = await database.Context.OutboxMessages
            .SingleAsync(message => message.EventType ==
                "notifications.telegram-delivery-requested.v1");
        originalOutbox.ProcessedAtUtc = OccurredAt.AddSeconds(1);
        await database.Context.SaveChangesAsync();
        TransferIntegrationEventEnvelope orphan = CreateOrphanEnvelope(Guid.NewGuid());
        var orphanProcessor = new TransferOrphanProcessor(
            new TransferOrphanStore(database.Context, new TestNetworkResolver()));

        OrphanProcessingResult first = await orphanProcessor.ProcessAsync(
            orphan,
            CancellationToken.None);
        OrphanProcessingResult duplicate = await orphanProcessor.ProcessAsync(
            orphan,
            CancellationToken.None);

        Assert.Equal(new OrphanProcessingResult(1, 1, 0), first);
        Assert.Equal(new OrphanProcessingResult(0, 0, 0), duplicate);
        var notification = await database.Context.TransferNotifications.SingleAsync();
        Assert.True(notification.IsOrphaned);
        Assert.NotNull(notification.CorrectionDeliveryEventId);
        Assert.Equal(2, await database.Context.OutboxMessages.CountAsync());
        var correction = await database.Context.OutboxMessages
            .SingleAsync(message => message.Id == notification.CorrectionDeliveryEventId);
        Assert.Contains("reorganization correction", correction.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PendingAlertIsCancelledWithoutSendingCorrection()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        await CreateProcessor(database.Context).ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress),
            CancellationToken.None);
        var orphanProcessor = new TransferOrphanProcessor(
            new TransferOrphanStore(database.Context, new TestNetworkResolver()));

        OrphanProcessingResult result = await orphanProcessor.ProcessAsync(
            CreateOrphanEnvelope(Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(new OrphanProcessingResult(1, 0, 1), result);
        var original = await database.Context.OutboxMessages.SingleAsync();
        Assert.NotNull(original.DeadLetteredAtUtc);
        Assert.Equal(1, await database.Context.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task ReobservedTransferReactivatesLogicalNotification()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        TransferEventProcessor observedProcessor = CreateProcessor(database.Context);
        await observedProcessor.ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress),
            CancellationToken.None);
        var original = await database.Context.OutboxMessages.SingleAsync();
        original.ProcessedAtUtc = OccurredAt.AddSeconds(1);
        await database.Context.SaveChangesAsync();
        await new TransferOrphanProcessor(
                new TransferOrphanStore(database.Context, new TestNetworkResolver()))
            .ProcessAsync(CreateOrphanEnvelope(Guid.NewGuid()), CancellationToken.None);
        string replacementBlockHash =
            "0xcccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc";

        TransferProcessingResult result = await observedProcessor.ProcessAsync(
            CreateTransferEnvelope(
                Guid.NewGuid(),
                OtherAddress,
                MonitoredAddress,
                replacementBlockHash,
                101),
            CancellationToken.None);

        Assert.Equal(1, result.CreatedNotifications);
        var notification = await database.Context.TransferNotifications.SingleAsync();
        Assert.False(notification.IsOrphaned);
        Assert.Equal(replacementBlockHash, notification.BlockHash);
        Assert.Equal(3, await database.Context.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task OrphanTombstoneSuppressesLateObservedEvent()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        await new TransferOrphanProcessor(
                new TransferOrphanStore(database.Context, new TestNetworkResolver()))
            .ProcessAsync(CreateOrphanEnvelope(Guid.NewGuid()), CancellationToken.None);

        TransferProcessingResult result = await CreateProcessor(database.Context).ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress),
            CancellationToken.None);

        Assert.Equal(0, result.CreatedNotifications);
        Assert.Equal(0, await database.Context.TransferNotifications.CountAsync());
        Assert.Equal(0, await database.Context.OutboxMessages.CountAsync());
        Assert.Equal(1, await database.Context.OrphanedTransfers.CountAsync());
    }

    [Fact]
    public async Task CatalogEnrichmentIsPersistedInDeliveryOutbox()
    {
        const string binance = "0xeb2d2f1b8c558a40207669291fda468e50c8a0bb";
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), binance, 42, 84, label: null);
        var processor = new TransferEventProcessor(
            new WatchlistProjectionStore(database.Context),
            new TransferNotificationStore(database.Context),
            new TestNetworkResolver(),
            new DuneAddressLabelProvider());

        await processor.ProcessAsync(
            CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, binance), CancellationToken.None);

        var stored = await database.Context.TransferNotifications.SingleAsync();
        Assert.Equal("Binance Withdrawals 1", stored.Label);
        var outbox = await database.Context.OutboxMessages.SingleAsync();
        TelegramDeliveryRequestedV1 delivery = JsonSerializer.Deserialize<TelegramDeliveryRequestedV1>(
            outbox.Payload, SerializerOptions)!;
        Assert.Contains("Binance Withdrawals 1", delivery.Message, StringComparison.Ordinal);
        Assert.Contains($"https://etherscan.io/address/{binance}", delivery.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransactionActivityIsDeduplicatedAndCorrectedAfterReorganization()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        TransferIntegrationEventEnvelope observed = CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress);
        Erc20TransferObservedV1 transfer = observed.Payload.Deserialize<Erc20TransferObservedV1>(SerializerOptions)!;
        var activity = new TransactionActivityObservedV1(Guid.NewGuid(), OccurredAt, 1,
            transfer.TransactionHash, transfer.BlockHash, false, [transfer]);
        IntegrationEventEnvelope raw = IntegrationEventEnvelopeFactory.Create(activity);
        var envelope = new TransferIntegrationEventEnvelope(raw.EventId, raw.EventType, raw.EventVersion,
            raw.OccurredAt, raw.CorrelationId, raw.CausationId, raw.Payload);
        var processor = new TransactionActivityProcessor(new WatchlistProjectionStore(database.Context),
            new TransferNotificationStore(database.Context), new TestNetworkResolver());
        Assert.Equal(1, (await processor.ProcessAsync(envelope, CancellationToken.None)).CreatedNotifications);
        Assert.Equal(0, (await processor.ProcessAsync(envelope, CancellationToken.None)).CreatedNotifications);
        var outbox = await database.Context.OutboxMessages.SingleAsync();
        outbox.ProcessedAtUtc = OccurredAt;
        await database.Context.SaveChangesAsync();
        var orphan = new TransferOrphanProcessor(new TransferOrphanStore(database.Context, new TestNetworkResolver()));
        Assert.Equal(1, (await orphan.ProcessAsync(CreateOrphanEnvelope(Guid.NewGuid()), CancellationToken.None)).CorrectionsCreated);
        Assert.True((await database.Context.TransferNotifications.SingleAsync()).IsOrphaned);
    }

    [Fact]
    public async Task LateTransactionActivityIsSuppressedByOrphanTombstone()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedSubscriptionAsync(database.Context, Guid.NewGuid(), MonitoredAddress, 42, 84);
        await new TransferOrphanProcessor(new TransferOrphanStore(database.Context, new TestNetworkResolver()))
            .ProcessAsync(CreateOrphanEnvelope(Guid.NewGuid()), CancellationToken.None);
        Erc20TransferObservedV1 transfer = CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress)
            .Payload.Deserialize<Erc20TransferObservedV1>(SerializerOptions)!;
        IntegrationEventEnvelope raw = IntegrationEventEnvelopeFactory.Create(new TransactionActivityObservedV1(
            Guid.NewGuid(), OccurredAt, 1, transfer.TransactionHash, transfer.BlockHash, true, [transfer]));
        var envelope = new TransferIntegrationEventEnvelope(raw.EventId, raw.EventType, raw.EventVersion,
            raw.OccurredAt, raw.CorrelationId, raw.CausationId, raw.Payload);
        var processor = new TransactionActivityProcessor(new WatchlistProjectionStore(database.Context),
            new TransferNotificationStore(database.Context), new TestNetworkResolver());
        Assert.Equal(0, (await processor.ProcessAsync(envelope, CancellationToken.None)).CreatedNotifications);
        Assert.Empty(await database.Context.TransferNotifications.ToArrayAsync());
    }

    [Theory]
    [InlineData("0x38f06e14fdc2014fde8f7a53c0000ccbb6d672a0")]
    [InlineData("0x11ef45694dcc5def3378f65f00259cbc0b4e8211")]
    public async Task LegacyQueuedFraudIsAcknowledgedWithoutAlert(string token)
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedBscSubscriptionAsync(database.Context);
        TransferIntegrationEventEnvelope envelope = CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress);
        Erc20TransferObservedV1 transfer = envelope.Payload.Deserialize<Erc20TransferObservedV1>(SerializerOptions)!;
        envelope = envelope with
        {
            Payload = JsonSerializer.SerializeToElement(transfer with
            {
                ChainId = 56,
                TokenContract = token,
                TokenSymbol = "USDT",
                TokenName = "Tether USD",
            }, SerializerOptions)
        };
        var processor = CreateProcessor(database.Context);
        Assert.Equal(0, (await processor.ProcessAsync(envelope, CancellationToken.None)).CreatedNotifications);
        Assert.Empty(await database.Context.OutboxMessages.ToArrayAsync());
        Assert.True(await database.Context.InboxMessages.AnyAsync(item => item.EventId == envelope.EventId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedActivityRetainsSueButSuppressesFraudAndSwapClaim(bool onlyFraud)
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedBscSubscriptionAsync(database.Context);
        Erc20TransferObservedV1 seed = CreateTransferEnvelope(Guid.NewGuid(), OtherAddress, MonitoredAddress)
            .Payload.Deserialize<Erc20TransferObservedV1>(SerializerOptions)!;
        Erc20TransferObservedV1 sue = seed with { ChainId = 56, TokenSymbol = "Sue", TokenName = "Sue" };
        Erc20TransferObservedV1 fake = sue with
        {
            EventId = Guid.NewGuid(),
            TokenContract = "0x38f06e14fdc2014fde8f7a53c0000ccbb6d672a0",
            TokenSymbol = "USDT",
            TokenName = "Tether USD",
            FromAddress = MonitoredAddress,
            ToAddress = OtherAddress,
            LogIndex = sue.LogIndex + 1,
        };
        IntegrationEventEnvelope raw = IntegrationEventEnvelopeFactory.Create(new TransactionActivityObservedV1(
            Guid.NewGuid(), OccurredAt, 56, sue.TransactionHash, sue.BlockHash, true, onlyFraud ? [fake] : [sue, fake]));
        var envelope = new TransferIntegrationEventEnvelope(raw.EventId, raw.EventType, raw.EventVersion,
            raw.OccurredAt, raw.CorrelationId, raw.CausationId, raw.Payload);
        var processor = new TransactionActivityProcessor(new WatchlistProjectionStore(database.Context),
            new TransferNotificationStore(database.Context), new TestNetworkResolver());
        int created = (await processor.ProcessAsync(envelope, CancellationToken.None)).CreatedNotifications;
        if (onlyFraud)
        {
            Assert.Equal(0, created);
            Assert.Empty(await database.Context.OutboxMessages.ToArrayAsync());
            Assert.True(await database.Context.InboxMessages.AnyAsync(item => item.EventId == envelope.EventId));
            return;
        }
        Assert.Equal(1, created);
        var outbox = await database.Context.OutboxMessages.SingleAsync();
        string message = JsonSerializer.Deserialize<TelegramDeliveryRequestedV1>(outbox.Payload, SerializerOptions)!.Message;
        Assert.Contains("Sue", message, StringComparison.Ordinal);
        Assert.Contains("Unverified token", message, StringComparison.Ordinal);
        Assert.Contains(sue.TokenContract, message, StringComparison.Ordinal);
        Assert.Contains("Suspect token legs suppressed", message, StringComparison.Ordinal);
        Assert.DoesNotContain("🔀 Swap", message, StringComparison.Ordinal);
        Assert.DoesNotContain(fake.TokenContract, message, StringComparison.Ordinal);
        Assert.DoesNotContain("USDT", message, StringComparison.Ordinal);
    }

    private static async Task SeedBscSubscriptionAsync(NotificationDbContext context)
    {
        Guid eventId = Guid.NewGuid();
        await new WatchlistProjectionStore(context).ApplyAddedAsync(eventId, OccurredAt,
            new AddressAddedV1(eventId, OccurredAt, Guid.NewGuid(), 42, 84, MonitoredAddress, "Wallet", [56]),
            CancellationToken.None);
    }

    private const string TokenAddress =
        "0x9999999999999999999999999999999999999999";

    private static TransferEventProcessor CreateProcessor(NotificationDbContext context) =>
        new(
            new WatchlistProjectionStore(context),
            new TransferNotificationStore(context),
            new TestNetworkResolver());

    private static async Task SeedSubscriptionAsync(
        NotificationDbContext context,
        Guid subscriptionId,
        string address,
        long userId,
        long chatId,
        string? label = "Treasury")
    {
        var store = new WatchlistProjectionStore(context);
        Guid eventId = Guid.NewGuid();
        await store.ApplyAddedAsync(
            eventId,
            OccurredAt,
            new AddressAddedV1(
                eventId,
                OccurredAt,
                subscriptionId,
                userId,
                chatId,
                address,
                label,
                [1]),
            CancellationToken.None);
    }

    private static TransferIntegrationEventEnvelope CreateTransferEnvelope(
        Guid eventId,
        string fromAddress,
        string toAddress,
        string blockHash =
            "0xbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
        long blockNumber = 100)
    {
        var transfer = new Erc20TransferObservedV1(
            eventId,
            OccurredAt,
            1,
            TokenAddress,
            fromAddress,
            toAddress,
            "1234500",
            "USDC",
            "USD Coin",
            6,
            "0xaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            blockNumber,
            blockHash,
            3);
        IntegrationEventEnvelope envelope = IntegrationEventEnvelopeFactory.Create(transfer);
        return new TransferIntegrationEventEnvelope(
            envelope.EventId,
            envelope.EventType,
            envelope.EventVersion,
            envelope.OccurredAt,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.Payload);
    }

    private static TransferIntegrationEventEnvelope CreateOrphanEnvelope(Guid eventId)
    {
        var orphan = new Erc20TransferOrphanedV1(
            eventId,
            OccurredAt.AddSeconds(2),
            1,
            "0xaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            3,
            "0xbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        IntegrationEventEnvelope envelope = IntegrationEventEnvelopeFactory.Create(orphan);
        return new TransferIntegrationEventEnvelope(
            envelope.EventId,
            envelope.EventType,
            envelope.EventVersion,
            envelope.OccurredAt,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.Payload);
    }

    private sealed class TestNetworkResolver : INetworkPresentationResolver
    {
        public NetworkPresentation Resolve(long chainId) => new(
            chainId == 1 ? "Ethereum" : $"Chain {chainId}",
            chainId == 1 ? "https://etherscan.io" : null);
    }

    private sealed class TestDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection connection;

        private TestDatabase(SqliteConnection connection, NotificationDbContext context)
        {
            this.connection = connection;
            Context = context;
        }

        public NotificationDbContext Context { get; }

        public static async Task<TestDatabase> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<NotificationDbContext>()
                .UseSqlite(connection)
                .Options;
            var context = new NotificationDbContext(options);
            await context.Database.EnsureCreatedAsync();
            return new TestDatabase(connection, context);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
