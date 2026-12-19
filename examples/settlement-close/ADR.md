# Bind settlement closure to an evidence revision

**Decision.** Consider amount-only closure, automatic closure on complete evidence, or complete evidence followed by named approval. Choose the last option. A bank amount and net gateway sum must agree and every pinned fragment must pass source, currency, version and digest checks. A revision identifies the exact manifest selection. A repeat produces no second action.

**Stop and resume.** Hold the batch on missing, rejected or unreconciled input. Only the simulated Settlement Operations role can close a Ready revision. Any different approval token is refused. A correctly identified later correction opens a separate follow-up tied to the immutable close receipt. Review of a correction is outside this replay.

**Ownership.** The Tech Lead owns the gate design and the evidence schema. The Operations reviewer owns each simulated close. The separate evidence linker reads the Ledger demo report and matching statement from the signed public release, validates the synthetic scope and records the input digests. The public LAB/scale2 contract is kept separate from EUR.
