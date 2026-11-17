namespace EVMTracker.Contracts.Transfers;

public sealed record TransactionActivityObservedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    long ChainId,
    string TransactionHash,
    string BlockHash,
    bool HasSwapEvent,
    IReadOnlyList<Erc20TransferObservedV1> Transfers) : ITransferIntegrationEvent
{
    public string EventType => TransferEventTypes.TransactionActivityObservedV1;

    public int EventVersion => 1;
}
