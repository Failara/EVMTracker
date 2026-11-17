using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EVMTracker.Notification.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddHyperliquidMonitoring : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "hyperliquid_cursors",
            schema: "notification",
            columns: table => new
            {
                SubscriptionId = table.Column<Guid>(type: "uuid", nullable: false),
                NextTime = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_hyperliquid_cursors", x => x.SubscriptionId);
            });

        migrationBuilder.CreateTable(
            name: "hyperliquid_processed_fills",
            schema: "notification",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Time = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_hyperliquid_processed_fills", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_hyperliquid_processed_fills_Time",
            schema: "notification",
            table: "hyperliquid_processed_fills",
            column: "Time");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "hyperliquid_cursors",
            schema: "notification");

        migrationBuilder.DropTable(
            name: "hyperliquid_processed_fills",
            schema: "notification");
    }
}
