/*
 * Pure state helpers for the Bulk Inbox draft buffer (issue #84). Keeps the
 * per-row prefill / dirty / build-request / save-all orchestration out of the
 * React component so the orchestration contract (preflight new-CP dedup,
 * sequential per-row commit, best-effort failure handling) is unit-testable.
 *
 * Per-row scope only — the inline editor mirrors the existing detail page's
 * single-line "credit/debit the full BT amount" projection. Splits, custom
 * date, and custom description are still the detail page's job.
 */

import { parseDate } from '@internationalized/date';
import { t } from '@lingui/core/macro';
import type { Account } from '../api/accounts';
import type { BankAccount } from '../api/bankAccounts';
import type { BankTransaction } from '../api/bankTransactions';
import type { SuggestedCounterAccount } from '../api/counterparties';
import type { components } from '../lib/api-types.gen';
import type { AccountId, BankTransactionId, CounterpartyId, JournalEntryId } from '../lib/domain';
import { resolveOpenContext, resolveOwnAccountByIban } from '../lib/selfTransfer';

type WireCategorizeRequest = components['schemas']['CategorizeBankTransactionRequest'];

/** The Attach predicate's date window (ADR 0012 condition 4). Sibling-leg
 *  detection uses the same window: a pair the server would never hint at must
 *  not be deferred here, or the deferred row waits for a hint that never
 *  arrives. */
const ATTACH_DATE_WINDOW_DAYS = 7;

const UTC_TIME_ZONE = 'UTC';
const MS_PER_DAY = 86_400_000;

export type RowDraftMode = 'existing' | 'new';

export type RowDraft = {
    counterpartyMode: RowDraftMode;
    counterpartyId: CounterpartyId | null;
    newCounterpartyName: string;
    accountId: AccountId | null;
};

export type RowStatus =
    | 'ready' // both cells set (or self-transfer + account)
    | 'invalid' // partially filled in a way that won't pass server validation
    | 'deferred' // the other leg of a selected self-transfer will create the entry
    | 'empty'; // nothing usefully filled

export function emptyDraft(): RowDraft {
    return {
        counterpartyMode: 'existing',
        counterpartyId: null,
        newCounterpartyName: '',
        accountId: null,
    };
}

export function isPristine(draft: RowDraft, prefill: RowDraft): boolean {
    return (
        draft.counterpartyMode === prefill.counterpartyMode &&
        draft.counterpartyId === prefill.counterpartyId &&
        draft.newCounterpartyName.trim() === prefill.newCounterpartyName.trim() &&
        draft.accountId === prefill.accountId
    );
}

/** Pick the best suggested counter-side account for a single-line bulk row,
 *  honoring the per-row currency filter and excluding the BT's own bank-side
 *  account. Returns null when no suggestion fits. */
export function pickSuggestedAccountId(
    suggestions: readonly SuggestedCounterAccount[],
    accountsById: ReadonlyMap<AccountId, Account>,
    currencyCode: string,
    ownBankSideAccountId: AccountId | null,
): AccountId | null {
    for (const s of suggestions) {
        if (s.accountId === ownBankSideAccountId) continue;
        const account = accountsById.get(s.accountId);
        if (!account) continue;
        if (account.currencyCode !== currencyCode) continue;
        return s.accountId;
    }
    return null;
}

/** Build the per-row user-override patch produced by the "Apply suggestions"
 *  action. An IBAN that belongs to one of your own BankAccounts makes the row a
 *  self-transfer (ADR 0013(e)): the counter-side is that own Account and the
 *  counterparty stays null. Otherwise the IBAN→Counterparty exact match plus
 *  the last-used-Account heuristic fill the row. Returns null when nothing
 *  useful was found, so the caller can skip the row.
 *
 *  Per the inbox-suggestion-gating amendment to ADR 0013, this is only called
 *  on user demand — not at render time. */
export function buildSuggestionOverride(
    bt: BankTransaction,
    bankAccounts: readonly BankAccount[],
    suggestionsByCpId: ReadonlyMap<CounterpartyId, readonly SuggestedCounterAccount[]>,
    accountsById: ReadonlyMap<AccountId, Account>,
    ownBankSideAccountId: AccountId | null,
): Partial<RowDraft> | null {
    // A hinted row's only correct exit is Attach (ADR 0012); filling it would
    // let Save-all create a second JournalEntry for a movement that already
    // has one.
    if (bt.matchingJournalEntry !== null) return null;

    const context = resolveOpenContext(bt.counterpartyAccountNumber, bankAccounts);
    if (context.kind === 'self-transfer') {
        const ownAccountId = context.prefilledAccountId;
        if (ownAccountId === ownBankSideAccountId) return null;
        if (accountsById.get(ownAccountId)?.currencyCode !== bt.money.currencyCode) return null;
        return {
            counterpartyMode: 'existing',
            counterpartyId: null,
            newCounterpartyName: '',
            accountId: ownAccountId,
        };
    }

    const cpId = context.kind === 'counterparty' ? context.counterpartyId : null;
    const suggestions = cpId !== null ? suggestionsByCpId.get(cpId) : undefined;
    const accountId =
        suggestions !== undefined
            ? pickSuggestedAccountId(
                  suggestions,
                  accountsById,
                  bt.money.currencyCode,
                  ownBankSideAccountId,
              )
            : null;
    if (cpId === null && accountId === null) return null;
    const patch: Partial<RowDraft> = {
        counterpartyMode: 'existing',
        counterpartyId: cpId,
        newCounterpartyName: '',
    };
    if (accountId !== null) patch.accountId = accountId;
    return patch;
}

export function rowStatus(draft: RowDraft, deferredToSibling = false): RowStatus {
    if (deferredToSibling) return 'deferred';
    const hasAccount = draft.accountId !== null;
    const hasNewName =
        draft.counterpartyMode === 'new' && draft.newCounterpartyName.trim().length > 0;
    const hasExistingCp = draft.counterpartyMode === 'existing' && draft.counterpartyId !== null;
    // Self-transfer: existing mode with null counterpartyId is legal (CONTEXT.md,
    // ADR 0013(e)) — counts as "counterparty side resolved" as long as the
    // user has explicitly set an account.
    const isSelfTransfer = draft.counterpartyMode === 'existing' && draft.counterpartyId === null;

    if (hasAccount && (hasExistingCp || hasNewName || isSelfTransfer)) return 'ready';
    if (!hasAccount && !hasExistingCp && !hasNewName) return 'empty';
    return 'invalid';
}

/** The rows that must not be categorized because the other leg of the same
 *  self-transfer is in the same batch, each mapped to the leg that will create
 *  the entry — so a deferral can be released when its generating row is reset
 *  or edited away. Both legs resolve to each other's own
 *  Account, so filling both and saving would create two JournalEntries for one
 *  movement. The earlier-dated leg creates the entry; its sibling is deferred
 *  and picks up an Attach hint once the save lands.
 *
 *  The pair test mirrors the Attach predicate as far as the client can see it
 *  (ADR 0012): equal magnitude, opposite sign, same currency, each row's
 *  counterparty IBAN resolving to the other's bank-side Account, within the
 *  attach date window. */
export function findDeferredSiblings(
    bts: readonly BankTransaction[],
    bankAccounts: readonly BankAccount[],
): Map<BankTransactionId, BankTransactionId> {
    const ownAccountByBankAccountId = new Map<string, AccountId | null>();
    for (const ba of bankAccounts) ownAccountByBankAccountId.set(ba.id, ba.accountId);
    const ownAccountOf = (bt: BankTransaction): AccountId | null =>
        ownAccountByBankAccountId.get(bt.bankAccountId) ?? null;

    const deferred = new Map<BankTransactionId, BankTransactionId>();
    const paired = new Set<BankTransactionId>();
    for (let i = 0; i < bts.length; i++) {
        const a = bts[i];
        if (a === undefined || paired.has(a.id)) continue;
        for (let j = i + 1; j < bts.length; j++) {
            const b = bts[j];
            if (b === undefined || paired.has(b.id)) continue;
            if (!isSiblingLeg(a, b, bankAccounts, ownAccountOf)) continue;
            paired.add(a.id);
            paired.add(b.id);
            // Oldest-first is the inbox's own ordering, so the earlier leg is
            // the one the user would have worked first anyway. Ties fall to
            // list order, which keeps the choice deterministic.
            const [generator, sibling] =
                b.bookingDate < a.bookingDate ? ([b, a] as const) : ([a, b] as const);
            deferred.set(sibling.id, generator.id);
            break;
        }
    }
    return deferred;
}

function isSiblingLeg(
    a: BankTransaction,
    b: BankTransaction,
    bankAccounts: readonly BankAccount[],
    ownAccountOf: (bt: BankTransaction) => AccountId | null,
): boolean {
    if (a.money.currencyCode !== b.money.currencyCode) return false;
    if (a.money.amount !== -b.money.amount) return false;
    if (daysBetween(a.bookingDate, b.bookingDate) > ATTACH_DATE_WINDOW_DAYS) return false;

    const aOwn = ownAccountOf(a);
    const bOwn = ownAccountOf(b);
    if (aOwn === null || bOwn === null || aOwn === bOwn) return false;

    return (
        resolveOwnAccountByIban(a.counterpartyAccountNumber, bankAccounts) === bOwn &&
        resolveOwnAccountByIban(b.counterpartyAccountNumber, bankAccounts) === aOwn
    );
}

function daysBetween(a: string, b: string): number {
    return (
        Math.abs(
            parseDate(a).toDate(UTC_TIME_ZONE).getTime() -
                parseDate(b).toDate(UTC_TIME_ZONE).getTime(),
        ) / MS_PER_DAY
    );
}

/** Drop every deferral that involves one of `ids`, on either end of the pair:
 *  a row the user has just acted on is no longer waiting, and a row that was
 *  going to create the entry no longer will. */
export function releaseDeferrals(
    deferredBy: Map<BankTransactionId, BankTransactionId>,
    ids: readonly BankTransactionId[],
): Map<BankTransactionId, BankTransactionId> {
    const touched = new Set(ids);
    const next = new Map<BankTransactionId, BankTransactionId>();
    for (const [sibling, generator] of deferredBy) {
        if (touched.has(sibling) || touched.has(generator)) continue;
        next.set(sibling, generator);
    }
    return next.size === deferredBy.size ? deferredBy : next;
}

/** Distinct (case-insensitive) new-counterparty names across the given
 *  drafts. Used by the Save-all preflight to create each new CP once before
 *  any categorize call — required because parallel category calls that share
 *  an unseen-CP name would race on the server's name uniqueness. */
export function collectNewCounterpartyNames(drafts: Iterable<RowDraft>): string[] {
    const seen = new Set<string>();
    const out: string[] = [];
    for (const draft of drafts) {
        if (draft.counterpartyMode !== 'new') continue;
        const trimmed = draft.newCounterpartyName.trim();
        if (trimmed.length === 0) continue;
        const key = trimmed.toLowerCase();
        if (seen.has(key)) continue;
        seen.add(key);
        out.push(trimmed);
    }
    return out;
}

/** Project a ready row into the `POST /api/bank-transactions/{id}/categorize`
 *  request body. Mirrors the detail page's projection for the single-line
 *  case: one counter-line carrying the full BT magnitude with the inverse
 *  sign, Date = BookingDate, Description = BT.Description, empty line desc.
 *
 *  For 'new' counterparty rows, the caller passes in the
 *  `createdCounterpartiesByName` map populated by the preflight pass, so the
 *  row is committed as an existing-CP categorize. */
export function buildRowRequest(
    bt: BankTransaction,
    draft: RowDraft,
    createdCounterpartiesByName: ReadonlyMap<string, CounterpartyId>,
): WireCategorizeRequest | null {
    if (rowStatus(draft) !== 'ready') return null;
    if (draft.accountId === null) return null;

    let counterpartyId: CounterpartyId | null;
    if (draft.counterpartyMode === 'new') {
        const resolved = createdCounterpartiesByName.get(
            draft.newCounterpartyName.trim().toLowerCase(),
        );
        if (!resolved) return null;
        counterpartyId = resolved;
    } else {
        counterpartyId = draft.counterpartyId;
    }

    const counterSign = bt.money.amount < 0 ? 1 : -1;
    const magnitude = Math.abs(bt.money.amount);

    return {
        counterpartyId,
        newCounterparty: null,
        date: bt.bookingDate,
        description: bt.description.trim() === '' ? null : bt.description,
        lines: [
            {
                accountId: draft.accountId,
                amount: counterSign * magnitude,
                description: null,
            },
        ],
    };
}

/** Issue #86: a Save-all row can either categorize (existing draft pipeline)
 *  or dismiss (new flow with a reason). The two are mutually exclusive at the
 *  component level (setting a dismiss-draft clears any categorize override and
 *  vice versa), so the orchestrator only sees one action per row. */
export type SaveAllAction =
    { kind: 'categorize'; draft: RowDraft } | { kind: 'dismiss'; reason: string };

export type SaveAllRow = {
    id: BankTransactionId;
    bt: BankTransaction;
    action: SaveAllAction;
};

export type SaveAllOutcome = { ok: true } | { ok: false; error: string };

export type SaveAllDeps = {
    createCounterparty: (name: string) => Promise<CounterpartyId>;
    categorize: (id: BankTransactionId, request: WireCategorizeRequest) => Promise<void>;
    dismiss: (id: BankTransactionId, reason: string) => Promise<void>;
    onProgress?: (done: number, total: number) => void;
    onCounterpartyCreated?: (name: string, id: CounterpartyId) => void;
    onRowResult?: (id: BankTransactionId, outcome: SaveAllOutcome) => void;
};

export type SaveAllSummary = {
    categorized: number;
    dismissed: number;
    failed: number;
};

/**
 * Sequential, best-effort Save-all orchestrator.
 *
 * 1. Pre-flight: collect distinct new-counterparty names from `rows` and
 *    `POST /api/counterparties` for each. This avoids the duplicate-name race
 *    when several rows share the same new CP. A failed creation marks every
 *    row that depends on that name as failed; the remaining rows still run.
 *
 * 2. Per row, *sequentially*: call `categorize`. Sequential rather than
 *    parallel is required because the categorize service inserts a
 *    counterparty-side BankAccount keyed on `CounterpartyAccountNumber` and
 *    multiple rows sharing the same IBAN would race the `UNIQUE(Iban)` index,
 *    producing `ConflictError` on all but the first.
 *
 * Failure of any individual row does not abort the remainder.
 */
export async function runSaveAll(
    rows: readonly SaveAllRow[],
    deps: SaveAllDeps,
): Promise<SaveAllSummary> {
    // Preflight only looks at categorize rows; dismiss rows carry just a reason.
    const categorizeDrafts: RowDraft[] = [];
    for (const row of rows) {
        if (row.action.kind === 'categorize') categorizeDrafts.push(row.action.draft);
    }
    const names = collectNewCounterpartyNames(categorizeDrafts);
    const created = new Map<string, CounterpartyId>();
    const failedNames = new Map<string, string>();
    for (const name of names) {
        try {
            const id = await deps.createCounterparty(name);
            created.set(name.toLowerCase(), id);
            deps.onCounterpartyCreated?.(name, id);
        } catch (err) {
            failedNames.set(name.toLowerCase(), errorMessage(err));
        }
    }

    let categorized = 0;
    let dismissed = 0;
    let failed = 0;
    const total = rows.length;
    deps.onProgress?.(0, total);

    for (const row of rows) {
        if (row.action.kind === 'dismiss') {
            try {
                await deps.dismiss(row.id, row.action.reason);
                dismissed += 1;
                deps.onRowResult?.(row.id, { ok: true });
            } catch (err) {
                failed += 1;
                deps.onRowResult?.(row.id, { ok: false, error: errorMessage(err) });
            }
            deps.onProgress?.(categorized + dismissed + failed, total);
            continue;
        }

        const draft = row.action.draft;
        const status = rowStatus(draft);
        if (status !== 'ready') {
            failed += 1;
            deps.onRowResult?.(row.id, { ok: false, error: t`Row is not ready` });
            deps.onProgress?.(categorized + dismissed + failed, total);
            continue;
        }

        if (draft.counterpartyMode === 'new') {
            const key = draft.newCounterpartyName.trim().toLowerCase();
            const cpError = failedNames.get(key);
            if (cpError !== undefined) {
                failed += 1;
                deps.onRowResult?.(row.id, { ok: false, error: cpError });
                deps.onProgress?.(categorized + dismissed + failed, total);
                continue;
            }
        }

        const request = buildRowRequest(row.bt, draft, created);
        if (request === null) {
            failed += 1;
            deps.onRowResult?.(row.id, { ok: false, error: t`Row is not ready` });
            deps.onProgress?.(categorized + dismissed + failed, total);
            continue;
        }
        try {
            await deps.categorize(row.id, request);
            categorized += 1;
            deps.onRowResult?.(row.id, { ok: true });
        } catch (err) {
            failed += 1;
            deps.onRowResult?.(row.id, { ok: false, error: errorMessage(err) });
        }
        deps.onProgress?.(categorized + dismissed + failed, total);
    }

    return { categorized, dismissed, failed };
}

export type AttachMatchesSummary = { attached: number; failed: number };

export type AttachMatchesDeps = {
    attach: (id: BankTransactionId, journalEntryId: JournalEntryId) => Promise<void>;
    onRowResult?: (id: BankTransactionId, outcome: SaveAllOutcome) => void;
    onProgress?: (done: number, total: number) => void;
};

/** The rows among `bts` that carry an Attach hint, paired with the hinted
 *  JournalEntry. */
export function attachableRows(
    bts: readonly BankTransaction[],
): { id: BankTransactionId; journalEntryId: JournalEntryId }[] {
    const out: { id: BankTransactionId; journalEntryId: JournalEntryId }[] = [];
    for (const bt of bts) {
        if (bt.matchingJournalEntry !== null) {
            out.push({ id: bt.id, journalEntryId: bt.matchingJournalEntry.id });
        }
    }
    return out;
}

/**
 * Attach each row to its hinted JournalEntry. Sequential, because two rows can
 * hint at the same entry and only one of them may claim its Uncleared line; the
 * server rejects the second. A failed row does not abort the remainder.
 */
export async function runAttachMatches(
    rows: readonly { id: BankTransactionId; journalEntryId: JournalEntryId }[],
    deps: AttachMatchesDeps,
): Promise<AttachMatchesSummary> {
    let attached = 0;
    let failed = 0;
    deps.onProgress?.(0, rows.length);
    for (const row of rows) {
        try {
            await deps.attach(row.id, row.journalEntryId);
            attached += 1;
            deps.onRowResult?.(row.id, { ok: true });
        } catch (err) {
            failed += 1;
            deps.onRowResult?.(row.id, { ok: false, error: errorMessage(err) });
        }
        deps.onProgress?.(attached + failed, rows.length);
    }
    return { attached, failed };
}

function errorMessage(err: unknown): string {
    if (err instanceof Error) return err.message;
    return t`Failed`;
}

// ─────────────────────────────────────────────────────────────────────────────
// Bulk-apply (issue #85). Selection mechanics now come from RAC's GridList
// (ADR-0035); only the bulk-apply mutator and currency helpers stay pure.
// ─────────────────────────────────────────────────────────────────────────────

/** Distinct currency codes across the given rows, preserving first-seen
 *  order. Used by the sticky footer to decide whether the Account picker is
 *  applyable (single-currency only). */
export function distinctRowCurrencies(
    rows: readonly { money: { currencyCode: string } }[],
): string[] {
    const seen = new Set<string>();
    const out: string[] = [];
    for (const row of rows) {
        const code = row.money.currencyCode;
        if (seen.has(code)) continue;
        seen.add(code);
        out.push(code);
    }
    return out;
}

export type BulkApplyCounterparty =
    { kind: 'existing'; counterpartyId: CounterpartyId | null } | { kind: 'new'; name: string };

export type BulkApplyInput = {
    /** null = don't touch the row's counterparty draft. */
    counterparty: BulkApplyCounterparty | null;
    /** null = don't touch the row's account draft. */
    accountId: AccountId | null;
};

/**
 * Build the new per-row override produced by applying the footer's bulk
 * patch on top of the row's existing override. Mirrors the row picker's
 * intent: Counterparty selection overwrites both `counterpartyMode` and
 * `counterpartyId`/`newCounterpartyName`; Account selection overwrites
 * `accountId`. Fields whose picker is unfilled (`null`) are left alone.
 *
 * Note: this is the *override layer*. The effective draft is still
 * `{ ...prefill, ...override }`, so applying only a counterparty to a row
 * whose effective account was empty still benefits from the suggestion
 * cascade — the override now contains the new cpId, the per-row suggestion
 * query refires, and `withSuggestedAccount` fills the prefill.
 */
export function applyBulkPatchToOverride(
    override: Partial<RowDraft> | undefined,
    input: BulkApplyInput,
): Partial<RowDraft> {
    const next: Partial<RowDraft> = { ...(override ?? {}) };
    if (input.counterparty !== null) {
        if (input.counterparty.kind === 'new') {
            next.counterpartyMode = 'new';
            next.counterpartyId = null;
            next.newCounterpartyName = input.counterparty.name;
        } else {
            next.counterpartyMode = 'existing';
            next.counterpartyId = input.counterparty.counterpartyId;
            next.newCounterpartyName = '';
        }
    }
    if (input.accountId !== null) {
        next.accountId = input.accountId;
    }
    return next;
}

// ─────────────────────────────────────────────────────────────────────────────
// Bulk dismiss-draft helpers (issue #86). Pure helpers so the React component
// owns only state wiring; mutual exclusion against the categorize override map
// is enforced by the component, which composes these with `removeKeysFor`.
// ─────────────────────────────────────────────────────────────────────────────

/** Stage the same dismiss reason on every id in `ids`. */
export function setBulkDismissDrafts(
    current: ReadonlyMap<BankTransactionId, string>,
    ids: Iterable<BankTransactionId>,
    reason: string,
): Map<BankTransactionId, string> {
    const next = new Map(current);
    for (const id of ids) {
        next.set(id, reason);
    }
    return next;
}

/** Drop entries for the given keys from `map`. Returns the same instance when
 *  no key matched, so React state setters can short-circuit. */
export function removeKeysFor<K, V>(map: Map<K, V>, keys: Iterable<K>): Map<K, V> {
    let next: Map<K, V> | null = null;
    for (const k of keys) {
        if (!(next ?? map).has(k)) continue;
        next ??= new Map(map);
        next.delete(k);
    }
    return next ?? map;
}
