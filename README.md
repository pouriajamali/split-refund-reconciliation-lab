# Split Refund Reconciliation Lab

A C# / .NET 10 lab that finds wrong-account marketplace refund debits when the refund total still matches. Author and maintainer **Pouria Jamali**. MIT licensed.

The capture allocates EUR 85 to the seller and EUR 15 to the platform. A EUR 30 refund should debit EUR 25.50 and EUR 4.50 respectively. The synthetic report debits EUR 30 from the platform. The totals-only baseline passes. Account comparison finds a missing seller debit of EUR 25.50 and a platform over-debit of EUR 25.50.

## Quickstart

From a fresh source archive or checkout with the .NET 10 SDK, run:

```powershell
dotnet run --project tests/SplitRefund.Tests -c Release
dotnet run --project src/SplitRefund -c Release -- reconcile fixtures/wrong-account/intent.json fixtures/wrong-account/psp.json --html demo.html
```

The second command writes JSON to stdout and exits **2** for the deliberate mismatch. Open `demo.html` locally to compare the two columns and inspect evidence rows. Use a fresh HTML filename on each run. Exit **0** means all keys matched and **1** means incomplete input, conflicting identities or an output failure.

[Intent](fixtures/wrong-account/intent.json) · [PSP rows](fixtures/wrong-account/psp.json) · [Independent expected result](fixtures/wrong-account/expected.json) · [Tests](tests/SplitRefund.Tests/Program.cs) · [Decision record](docs/ADR-001-account-level-reconciliation.md)

The JSON profile uses synthetic identifiers and integer minor units. The lab only reads local synthetic files. Adyen terminology informed the design of the normalized fields. See [Adyen split refunds](https://docs.adyen.com/marketplaces/split-transactions/split-refunds) and the [Balance Platform Accounting Report](https://docs.adyen.com/marketplaces/reports-and-fees/balance-platform-accounting-report/).
