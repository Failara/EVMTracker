# Hyperliquid perpetual monitoring

HyperCore perpetual fills require Hyperliquid's public `POST https://api.hyperliquid.xyz/info` API; they are not ERC-20 transfer logs and cannot be reconstructed from HyperEVM logs. Opt in with `/add hyperliquid <account-address> [label]`. Use the actual account/subaccount address, not an agent signing wallet. The internal subscription network ID is 1337; HyperEVM remains a separate EVM network (999).

`HyperliquidMonitoring:Enabled` controls polling after applying the database migration. Defaults: enabled, ten-second poll, one-minute initial lookback, twenty pages per subscription per poll. No API key is needed and only subscriptions explicitly added with the `hyperliquid` network cause API requests. Existing subscriptions resume from their durable cursor; newly tracked subscriptions start near the present to avoid historical-alert floods.

The worker requests unaggregated `userFillsByTime` fills and emits open/increase long, open/increase short, partial/full close, and position flip messages. Spot buys/sells are excluded. Notifications include fill size, fill notional, execution price, reported realized P&L before fees, fee amount/currency, remaining signed position calculated from that fill's `startPosition` and side, and explorer transaction link. For closing fills the previous average entry is derived from reported closed P&L and closed size (`price - pnl/size` for longs, `price + pnl/size` for shorts); displayed return is unlevered P&L divided by closed entry notional, before fees. An increase's historical entry and current mark-to-market position value are omitted because a fill alone cannot establish them. Flips use the starting position as closed size.

Source: [official Hyperliquid info endpoint](https://hyperliquid.gitbook.io/hyperliquid-docs/for-developers/api/info-endpoint). Historical API availability is limited (currently only the most recent 10,000 fills); prolonged downtime may require external reconciliation.

## Durability and limits

Each subscription owns a cursor. A deterministic identity over subscription/account/coin/trade ID prevents repeated logical deliveries. The processed-fill marker, Telegram outbox row, and cursor advance commit atomically, so crashes retry safely through the existing durable outbox/Telegram ledger. Time-range pages retain the final timestamp inclusively; timestamp saturation fails loudly instead of skipping unseen fills. HTTP errors retain the cursor for the next poll. Provider rate limits therefore delay delivery rather than lose a committed page.

Processed-fill markers are retained for thirty days. A cursor older than that stops for operator reconciliation, protecting the deduplication boundary. A watchlist removal stops future polling; cursor rows contain only subscription IDs and timestamps. Each subscription adds one cursor row; processed receipts add a GUID and timestamp per relevant fill. Raw API responses are never stored. Telegram outbox retention uses existing service settings.

Run a single Notification poller instance for this initial deployment. Unique receipt/outbox identities prevent duplicate logical commit if accidentally run concurrently, but distributed leases are not implemented. Retry failures are logged; no claims are made of recovering fills older than the provider's finite retention window.
