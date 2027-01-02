---
status: accepted
---

# Suggestions come from a nearest-neighbor search over the ledger's own history

The Categorization flow used to suggest a counter-side Account only when the Counter-side BankAccount resolved to a Counterparty, by copying that Counterparty's most recent entry (ADR-0013). That covered nothing for card rows, first-time merchants, or rows routed through a payment processor, and it had no notion of confidence. We replace it with **Suggestions** computed from the ledger's own categorized history: a counter-side Account and an existing Counterparty for every Inbox row, each with a confidence.

- **Above a per-install calibrated cutoff,** a row arrives pre-filled and the user confirms it, one at a time or in bulk.
- **Below the cutoff,** the row shows the top three Accounts as choices.
- **Nothing is posted without confirmation,** and nobody writes rules by hand.

The engine is a small nearest-neighbor search written in plain C#, with no machine-learning library.

## Constraints

- **Local only.** No third-party service and no generic pretrained model. The user's own decisions are the training data: they reflect the user's chart of accounts, and Dutch bank descriptors are far from any generic model's training data.
- **Small hardware.** The reference deployment is a 2-core NAS with 4 GB RAM shared with other containers, with the app idling at about 80 MB.
- **One mechanism.** One engine serves both targets. Mixing a library model with custom code for the other target was explicitly unwanted.

## Decision

- **Engine:** TF-IDF cosine similarity between the normalized counterparty name plus description (words, and character 4-grams at half weight) and every confirmed row.
  - The 15 nearest rows vote, each weighted by similarity squared.
  - Confidence is the winner's vote share times the similarity of the single nearest row.
  - The Counterparty target adds the Counter-side BankAccount as one exact token. Nothing else is used: mandate and creditor IDs, own BankAccount, amount, day of month, and statement metadata were measured and added nothing on top of the text.
- **Learned from:** BankTransactions whose entry has exactly one counter-side line, labeled with that line's _current_ Account and the entry's Counterparty, so a Reassign corrects the label.
- **Excluded from learning:** self-transfers, Loan-managed entries, splits, Dismissed rows, and entries shared by several BankTransactions. Their own flows are already exact.
- **Candidates:** only Postable, non-Loan-managed Accounts in the BankTransaction's Currency.
- **No Suggestion** for a row with any Attach match or a Loan payment hint (ADR-0044).
- **Self-transfers** stay an exact rule (ADR-0013(e)): when the Counter-side BankAccount is one of your own, the Suggestion is that own Account, always pre-filled.
- **New Counterparty name:** when no Counterparty is confidently known, the statement's counterparty name is cleaned up (digits dropped, ALL CAPS title-cased) and matched against existing Counterparty names. Without a match, it becomes the default name for a new one, which the user can correct.
- **Confirming:** pre-filled rows stay untouched drafts until the user confirms them with **Confirm suggestions** (the selected rows, or all of them). **Save all** only commits rows the user edited, so confirming a Suggestion is always a deliberate action. Rows below the cutoff show the candidate Accounts as one-click picks.
- **Calibration.** Each build calibrates its own cutoffs, one per target:
  1. Build an index from everything except the last 600 confirmed rows.
  2. Take the lowest confidence that reaches 96% precision on those 600 rows.
  3. Build the final index from everything.

  The one-point margin is what makes the realized precision land at 95%. Below 850 confirmed rows (600 to calibrate on, plus 250 to learn from), nothing is pre-filled and only the top three are shown.

- **Lifecycle.** The index and its cutoffs live only in memory, in a singleton that is swapped whole when a rebuild finishes.
  - **Who builds it:** a `SuggestionIndexJob` in the existing Quartz scheduler, registered without a cron schedule, with `DisallowConcurrentExecution`.
  - **Triggers:** once at application start, and whenever an Inbox read finds the index stale. The check is a cheap fingerprint of confirmed entries, triggering only when no rebuild is already pending.
  - **Serving during a rebuild:** the previous index keeps serving. The job rechecks the fingerprint and exits if the index is already current.
  - **What this rules out:** no model file, no database table, no scheduled training and no _Train now_ action. A confirmation counts from the next Inbox load.
- **Single place:** Suggestions are computed server-side as an optional field on each Inbox row, in the same pass that produces the Attach and loan hints. The previous heuristic and its `suggested-accounts` endpoint are removed: with no history there is simply no Suggestion.

## Evidence

From a real ledger of about ten years: about 9k labeled rows, about 40 Accounts in use, about 800 Counterparties.

- **How it was tested:** the last twelve months were replayed, each month predicted from everything older. Settings were tuned on the year before and then only _confirmed_ on the test year.
- **How precision is measured:** each month uses the cutoff calibrated beforehand, as in the app.
- **The previous heuristic** was replayed live, which slightly favored it.

|                                                  | Previous heuristic | Nearest neighbors       |
| ------------------------------------------------ | ------------------ | ----------------------- |
| Account top-1 / top-3                            | 30% / 30%          | 82% / 90%               |
| Account pre-filled at the calibrated cutoff      | 0% (no confidence) | 66%, at 95.8% precision |
| Counterparty top-1                               | 35%                | 78%                     |
| Counterparty pre-filled at the calibrated cutoff | 0%                 | 72%, at 96.0% precision |
| Card rows, Account top-1                         | 0%                 | 77%                     |

- **History length:** with the test rows fixed and only the history shortened, Account top-1 is 71% after 250 rows, 80% after 1,000, and flat beyond that. Counterparty keeps creeping up to about 4,000 rows, since each Counterparty has to be seen once. The remaining errors are first-time merchants (about a third of each month's rows) and Accounts the text cannot separate, so more history will not lift the plateau much.
- **Cost:** building the index takes 0.17 s and 10 MB at 9k rows, and 0.33 s and 20 MB at three times that. Scoring an Inbox page of 50 rows takes about 15 ms on Apple silicon; expect about three times that on the NAS CPU. A full rebuild (calibration index, calibration, final index) takes a second or two on the NAS.
- **Weak Accounts:** the engine does worst on catch-all Accounts (_Unclassified_, _Other Income_) and on Accounts that reflect intent rather than merchant (_Gifts_, _Shopping_ versus _Household_ at the same store). The calibrated cutoff sends those to the top-three choices.

## Considered options

- **Keeping the Counter-side BankAccount heuristic.** It answers fewer than half of the rows and gets less than a third right. Payment processors make it wrong by construction, because the IBAN names the processor rather than the merchant. This is also why ADR-0013 kept pre-fill opt-in.
- **A user-written rules engine.** Every confirmed entry is already a labeled example, so rules would add upkeep for nothing.
- **ML.NET for Accounts** (`SdcaMaximumEntropy` over `FeaturizeText`). It is the most accurate Account engine measured: 77% pre-filled at 95.6% precision, with better handling of first-time merchants, because character n-gram weights generalize across spelling variants. It was rejected because it needs a second mechanism for Counterparties (see the next option). The cost of rejecting it is about 11 points of Account pre-fill, a handful of rows a month, most of which still show the right Account among the top three. It remains the measured upgrade path.
- **ML.NET for Counterparties.** With hundreds of classes and a handful of examples each, its confidence was unreliable (0% pre-fillable on card and processor rows). The model grows with the number of classes: about 14 MB loaded for 40 Accounts, so roughly 300 MB for 800 Counterparties, which is far over budget. ML.NET has no nearest-neighbor trainer (a 2018 attempt, dotnet/machinelearning#1889, was never merged) and no similarity-search component. So an all-ML.NET design would mean dropping Counterparty Suggestions.
- **Blending ML.NET and nearest neighbors.** Best with a cutoff chosen in hindsight (84% pre-fillable), but with a cutoff calibrated beforehand it had to be tightened to 72% pre-filled to hold 95%, below ML.NET alone. It also mixes two mechanisms.
- **Tuned neighbor settings.** The search covered neighbor count, vote weighting, character n-gram length and weight, word bigrams, and a recency half-life. It found settings that won clearly on the tuning year and were indistinguishable from the defaults, or worse, on the test year. Confidence as plain vote share looked best while tuning but saturates at 1.0 whenever all neighbors agree, so no cutoff can reach 95% on a new year. Recency weighting only ever won with an eight-year half-life, which is effectively none.
- **Shorter calibration windows or a 95% holdout target.** 300 rows or two months gave cutoffs that swung from month to month. Targeting 95% on the holdout realized about 94% on the following month.
- **A nightly training job with a _Train now_ action, a model file and a cutoff table.** That was the ML.NET-era design. A rebuild that takes a second or two makes all of it unnecessary, and drops the overnight learning lag.
- **Pretrained sentence embeddings (ONNX).** Tens of megabytes for a model that does not know the user's Accounts. The history-length results show the engine is useful within a few hundred confirmed rows without one.

## Revisiting

The evaluation harness behind these numbers lives in the history of PR #296 (`tools/suggestion-eval.cs`, including the ML.NET engine in its earlier commits). It replays a ledger and prints a metrics-only report, so it can be restored and rerun against any install. Tuning improvements should always be confirmed on a later year than they were tuned on: that is exactly where every tuned variant here failed.
