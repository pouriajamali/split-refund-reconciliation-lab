// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;

record AccountEntry([property: JsonRequired] string Account, [property: JsonRequired] long Amount);
record AccountBaseline(string Currency, string Unit, int Scale, AccountEntry?[]? Entries);
record AccountCorrection(string ReceiptId, string Id, int Version,
    [property: JsonRequired] string? PreviousId, string Currency, string Unit, int Scale,
    AccountEntry?[]? Entries);
record AccountDifference(string Account, long BeforeMinor, long AfterMinor, long DeltaMinor);
record CorrectionDecision(string? Id, int Version, string Status, string Reason,
    string? PayloadSha256, IReadOnlyList<AccountDifference> Differences);

sealed class AccountCorrectionReview(string receiptId, string currency, Dictionary<string, long> closed)
{
    public const string Unit = "minor";
    public const int Scale = 2;
    private const long MaxEntry = 1_000_000_000_000;
    private const int MaxEntries = 1_000;
    private readonly long controlTotal = closed.Values.Sum();
    private readonly Dictionary<string, string> applied = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> original = closed;
    private Dictionary<string, long> current = closed;
    private string? previousId;
    public int Version { get; private set; } = 1;
    public long ClosedTotalMinor => controlTotal;
    public long CurrentTotalMinor => current.Values.Sum();
    public AccountDifference[] CumulativeDifferences => Differences(original, current);

    public CorrectionDecision Apply(AccountCorrection? candidate)
    {
        CorrectionDecision Refused(string reason) =>
            new(candidate?.Id, candidate?.Version ?? 0, "rejected", reason, null, []);

        if (candidate is null || !ValidId(candidate.Id)) return Refused("invalid-correction");
        var digest = Settlement.Hash(JsonSerializer.SerializeToUtf8Bytes(candidate, Settlement.Json));
        if (applied.TryGetValue(candidate.Id, out var existing))
            return existing == digest
                ? new(candidate.Id, candidate.Version, "duplicate", "already-applied", digest, [])
                : Refused("correction-id-conflict");
        if (candidate.ReceiptId != receiptId) return Refused("receipt-mismatch");
        if (!MatchesScope(currency, candidate.Currency, candidate.Unit, candidate.Scale))
            return Refused("scope-mismatch");
        if (candidate.Version <= Version) return Refused("stale-version");
        if (candidate.Version != Version + 1 || candidate.PreviousId != previousId)
            return Refused("predecessor-mismatch");
        if (!TryAggregate(candidate.Entries, out var replacement, out var total))
            return Refused("invalid-entries");
        if (total != controlTotal) return Refused("control-total-mismatch");

        var differences = Differences(current, replacement);
        applied.Add(candidate.Id, digest);
        current = replacement;
        previousId = candidate.Id;
        Version = candidate.Version;
        return new(candidate.Id, candidate.Version, "applied", "balanced-replacement", digest, differences);
    }

    public static bool MatchesScope(string expectedCurrency, string? currency, string? unit, int scale) =>
        currency == expectedCurrency && unit == Unit && scale == Scale;

    internal static bool TryAggregate(AccountEntry?[]? rows, out Dictionary<string, long> totals,
        out long total)
    {
        totals = new(StringComparer.Ordinal);
        total = 0;
        if (rows is not { Length: > 0 and <= MaxEntries }) return false;
        foreach (var row in rows)
        {
            if (row is null || !ValidId(row.Account) || row.Amount is < -MaxEntry or > MaxEntry)
                return false;
            totals[row.Account] = totals.GetValueOrDefault(row.Account) + row.Amount;
            total += row.Amount;
        }
        return true;
    }

    private static bool ValidId(string? value) => value is { Length: > 0 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static AccountDifference[] Differences(Dictionary<string, long> before,
        Dictionary<string, long> after) =>
        before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(account => new AccountDifference(account, before.GetValueOrDefault(account),
                after.GetValueOrDefault(account), after.GetValueOrDefault(account) - before.GetValueOrDefault(account)))
            .Where(change => change.DeltaMinor != 0)
            .ToArray();
}
