# Token authenticity in alerts

ERC-20 symbol/name metadata is an untrusted claim. Anyone can deploy a token named USDT; that does not make it Tether or give its balances a USD value.

`TokenAuthenticityPolicy` applies before processing both legacy per-transfer envelopes (including backlog replays) and transaction activity. On BSC (chain 56), USDT/Tether USD, USDC/USD Coin, and WBNB/Wrapped BNB claims must match their pinned canonical contracts:

| Identity | Contract |
| --- | --- |
| USDT | `0x55d398326f99059ff775485246999027b3197955` |
| USDC | `0x8ac76a51cc950d9822d68b83fe1ad97b32cd580d` |
| WBNB | `0xbb4cdb9cbd36b01bd1cbaebf2de08d9173bc095c` |

Reserved metadata matching ignores case, whitespace and Unicode format characters and normalizes compatibility characters. Symbol and name are each checked; a conflicting name cannot hide behind an ordinary symbol.

BSC contracts `0x38f06e14fdc2014fde8f7a53c0000ccbb6d672a0` and `0x11ef45694dcc5def3378f65f00259cbc0b4e8211` are always blocked, regardless of metadata. These identities are chain-scoped; the same bytes on another chain do not inherit a BSC classification.

Unknown tokens such as Sue remain visible with their full contract and an **Unverified token** indication. This is a limited identity registry, not a general guarantee that an unknown or even known token is safe. No USD value is inferred from a token's name.

An entirely blocked event is still written to the consumer inbox with no notification/outbox. In mixed transactions, suspect legs are removed before netting and swap classification; retained legs remain visible and the message states that suspect legs were suppressed. Such an incomplete transaction is never labelled Swap. Existing persisted Telegram requests require separate dispatch-side suppression or queue cleanup because their pre-rendered text cannot be repaired by reprocessing metadata here.

Public policy methods for dispatch/backlog checks: `IsBlocked(chainId, contract, symbol, name)`, `IsKnownBlockedContract(chainId, contract)`, and `IsVerified(chainId, contract)` in `EVMTracker.Notification.Application.Transfers`.

Telegram alerts and command replies set `link_preview_options.is_disabled=true`. Explorer links remain clickable; repeated BscScan cards are no longer generated for new messages. Existing Telegram messages and persisted delivery history are not edited or deleted.
