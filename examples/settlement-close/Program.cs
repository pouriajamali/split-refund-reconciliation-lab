// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text.Json;

var accountMode = args is ["--account-corrections", _];
if (!accountMode && args.Length != 1)
{
    Console.Error.WriteLine("Usage: SettlementClose [--account-corrections] <fixture-directory>");
    return 2;
}
var directory = args[^1];
try
{
    var manifest = Read<Manifest>("manifest.json");
    if (accountMode)
    {
        var report = AccountCorrectionDemo.Run(manifest, Bytes);
        Console.WriteLine(JsonSerializer.Serialize(report, Settlement.Json));
        return 0;
    }
    var batch = new Settlement(manifest);
    var steps = new List<Step>();
    steps.Add(batch.Accept("bank", Bytes("bank.json")));
    steps.Add(batch.Accept("gateway", Bytes("gateway.json")));
    steps.Add(batch.Accept("adjustments", Bytes("correction.json")));
    steps.Add(batch.Accept("adjustments", Bytes("adjustments.json")));
    steps.Add(batch.Accept("adjustments", Bytes("adjustments.json")));
    steps.Add(batch.Approve("operations", new string('0', 64)));
    steps.Add(batch.Approve("operations", batch.Revision));
    var original = batch.Receipt;
    steps.Add(batch.Accept("adjustments", Bytes("adjustments.json")));
    steps.Add(batch.Correct("adjustments", Bytes("correction.json")));
    var followUp = batch.FollowUp;
    Console.WriteLine(JsonSerializer.Serialize(new {
        steps = steps.Skip(1).Select(x => new object[] { x.State, x.Reason, x.AmountsMatch }),
        batch.BankMinor, batch.GatewayMinor, OriginalReceiptUnchanged = original == batch.Receipt,
        batch.Receipt, followUp, LedgerPostingAllowed = false,
        LedgerEvidence = new {
            batch = manifest.BatchId, currency = manifest.Currency,
            closeReceiptId = original?.Id, evidenceRevision = original?.Revision,
            ledgerProfile = "synthetic-ledger-v1", disposition = "correlation-only"
        }
    }, Settlement.Json));
    return 0;

    byte[] Bytes(string file) => File.ReadAllBytes(Path.Combine(directory, file));
    T Read<T>(string file) => JsonSerializer.Deserialize<T>(Bytes(file), Settlement.Json)
        ?? throw new InvalidDataException(file);
}
catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or OverflowException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

record RequiredFragment(string Source, int Version, string Sha256);
record Manifest(string BatchId, string Currency, Dictionary<string, RequiredFragment> Required,
    string? AccountBaselineSha256 = null);
record Fragment(string Source, int Version, string Currency, long[] Entries);
record Step(string State, string Reason, bool AmountsMatch);
record CloseReceipt(string Id, string Revision, string ApprovedBy);
record FollowUp(string PreviousReceiptId, string Fragment, int Version, string Sha256);

sealed class Settlement
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
        WriteIndented = true, AllowDuplicateProperties = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };
    private readonly Manifest manifest;
    private readonly Dictionary<string, Fragment> evidence = new(StringComparer.Ordinal);
    private Dictionary<string, long>? accountBaseline;

    public Settlement(Manifest manifest)
    {
        this.manifest = manifest;
        if (manifest.Currency != "EUR" || string.IsNullOrWhiteSpace(manifest.BatchId) ||
            manifest.Required is null ||
            (manifest.AccountBaselineSha256 is not null && !ValidHash(manifest.AccountBaselineSha256)) ||
            !manifest.Required.Keys.ToHashSet().SetEquals(["bank", "gateway", "adjustments"]) ||
            manifest.Required.Any(pair => pair.Value is null || pair.Value.Version != 1 ||
                pair.Value.Source != (pair.Key == "bank" ? "bank" : "gateway") ||
                !ValidHash(pair.Value.Sha256)))
            throw new InvalidDataException("Unexpected batch or evidence manifest.");
    }

    private static bool ValidHash(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public string Revision
    {
        get
        {
            var fragments = evidence.Keys.Order(StringComparer.Ordinal)
                .Select(key => new { key, fragment = manifest.Required[key] });
            return accountBaseline is null
                ? Hash(JsonSerializer.SerializeToUtf8Bytes(new {
                    manifest.BatchId, manifest.Currency, Evidence = fragments
                }))
                : Hash(JsonSerializer.SerializeToUtf8Bytes(new {
                    manifest.BatchId, manifest.Currency, Evidence = fragments, manifest.AccountBaselineSha256
                }));
        }
    }
    public CloseReceipt? Receipt { get; private set; }
    public FollowUp? FollowUp { get; private set; }
    public AccountCorrectionReview? AccountReview { get; private set; }
    public long BankMinor => Sum("bank");
    public long GatewayMinor => checked(Sum("gateway") + Sum("adjustments"));
    private long Sum(string key) => evidence.TryGetValue(key, out var fragment) ? fragment.Entries.Sum() : 0;
    private bool AmountsMatch => evidence.ContainsKey("bank") && evidence.ContainsKey("gateway") &&
        BankMinor == GatewayMinor;
    private bool Complete => evidence.Count == manifest.Required.Count &&
        (manifest.AccountBaselineSha256 is null || accountBaseline is not null);
    private string State => Receipt is not null ? "Closed" : Complete && AmountsMatch ? "Ready" : "Held";
    private Step Report(string reason) => new(State, reason, AmountsMatch);

    public Step Accept(string key, byte[] bytes)
    {
        if (!manifest.Required.TryGetValue(key, out var pinned) || Hash(bytes) != pinned.Sha256)
            return Report("invalid-evidence");
        var fragment = JsonSerializer.Deserialize<Fragment>(bytes, Json);
        if (fragment is null || fragment.Currency != manifest.Currency || fragment.Source != pinned.Source ||
            fragment.Version != pinned.Version || fragment.Entries is not { Length: > 0 })
            return Report("invalid-evidence");
        if (!evidence.TryAdd(key, fragment)) return Report("duplicate");
        return Report(!Complete ? "missing-fragment" : AmountsMatch ? "complete-and-reconciled" : "bank-mismatch");
    }

    public Step Approve(string actor, string revision)
    {
        if (Receipt is not null) return Report("already-closed");
        if (State != "Ready" || actor != "operations" || revision != Revision)
            return Report("approval-mismatch");
        Receipt = new(Hash(JsonSerializer.SerializeToUtf8Bytes(new { revision, actor })), revision, actor);
        if (accountBaseline is not null)
            AccountReview = new AccountCorrectionReview(Receipt.Id, manifest.Currency, accountBaseline);
        return Report("operations-approved");
    }

    public Step AcceptAccountBaseline(byte[] bytes)
    {
        if (Receipt is not null) return Report("already-closed");
        if (!evidence.TryGetValue("adjustments", out var adjustments) ||
            manifest.AccountBaselineSha256 != Hash(bytes))
            return Report("invalid-account-baseline");
        var baseline = JsonSerializer.Deserialize<AccountBaseline>(bytes, Json);
        if (baseline is null || !AccountCorrectionReview.MatchesScope(
                manifest.Currency, baseline.Currency, baseline.Unit, baseline.Scale) ||
            !AccountCorrectionReview.TryAggregate(baseline.Entries, out var totals, out _) ||
            !baseline.Entries!.Select(row => row!.Amount).SequenceEqual(adjustments.Entries))
            return Report("invalid-account-baseline");
        if (accountBaseline is not null) return Report("duplicate");
        accountBaseline = totals;
        return Report(Complete && AmountsMatch ? "complete-and-reconciled" :
            Complete ? "bank-mismatch" : "missing-fragment");
    }

    public Step Correct(string key, byte[] bytes)
    {
        if (Receipt is null || key != "adjustments") return Report("correction-needs-closed-receipt");
        if (AccountReview is not null) return Report("account-correction-required");
        var original = evidence[key];
        var corrected = JsonSerializer.Deserialize<Fragment>(bytes, Json);
        if (corrected is null || corrected.Currency != original.Currency ||
            corrected.Source != original.Source || corrected.Version != original.Version + 1 ||
            corrected.Entries is not { Length: > 0 })
            return Report("invalid-correction");
        var candidate = new FollowUp(Receipt.Id, key, corrected.Version, Hash(bytes));
        if (FollowUp is not null) return Report(FollowUp == candidate ? "duplicate" : "correction-conflict");
        FollowUp = candidate;
        return Report("follow-up-opened");
    }
}
