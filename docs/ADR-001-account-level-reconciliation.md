# ADR 001 · Compare debits at the split and account level

An aggregate refund amount cannot identify which balance account funded the refund. Normalize the expected intent and booked PSP report independently. Group by payment reference, operation reference, split reference, balance account and currency. Preserve the contributing input rows and expected order/intent references. Deltas are actual debit minus expected debit in minor units.

A PSP report ID identifies a booked row in this synthetic profile. Equal rows with the same ID contribute once. If payloads differ, exclude every variant, report the conflict and mark the result incomplete. Different IDs contribute independently. A totals-only outcome exists for comparison, and a conflict prevents it from passing.

The v1 capture model supports one capture per order, two fixed capture splits and one refund per payment with an exact proportional allocation. Missing booking evidence appears as a missing debit. The profile assumes stable report identifiers and a shared reference namespace. A production adapter would need to prove reference mapping, reporting completeness and the meaning of each booked event.

References: [Split refunds](https://docs.adyen.com/marketplaces/split-transactions/split-refunds), [Balance Platform Accounting Report](https://docs.adyen.com/marketplaces/reports-and-fees/balance-platform-accounting-report/).
