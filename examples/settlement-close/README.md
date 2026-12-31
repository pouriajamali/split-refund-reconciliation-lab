# Settlement close evidence

[Pouria Jamali](https://github.com/pouriajamali) · Synthetic EUR batch, offline

I can reconcile â‚¬1,000 to the bank and still lack an expected gateway fragment. The missing file contains offsetting entries, so the total gives no warning.

| What arrived | Amounts match | Decision |
| --- | --- | --- |
| Bank + gateway base | Yes | Held, missing expected fragment |
| Complete pinned fragments | Yes | Ready for Operations |
| Approval of that revision | Yes | Closed |
| Later correction | Yes | Original Closed, linked follow-up opened |

From this directory, with .NET SDK 10.0.303 and Python 3.13:

```pwsh
dotnet build SettlementClose.csproj -c Release -p:NuGetAudit=false
dotnet bin/Release/net10.0/SettlementClose.dll fixtures
python -B verify.py bin/Release/net10.0/SettlementClose.dll
```

For the optional Ledger bridge, verify and extract [Ledger v0.1.0-preview.3](https://github.com/pouriajamali/financial-reconciliation-ledger/releases/tag/v0.1.0-preview.3) using its signing instructions. With PowerShell 7 run the Ledger demo into a fresh directory.

```pwsh
dotnet bin/Release/net10.0/SettlementClose.dll fixtures | Set-Content -Encoding utf8 settlement-report.json
& ./ledger.exe demo ledger-demo | Set-Content -Encoding utf8 ledger-report.json
python -B ledger_link.py settlement-report.json ledger-report.json ledger-demo/statement-match.json --expect fixtures/ledger-link-expected.json
```

Use the actual path to the verified ledger executable. The linker binds the evidence digests and preserves the separate currencies.

Exit 0 means the replay completed, including held steps. Exit 2 means an input or runtime validation error. See the [demo inputs](fixtures/manifest.json), [expected decisions](fixtures/expected.json), [ADR](ADR.md), and [article](ARTICLE.md).

## Account corrections

Version 1.3.0 replays corrections against the closed allocation for the adjustments fragment.

```mermaid
flowchart LR
  A[Pinned evidence and account allocation] --> B[Operations close receipt]
  B --> C[Versioned replacement for review]
  C --> D[Per-account differences and total control]
```

Run from the repository root with .NET SDK 10.0.303 or a compatible .NET 10 SDK. The test script uses Python 3.13. The build needs no external packages.

```powershell
dotnet build examples/settlement-close -c Release
dotnet examples/settlement-close/bin/Release/net10.0/SettlementClose.dll --account-corrections examples/settlement-close/fixtures/accounts
python -B examples/settlement-close/verify_accounts.py examples/settlement-close/bin/Release/net10.0/SettlementClose.dll
```

The [synthetic input](fixtures/accounts/account-corrections.json) moves a 375-cent debit from `seller` to `holding` in version 2. The JSON report shows `seller +375` and `holding -375`; the sum is zero. Version 3 replaces that allocation and reports its differences from version 2. The cumulative result compares version 3 with the closed version and shows `platform +75` and `seller -75`. Both repeats of version 2 are reported as duplicates, including the repeat after version 3. The closed receipt ID, revision and 100,000-cent batch totals remain stable.

### Upgrade from v1.2.0

The existing single-directory command, its JSON fields and the Ledger bridge still use [the original fixture format](fixtures/manifest.json). Account reporting requires account-attributed evidence at close. Start an account replay with the following files:

1. Include `accountBaselineSha256` in `manifest.json` and pin the exact bytes of `adjustment-accounts.json`. The baseline lists an account for each signed entry of the pinned adjustments fragment, in the same order. A different baseline changes the evidence revision and the receipt ID.
2. Run the account command with `account-corrections.json` set to `[]` to obtain the closed receipt ID for the input. Use that ID on each correction. Corrections start at version 2 with `previousId: null`. Submit each subsequent full replacement with the next version and the last applied correction's ID. A correction that arrived ahead of its predecessor can be retried once the predecessor is applied.
3. Read `correctionReport.decisions` for per-attempt updates. Each applied attempt lists changed accounts with previous and replacement amounts and their signed differences. Rejections and exact replays have empty differences. The cumulative section compares the current proposed allocation with the closed allocation.

IDs are case-sensitive. An accepted ID binds to the parsed payload including row order. Reusing it with a different payload is a conflict. A different ID for an already-applied version is stale. Both preserve the current version and allocation. The replay first binds the receipt, currency, unit and scale, then requires the replacement total to equal the closed adjustment total. This lab supports one EUR/minor/scale-2 scope, with no cross-unit or cross-currency netting. Each replacement has 1–1,000 entries of up to 10¹² minor units in absolute value.

Exit 0 produces a review report, which can contain rejected attempts. Exit 2 means the replay cannot produce a report from the input, such as an invalid JSON document or a missing or invalid account baseline. The report is an offline calculation over synthetic evidence. It has no posting capability, and the caller must supply the full correction sequence for each replay.
