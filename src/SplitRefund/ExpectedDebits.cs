// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
namespace SplitRefund;

internal static class ExpectedDebits
{
    internal static (ExpectedLine[] Refunds, FeeExpectation[] Fees) Build(Intent intent)
    {
        Validate.Items(intent.Orders);
        Validate.Items(intent.Captures);
        Validate.Items(intent.Refunds);
        Validate.Items(intent.Fees);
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

        var lookup = new Dictionary<(string, string), Refund>();
        foreach (var refund in intent.Refunds)
        {
            Validate.Id(refund.Reference);
            Validate.Id(refund.PaymentReference);
            Validate.Money(refund.AmountMinor);
            Validate.Require(lookup.TryAdd((refund.PaymentReference, refund.Reference), refund),
                "Duplicate refund reference within the payment.");
        }

        var refunds = new List<ExpectedLine>();
        foreach (var payment in intent.Refunds.GroupBy(x => x.PaymentReference))
        {
            if (!captures.TryGetValue(payment.Key, out var capture))
                throw new InvalidDataException("Refund lacks its capture.");

            var batch = payment.OrderBy(x => x.Sequence).ToArray();
            Validate.Require(batch.Length == 1 ? batch[0].Sequence >= 0 :
                batch.All(x => x.Sequence > 0) && batch.Select(x => x.Sequence).Distinct().Count() == batch.Length,
                "Multiple refunds require distinct positive sequences per payment.");

            var currency = orders[capture.OrderId].Currency;
            long refunded = 0;
            long sellerRefunded = 0;
            foreach (var refund in batch)
            {
                refunded += refund.AmountMinor;
                Validate.Require(refunded <= capture.AmountMinor, "Cumulative refund exceeds the capture.");
                // Round the cumulative target once, then emit the increment. On an exact tie the seller receives the cent.
                Int128 numerator = (Int128)refunded * capture.Seller.AmountMinor;
                long sellerTarget = (long)((2 * numerator + capture.AmountMinor) / (2 * capture.AmountMinor));
                long sellerMinor = sellerTarget - sellerRefunded;
                long platformMinor = refund.AmountMinor - sellerMinor;
                if (sellerMinor > 0)
                    refunds.Add(Line(capture, refund.Reference, capture.Seller, currency, "refund", sellerMinor));
                if (platformMinor > 0)
                    refunds.Add(Line(capture, refund.Reference, capture.Platform, currency, "refund", platformMinor));
                sellerRefunded = sellerTarget;
            }
        }

        var feeKeys = new HashSet<(string, string)>();
        var fees = new List<FeeExpectation>();
        foreach (var fee in intent.Fees)
        {
            Validate.Id(fee.Reference);
            Validate.Id(fee.PaymentReference);
            Validate.Id(fee.RefundReference);
            Validate.Id(fee.SplitReference);
            Validate.Id(fee.Account);
            Validate.Money(fee.AmountMinor);
            Validate.Utc(fee.DueAtUtc);
            Validate.Require(lookup.ContainsKey((fee.PaymentReference, fee.RefundReference)), "Fee lacks its refund.");
            Validate.Require(feeKeys.Add((fee.PaymentReference, fee.Reference)), "Duplicate fee reference within the payment.");
            var capture = captures[fee.PaymentReference];
            var split = new Split(fee.SplitReference, fee.Account, fee.AmountMinor);
            fees.Add(new FeeExpectation(
                Line(capture, fee.Reference, split, orders[capture.OrderId].Currency, "fee", fee.AmountMinor),
                fee.RefundReference, fee.DueAtUtc));
        }
        return (refunds.ToArray(), fees.ToArray());
    }

    private static ExpectedLine Line(Capture capture, string operation, Split split, string currency, string kind, long minor) =>
        new(new MatchKey(capture.PaymentReference, operation, split.Reference, split.Account, currency, kind),
            minor, capture.OrderId, operation);
}

internal sealed record FeeExpectation(ExpectedLine Line, string RefundReference, DateTimeOffset DueAtUtc);
