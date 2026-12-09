// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
namespace SplitRefund;

internal sealed record History(
    ReportRow[] ActiveRows, string[] ReplayIds, RowConflict[] Conflicts,
    Correction[] Corrections, CorrectionIssue[] CorrectionIssues, string[] FutureRowIds);

internal static class ReportHistory
{
    internal static History Read(ReportRow[] rows, DateTimeOffset asOfUtc)
    {
        Validate.Items(rows);
        foreach (var row in rows)
        {
            Validate.Id(row.Id);
            Validate.Id(row.PaymentReference);
            Validate.Id(row.OperationReference);
            Validate.Id(row.SplitReference);
            Validate.Id(row.Account);
            Validate.Currency(row.Currency);
            Validate.Money(row.AmountMinor);
            Validate.Require(row.Kind is "refund" or "fee", "Unsupported report row kind.");
            if (row.BookedAtUtc is { } booked)
                Validate.Utc(booked);
            if (row.ReplacesId is not null)
                Validate.Id(row.ReplacesId);
            Validate.Require(row.BookedAtUtc.HasValue || row.Kind == "refund" && row.ReplacesId is null,
                "Fees and replacements require a UTC booking time.");
        }

        var futureIds = rows.Where(x => x.BookedAtUtc > asOfUtc).Select(x => x.Id)
            .Distinct().Order(StringComparer.Ordinal).ToArray();
        var versions = rows.Where(x => x.BookedAtUtc is null || x.BookedAtUtc <= asOfUtc)
            .GroupBy(x => x.Id).OrderBy(x => x.Key, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.Ordinal);
        var variants = versions.ToDictionary(group => group.Key, group => group.Value.Distinct()
            .OrderBy(row => row.PaymentReference, StringComparer.Ordinal)
            .ThenBy(row => row.OperationReference, StringComparer.Ordinal)
            .ThenBy(row => row.Kind, StringComparer.Ordinal)
            .ThenBy(row => row.Currency, StringComparer.Ordinal)
            .ThenBy(row => row.SplitReference, StringComparer.Ordinal)
            .ThenBy(row => row.Account, StringComparer.Ordinal)
            .ThenBy(row => row.AmountMinor)
            .ThenBy(row => row.BookedAtUtc)
            .ThenBy(row => row.ReplacesId, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
        var replays = variants.Where(x => x.Value.Length < versions[x.Key].Length).Select(x => x.Key).ToArray();
        var conflicts = variants.Where(x => x.Value.Length > 1).Select(x => new RowConflict(x.Key, x.Value)).ToArray();

        var graph = variants.Keys.ToDictionary(id => id, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var row in variants.Values.SelectMany(x => x).Where(x => x.ReplacesId is not null))
        {
            string target = row.ReplacesId!;
            if (!graph.ContainsKey(target))
                graph.Add(target, new HashSet<string>(StringComparer.Ordinal));
            graph[row.Id].Add(target);
            graph[target].Add(row.Id);
        }

        var active = new List<ReportRow>();
        var corrections = new List<Correction>();
        var issues = new List<CorrectionIssue>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in graph.Keys.Order(StringComparer.Ordinal))
        {
            if (!visited.Add(id))
                continue;
            var ids = new List<string> { id };
            for (int i = 0; i < ids.Count; i++)
                ids.AddRange(graph[ids[i]].Where(visited.Add));

            var component = ids.Order(StringComparer.Ordinal).ToArray();
            var members = component.Where(variants.ContainsKey).SelectMany(key => variants[key]).ToArray();
            var replacements = members.Where(row => row.ReplacesId is not null).ToArray();
            if (replacements.Length == 0)
            {
                if (members.Length == 1)
                    active.Add(members[0]);
                continue;
            }

            string? reason = ComponentIssue(component, members, replacements, variants);
            if (reason is not null)
            {
                issues.Add(new CorrectionIssue(reason, component, members));
                continue;
            }

            var replaced = replacements.Select(row => row.ReplacesId!).ToHashSet(StringComparer.Ordinal);
            active.Add(members.Single(row => !replaced.Contains(row.Id)));
            corrections.AddRange(replacements.Select(row => new Correction(variants[row.ReplacesId!][0], row)));
        }

        return new History(active.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray(), replays, conflicts,
            corrections.ToArray(), issues.ToArray(), futureIds);
    }

    private static string? ComponentIssue(string[] ids, ReportRow[] rows, ReportRow[] replacements,
        Dictionary<string, ReportRow[]> variants)
    {
        if (ids.Any(id => !variants.ContainsKey(id)))
            return "missing-predecessor";
        if (rows.Length != ids.Length)
            return "conflicting-row-id";
        if (replacements.Length == rows.Length)
            return "replacement-cycle";
        if (replacements.GroupBy(row => row.ReplacesId).Any(group => group.Count() > 1))
            return "replacement-fork";

        foreach (var replacement in replacements)
        {
            var prior = variants[replacement.ReplacesId!][0];
            if (replacement.PaymentReference != prior.PaymentReference ||
                replacement.OperationReference != prior.OperationReference ||
                replacement.Kind != prior.Kind || replacement.Currency != prior.Currency)
                return "replacement-scope-changed";
            if (prior.BookedAtUtc is null || replacement.BookedAtUtc <= prior.BookedAtUtc)
                return "non-increasing-booking-time";
        }
        return null;
    }
}
