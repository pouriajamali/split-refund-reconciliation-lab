# ADR 001 · Compare debits at the split and account level

An aggregate refund amount cannot identify which balance account funded the refund. Normalize the expected intent and booked PSP report independently. Compare payment reference, operation reference, split reference, balance account, currency and booking kind. Preserve contributing report rows and expected order/intent references. Deltas are actual debit minus expected debit in minor units. The totals-only baseline groups by payment, operation, currency and kind, so unrelated operations, currencies and fees cannot cancel one another.

A PSP row ID identifies an immutable version in this synthetic profile. Equal observations of the same version contribute once. If payloads differ, preserve every variant, exclude the ambiguous booking and mark the result incomplete. All copies spanning a conflicted correction component are excluded. Different IDs contribute independently unless connected by an explicit replacement.

## Refund intent and booking history

The capture model has one capture per order with fixed seller and platform splits. Partial refunds use a positive sequence unique per payment. Round the cumulative seller target to the nearest minor unit using integer arithmetic and assign the platform the complement. Emit increments, omitting zero legs. The rule conserves each refund, caps total refunds at the capture and closes both original split balances on full refund. The exact midpoint goes to the seller. The policy belongs to this lab and can differ from a merchant's actual split instructions.

Fee intents have a due time in UTC and are compared separately from refund principal. A missing fee stays pending until its due instant. The timing observation uses the latest active booking time on its exact key. Timing stays visible even when amounts match. The supplied intent is taken as the caller's snapshot for the selected cutoff.

A correction creates a new booked version and points to the previous ID. Both timestamps must be UTC and strictly increasing. The payment, operation, kind and currency are invariant. Allow changes to the amount, account or split because these are precisely what a correction can repair. A missing predecessor, fork, cycle, scope change or conflicting identity quarantines the connected component. A valid chain contributes only the current tip at the cutoff and keeps its history in the report. The bounded lab stores no append log between invocations. Both current and old booked versions must be supplied to reconstruct history.

## Downstream journal

A balanced reclassification proposal is emitted for a complete refund scope whose only deltas are on the two expected legs and sum to zero. An under-debited account receives a debit and an over-debited account a credit. Unknown keys and nonzero refund totals prevent that scope from producing proposals. Ambiguous booking history suppresses all proposals. The evidence-keyed proposal ID is stable on exact replay. A later correction can change the proposal and must be reviewed against any prior approval or posting. The caller retains posting authority. See the [separate synthetic Ledger check](ledger-connection.md).

A production adapter would need to establish reference mapping, completeness, amount and fee semantics and how source corrections are represented. Adyen's [split refund guide](https://docs.adyen.com/marketplaces/split-transactions/split-refunds) and [accounting report](https://docs.adyen.com/marketplaces/reports-and-fees/balance-platform-accounting-report/) inform identifiers and scope. The explicit replacement chain and proportional split policy are lab conventions.
