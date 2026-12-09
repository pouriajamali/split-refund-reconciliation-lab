// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Text.Json;
using SplitRefund;

internal static class UpgradeCases
{
    internal static (string Name, Action Run)[] Create()
    {
        var intent = Load<Intent>("intent.json");
        var rows = Load<ReportRow[]>("psp.json");
        var oracle = Load<LifecycleOracle>("expected.json");
        var at = oracle.AsOfUtc;
        var original = rows[0];
        var replacement = rows[1];
        var fee = rows[^1];
        Result Run(ReportRow[] input, DateTimeOffset instant) => Reconciler.Run(intent, input, new Clock(instant));
        Result AtEnd(ReportRow[] input) => Run(input, at);

        return
        [
            ("independent lifecycle oracle", () =>
            {
                var result = AtEnd(rows);
                Eq(oracle.Status, result.Status);
                Eq(oracle.RefundMinor, result.Totals.Where(x => x.Kind == "refund").Sum(x => x.ActualMinor));
                var refunds = result.Comparisons.Where(x => x.Key.Kind == "refund");
                Eq(oracle.SellerMinor, refunds.Where(x => x.Key.Account == "seller").Sum(x => x.ExpectedMinor));
                Eq(oracle.PlatformMinor, refunds.Where(x => x.Key.Account == "platform").Sum(x => x.ExpectedMinor));
                Eq(oracle.CentSellerMinor, refunds.Single(x => x.Key.OperationReference == "refund-02").ExpectedMinor);
                Eq(oracle.FeeMinor, result.Totals.Single(x => x.Kind == "fee").ActualMinor);
                Eq(oracle.FeeTiming, result.Fees.Single().Timing);
                Eq(oracle.RetiredRow, result.Corrections.Single().Retired.Id);
                Eq(oracle.ActiveReplacement, result.Corrections.Single().Replacement.Id);
            }),
            ("fee pending before deadline and overdue at boundary", () =>
            {
                var before = Run(rows, at.AddDays(-1).AddTicks(-1));
                Eq("pending", before.Fees.Single().Timing);
                Eq(0, before.Totals.Count(x => x.Kind == "fee"));
                Eq(0, before.Corrections.Length);
                var due = Run(rows, at.AddDays(-1));
                Eq("overdue", due.Fees.Single().Timing);
                Eq(-75L, due.Totals.Single(x => x.Kind == "fee").DeltaMinor);
                Eq(true, due.FutureRowIds.Contains(fee.Id));
            }),
            ("fee on time at exact due timestamp", () =>
            {
                var due = intent.Fees.Single().DueAtUtc;
                var result = Run([.. rows[..^1], fee with { BookedAtUtc = due }], due);
                Eq("on-time", result.Fees.Single().Timing);
                Eq(0L, result.Totals.Single(x => x.Kind == "fee").DeltaMinor);
            }),
            ("fee and refund sharing a reference never net", () =>
            {
                var sameName = intent with { Fees = [intent.Fees[0] with { Reference = "refund-01" }] };
                var result = Reconciler.Run(sameName, rows[..^1], new Clock(at));
                Eq(2, result.Totals.Count(x => x.OperationReference == "refund-01"));
                Eq(-75L, result.Totals.Single(x => x.Kind == "fee").DeltaMinor);
                Eq(0, result.JournalProposals.Length);
            }),
            ("cumulative capture ceiling", () =>
            {
                var over = intent with { Refunds = [..intent.Refunds[..^1], intent.Refunds[^1] with { AmountMinor = 7000 }] };
                Invalid(() => Reconciler.Run(over, rows, new Clock(at)));
            }),
            ("duplicate refund sequence and reference rejected", () =>
            {
                var duplicate = intent with { Refunds = [intent.Refunds[0], intent.Refunds[1] with { Sequence = 1 }] };
                Invalid(() => Reconciler.Run(duplicate, rows, new Clock(at)));
                duplicate = intent with { Refunds = [intent.Refunds[0], intent.Refunds[1] with { Reference = "refund-01" }] };
                Invalid(() => Reconciler.Run(duplicate, rows, new Clock(at)));
            }),
            ("one-cent tie, no zero row, exact refund cap", () =>
            {
                var capture = intent.Captures.Single();
                var tiny = intent with
                {
                    Captures = [capture with
                    {
                        AmountMinor = 2,
                        Seller = capture.Seller with { AmountMinor = 1 },
                        Platform = capture.Platform with { AmountMinor = 1 }
                    }],
                    Refunds = [intent.Refunds[0] with { AmountMinor = 1 }, intent.Refunds[1]],
                    Fees = []
                };
                var result = Reconciler.Run(tiny, [], new Clock(at));
                Eq("seller", result.Comparisons.Single(x => x.Key.OperationReference == "refund-01").Key.Account);
                Eq("platform", result.Comparisons.Single(x => x.Key.OperationReference == "refund-02").Key.Account);
                Eq(2L, result.Totals.Sum(x => x.ExpectedMinor));
            }),
            ("deterministic ordering and exact replacement replay", () =>
            {
                var reversed = intent with { Refunds = intent.Refunds.Reverse().ToArray() };
                var expected = AtEnd([.. rows, replacement]);
                var actual = Reconciler.Run(reversed, [replacement, .. rows.Reverse()], new Clock(at));
                Eq(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
                Eq(replacement.Id, actual.ReplayIds.Single());
                Eq(450L, actual.Comparisons.Single(x => x.Key.OperationReference == "refund-01" &&
                    x.Key.Account == "platform").ActualMinor);
            }),
            ("multi-generation correction contributes only the last row", () =>
            {
                var third = replacement with
                {
                    Id = "third", ReplacesId = replacement.Id, BookedAtUtc = at.AddDays(1), AmountMinor = 451
                };
                var result = Run([.. rows, third], at.AddDays(1));
                Eq(2, result.Corrections.Length);
                Eq(1L, result.Totals.Single(x => x.OperationReference == "refund-01").DeltaMinor);
                Eq(0, result.JournalProposals.Length);
            }),
            ("orphan, cycle, fork, scope change, time regression and ID conflict quarantined", () =>
            {
                void Check(ReportRow[] input, string reason)
                {
                    var result = AtEnd(input);
                    Eq("incomplete", result.Status);
                    Eq(false, result.TotalOnlyPass);
                    Eq(reason, result.CorrectionIssues.Single().Reason);
                    Eq(0, result.JournalProposals.Length);
                }
                Check([replacement], "missing-predecessor");
                Check([original with { ReplacesId = replacement.Id }, replacement], "replacement-cycle");
                Check([original, replacement, replacement with { Id = "fork" }], "replacement-fork");
                Check([original, replacement with { Currency = "USD" }], "replacement-scope-changed");
                Check([original, replacement with { BookedAtUtc = original.BookedAtUtc }], "non-increasing-booking-time");
                Check([original, replacement, original with { AmountMinor = 2999 }], "conflicting-row-id");
            }),
            ("journal drift is balanced, scoped, and stable across retries", () =>
            {
                var before = Run(rows, at.AddDays(-2));
                var proposal = before.JournalProposals.Single();
                Eq("review-required", proposal.Status);
                Eq("EUR", proposal.Currency);
                Eq(new JournalLine("seller", "split-seller", 2550L, 0), proposal.Lines.Single(x => x.Account == "seller"));
                Eq(new JournalLine("platform", "split-platform", 0, 2550L), proposal.Lines.Single(x => x.Account == "platform"));
                Eq(original.Id, proposal.ReportRowIds.Single());
                Eq(proposal.Id, Run([original, .. rows.Reverse()], at.AddDays(-2)).JournalProposals.Single().Id);
                Eq(0, AtEnd(rows).JournalProposals.Length);
                Eq(0, Run([original with { SplitReference = "unknown" }, .. rows[1..]],
                    at.AddDays(-2)).JournalProposals.Length);
            }),
            ("non-UTC report timestamp rejected", () =>
                Invalid(() => AtEnd([original with { BookedAtUtc = at.ToOffset(TimeSpan.FromHours(1)) }])))
        ];
    }

    private static T Load<T>(string name) => JsonSerializer.Deserialize<T>(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "fixtures", "lifecycle", name)), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static void Eq<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"Expected {expected}, got {actual}.");
    }

    private static void Invalid(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Expected invalid input.");
    }

    private sealed record LifecycleOracle(DateTimeOffset AsOfUtc, string Status, string FeeTiming, long RefundMinor,
        long SellerMinor, long PlatformMinor, long CentSellerMinor, long FeeMinor, string RetiredRow, string ActiveReplacement);

    private sealed class Clock(DateTimeOffset instant) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => instant;
    }
}
