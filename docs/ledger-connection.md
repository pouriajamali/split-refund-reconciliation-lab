# Financial Reconciliation Ledger check

The two labs exercise different steps. Split Refund compares an intended split with booked PSP rows. [Financial Reconciliation Ledger](https://github.com/pouriajamali/financial-reconciliation-ledger) records a balanced synthetic post and compares the saved journal with a synthetic statement.

The Windows check invokes the existing [Ledger v0.1.0-preview.3](https://github.com/pouriajamali/financial-reconciliation-ledger/releases/tag/v0.1.0-preview.3) executable as an independent process. It pins the archive SHA-256 and checks the release checksum signature against the fingerprint in the original publisher's [provenance guide](https://github.com/pouriajamali/financial-reconciliation-ledger/blob/v0.1.0-preview.3/PROVENANCE.md). Establish trust in the publisher's fingerprint independently before use. The checked release is self-contained and separate from this project's .NET 10 runtime.

## Reproduce on Windows x64

Use Python 3.10 or newer, OpenSSH `ssh-keygen`, and .NET SDK 10.0.303 or a compatible later .NET 10 SDK selected by global.json. Save the original Windows ZIP, `SHA256SUMS.txt`, `SHA256SUMS.txt.sig` and `SIGNING-PUBLIC-KEY.pub` in one local directory. Keep the original archive filename. Create `artifacts/` if absent and choose a new test directory for each execution.

```powershell
dotnet build src/SplitRefund -c Release
python tools/check_ledger.py path/to/verified-inputs artifacts/ledger-test src/SplitRefund/bin/Release/net10.0/SplitRefund.dll
```

The test builds a separate input in the Ledger's toy LAB unit. It preserves the fixture integers and supplies explicit LAB metadata at input construction. It maps the fixture seller to `cash` and the platform to `clearing`. The adapter handles only this test mapping and never submits the EUR proposal. The native post debits `cash` 2,550 and credits `clearing` 2,550 LAB minor units. Reposting unchanged content returns the exact saved receipt, and modified content with the same ID returns `REQUEST_ID_CONFLICT`. The statement comparison passes at through-sequence one. Evidence is saved as `evidence.json` under the test directory.

The test uses a fresh lab book. No PSP, bank, production account or live balance is involved. The reference package and synthetic book stay local and are excluded from this project's release.
