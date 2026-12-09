# Split Refund Reconciliation Lab

A C# / .NET 10 lab that detects wrong-account marketplace refund debits even when the refund total matches. Author and maintainer **Pouria Jamali**. MIT licensed.

A EUR 100 capture allocates EUR 85 to the seller and EUR 15 to the platform. A EUR 30 refund should debit EUR 25.50 and EUR 4.50 respectively. The synthetic PSP report debits EUR 30 from the platform. The totals-only check passes. Account comparison finds a missing seller debit of EUR 25.50 and a platform over-debit of EUR 25.50.

## Quickstart

From a fresh source archive or checkout with .NET SDK 10.0.303 or a compatible later .NET 10 SDK allowed by global.json, run:

```powershell
dotnet run --project tests/SplitRefund.Tests -c Release
dotnet run --project src/SplitRefund -c Release -- reconcile fixtures/wrong-account/intent.json fixtures/wrong-account/psp.json --as-of 2026-01-01T00:00:00Z --html demo.html
dotnet run --project src/SplitRefund -c Release -- reconcile fixtures/lifecycle/intent.json fixtures/lifecycle/psp.json --as-of 2026-01-03T00:00:00Z --html lifecycle.html
```

The commands write JSON to stdout. The wrong-account example exits **2** for the deliberate differences. The lifecycle example exits **0**. Open either HTML file to compare the two columns, filter differences or inspect the rows and CLI JSON offline. Pick a fresh HTML filename on each run. Exit **1** indicates incomplete evidence, invalid input or an output failure. An incomplete report can contain provisional comparisons.

The release ZIP also includes `app/SplitRefund.dll`, which runs with the .NET 10 runtime. Replace the `dotnet run --project src/SplitRefund -c Release --` prefix above with `dotnet app/SplitRefund.dll`. The prebuilt demo files are in `demo/`.

| Scenario | Inputs and independently specified result |
| --- | --- |
| Wrong-account debit with a replayed row | [Expected intent](fixtures/wrong-account/intent.json) · [PSP rows](fixtures/wrong-account/psp.json) · [Oracle](fixtures/wrong-account/expected.json) · [Tests](tests/SplitRefund.Tests/Program.cs) |
| Three partial refunds, a one-cent allocation, late fee and correcting report | [Expected intent](fixtures/lifecycle/intent.json) · [PSP rows](fixtures/lifecycle/psp.json) · [Oracle](fixtures/lifecycle/expected.json) · [Tests](tests/SplitRefund.Tests/UpgradeCases.cs) |

## Input and evidence

- Files use strict JSON. Each input is limited to 2 MiB and each list to 1,000 records. Use positive integers up to 10¹² in the currency's minor units. Currency codes isolate scopes. Currency conversion and currency-specific amount validation are outside this profile.
- The intent stream carries orders, one capture per order with two distinct splits, and refunds linked to each capture. Multiple partial refunds have distinct positive sequences per payment. Cumulative integer allocation assigns the nearest minor unit to the seller target, breaking exact ties in its favor. Each refund posts the increment from the previous target and the platform carries the complementary amount.
- The report stream uses payment, operation, split, balance account, currency and booking kind. IDs are immutable per observed version. Identical repeats contribute once. Changed payloads sharing an ID make the result incomplete. The lab compares debit magnitudes and reports signed actual-minus-expected differences.
- Fees are separately keyed, linked to a refund and evaluated at the UTC cutoff. Missing fees become overdue at the due instant. Booking timing describes the latest active row on the fee key, independently of amount agreement. A replacement explicitly references an earlier booked ID in the same payment, operation, currency and kind. Only the final observed row of a valid chain contributes. Corrections that alter the account or split remain visible in the version history.
- The optional `--as-of` uses an explicit UTC timestamp. The default is the local process's current UTC instant. Undated refund rows from v1 are assumed visible at every cutoff. The as-of switch filters report bookings. The supplied intent is assumed to be the authoritative intent for that cutoff.
- When both sides of a refund redistribution are known and the total agrees, the output includes balanced journal proposals marked `review-required`. The lab only reads files and generates evidence. See the [Ledger check](docs/ledger-connection.md) for the separate executable test against a fresh synthetic LAB/scale2 book.

The [decision record](docs/ADR-001-account-level-reconciliation.md) explains matching and correction trade-offs. The normalized profile takes field cues from [Adyen split refunds](https://docs.adyen.com/marketplaces/split-transactions/split-refunds) and the [Balance Platform Accounting Report](https://docs.adyen.com/marketplaces/reports-and-fees/balance-platform-accounting-report/). The fixtures model already-booked debits using synthetic identifiers and an explicit lab correction convention. They do not certify coverage of native Adyen reports, APIs or accounting treatment.
