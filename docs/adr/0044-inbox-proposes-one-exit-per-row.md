# The Inbox proposes one exit per row, and every exit is a draft

Each Inbox row shows the one way it should leave the Inbox in a single place, the Counterparty and Account columns, which we call the row's resolution slot. In order of precedence, the slot shows:

1. **Attach matches.** With one match, the Attach hint arrives pre-selected. With several, the user picks one of them.
2. **The Loan payment hint.** A link into the loan-aware Categorization flow.
3. **The Suggestion.** It fills the pickers, or offers candidate chips.

The Categorize page shows the same proposal at the top.

Every exit from the Inbox editor is a draft, including Attach and single-row Dismiss:

- **Confirm** commits the untouched pre-filled rows: unique Attach matches and confident Suggestions.
- **Save** commits the rows the user edited.

Without this, the same decision lived in four places: a description badge, an instant Attach button, a bulk Attach action, and a Confirm bar. Several matches showed nothing at all until the user opened the row.

## Decision

- **Several matches turn the Suggestion off.** A row with any Attach match gets no Suggestion, not just a row with a unique match. Two entries that pass the Attach predicate mean the row is almost certainly the second leg of an entry that already exists. Categorizing it stays possible through an explicit *Create new entry instead*, but it is never the default.
- **Categorize still refuses only a unique match** (ADR-0041). With several matches the user may genuinely need a new entry, and the refusal message could not name a single entry to attach to.
- **Bulk Apply skips matched rows.** When the user applies a Counterparty and Account to a selection, rows with any Attach match are left out, and the bar says how many were skipped.
- **Deferred siblings attach in the same save.** When both legs of one self-transfer are saved together, the earlier leg creates the entry and the same save then attaches the later leg to it. If the Attach predicate refuses, the later leg stays in the Inbox with its normal proposal.
- **The slot has three modes.** A selected chip says what the row will do (the entry it attaches to, a deferred leg). Unselected chips offer proposals to pick from: several Attach matches, the Loan payment hint, or a Suggestion's candidate Accounts under its Counterparty guess. Each chip row ends in one way out to the pickers. The pickers edit the row by hand, and a row never shows chips and pickers at once.
- **The wide JE-picker is the escape hatch** on both pages, offered as *Find another entry…*. Whatever the user picks there becomes the row's Attach draft.

## Considered options

- **Keeping one-click Attach.** It saves a click on the common self-transfer sibling, but it was the only exit that committed instantly, so a mis-click mutated the ledger while every other exit could still be discarded. A unique match now arrives pre-selected and is confirmed in bulk with everything else, which costs nothing when there are several rows to confirm.
- **Merging Confirm and Save into one button.** Rejected for the reason in ADR-0043: confirming a proposal the user did not touch must be a deliberate action.
- **Confirming the loan proposal inline.** A Loan payment needs a per-part split, and its amounts often need adjusting to the bank's real charge. That needs the full form, so the slot links to it.
