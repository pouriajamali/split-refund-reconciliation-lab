// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SplitRefund;

public sealed record JournalLine(string Account, string SplitReference, long DebitMinor, long CreditMinor);
public sealed record JournalProposal(string Id, string Status, string PaymentReference,
    string OperationReference, string Currency, JournalLine[] Lines, string[] ReportRowIds);

internal static class Journal
{
    internal static JournalProposal Create(Comparison[] differences)
    {
        var scope = differences[0].Key;
        var lines = differences.Select(x => new JournalLine(x.Key.Account, x.Key.SplitReference,
            Math.Max(-x.DeltaMinor, 0), Math.Max(x.DeltaMinor, 0))).ToArray();
        var evidence = differences.SelectMany(x => x.ReportRows).OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
        var seed = JsonSerializer.Serialize(new { scope.PaymentReference, scope.OperationReference, scope.Currency, lines, evidence });
        var id = "sr-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
        return new JournalProposal(id, "review-required", scope.PaymentReference, scope.OperationReference,
            scope.Currency, lines, evidence.Select(x => x.Id).ToArray());
    }
}
