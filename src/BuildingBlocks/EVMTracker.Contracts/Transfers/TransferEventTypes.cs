namespace EVMTracker.Contracts.Transfers;

public static class TransferEventTypes
{
    public const string TransactionActivityObservedV1 = "transfers.transaction-activity-observed.v1";
    public const string Erc20TransferObservedV1 = "transfers.erc20-observed.v1";
    public const string Erc20TransferOrphanedV1 = "transfers.erc20-orphaned.v1";
}
