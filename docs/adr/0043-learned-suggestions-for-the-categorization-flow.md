---
status: accepted
---

# Suggestions are learned locally from the ledger's own history

The Categorization flow used to suggest a counter-side Account only when the Counter-side BankAccount resolved to a Counterparty, by copying that Counterparty's most recent entry (ADR-0013). That covers nothing for card rows, first-time merchants, or rows routed through a payment processor, and it has no notion of confidence. We replace it with **Suggestions** learned from the ledger's own categorized history: a predicted counter-side Account and an existing Counterparty for every Inbox row, each with a confidence. Rows above a per-install calibrated cutoff arrive pre-filled and the user confirms them, individually or in bulk. Rows below it show the top three Accounts as choices. Nothing is ever posted without confirmation, and nobody writes rules by hand.

## Constraints

- **Local only.** No third-party service and no generic pretrained model. A model trained on the user's own decisions outperforms a generic one here: it knows the user's chart of accounts, and Dutch bank descriptors are far from any generic model's training data.
- **Small hardware.** The reference deployment is a 2-core NAS with 4 GB RAM shared with other containers, with the app idling at about 80 MB. Budget: one training at most about 30 s and about 150 MB above baseline, and scoring one Inbox page in under 100 ms.
- **Microsoft libraries for the ML part.** ML.NET (`Microsoft.ML`).

## Decision

- **Account:** the Suggestion is the average of two score distributions over the same candidates:
  - ML.NET multiclass logistic regression (`SdcaMaximumEntropy`) over `FeaturizeText` output (word 1–2-grams and character 4-grams of the normalized description and counterparty name)
  - a nearest-neighbor vote (TF-IDF cosine over the same text, 15 neighbors, similarity-weighted)
- **Counterparty:** nearest-neighbor vote only, over the text plus the Counter-side BankAccount as an exact token.
- **Features are text only** (apart from that counter-side token). Mandate and creditor IDs, the own BankAccount, amount, day of month, and statement metadata were measured and added nothing on top of text.
- **Learned from:** BankTransactions whose entry has exactly one counter-side line, labeled with that line's _current_ Account, so a Reassign corrects the label.
- **Excluded from learning:** self-transfers, Loan-managed entries, splits, Dismissed rows, and entries shared by several BankTransactions. Their own flows are already exact.
- **Candidates:** only Postable, non-Loan-managed Accounts in the BankTransaction's Currency.
- **No Suggestion** for a row that has an Attach hint or a loan hint (ADR-0041).
- **Training:** a Quartz job on a nightly cron, plus a _Train now_ action in Settings. There is no automatic trigger after imports or categorization, and no training at startup. Confirmations made since the last training only take effect at the next one, which is acceptable because imports are weekly or monthly.
- **Model storage:** the ML.NET model is saved in ML.NET's own zip format in the app's data directory and served through `PredictionEnginePool.FromFile(..., watchForChanges: true)`. It is a rebuildable cache, not domain data. An unreadable or incompatible file is treated as "no model". The calibrated cutoffs, the training time, and the row count live in a single-row table in the database: the artifact on disk, its metadata beside the ledger.
- **Neighbor index:** not persisted. It is built in memory on first use after startup and rebuilt whenever the training job runs. After a restart it can include confirmations newer than the ML.NET model, which only makes Counterparty Suggestions slightly fresher.
- **Without a model** (fresh install, format change), Suggestions fall back to the previous Counter-side BankAccount heuristic until the first training.
- **Calibration.** The pre-fill cutoff targets **95% precision** and is calibrated per install by the training job:
  1. Train on everything except the last two months.
  2. Pick the lowest confidence cutoff that still reaches 95% precision on those two months.
  3. Train the final model on everything.

  With fewer than 100 rows in the holdout window, nothing is pre-filled and only the top-three choices are shown. A fixed cutoff would be tuned to one ledger and silently miss 95% on others.

- **Single place:** Suggestions are computed server-side as an optional field on each Inbox row, in the same pass that produces the Attach and loan hints.

## Evidence

From a real ledger of about ten years: about 9k labeled rows, about 40 Accounts in use, about 800 Counterparties. The test replayed the last twelve months, retraining monthly on everything older. The previous heuristic was replayed live, which slightly favored it.

| Account            | Top-1 | Pre-fillable at 95% precision | Cards at 95% | First-time merchants at 95% |
| ------------------ | ----- | ----------------------------- | ------------ | --------------------------- |
| Previous heuristic | 30%   | 0% (no confidence)            | 0%           | 0%                          |
| Nearest neighbors  | 82%   | 71%                           | 84%          | 16%                         |
| ML.NET             | 86%   | 80%                           | 87%          | 41%                         |
| Blend              | 88%   | 84%                           | 95%          | 43%                         |

- **Counterparty:** nearest neighbors reached 78% top-1 and 77% pre-fillable at 95% precision. ML.NET reached 81% top-1 but only 61% pre-fillable, and 0% on card and processor rows. The cause is hundreds of classes with a handful of examples each, which makes a linear model's confidence unreliable.
- **Resources:** an Account training took about 7 s on two Apple-silicon threads (estimated about 20 s on the NAS CPU), with a peak of about 120 MB above baseline. The model file was under 1 MB, about 16 MB once loaded, and scoring a page took about 1 ms. The neighbor index builds in a fraction of a second.
- **Learning curve:** after only 50 labeled rows both engines already beat the previous heuristic (about 56% top-1). ML.NET's confidence only becomes trustworthy after a few hundred rows, hence the calibration floor.
- **Weak Accounts:** the engines do worst on catch-all Accounts (_Unclassified_, _Other Income_) and on Accounts that reflect intent rather than merchant (_Gifts_, _Shopping_ versus _Household_ at the same store). Text cannot separate those, so the confidence gate sends them to the top-three choices.

## Considered options

- **Keeping the Counter-side BankAccount heuristic.** It answers fewer than half of the rows and gets less than a third right. Payment processors make it wrong by construction: the IBAN names the processor, not the merchant. This is also why ADR-0013 kept pre-fill opt-in. A learned engine treats the counter-side IBAN as evidence, not as an answer.
- **A user-written rules engine.** Every confirmed entry is already a labeled example, so rules would add upkeep that learning makes unnecessary.
- **ML.NET alone for Accounts.** Close to the blend (80% vs 84% pre-fillable), but the neighbor index exists anyway for Counterparties, and the blend is markedly better on card rows.
- **Nearest neighbors alone for Accounts.** No training at all, but it is clearly worse at high precision (71%) and on first-time merchants (16% vs 41%), where character n-grams generalize across spelling variants.
- **ML.NET for Counterparties.** Poorly calibrated, as shown above, and a model with hundreds of classes would be far heavier to train than the Account model.
- **Pretrained sentence embeddings (ONNX).** Tens of megabytes on disk and in memory for a model that does not know the user's Accounts. It would only help the first weeks of a new install, and the learning curve shows those are already usable.
- **Storing the model in the database.** Models are artifacts. ML.NET's serving stack reads files, and blobs in the ledger database bloat backups for no gain.
- **Retraining after every import or categorization.** More moving parts for little benefit at a weekly or monthly import rhythm. _Train now_ covers the impatient case.
- **A hard-coded pre-fill cutoff.** The cutoff that gives 95% precision differs per ledger and per engine.

## Revisiting

The evaluation harness used for these numbers lives in the history of PR #296 (`tools/suggestion-eval.cs`). It replays a ledger and prints a metrics-only report, so it can be restored and rerun against any install. Levers worth trying when improving the engine:

- **Amount and day of month** might separate Accounts that share a merchant (for example _Groceries_ and _Household_ at the same store). They didn't help overall, but were never tried restricted to the ambiguous Accounts.
- **Text features:** character n-gram length, word n-gram length, and text normalization (digits and punctuation are currently dropped).
- **The blend:** the neighbor count, and the blend weight (currently an equal average).
- **Trainer:** `LbfgsMaximumEntropy` instead of SDCA.
- **Calibration:** the holdout window (two months) and the minimum holdout size (100 rows).
- **Precision target:** 95% was chosen as the point where a wrong pre-fill is rare enough to approve in bulk.
