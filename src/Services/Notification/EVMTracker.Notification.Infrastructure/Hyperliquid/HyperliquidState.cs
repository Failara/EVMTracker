using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EVMTracker.Notification.Infrastructure.Hyperliquid;

internal sealed class HyperliquidCursor
{
    public Guid SubscriptionId { get; set; }
    public long NextTime { get; set; }
}

internal sealed class HyperliquidProcessedFill
{
    public Guid Id { get; set; }
    public long Time { get; set; }
}

internal sealed class HyperliquidCursorConfiguration : IEntityTypeConfiguration<HyperliquidCursor>
{
    public void Configure(EntityTypeBuilder<HyperliquidCursor> builder)
    {
        builder.ToTable("hyperliquid_cursors");
        builder.HasKey(record => record.SubscriptionId);
    }
}

internal sealed class HyperliquidProcessedFillConfiguration : IEntityTypeConfiguration<HyperliquidProcessedFill>
{
    public void Configure(EntityTypeBuilder<HyperliquidProcessedFill> builder)
    {
        builder.ToTable("hyperliquid_processed_fills");
        builder.HasKey(record => record.Id);
        builder.HasIndex(record => record.Time);
    }
}
