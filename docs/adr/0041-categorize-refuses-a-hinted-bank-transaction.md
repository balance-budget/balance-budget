# Categorize refuses a BankTransaction that matches an existing entry

One movement is one `JournalEntry`. A `BankTransaction` carrying a unique **Attach hint** belongs to the entry the other statement already produced, so `POST /api/bank-transactions/{id}/categorize` now returns `bank_transaction.matches_existing_entry` (409) for it: creating a second entry would double the money and strand the first entry's `Uncleared` line, which no row can claim afterwards. Until now the invariant was protected only by which button the UI offered, which bulk Inbox actions made reachable in two clicks.

## Considered options

- **An override flag on the categorize request** (`force: true`). Rejected: the false positive it would serve — two genuinely distinct movements of the same amount between the same two accounts inside the Attach predicate's date window — is self-clearing. Attaching the first one claims the entry's only `Uncleared` line, after which the second stops matching and categorizes normally. A permanent widening of a composite endpoint ADR-0013 deliberately kept narrow is not worth a case that resolves by doing the right thing first.
- **Client-side guards only.** Rejected: the Inbox and the Categorize detail page would each have to re-derive the Attach predicate, and any future caller (PAT scripts, a mobile client) would bypass it.

## Consequences

- The conflict is reachable from both the Inbox and the Categorize detail page. Neither screen pre-empts it; the error message names the matched entry and says to attach instead.
- The guard costs one hint computation per categorize call, the same read the Inbox already performs per row.
- The Inbox's bulk actions mirror the rule client-side so the user sees it before saving: a row with any Attach match is skipped by bulk Apply, and when both legs of one self-transfer are selected, only the earlier-dated leg is filled (ADR-0044).
