# Copyright (c) 2026 Pouria Jamali. SPDX-License-Identifier: MIT
"""Link local settlement evidence to a separate synthetic Ledger demo receipt."""
from argparse import ArgumentParser
from hashlib import sha256
import json
from pathlib import Path


def link(settlement_bytes, ledger_bytes, statement_bytes):
    settlement, ledger, statement = (json.loads(value) for value in (
        settlement_bytes, ledger_bytes, statement_bytes))
    receipt = settlement["receipt"]
    batch = settlement["ledgerEvidence"]
    if (not receipt or batch["currency"] != "EUR" or batch["closeReceiptId"] != receipt["id"]
        or batch["evidenceRevision"] != receipt["revision"] or settlement["ledgerPostingAllowed"] is not False):
        raise ValueError("Expected a closed EUR batch with a bound reference-only receipt")
    if (ledger["schema"] != "synthetic-ledger-demo-v1" or ledger["complete"] is not True
        or ledger["outcome"] != "pass" or ledger["matching"]["outcome"] != "pass"
        or ledger["negative"]["outcome"] != "fail" or ledger["entries"] != 2
        or statement["schema"] != "synthetic-statement-v1" or statement["bookId"] != ledger["bookId"]
        or statement["unit"] != "LAB" or statement["scale"] != 2 or statement["throughSequence"] != 2
        or {item["requestId"]: item["amountMinor"] for item in statement["rows"]}
           != {"DEMO_A": 123456789012, "DEMO_B": 1000} or len(statement["rows"]) != 2):
        raise ValueError("Expected the separate Ledger LAB demo and its matching synthetic statement")
    return {"settlementCurrency": batch["currency"], "ledgerUnit": statement["unit"],
            "ledgerScale": statement["scale"], "verdict": "linked-evidence-only", "postsAllowed": False,
            "batchId": batch["batch"], "settlementReceiptId": receipt["id"],
            "settlementRevision": receipt["revision"], "ledgerBookId": ledger["bookId"],
            "settlementSha256": sha256(settlement_bytes).hexdigest(),
            "ledgerDemoSha256": sha256(ledger_bytes).hexdigest(),
            "ledgerStatementSha256": sha256(statement_bytes).hexdigest()}


def main():
    parser = ArgumentParser(description=__doc__)
    for name in ("settlement", "ledger", "statement"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--expect", type=Path)
    args = parser.parse_args()
    try:
        inputs = [path.read_bytes() for path in (args.settlement, args.ledger, args.statement)]
        result = link(*inputs)
        if args.expect:
            expected = json.loads(args.expect.read_bytes())
            if any(result[key] != value for key, value in expected.items()):
                parser.exit(1, "Linked evidence does not match the written expectation.\n")
            altered = json.loads(inputs[2])
            altered["unit"] = "EUR"
            try:
                link(inputs[0], inputs[1], json.dumps(altered).encode())
            except ValueError:
                pass
            else:
                parser.exit(1, "A non-LAB statement was incorrectly linked.\n")
        print(json.dumps(result, indent=2))
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        parser.exit(2, f"{error}\n")


if __name__ == "__main__":
    main()
