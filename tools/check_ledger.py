# Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
"""Exercise a verified, pinned public Ledger package in a fresh synthetic book."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import zipfile

RELEASE = "v0.1.0-preview.3"
COMMIT = "36cfa2f042a50b2bffa9680dca09dd1d311fa430"
FINGERPRINT = "SHA256:AgU5bZlJSjUu0KsWMmVEEr+BfXpcMVNroTA33bHcQdU"
ARCHIVE = f"financial-reconciliation-ledger-{RELEASE}-win-x64.zip"
ARCHIVE_SHA = "91e7bcf8f6b2e3c2480179123623b544837dc356f5719e67677870a2367b668a"
CUTOFF = "2026-01-01T00:00:00Z"
PROJECT = Path(__file__).resolve().parent.parent


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def invoke(args, expected=0, **options):
    command = subprocess.run(args, capture_output=True, timeout=30, **options)
    require(command.returncode == expected,
            f"Expected exit {expected}, got {command.returncode} from {args[0]}: "
            f"{command.stdout[:500]!r} {command.stderr[:500]!r}")
    return command.stdout


def digest(path):
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def save(path, data):
    with path.open("x", encoding="utf-8") as file:
        json.dump(data, file, indent=2)
        file.write("\n")


def prepare(download, work):
    key = download / "SIGNING-PUBLIC-KEY.pub"
    signature = download / "SHA256SUMS.txt.sig"
    checksum = (download / "SHA256SUMS.txt").read_bytes()
    require(invoke(["ssh-keygen", "-lf", str(key)]).split()[1].decode() == FINGERPRINT,
            "Unexpected publisher key fingerprint")
    signers = work / "allowed-signers"
    signers.write_bytes(b"pouriajamali " + key.read_bytes().strip() + b"\n")
    invoke(["ssh-keygen", "-Y", "verify", "-f", str(signers), "-I", "pouriajamali",
            "-n", "file", "-s", str(signature)], input=checksum)
    entries = [line.split()[0] for line in checksum.decode("ascii").splitlines()
               if line.split()[-1].lstrip("*") == ARCHIVE]
    archive = download / ARCHIVE
    require(entries == [ARCHIVE_SHA] and digest(archive) == ARCHIVE_SHA, "Ledger archive SHA-256 mismatch")

    target = work / "vendor"
    with zipfile.ZipFile(archive) as package:
        names = [item.filename for item in package.infolist()]
        require(len(names) == len({name.casefold() for name in names}), "Duplicate ZIP path")
        for name in names:
            require(re.fullmatch(r"[A-Za-z0-9_. /+-]+", name) and
                    all(part not in ("", ".", "..") for part in name.rstrip("/").split("/")),
                    f"Unsafe ZIP member {name}")
        package.extractall(target)
    binary, = target.rglob("ledger.exe")
    manifest = json.loads((binary.parent / "BUILD-MANIFEST.json").read_bytes())
    require(manifest["sourceCommit"] == COMMIT and manifest["rid"] == "win-x64", "Unexpected Ledger build commit")
    return binary


def synthetic_inputs(work):
    # A distinct toy LAB scenario uses the same integers as the EUR example.
    fixture = PROJECT / "fixtures" / "wrong-account"
    intent = json.loads((fixture / "intent.json").read_bytes())
    psp = json.loads((fixture / "psp.json").read_bytes())
    intent["orders"][0]["currency"] = "LAB"
    for row in psp:
        row["currency"] = "LAB"
    save(work / "lab-intent.json", intent)
    save(work / "lab-psp.json", psp)


def adapt(proposal, book_id):
    require(proposal["currency"] == "LAB" and proposal["status"] == "review-required",
            "Only the synthetic LAB proposal is supported")
    accounts = {"seller": "cash", "platform": "clearing"}
    return {
        "profile": "synthetic-ledger-v1", "bookId": book_id,
        "requestId": "SR_" + proposal["id"][3:43].upper(), "unit": "LAB", "scale": 2,
        "splits": [{"account": accounts[line["account"]], "debit": line["debitMinor"],
                    "credit": line["creditMinor"]} for line in proposal["lines"]],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("download", type=Path)
    parser.add_argument("work", type=Path)
    parser.add_argument("split_refund_dll", type=Path)
    args = parser.parse_args()
    work = args.work.resolve()
    require(work.is_relative_to(PROJECT / "artifacts"), "Work path must be under local artifacts/")
    work.mkdir()
    binary = prepare(args.download.resolve(), work)
    version = invoke([str(binary), "--version"]).decode().strip()
    require(version == f"Financial Reconciliation Ledger {RELEASE[1:]}", "Unexpected Ledger version")

    synthetic_inputs(work)
    book = work / "synthetic-book"
    report = json.loads(invoke(["dotnet", str(args.split_refund_dll.resolve()), "reconcile",
                                str(work / "lab-intent.json"), str(work / "lab-psp.json"), "--as-of", CUTOFF], 2))
    proposal, = report["journalProposals"]
    init = json.loads(invoke([str(binary), "init", str(book)]))
    post = adapt(proposal, init["bookId"])
    expected = [{"account": "cash", "debit": 2550, "credit": 0},
                {"account": "clearing", "debit": 0, "credit": 2550}]
    require(sorted(post["splits"], key=lambda line: line["account"]) == expected, "Unexpected journal legs")
    request = work / "post.json"
    save(request, post)
    posted = json.loads(invoke([str(binary), "post", str(book), str(request)]))["result"]
    replay = json.loads(invoke([str(binary), "post", str(book), str(request)]))["result"]
    require(posted["disposition"] == "posted" and replay["disposition"] == "replayed" and
            (posted["receipt"], posted["receiptSha256"]) == (replay["receipt"], replay["receiptSha256"]),
            "Replay changed the native receipt")
    receipt = json.loads(posted["receipt"])
    require(receipt["sequence"] == 1 and receipt["totalDebitMinor"] == 2550, "Unexpected native receipt")

    changed = work / "changed-post.json"
    save(changed, post | {"splits": [{"account": "cash", "debit": 2551, "credit": 0},
                                     {"account": "clearing", "debit": 0, "credit": 2551}]})
    rejected = json.loads(invoke([str(binary), "post", str(book), str(changed)], 2))
    require(rejected["reason"] == "REQUEST_ID_CONFLICT", "Unexpected changed-content result")
    statement = work / "statement.json"
    save(statement, {"schema": "synthetic-statement-v1", "bookId": init["bookId"], "unit": "LAB",
                     "scale": 2, "throughSequence": 1, "rows": [{"requestId": post["requestId"], "amountMinor": 2550}]})
    comparison = json.loads(invoke([str(binary), "reconcile", str(book), str(statement), str(work / "comparison")]))
    require(comparison["outcome"] == "pass", "Unexpected Ledger comparison")
    evidence = {
        "ledgerVersion": version, "sourceCommit": COMMIT, "archiveSha256": ARCHIVE_SHA,
        "signatureVerifiedWithPublisherFingerprint": FINGERPRINT,
        "splitRefundCliExit": 2, "journalScope": "synthetic LAB/scale2",
        "expectedAndActualSplits": expected, "posted": posted["disposition"], "replayed": replay["disposition"],
        "receiptSha256": posted["receiptSha256"], "sequence": receipt["sequence"],
        "changedContent": rejected["reason"], "comparison": comparison["outcome"]
    }
    save(work / "evidence.json", evidence)
    print(json.dumps(evidence, indent=2))


if __name__ == "__main__":
    main()
