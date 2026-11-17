namespace EVMTracker.Notification.Infrastructure.Hyperliquid;

public sealed class HyperliquidMonitoringOptions
{
    public bool Enabled { get; set; } = true;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan InitialLookback { get; set; } = TimeSpan.FromMinutes(1);
    public int MaximumPagesPerPoll { get; set; } = 20;
}
