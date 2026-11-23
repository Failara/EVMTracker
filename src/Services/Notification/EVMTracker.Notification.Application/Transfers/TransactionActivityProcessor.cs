using System.Text.Json;
using EVMTracker.Contracts.Notifications;
using EVMTracker.Contracts.Transfers;
using EVMTracker.Notification.Application.Watchlists;
using EVMTracker.Notification.Domain.Notifications;

namespace EVMTracker.Notification.Application.Transfers;

public sealed class TransactionActivityProcessor(
    IWatchlistProjectionStore watchlists,
    ITransferNotificationStore store,
    INetworkPresentationResolver networks,
    IAddressLabelProvider? labels = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<TransferProcessingResult> ProcessAsync(TransferIntegrationEventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        TransactionActivityObservedV1 activity = envelope.Payload.Deserialize<TransactionActivityObservedV1>(JsonOptions)
            ?? throw new JsonException("Missing transaction activity payload.");
        if (activity.EventId != envelope.EventId || envelope.EventType != activity.EventType ||
            envelope.EventVersion != 1 || activity.Transfers.Count == 0 ||
            activity.Transfers.Any(transfer => transfer.ChainId != activity.ChainId ||
                transfer.TransactionHash != activity.TransactionHash || transfer.BlockHash != activity.BlockHash))
        {
            throw new JsonException("Inconsistent transaction activity envelope.");
        }

        IReadOnlyList<ProjectedWatchlistEntry> subscriptions = await watchlists.ListAsync(cancellationToken).ConfigureAwait(false);
        var prepared = new List<PreparedTransferNotification>();
        NetworkPresentation network = networks.Resolve(activity.ChainId);
        foreach (ProjectedWatchlistEntry subscription in subscriptions.Where(subscription =>
            subscription.ChainId == activity.ChainId))
        {
            Erc20TransferObservedV1[] walletLegs = activity.Transfers.Where(transfer =>
                string.Equals(transfer.FromAddress, subscription.Address, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(transfer.ToAddress, subscription.Address, StringComparison.OrdinalIgnoreCase))
                .OrderBy(transfer => transfer.LogIndex).ToArray();
            Erc20TransferObservedV1[] legs = walletLegs.Where(transfer => !TokenAuthenticityPolicy.IsBlocked(
                transfer.ChainId, transfer.TokenContract, transfer.TokenSymbol, transfer.TokenName)).ToArray();
            bool suppressedLegs = legs.Length != walletLegs.Length;
            if (legs.Length == 0) { continue; }
            Erc20TransferObservedV1 first = legs[0];
            bool from = string.Equals(first.FromAddress, subscription.Address, StringComparison.OrdinalIgnoreCase);
            bool to = string.Equals(first.ToAddress, subscription.Address, StringComparison.OrdinalIgnoreCase);
            TransferNotification notification = TransferNotification.Create(subscription.TrackedAddressId,
                envelope.EventId, subscription.TelegramUserId, subscription.TelegramChatId, activity.ChainId,
                network.DisplayName, subscription.Address,
                string.IsNullOrWhiteSpace(subscription.Label) ? labels?.Resolve(activity.ChainId, subscription.Address) : subscription.Label,
                from && to ? TransferDirection.Self : from ? TransferDirection.Outgoing : TransferDirection.Incoming,
                first.TokenContract, first.TokenSymbol, first.TokenName, first.TokenDecimals, first.RawValue,
                first.FromAddress, first.ToAddress, first.TransactionHash, first.BlockNumber, first.BlockHash,
                first.LogIndex, envelope.OccurredAt);
            Guid deliveryId = NotificationDeliveryIdentity.CreateTransferDeliveryId(notification.Id, notification.BlockHash);
            prepared.Add(new PreparedTransferNotification(notification, new TelegramDeliveryRequestedV1(
                deliveryId, envelope.OccurredAt, deliveryId, subscription.TelegramChatId,
                TransactionActivityRenderer.Render(notification, legs, activity.HasSwapEvent && !suppressedLegs,
                    network.ExplorerBaseUrl, labels, suppressedLegs), "HTML")));
        }

        int inserted = await store.PersistAsync(envelope, prepared, cancellationToken).ConfigureAwait(false);
        return new TransferProcessingResult(prepared.Count, inserted);
    }
}
