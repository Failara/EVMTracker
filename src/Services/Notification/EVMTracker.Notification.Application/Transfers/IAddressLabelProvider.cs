namespace EVMTracker.Notification.Application.Transfers;

public interface IAddressLabelProvider
{
    string? Resolve(long chainId, string address);
}
