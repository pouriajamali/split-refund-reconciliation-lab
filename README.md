# Split Refund Reconciliation Lab

[Settlement batch closure · v1.3.0](examples/settlement-close/README.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

<!-- portfolio-case-P1 -->
## Settlement batch closure

Bank and gateway evidence lead to an Operations close. A later correction can move a debit to the wrong account even when the adjustment total stays fixed. The offline example pins the account allocation to the close receipt and reports each account difference separately as corrections arrive.

[Offline demo and local checks](examples/settlement-close/README.md#account-corrections) · [Upgrade guide](examples/settlement-close/README.md#upgrade-from-v120) · [Design decision](examples/settlement-close/ADR.md)

Author and maintainer: [Pouria Jamali](https://github.com/pouriajamali).

A marketplace refund can balance to the cent and still debit the wrong account. This C# / .NET 10 lab compares intended refund splits with booked payment service provider (PSP) rows and shows which accounts the PSP report debited.

[Latest release](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/latest) · [Download the offline HTML demo](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/download/v1.1.0/wrong-account.html) · [Run the Quickstart](#quickstart)

![A €30 refund totals €30 on both sides. The seller is under-debited by €25.50 and the platform is over-debited by €25.50.](docs/wrong-account-refund.svg)

In the reference case, a €100 capture allocates €85 to the seller and €15 to the platform. The €30 refund should debit €25.50 from the seller and €4.50 from the platform. The synthetic PSP report debits the full €30 from the platform. The totals-only check passes. Account reconciliation reports both discrepancies and shows their contributing rows.

## Quickstart

From a fresh source archive or checkout with .NET SDK 10.0.303 or a compatible later .NET 10 SDK selected by [global.json](global.json), run the local checks and generate the two demos. The CLI and tests require no external NuGet packages.

```powershell
dotnet run --project tests/SplitRefund.Tests -c Release
dotnet run --project src/SplitRefund -c Release -- reconcile fixtures/wrong-account/intent.json fixtures/wrong-account/psp.json --as-of 2026-01-01T00:00:00Z --html demo.html
dotnet run --project src/SplitRefund -c Release -- reconcile fixtures/lifecycle/intent.json fixtures/lifecycle/psp.json --as-of 2026-01-03T00:00:00Z --html lifecycle.html
```

The two `reconcile` commands print JSON. The wrong-account demo exits **2** for the deliberate discrepancy. The corrected lifecycle exits **0**. Exit **1** indicates incomplete evidence, invalid input or an output failure. An incomplete report can contain provisional comparisons.

Open either generated HTML file locally to compare expected and reported debits, filter differences and inspect the original evidence. Use fresh HTML filenames on each run.

**Run with the .NET 10 runtime.** Extract the [v1.1.0 ZIP](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/download/v1.1.0/split-refund-reconciliation-lab-v1.1.0.zip) and replace the command prefix `dotnet run --project src/SplitRefund -c Release --` with `dotnet app/SplitRefund.dll`. The ready-to-open demos are in `demo/`. Check the download against the [checksums in a GitHub-signed commit](https://github.com/pouriajamali/split-refund-reconciliation-lab/blob/14272379216db918fe033c3d41a483bc12c62269/v1.1.0-SHA256SUMS.txt).

## Trace the evidence

| Scenario | Inputs, expected result and tests |
| --- | --- |
| Wrong-account debit and an exact replay | [Intent](fixtures/wrong-account/intent.json) · [PSP rows](fixtures/wrong-account/psp.json) · [Expected result](fixtures/wrong-account/expected.json) · [Tests](tests/SplitRefund.Tests/Program.cs) |
| Three partial refunds, a one-cent allocation, a late fee and a correcting report | [Intent](fixtures/lifecycle/intent.json) · [PSP rows](fixtures/lifecycle/psp.json) · [Expected result](fixtures/lifecycle/expected.json) · [Tests](tests/SplitRefund.Tests/UpgradeCases.cs) · [Download the lifecycle demo](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/download/v1.1.0/lifecycle.html) |

[v1.0.0](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/tag/v1.0.0) is the original account-level MVP. [v1.1.0](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/tag/v1.1.0) adds cumulative partial refunds, fee timing, explicit replacements and journal proposals. The [decision record](docs/ADR-001-account-level-reconciliation.md) explains the matching and correction rules.

## Input contract and limits

- Files use strict JSON. Each input is limited to 2 MiB and each list to 1,000 records. Amounts are positive integers up to 10¹² in the currency's minor units. Currency codes isolate scopes. Currency conversion and currency-specific amount validation are outside this profile.
- Intent includes orders, one capture per order with two distinct splits, and refunds linked to each capture. Multiple partial refunds have distinct positive sequences per payment and cannot exceed the capture. The cumulative seller target rounds to the nearest minor unit, with exact ties assigned to the seller. Each refund uses the increase from the prior target, and the platform receives the remainder of the allocation.
- Report rows match on payment, operation, split, balance account, currency and booking kind. An exact repeat contributes once. Different payloads with the same ID make the result incomplete. Deltas are reported debit minus expected debit.
- Fees have separate keys, refer to a refund and become overdue at the UTC due instant if missing. Timing uses the latest active booking independently of amount agreement. A correcting row explicitly references an earlier booked ID in the same payment, operation, currency and kind. The latest row in a valid chain contributes to the total, with earlier versions retained in the evidence.
- `--as-of` filters report bookings at the supplied UTC cutoff and defaults to the current UTC instant. Undated v1 refund rows are visible at every cutoff. The supplied intent is assumed authoritative for that cutoff.
- When exactly two expected refund lines differ, their deltas sum to zero, and the report evidence is complete, the CLI can propose a balanced reclassification marked `review-required`. The CLI reads files and generates evidence. The separate [Ledger check](docs/ledger-connection.md) exercises the proposal against a fresh synthetic LAB/scale2 book.

The fixtures model booked debits with synthetic identifiers and a lab-specific correction convention. They do not certify coverage of native Adyen reports, APIs or accounting treatment. The normalized fields take cues from [Adyen split refunds](https://docs.adyen.com/marketplaces/split-transactions/split-refunds) and the [Balance Platform Accounting Report](https://docs.adyen.com/marketplaces/reports-and-fees/balance-platform-accounting-report/).

## Feedback and contributions

Use [GitHub Issues](https://github.com/pouriajamali/split-refund-reconciliation-lab/issues) for usage questions, reproducible bugs and proposed changes. Include the release or commit, SDK version, commands, expected and actual behavior, and a small synthetic fixture where possible. For a proposed code or documentation change, describe the local check that would verify it.

Keep payment records, credentials and vulnerability details out of public issues. Use the [private reporting instructions](SECURITY.md) for sensitive findings. Support is limited to questions and evidence about the documented synthetic lab.

**Author and maintainer** · Pouria Jamali · [MIT license](LICENSE)
