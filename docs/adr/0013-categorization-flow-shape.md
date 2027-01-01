# Categorization flow is one composite endpoint

Turning one unmatched `BankTransaction` into one `JournalEntry` is a single composite endpoint `POST /api/bank-transactions/{id}/categorize`, accepting (a) an existing `CounterpartyId` _or_ a `NewCounterparty: { Name }` block (mutually exclusive, FluentValidation), (b) an optional `LinkBankAccount` payload that creates a counterparty-owned `BankAccount` (`CounterpartyId` set, `AccountId`/`CurrencyCode` null per ADR-0010), and (c) the `JournalEntry` fields. All writes run in one transaction; a `Counterparty` or `BankAccount` never persists unless the `JournalEntry` does.

Counter-side pre-fill resolves in order:

1. **Self-transfer recognition** — if the BT's **Counter-side BankAccount** (ADR-0042) has `AccountId IS NOT NULL` (your own `Account`), pre-fill that own-`Account` and leave `CounterpartyId` null on submit. The resulting JE has every line on an own-`Account`, the bank-side line `Cleared`, the counter-side `Uncleared` awaiting the sibling BT to attach (ADR-0012).
2. **Suggestion** — otherwise the Account and Counterparty come from the row's learned **Suggestion** (ADR-0043). The bank-side line is `Cleared`; splits are N counter-lines summing to `−BT.Amount`; cross-currency lines are refused.

The self-transfer rule above is the path code cites as **ADR-0013(e)**. The sibling BT's flow also offers a **manual JE-picker** that relaxes the predicate's date window. We rejected three separate SPA calls (partial-state on mid-sequence failure) and extending the generic `POST /api/journal-entries` (it conflates two activities).
