# Dune exchange address labels

Notifications use a bundled snapshot of Dune's `cex_evms.addresses` table, the source of [hildobby's All Known EVM CEX Addresses query](https://dune.com/queries/3237025/5414660). The saved page supplied on 2026-11-17 contains 25 rows and reports 4,957 total rows. Its query is `SELECT * FROM cex_evms.addresses`.

The complete static source was retrieved from Dune's public Spellbook repository at revision `475a7e1db901aeb67539bfa701033eb9b32dcd79`, path `dbt_subprojects/hourly_spellbook/models/_sector/cex/addresses/chains/cex_evms_addresses.sql`. It contains 4,957 unique addresses. Every visible address/name pair in the saved page matches the source. The full cached Dune query result was not exported, so this is a pinned source-table snapshot, with its own revision and checksum recorded in the catalog.

## Behavior

- `distinct_name` supplies the displayed name, for example `Binance Withdrawals 1`.
- The monitored wallet's manual alias takes priority, including when it appears on the From/To line.
- Both sender and recipient receive catalog names when known. Unknown addresses retain shortened text and explorer links.
- Matching is case-insensitive. The source table provides EVM-wide attribution without chain IDs; those names apply across configured EVM networks. They are source attributions, not chain-specific ownership verification.
- Names are HTML-escaped before Telegram rendering. The raw addresses and transfer identities stay intact.
- The resolved monitored-wallet name is saved with the notification, preserving its name in later reorganization corrections.
- The catalog is loaded once into a singleton lookup. No database growth, Dune API calls, or network lookup is introduced while processing transfers.

## Refresh and deployment

Run from the repository root (no API key required):

```powershell
./scripts/import-dune-address-labels.ps1
```

Use `-Revision <full-commit-sha>` to deliberately update the pinned revision, and optionally `-SavedHtmlPath <path>` to verify visible rows against a saved Dune table. The importer rejects unparsed SQL rows, duplicate addresses, or a mismatch with the saved table before writing output. Review the generated JSON diff and rerun Notification unit/integration tests after an update.

The JSON is embedded in the Notification Infrastructure assembly and is included automatically in published Docker images. Rebuild/restart the Notification worker to activate a new snapshot:

```powershell
docker compose up --detach --build --no-deps notification-worker
```

Only newly prepared delivery requests receive updated labels; queued and historical messages retain their original text. No database migration or additional secret is required.

## Attribution and license

Credit: Dune Analytics Spellbook, hildobby, soispoke, and the contributors recorded per entry. The source license is preserved alongside the catalog as `DUNE-SPELLBOOK-LICENSE.txt` and copied into published output. The source is distributed under Business Source License 1.1 with its stated Additional Use Grant and change date; retain and review that license before production redistribution. This integration is for the thesis project.
