# Settlement close evidence

Pouria Jamali · Synthetic EUR batch, offline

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
