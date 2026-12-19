# Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
from hashlib import sha256
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

fixture = Path("fixtures")
command = ["dotnet", sys.argv[1]]
def replay(directory):
    return json.loads(subprocess.check_output([*command, str(directory)]))

report = replay(fixture)
expected = json.loads((fixture / "expected.json").read_bytes())
for key, value in expected.items():
    if report[key] != value:
        raise AssertionError((key, value, report[key]))
receipt = report["receipt"]
follow_up = report["followUp"]
assert receipt["approvedBy"] == "operations"
assert follow_up["previousReceiptId"] == receipt["id"]
assert follow_up["sha256"] == sha256((fixture / "correction.json").read_bytes()).hexdigest()
assert report["ledgerEvidence"]["closeReceiptId"] == receipt["id"]
assert report["ledgerEvidence"]["disposition"] == "correlation-only"
assert replay(fixture) == report

with tempfile.TemporaryDirectory() as scratch:
    directory = shutil.copytree(fixture, Path(scratch) / "fixtures")
    tampered = directory / "adjustments.json"
    tampered.write_bytes(tampered.read_bytes() + b" ")
    result = replay(directory)
    assert result["receipt"] is None and result["followUp"] is None
    assert result["steps"][2] == ["Held", "invalid-evidence", True]

print(json.dumps(report, indent=2))
print("PASS: expected steps, stable replay, receipt link, ledger boundary and digest tamper.", file=sys.stderr)
