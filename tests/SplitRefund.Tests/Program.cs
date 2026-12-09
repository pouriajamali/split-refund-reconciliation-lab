// Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
using System.Text.Json;
using SplitRefund;

var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
T Load<T>(string name) => JsonSerializer.Deserialize<T>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "wrong-account", name)), options)!;
var intent = Load<Intent>("intent.json");
var rows = Load<ReportRow[]>("psp.json");
var oracle = Load<Oracle>("expected.json");
var row = rows[0];
var seller = row with { Id = "seller-row", Account = "seller", SplitReference = "split-seller", AmountMinor = 2550 };
var platform = row with { AmountMinor = 450 };

var baseTests = new (string Name, Action Run)[]
{
    ("wrong-account oracle", () =>
    {
        var report = Reconciler.Run(intent, rows);
        Equal("differences", report.Status);
        Equal(oracle.TotalOnlyPass, report.TotalOnlyPass);
        Equal(oracle.TotalDeltaMinor, report.Totals.Single().DeltaMinor);
        Sequence(oracle.ReplayIds, report.ReplayIds);
        Sequence(oracle.Accounts, report.Comparisons.Select(x =>
            new AccountOracle(x.Key.Account, x.ExpectedMinor, x.ActualMinor, x.DeltaMinor, x.Reason)));
        Equal("psp-01", report.Comparisons[0].ReportRows.Single().Id);
        Equal("order-demo", report.Comparisons[1].ExpectedLines.Single().OrderId);
    }),
    ("full key matches", () => Equal("matched", Reconciler.Run(intent, [seller, platform]).Status)),
    ("exact retry contributes once", () => Equal(3000L, Reconciler.Run(intent, [row, row]).Totals.Single().ActualMinor)),
    ("conflicting identity quarantined", () =>
    {
        var report = Reconciler.Run(intent, [row, row with { Account = "seller" }, row]);
        Equal("incomplete", report.Status);
        Equal(false, report.TotalOnlyPass);
        Equal(0L, report.Totals.Single().ActualMinor);
        Equal(2, report.Conflicts.Single().Variants.Length);
        Sequence(new[] { row.Id }, report.ReplayIds);
    }),
    ("equal amount with wrong split does not match", () =>
    {
        var report = Reconciler.Run(intent, [seller with { SplitReference = "unrelated" }, platform]);
        Equal(true, report.TotalOnlyPass);
        Equal(2, report.Comparisons.Count(x => x.DeltaMinor != 0));
    }),
    ("currency and operations stay separate", () =>
    {
        var report = Reconciler.Run(intent, [seller with { OperationReference = "other" }, platform with { Currency = "USD" }]);
        Equal(3, report.Totals.Length);
        Equal(false, report.TotalOnlyPass);
    }),
    ("payment references stay separate", () =>
        Equal(2, Reconciler.Run(intent, [row with { PaymentReference = "other" }]).Totals.Length)),
    ("missing report rows", () =>
        Equal(-3000L, Reconciler.Run(intent, []).Totals.Single().DeltaMinor)),
    ("refund over capture rejected", () => Reject(() => Reconciler.Run(
        intent with { Refunds = [intent.Refunds[0] with { AmountMinor = 10_001 }] }, rows))),
    ("invalid capture allocation rejected", () => Reject(() => Reconciler.Run(
        intent with { Captures = [intent.Captures[0] with { AmountMinor = 9_999 }] }, rows))),
    ("zero amount rejected", () => Reject(() => Reconciler.Run(intent, [row with { AmountMinor = 0 }]))),
    ("null report element rejected", () => Reject(() => Reconciler.Run(intent, [null!])))
};

var tests = baseTests.Concat(UpgradeCases.Create()).ToArray();
var failed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {test.Name}. {error.Message}");
    }
}

Console.WriteLine($"{tests.Length - failed}/{tests.Length} passed");
return failed == 0 ? 0 : 1;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}.");
}
static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
{
    if (!expected.SequenceEqual(actual))
        throw new Exception($"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}].");
}
static void Reject(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Expected invalid input.");
}

record Oracle(bool TotalOnlyPass, long TotalDeltaMinor, string[] ReplayIds, AccountOracle[] Accounts);
record AccountOracle(string Account, long ExpectedMinor, long ActualMinor, long DeltaMinor, string Reason);
