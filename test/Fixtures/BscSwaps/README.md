# Public BSC swap fixtures

Read-only JSON-RPC snapshots of the two transaction hashes supplied for swap-alert implementation. Files contain only public transaction, receipt, and ERC-20 metadata responses; no RPC endpoint or credentials are included. Chain ID: 56. Token metadata was queried at `latest`; receipt data is pinned by transaction/block hash.

Both transactions originate from `0x03911b4b6ef3bf729025348b03eb7a872646fde5` and call router `0x5994814f2c4040b863a0125a45de152a8c2a4dec`, selector `0x0c307f76`, with zero native value. All fixture tokens use 18 decimals: Sue (`0x2ab8a4dd2191989ac2898006df350b236d2b7777`), USDT (`0x55d398326f99059ff775485246999027b3197955`), WBNB (`0xbb4cdb9cbd36b01bd1cbaebf2de08d9173bc095c`), USDC (`0x8ac76a51cc950d9822d68b83fe1ad97b32cd580d`).

## Expected wallet totals

| Transaction prefix | Block | Wallet sends | Wallet receives |
| --- | --- | --- | --- |
| `0xc752fbc2` | 133265396 | 15144.705791171883405602 Sue | 10.930773638090860783 USDT |
| `0x94e8e852` | 133265151 | 160 USDT | 216932.467111875104762524 Sue |

The first transaction splits outgoing Sue into 151.447057911718834056 sent to the token contract and 14993.258733260164571546 sent to the pair. The screenshot's 151.45 Sue corresponds to the small first leg; using it as the entire swap input would be inaccurate. The second transaction splits outgoing USDT into 0.8 sent to a fee recipient and 159.2 sent to the first pair. Sum all wallet transfer legs when presenting total wallet spend.

Both receipts include the V2 `Swap(address,uint256,uint256,uint256,uint256,address)` topic `0xd78ad95fa46c994b6551d0da85fc275fe613ce37657fb8d5e3d130840159d822`. The second also includes Pancake V3 swap topic `0x19b47279256b2a23a1665c810c8d55a1758940ee09377d4f8d26497a3577dc83`.

These are multi-hop swaps; intermediate USDC/WBNB movements belong to router/pool addresses and must not be presented as assets received by the monitored wallet. Receipts provide evidence beyond merely observing an outgoing and incoming ERC-20 transfer.
