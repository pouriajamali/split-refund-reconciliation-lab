// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
namespace SplitRefund;

public static class Reconciler
{
    public static Result Run(Intent intent, ReportRow[] rows)
    {
        var expected = BuildExpected(intent).ToLookup(line => line.Key);
        Validate.Items(rows);
        foreach (var row in rows)
            ValidateRow(row);

        var conflicts = new List<RowConflict>();
        var replays = new List<string>();
        var accepted = new List<ReportRow>();
        foreach (var group in rows.GroupBy(row => row.Id).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var variants = group.Distinct().OrderBy(row => row.PaymentReference, StringComparer.Ordinal)
                .ThenBy(row => row.OperationReference, StringComparer.Ordinal)
                .ThenBy(row => row.SplitReference, StringComparer.Ordinal)
                .ThenBy(row => row.Account, StringComparer.Ordinal)
                .ThenBy(row => row.Currency, StringComparer.Ordinal)
                .ThenBy(row => row.AmountMinor).ToArray();
            if (variants.Length > 1)
                conflicts.Add(new RowConflict(group.Key, variants));
            else
                accepted.Add(variants[0]);

            if (group.Count() > variants.Length)
                replays.Add(group.Key);
        }

        var actual = accepted.ToLookup(row => row.Key);
        var comparisons = expected.Select(group => group.Key).Union(actual.Select(group => group.Key))
            .OrderBy(key => key.PaymentReference, StringComparer.Ordinal)
            .ThenBy(key => key.OperationReference, StringComparer.Ordinal)
            .ThenBy(key => key.Currency, StringComparer.Ordinal)
            .ThenBy(key => key.SplitReference, StringComparer.Ordinal)
            .ThenBy(key => key.Account, StringComparer.Ordinal)
            .Select(key => Compare(key, expected[key].ToArray(), actual[key].ToArray()))
            .ToArray();

        var totals = comparisons.GroupBy(item => (
                item.Key.PaymentReference, item.Key.OperationReference, item.Key.Currency))
            .Select(group => new Total(group.Key.PaymentReference, group.Key.OperationReference,
                group.Key.Currency, group.Sum(x => x.ExpectedMinor), group.Sum(x => x.ActualMinor),
                group.Sum(x => x.DeltaMinor))).ToArray();

        return new Result("split-refund-report-v1",
            conflicts.Count > 0 ? "incomplete" : comparisons.Any(x => x.DeltaMinor != 0) ? "differences" : "matched",
            conflicts.Count == 0 && totals.Length > 0 && totals.All(x => x.DeltaMinor == 0),
            totals, comparisons, replays.ToArray(), conflicts.ToArray());
    }

    private static IEnumerable<ExpectedLine> BuildExpected(Intent intent)
    {
        Validate.Items(intent.Orders);
        Validate.Items(intent.Captures);
        Validate.Items(intent.Refunds);
        Validate.Require(intent.Refunds.Length > 0, "At least one refund is required.");
        var orders = new Dictionary<string, Order>(StringComparer.Ordinal);
        foreach (var order in intent.Orders)
        {
            Validate.Id(order.Id);
            Validate.Currency(order.Currency);
            Validate.Money(order.AmountMinor);
            Validate.Require(orders.TryAdd(order.Id, order), "Duplicate order ID.");
        }

        var captures = new Dictionary<string, Capture>(StringComparer.Ordinal);
        var capturedOrders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capture in intent.Captures)
        {
            Validate.Id(capture.PaymentReference);
            Validate.Id(capture.OrderId);
            Validate.Money(capture.AmountMinor);
            Validate.Require(capture.Seller is not null && capture.Platform is not null, "Both capture splits are required.");
            foreach (var split in new[] { capture.Seller!, capture.Platform! })
            {
                Validate.Id(split.Reference);
                Validate.Id(split.Account);
                Validate.Money(split.AmountMinor);
            }

            Validate.Require(orders.TryGetValue(capture.OrderId, out var order) &&
                capture.AmountMinor <= order.AmountMinor, "Capture exceeds or lacks its order.");
            Validate.Require(capture.Seller!.AmountMinor + capture.Platform!.AmountMinor == capture.AmountMinor,
                "Capture splits do not sum to the captured amount.");
            Validate.Require(capture.Seller.Reference != capture.Platform.Reference &&
                capture.Seller.Account != capture.Platform.Account, "Split references and accounts must be distinct.");
            Validate.Require(capturedOrders.Add(capture.OrderId) &&
                captures.TryAdd(capture.PaymentReference, capture), "One capture per order with a unique payment reference is required.");
        }

        var refundedPayments = new HashSet<string>(StringComparer.Ordinal);
        foreach (var refund in intent.Refunds)
        {
            Validate.Id(refund.Reference);
            Validate.Id(refund.PaymentReference);
            Validate.Money(refund.AmountMinor);
            Validate.Require(captures.TryGetValue(refund.PaymentReference, out var capture) &&
                refund.AmountMinor <= capture.AmountMinor, "Refund exceeds or lacks its capture.");
            Validate.Require(refundedPayments.Add(refund.PaymentReference), "One refund per payment is supported in v1.");
            Capture source = capture!;
            var seller = (decimal)refund.AmountMinor * source.Seller.AmountMinor / source.AmountMinor;
            Validate.Require(seller == decimal.Truncate(seller), "Fractional split is outside the v1 scenario.");
            var sellerMinor = (long)seller;
            var currency = orders[source.OrderId].Currency;
            yield return Expected(source.Seller, sellerMinor, source, refund, currency);
            yield return Expected(source.Platform, refund.AmountMinor - sellerMinor, source, refund, currency);
        }
    }

    private static ExpectedLine Expected(Split split, long amount, Capture capture, Refund refund, string currency) =>
        new(new MatchKey(capture.PaymentReference, refund.Reference, split.Reference, split.Account, currency),
            amount, capture.OrderId, refund.Reference);

    private static void ValidateRow(ReportRow row)
    {
        Validate.Id(row.Id);
        Validate.Id(row.PaymentReference);
        Validate.Id(row.OperationReference);
        Validate.Id(row.SplitReference);
        Validate.Id(row.Account);
        Validate.Currency(row.Currency);
        Validate.Money(row.AmountMinor);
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
