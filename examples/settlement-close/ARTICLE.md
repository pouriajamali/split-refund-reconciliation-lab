# The Settlement Total Matched. Why Did I Keep the Batch Open?

The bank showed â‚¬1,000. The gateway report I had received also showed â‚¬1,000. I kept the simulated batch open. An expected gateway fragment was still missing, and its two entries, âˆ’â‚¬3.75 and +â‚¬3.75, cancelled each other. The exact bank match gave me no way to see that omission.

This mattered because I wanted the close receipt to answer two questions in a later review. Which inputs did Operations review, and what happened if a corrected file arrived after that decision? A number alone could answer neither. I used one artificial EUR batch with a bank source and a gateway source. The gateway has two fragments. Adyen’s settlement documentation provided the background for reconciling at the transaction level. The fragment manifest and approval gate are design choices I made for this example. [Adyen Settlement Details Report](https://docs.adyen.com/reporting/settlement-reconciliation/transaction-level/settlement-details-report/)

| At the desk | Bank / gateway | What I recorded |
| --- | --- | --- |
| Base reports received | â‚¬1,000 / â‚¬1,000 | Held. The adjustment fragment is missing. |
| Evidence complete | â‚¬1,000 / â‚¬1,000 | Ready. Source, currency, version and SHA-256 match. |
| Operations reviews the revision | â‚¬1,000 / â‚¬1,000 | Closed. The receipt binds the approval to this evidence. |
| A later offsetting correction arrives | Previous receipt still â‚¬1,000 | A follow-up points back to the original receipt. |

I chose to retain a separate Ready step. An operator can inspect the matching data before closing the batch. A stale approval digest leaves it Ready; re-delivering any already accepted bytes gives a duplicate result. The correction arrives under a subsequent fragment version, with a new digest. Keeping it in a linked follow-up gives an auditor both the original decision and the reason it needs attention again.

I ran the same demonstration twice and compared the full output. The acceptance checks covered the eight expected transitions, the close and follow-up link, the close receipt’s stability, and a byte-level tamper that left the amount matching and the batch Held. This is a bounded replay. It has no gateway access, live banking, persisted workflow or evaluated operational SLA. I also ran the signed public Ledger demo locally and linked its matching statement to the settlement receipt. The linker records digests for both sides and refused an altered statement labeled EUR during testing. The two examples keep their currencies separate and the linker performs no posting. [Ledger contract at the reference commit](https://github.com/pouriajamali/financial-reconciliation-ledger/blob/36cfa2f042a50b2bffa9680dca09dd1d311fa430/docs/CONTRACT.md)

Start with the [manifest](fixtures/manifest.json) and the [runnable demo](README.md). The published starting point was [Split Refund Reconciliation v1.1.0](https://github.com/pouriajamali/split-refund-reconciliation-lab/releases/tag/v1.1.0).
