// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Text.Json;

static class AccountCorrectionDemo
{
    public static object Run(Manifest manifest, Func<string, byte[]> read)
    {
        var batch = new Settlement(manifest);
        var evidence = new[] { "bank", "gateway", "adjustments" }
            .Select(key => batch.Accept(key, read(key + ".json"))).ToArray();
        var baseline = batch.AcceptAccountBaseline(read("adjustment-accounts.json"));
        var approval = batch.Approve("operations", batch.Revision);
        var receipt = batch.Receipt;
        var review = batch.AccountReview;
        if (receipt is null || review is null)
            throw new InvalidDataException($"Account corrections require a closed account baseline " +
                $"(evidence: {string.Join(", ", evidence.Select(step => step.Reason))}; baseline: {baseline.Reason}).");

        var candidates = JsonSerializer.Deserialize<AccountCorrection?[]>(read("account-corrections.json"), Settlement.Json);
        if (candidates is not { Length: <= 1000 })
            throw new InvalidDataException("Expected up to 1,000 correction attempts.");
        var decisions = candidates.Select(review.Apply).ToArray();
        return new
        {
            SchemaVersion = 1,
            manifest.BatchId,
            manifest.Currency,
            AccountCorrectionReview.Unit,
            AccountCorrectionReview.Scale,
            approval.State,
            ClosedReceipt = receipt,
            OriginalReceiptUnchanged = receipt == batch.Receipt && receipt.Revision == batch.Revision,
            batch.BankMinor,
            batch.GatewayMinor,
            CorrectionReport = new
            {
                ClosedVersion = 1,
                CurrentVersion = review.Version,
                review.ClosedTotalMinor,
                review.CurrentTotalMinor,
                Decisions = decisions,
                review.CumulativeDifferences
            },
            LedgerPostingAllowed = false
        };
    }
}
