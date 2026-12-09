// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace SplitRefund;

public sealed record Order(
    [property: JsonRequired] string Id,
    [property: JsonRequired] string Currency,
    [property: JsonRequired] long AmountMinor);

public sealed record Capture(
    [property: JsonRequired] string PaymentReference,
    [property: JsonRequired] string OrderId,
    [property: JsonRequired] long AmountMinor,
    [property: JsonRequired] Split Seller,
    [property: JsonRequired] Split Platform);

public sealed record Split(
    [property: JsonRequired] string Reference,
    [property: JsonRequired] string Account,
    [property: JsonRequired] long AmountMinor);

public sealed record Refund(
    [property: JsonRequired] string Reference,
    [property: JsonRequired] string PaymentReference,
    [property: JsonRequired] long AmountMinor);

public sealed record Intent(
    [property: JsonRequired] Order[] Orders,
    [property: JsonRequired] Capture[] Captures,
    [property: JsonRequired] Refund[] Refunds);

public sealed record ReportRow(
    [property: JsonRequired] string Id,
    [property: JsonRequired] string PaymentReference,
    [property: JsonRequired] string OperationReference,
    [property: JsonRequired] string SplitReference,
    [property: JsonRequired] string Account,
    [property: JsonRequired] string Currency,
    [property: JsonRequired] long AmountMinor)
{
    internal MatchKey Key => new(PaymentReference, OperationReference, SplitReference, Account, Currency);
}

public sealed record MatchKey(
    string PaymentReference, string OperationReference, string SplitReference, string Account, string Currency);

public sealed record ExpectedLine(MatchKey Key, long AmountMinor, string OrderId, string IntentReference);

public sealed record Comparison(
    MatchKey Key, long ExpectedMinor, long ActualMinor, long DeltaMinor,
    string Reason, ExpectedLine[] ExpectedLines, ReportRow[] ReportRows);

public sealed record Total(
    string PaymentReference, string OperationReference, string Currency,
    long ExpectedMinor, long ActualMinor, long DeltaMinor);

public sealed record RowConflict(string Id, ReportRow[] Variants);

public sealed record Result(
    string Schema, string Status, bool TotalOnlyPass, Total[] Totals,
    Comparison[] Comparisons, string[] ReplayIds, RowConflict[] Conflicts);

internal static class Validate
{
    internal const int MaxItems = 1000;
    internal const long MaxMinor = 1_000_000_000_000;

    internal static void Require(bool condition, string error)
    {
        if (!condition)
            throw new InvalidDataException(error);
    }

    internal static void Id(string? value) =>
        Require(value is { Length: > 0 and <= 80 } && value.All(c =>
            char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'), "Invalid identifier.");

    internal static void Currency(string? value) =>
        Require(value is { Length: 3 } && value.All(char.IsAsciiLetterUpper), "Invalid currency code.");

    internal static void Money(long amount) =>
        Require(amount is > 0 and <= MaxMinor, "Amount must be positive integer minor units within the lab limit.");

    internal static void Items<T>(T[]? values) where T : class =>
        Require(values is { Length: <= MaxItems } && values.All(x => x is not null), "Missing or oversized input list.");
}
