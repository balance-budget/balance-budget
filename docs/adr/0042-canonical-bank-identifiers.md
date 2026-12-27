---
status: accepted
---

# Bank identifiers are stored canonical and unique, and the counter-side BankAccount is resolved on the server

A statement row names its other side in `CounterpartyAccountNumber`, and that value is not always an IBAN: ING writes a savings account's `D…` number on the current-account leg, and a card's other leg may carry a masked card number. Self-transfer pre-fill, the **Attach predicate**, sibling pairing in the Inbox, counterparty suggestions, and loan payment hints each matched it against `BankAccount.Iban` on their own, in C# and TypeScript, with different normalization, and drifted.

We store every bank-side **Identifier** in one canonical form (whitespace, dashes, and dots dropped, upper-cased): a BankAccount's `Iban`, `AccountNumber`, and `CardIdentifier`, and a BankTransaction's `CounterpartyAccountNumber`. The unique index on each identifier column covers every owner, and the service layer also refuses a value repeated across columns, so a `CounterpartyAccountNumber` names at most one BankAccount. The server resolves that **Counter-side BankAccount** by equality and returns it on `BankTransactionOutput` as `CounterSideBankAccount { Id, AccountId?, CounterpartyId? }`. The client reads it and does no matching of its own.

## Considered options

- **Mirror the rule in the client.** Rejected: it already existed in four places, and a change that broadened three of them missed the fourth.
- **Keep stored values as written and normalize on read.** Rejected: SQL cannot do the comparison, so every reader loads BankAccounts into memory, uniqueness becomes a service-layer rule, and an identifier shared by two BankAccounts needs an "ambiguous resolves to none" rule.
- **A separate identifier table keyed by value.** It would let the database also refuse a value repeated across columns and make the lookup a single-column join. Rejected: an IBAN, an account number, and a masked card number do not collide in practice, and the table would duplicate the three columns and need keeping in step on every write.

## Consequences

- The migration normalizes existing rows. It fails when two BankAccounts end up sharing an identifier in one column; which one is right is the user's call. A value repeated across columns in existing data is not detected.
- Identifiers display in canonical form (an IBAN without spaces, a loan number without dots). The original statement text stays in `RawSource`.
- `CounterSideBankAccount` is resolved in one batched query per response rather than in the row's own query: matching three columns per row needs an APPLY, which SQLite cannot translate.
- Counterparty BankAccounts may no longer repeat an account number or card identifier, which ADR-0034's owned-only indexes allowed.
