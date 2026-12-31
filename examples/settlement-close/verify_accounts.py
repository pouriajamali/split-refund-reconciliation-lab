# Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
"""Run the account correction scenarios through the published executable."""

import copy
from hashlib import sha256
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


fixture = Path(__file__).resolve().parent / "fixtures" / "accounts"
command = ["dotnet", str(Path(sys.argv[1]).resolve()), "--account-corrections"]
candidates = json.loads((fixture / "account-corrections.json").read_bytes())
v2, _, v3, _ = candidates


def replay(directory, succeeds=True):
    process = subprocess.run([*command, str(directory)], capture_output=True, check=False)
    if not succeeds:
        assert process.returncode == 2 and not process.stdout, process
        return process.stderr.decode()
    assert process.returncode == 0 and not process.stderr, process
    return json.loads(process.stdout)


def changes(rows):
    return [(row["account"], row["beforeMinor"], row["afterMinor"], row["deltaMinor"]) for row in rows]


def check_report(result, receipt, version, expected):
    assert result["state"] == "Closed" and result["originalReceiptUnchanged"]
    assert result["closedReceipt"] == receipt
    assert (result["currency"], result["unit"], result["scale"]) == ("EUR", "minor", 2)
    assert result["bankMinor"] == result["gatewayMinor"] == 100_000
    assert result["ledgerPostingAllowed"] is False
    report = result["correctionReport"]
    assert (report["closedVersion"], report["currentVersion"]) == (1, version)
    assert report["closedTotalMinor"] == report["currentTotalMinor"] == 0
    assert changes(report["cumulativeDifferences"]) == expected
    for row in report["decisions"]:
        if row["status"] == "applied":
            assert row["payloadSha256"] and sum(change["deltaMinor"] for change in row["differences"]) == 0
        else:
            assert row["differences"] == []
    return report["decisions"]


result = replay(fixture)
assert replay(fixture) == result
receipt = result["closedReceipt"]
assert receipt["id"] == v2["receiptId"] == v3["receiptId"]
v2_changes = [("holding", 0, -375, -375), ("seller", -375, 0, 375)]
v3_changes = [("holding", -375, 0, 375), ("platform", 375, 450, 75), ("seller", 0, -450, -450)]
cumulative = [("platform", 375, 450, 75), ("seller", -375, -450, -75)]
decisions = check_report(result, receipt, 3, cumulative)
assert [row["status"] for row in decisions] == ["applied", "duplicate", "applied", "duplicate"]
assert changes(decisions[0]["differences"]) == v2_changes
assert changes(decisions[2]["differences"]) == v3_changes
assert decisions[0]["payloadSha256"] == decisions[1]["payloadSha256"] == decisions[3]["payloadSha256"]
print("PASS: wrong-account correction at a fixed total, multiple versions, repeat and late repeat")

with tempfile.TemporaryDirectory() as scratch:
    directory = shutil.copytree(fixture, Path(scratch) / "accounts")
    attempts = directory / "account-corrections.json"

    def run(*rows):
        attempts.write_text(json.dumps(rows), encoding="utf-8")
        return replay(directory)

    baseline_result = run()
    assert check_report(baseline_result, receipt, 1, []) == []
    wrong_total = copy.deepcopy(v3)
    wrong_total["entries"][1]["amount"] += 1
    cases = [
        (v3, "predecessor-mismatch"),
        (dict(v2, receiptId="different-receipt"), "receipt-mismatch"),
        (dict(v2, currency="USD"), "scope-mismatch"),
        (dict(v2, unit="major"), "scope-mismatch"),
        (dict(v2, scale=3), "scope-mismatch"),
        (dict(v2, previousId="unknown"), "predecessor-mismatch"),
        (dict(v2, id="has a space"), "invalid-correction"),
        (v2, "balanced-replacement"),
        (dict(v2, entries=v3["entries"]), "correction-id-conflict"),
        (dict(v2, id="other-amendment"), "stale-version"),
        (wrong_total, "control-total-mismatch"),
        (dict(v3, previousId="another-amendment"), "predecessor-mismatch"),
        (dict(v3, entries=[]), "invalid-entries"),
        (dict(v3, entries=[None]), "invalid-entries"),
        (v3, "balanced-replacement"),
    ]
    mid = check_report(run(*(row for row, _ in cases[:-1])), receipt, 2, v2_changes)
    assert [item["reason"] for item in mid] == [reason for _, reason in cases[:-1]]
    checked = check_report(run(*(row for row, _ in cases)), receipt, 3, cumulative)
    assert [item["reason"] for item in checked] == [reason for _, reason in cases]
    print("PASS: receipt binding, late predecessor retry, scope, ID conflict, stale version and total control")

    max_amount = 10**12
    big = [{"account": "A", "amount": max_amount}] * 500 + [{"account": "B", "amount": -max_amount}] * 500
    too_large = [{"account": "A", "amount": max_amount + 1}, {"account": "B", "amount": -(max_amount + 1)}]
    boundary = [
        dict(v2, entries=big + [{"account": "B", "amount": 0}]),
        dict(v2, entries=too_large),
        dict(v2, entries=big),
    ]
    expected = [("A", 0, 500 * max_amount, 500 * max_amount),
                ("B", 0, -500 * max_amount, -500 * max_amount),
                ("platform", 375, 0, -375), ("seller", -375, 0, 375)]
    checked = check_report(run(*boundary), receipt, 2, expected)
    assert [item["reason"] for item in checked] == ["invalid-entries", "invalid-entries", "balanced-replacement"]
    print("PASS: maximum row count and signed magnitude, aggregate bound, account removal")

    baseline = directory / "adjustment-accounts.json"
    manifest = directory / "manifest.json"
    original_baseline = baseline.read_bytes()
    baseline.write_bytes(original_baseline + b" ")
    assert "invalid-account-baseline" in replay(directory, succeeds=False)

    def pin_baseline(content):
        baseline.write_bytes(content)
        updated = json.loads(manifest.read_bytes())
        updated["accountBaselineSha256"] = sha256(content).hexdigest()
        manifest.write_text(json.dumps(updated), encoding="utf-8")

    pin_baseline(original_baseline.replace(b"375", b"376"))
    assert "invalid-account-baseline" in replay(directory, succeeds=False)
    pin_baseline(original_baseline.replace(b'"seller"', b'"holding"'))
    changed = run(v2)
    assert changed["closedReceipt"]["id"] != receipt["id"]
    assert changed["closedReceipt"]["revision"] != receipt["revision"]
    decision = check_report(changed, changed["closedReceipt"], 1, [])[0]
    assert decision["reason"] == "receipt-mismatch"
    attempts.write_bytes(b"[{")
    replay(directory, succeeds=False)
    print("PASS: pinned baseline and positional amounts, distinct close revision, malformed input")
