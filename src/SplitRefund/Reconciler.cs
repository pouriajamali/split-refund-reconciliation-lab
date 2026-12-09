// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
namespace SplitRefund;

public static class Reconciler
{
    public static Result Run(Intent intent, ReportRow[] rows, TimeProvider? clock = null)
    {
        var asOfUtc = (clock ?? TimeProvider.System).GetUtcNow();
        Validate.Utc(asOfUtc);
        var (refunds, fees) = ExpectedDebits.Build(intent);
        var history = ReportHistory.Read(rows, asOfUtc);
        var actual = history.ActiveRows.ToLookup(row => row.Key);
        var feeObservations = fees.OrderBy(x => x.Line.Key.PaymentReference, StringComparer.Ordinal)
            .ThenBy(x => x.Line.IntentReference, StringComparer.Ordinal)
            .Select(fee => ObserveFee(fee, actual[fee.Line.Key].ToArray(), asOfUtc)).ToArray();
        var expected = refunds.Concat(feeObservations.Where(x => x.Timing != "pending").Select(x => x.Expected))
            .ToLookup(line => line.Key);

        var comparisons = expected.Select(group => group.Key).Union(actual.Select(group => group.Key))
            .OrderBy(key => key.PaymentReference, StringComparer.Ordinal)
            .ThenBy(key => key.OperationReference, StringComparer.Ordinal)
            .ThenBy(key => key.Kind, StringComparer.Ordinal)
            .ThenBy(key => key.Currency, StringComparer.Ordinal)
            .ThenBy(key => key.SplitReference, StringComparer.Ordinal)
            .ThenBy(key => key.Account, StringComparer.Ordinal)
            .Select(key => Compare(key, expected[key].ToArray(), actual[key].ToArray()))
            .ToArray();

        var operations = comparisons.GroupBy(item => (
            item.Key.PaymentReference, item.Key.OperationReference, item.Key.Currency, item.Key.Kind)).ToArray();
        var totals = operations.Select(group => new Total(group.Key.PaymentReference, group.Key.OperationReference,
            group.Key.Currency, group.Key.Kind, group.Sum(x => x.ExpectedMinor), group.Sum(x => x.ActualMinor),
            group.Sum(x => x.DeltaMinor))).ToArray();

        bool incomplete = history.Conflicts.Length > 0 || history.CorrectionIssues.Length > 0;
        bool different = comparisons.Any(x => x.DeltaMinor != 0);
        var proposed = new List<JournalProposal>();
        if (!incomplete)
        {
            foreach (var operation in operations.Where(x => x.Key.Kind == "refund"))
            {
                var differences = operation.Where(x => x.DeltaMinor != 0).ToArray();
                if (differences.Length != 2 || differences.Any(x => x.ExpectedLines.Length != 1) ||
                    differences.Sum(x => x.DeltaMinor) != 0)
                    continue;
                proposed.Add(Journal.Create(differences));
            }
        }

        return new Result("split-refund-report-v2",
            incomplete ? "incomplete" : different ? "differences" : "matched",
            !incomplete && totals.Length > 0 && totals.All(x => x.DeltaMinor == 0),
            asOfUtc, totals, comparisons, history.ReplayIds, history.Conflicts, history.Corrections,
            history.CorrectionIssues, history.FutureRowIds, feeObservations, proposed.ToArray());
    }

    private static FeeObservation ObserveFee(FeeExpectation fee, ReportRow[] rows, DateTimeOffset asOfUtc)
    {
        // A corrected row changes the current amount. The observation uses the active version's booking time.
        DateTimeOffset? lastBookingUtc = rows.Length > 0 ? rows.Max(row => row.BookedAtUtc) : null;
        string timing = lastBookingUtc.HasValue
            ? (lastBookingUtc > fee.DueAtUtc ? "late" : "on-time")
            : (asOfUtc < fee.DueAtUtc ? "pending" : "overdue");
        return new FeeObservation(fee.Line, fee.RefundReference, fee.DueAtUtc, lastBookingUtc, timing);
    }

    private static Comparison Compare(MatchKey key, ExpectedLine[] expected, ReportRow[] actual)
    {
        var expectedMinor = expected.Sum(line => line.AmountMinor);
        var actualMinor = actual.Sum(row => row.AmountMinor);
        string reason = actualMinor.CompareTo(expectedMinor) switch
        {
            0 => "matched",
            _ when expected.Length == 0 => "unexpected-debit",
            _ when actual.Length == 0 => "missing-debit",
            < 0 => "under-debited",
            _ => "over-debited"
        };
        return new Comparison(key, expectedMinor, actualMinor, actualMinor - expectedMinor, reason, expected, actual);
    }
}
