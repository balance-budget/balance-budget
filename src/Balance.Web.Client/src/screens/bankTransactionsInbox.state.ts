/*
 * Pure state helpers for the Bulk Inbox draft buffer. Keeps the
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
import type { BankAccount } from '../api/bankAccounts';
import {
    attachHintOf,
    type AttachMatch,
    type BankTransaction,
    type Suggestion,
} from '../api/bankTransactions';
import type { CounterpartyMode } from '../components/CounterpartySelect';
import type { components } from '../lib/api-types.gen';
import type { AccountId, BankTransactionId, CounterpartyId, JournalEntryId } from '../lib/domain';

type WireCategorizeRequest = components['schemas']['CategorizeBankTransactionRequest'];

/** The Attach predicate's date window (ADR 0012 condition 4). Sibling-leg
 *  detection uses the same window: a pair the server would never match must
 *  not be deferred here, or the deferred row's attach is refused. */
const ATTACH_DATE_WINDOW_DAYS = 7;

const UTC_TIME_ZONE = 'UTC';
const MS_PER_DAY = 86_400_000;

export type RowDraft = {
    /** The entry the row attaches to. While set, the row exits via Attach and the
     *  categorize fields are ignored. */
    attachTo: AttachMatch | null;
    /** The user opted out of the row's proposals (its Attach matches, Loan payment hint or
     *  candidate Accounts) to fill in the pickers. */
    manual: boolean;
    counterpartyMode: CounterpartyMode;
    counterpartyId: CounterpartyId | null;
    newCounterpartyName: string;
    accountId: AccountId | null;
};

export type RowStatus =
    | 'ready' // an entry to attach to, or both cells set (or self-transfer + account)
    | 'invalid' // partially filled in a way that won't pass server validation
    | 'deferred' // the other leg of a selected self-transfer will create the entry
    | 'empty'; // nothing usefully filled

export function emptyDraft(): RowDraft {
    return {
        attachTo: null,
        manual: false,
        counterpartyMode: 'existing',
        counterpartyId: null,
        newCounterpartyName: '',
        accountId: null,
    };
}

export function isPristine(draft: RowDraft, prefill: RowDraft): boolean {
    return (
        draft.attachTo?.id === prefill.attachTo?.id &&
        draft.manual === prefill.manual &&
        draft.counterpartyMode === prefill.counterpartyMode &&
        draft.counterpartyId === prefill.counterpartyId &&
        draft.newCounterpartyName.trim() === prefill.newCounterpartyName.trim() &&
        draft.accountId === prefill.accountId
    );
}

/** The draft a row arrives with (ADR-0044): its Attach hint, else what a confident Suggestion
 *  fills in (ADR-0043), else nothing. A row with several Attach matches starts empty: the user
 *  picks one. */
export function prefillFor(bt: BankTransaction): RowDraft {
    const hint = attachHintOf(bt);
    if (hint !== null) return { ...emptyDraft(), attachTo: hint };
    const suggestion = bt.suggestion;
    const first = suggestion?.accounts[0];
    if (!suggestion?.prefill || first === undefined || bt.attachMatches.length > 0) {
        return emptyDraft();
    }
    return {
        ...emptyDraft(),
        counterpartyMode: 'existing',
        counterpartyId: suggestion.counterpartyId,
        newCounterpartyName: '',
        accountId: first.accountId,
    };
}

/** The patch for picking one of a Suggestion's candidate Accounts: that Account, plus the
 *  Suggestion's Counterparty (or new-Counterparty name) while the row's counterparty side is
 *  still untouched. */
export function suggestedAccountPatch(
    draft: RowDraft,
    suggestion: Suggestion,
    accountId: AccountId,
): Partial<RowDraft> {
    const counterpartyUntouched =
        draft.counterpartyMode === 'existing' &&
        draft.counterpartyId === null &&
        draft.newCounterpartyName.trim() === '';
    if (!counterpartyUntouched || suggestion.isSelfTransfer) return { accountId };
    if (suggestion.counterpartyId !== null) {
        return {
            accountId,
            counterpartyMode: 'existing',
            counterpartyId: suggestion.counterpartyId,
            newCounterpartyName: '',
        };
    }
    if (suggestion.newCounterpartyName !== null) {
        return {
            accountId,
            counterpartyMode: 'new',
            counterpartyId: null,
            newCounterpartyName: suggestion.newCounterpartyName,
        };
    }
    return { accountId };
}

export function rowStatus(draft: RowDraft, deferredToSibling = false): RowStatus {
    if (deferredToSibling) return 'deferred';
    if (draft.attachTo !== null) return 'ready';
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

/** What a row's resolution slot shows (ADR-0044), in order of precedence. A line says what the
 *  row will do, chips offer a few proposals to pick from (with a way out to the pickers), and
 *  the pickers edit the row by hand. */
export type RowSlot =
    | 'attach' // line: the entry the row attaches to
    | 'matches' // chips: the row's Attach matches
    | 'deferred' // line: the other leg of the same self-transfer creates the entry in this batch
    | 'loan' // chips: the Loan payment hint, reviewed on the Categorize page
    | 'candidates' // chips: a Suggestion's candidate Accounts, under its Counterparty guess
    | 'categorize'; // the Counterparty and Account pickers

export function rowSlot(bt: BankTransaction, draft: RowDraft, deferred: boolean): RowSlot {
    if (draft.attachTo !== null) return 'attach';
    if (bt.attachMatches.length > 0 && !draft.manual) return 'matches';
    if (deferred) return 'deferred';
    if (bt.loanPaymentHint !== null && !draft.manual) return 'loan';
    if (
        !draft.manual &&
        isUntouched(draft) &&
        bt.suggestion !== null &&
        bt.suggestion.accounts.length > 0
    ) {
        return 'candidates';
    }
    return 'categorize';
}

function isUntouched(draft: RowDraft): boolean {
    return (
        draft.accountId === null &&
        draft.counterpartyMode === 'existing' &&
        draft.counterpartyId === null &&
        draft.newCounterpartyName.trim() === ''
    );
}

/** Whether bulk Apply leaves the row alone: a row with Attach matches belongs to an entry that
 *  already exists (ADR-0044). */
export function skipsBulkApply(bt: BankTransaction): boolean {
    return bt.attachMatches.length > 0;
}

/** The rows that must not be categorized because the other leg of the same
 *  self-transfer is in the same batch, each mapped to the leg that will create
 *  the entry — so a deferral can be released when its generating row is reset
 *  or edited away. Both legs resolve to each other's own
 *  Account, so filling both and saving would create two JournalEntries for one
 *  movement. The earlier-dated leg creates the entry; its sibling is deferred
 *  and attaches to that entry in the same save.
 *
 *  The pair test mirrors the Attach predicate as far as the client can see it
 *  (ADR 0012): equal magnitude, opposite sign, same currency, each row's
 *  Counter-side BankAccount on the other's bank-side Account, within the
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
            if (!isSiblingLeg(a, b, ownAccountOf)) continue;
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
    ownAccountOf: (bt: BankTransaction) => AccountId | null,
): boolean {
    if (a.money.currencyCode !== b.money.currencyCode) return false;
    if (a.money.amount !== -b.money.amount) return false;
    if (daysBetween(a.bookingDate, b.bookingDate) > ATTACH_DATE_WINDOW_DAYS) return false;

    const aOwn = ownAccountOf(a);
    const bOwn = ownAccountOf(b);
    if (aOwn === null || bOwn === null || aOwn === bOwn) return false;

    return (
        a.counterSideBankAccount?.accountId === bOwn && b.counterSideBankAccount?.accountId === aOwn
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

/** How one committed row leaves the Inbox. `attachToCreated` attaches a deferred
 *  self-transfer leg to the entry its sibling creates earlier in the same batch. */
export type SaveAllAction =
    | { kind: 'categorize'; draft: RowDraft }
    | { kind: 'attach'; journalEntryId: JournalEntryId }
    | { kind: 'attachToCreated'; generatorId: BankTransactionId }
    | { kind: 'dismiss'; reason: string };

export type SaveAllRow = {
    id: BankTransactionId;
    bt: BankTransaction;
    action: SaveAllAction;
};

export type SaveAllOutcome = { ok: true } | { ok: false; error: string };

export type SaveAllDeps = {
    createCounterparty: (name: string) => Promise<CounterpartyId>;
    categorize: (id: BankTransactionId, request: WireCategorizeRequest) => Promise<JournalEntryId>;
    attach: (id: BankTransactionId, journalEntryId: JournalEntryId) => Promise<void>;
    dismiss: (id: BankTransactionId, reason: string) => Promise<void>;
    onProgress?: (done: number, total: number) => void;
    onCounterpartyCreated?: (name: string, id: CounterpartyId) => void;
    onRowResult?: (id: BankTransactionId, outcome: SaveAllOutcome) => void;
};

export type SaveAllSummary = {
    categorized: number;
    attached: number;
    dismissed: number;
    failed: number;
};

/** The action a row's draft commits as: Attach when it names an entry, else categorize. */
export function actionFor(draft: RowDraft): SaveAllAction {
    return draft.attachTo !== null
        ? { kind: 'attach', journalEntryId: draft.attachTo.id }
        : { kind: 'categorize', draft };
}

/** Defer the later leg of every self-transfer categorized twice in `rows`: it attaches to the
 *  entry the earlier leg creates, so it moves behind every other row. */
export function withDeferredSiblings(
    rows: readonly SaveAllRow[],
    bankAccounts: readonly BankAccount[],
): SaveAllRow[] {
    const categorizing = rows.filter(r => r.action.kind === 'categorize').map(r => r.bt);
    const deferred = findDeferredSiblings(categorizing, bankAccounts);
    const head: SaveAllRow[] = [];
    const tail: SaveAllRow[] = [];
    for (const row of rows) {
        const generatorId = deferred.get(row.id);
        if (generatorId === undefined) head.push(row);
        else tail.push({ ...row, action: { kind: 'attachToCreated', generatorId } });
    }
    return [...head, ...tail];
}

/**
 * Sequential, best-effort Save-all orchestrator.
 *
 * 1. Pre-flight: collect distinct new-counterparty names from `rows` and
 *    `POST /api/counterparties` for each. This avoids the duplicate-name race
 *    when several rows share the same new CP. A failed creation marks every
 *    row that depends on that name as failed; the remaining rows still run.
 *
 * 2. Per row, *sequentially*: categorize, attach, or dismiss. Sequential rather
 *    than parallel is required because the categorize service inserts a
 *    counterparty-side BankAccount keyed on `CounterpartyAccountNumber` and
 *    multiple rows sharing the same account number would race the unique
 *    identifier key, producing `ConflictError` on all but the first. Two rows
 *    can also attach to the same entry, and only the first may claim its
 *    Uncleared line. A deferred leg attaches to the entry its sibling created
 *    earlier in the batch.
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

    const summary: SaveAllSummary = { categorized: 0, attached: 0, dismissed: 0, failed: 0 };
    const createdEntries = new Map<BankTransactionId, JournalEntryId>();
    const total = rows.length;
    const done = () => summary.categorized + summary.attached + summary.dismissed + summary.failed;
    const fail = (id: BankTransactionId, error: string) => {
        summary.failed += 1;
        deps.onRowResult?.(id, { ok: false, error });
    };
    deps.onProgress?.(0, total);

    for (const row of rows) {
        try {
            await commitRow(row);
        } catch (err) {
            fail(row.id, errorMessage(err));
        }
        deps.onProgress?.(done(), total);
    }

    return summary;

    async function commitRow(row: SaveAllRow): Promise<void> {
        const action = row.action;
        switch (action.kind) {
            case 'dismiss':
                await deps.dismiss(row.id, action.reason);
                summary.dismissed += 1;
                break;
            case 'attach':
                await deps.attach(row.id, action.journalEntryId);
                summary.attached += 1;
                break;
            case 'attachToCreated': {
                const entryId = createdEntries.get(action.generatorId);
                if (entryId === undefined) {
                    fail(row.id, t`The other leg didn't save`);
                    return;
                }
                await deps.attach(row.id, entryId);
                summary.attached += 1;
                break;
            }
            case 'categorize': {
                const draft = action.draft;
                if (draft.counterpartyMode === 'new') {
                    const cpError = failedNames.get(draft.newCounterpartyName.trim().toLowerCase());
                    if (cpError !== undefined) {
                        fail(row.id, cpError);
                        return;
                    }
                }
                const request = buildRowRequest(row.bt, draft, created);
                if (request === null) {
                    fail(row.id, t`Row is not ready`);
                    return;
                }
                createdEntries.set(row.id, await deps.categorize(row.id, request));
                summary.categorized += 1;
                break;
            }
        }
        deps.onRowResult?.(row.id, { ok: true });
    }
}

function errorMessage(err: unknown): string {
    if (err instanceof Error) return err.message;
    return t`Failed`;
}

// ─────────────────────────────────────────────────────────────────────────────
// Bulk-apply. Selection mechanics are RAC's GridList (ADR-0035); only the
// bulk-apply mutator and currency helpers live here.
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
 * This is the *override layer*: the effective draft is still
 * `{ ...prefill, ...override }`, so a field the bulk patch leaves alone keeps
 * whatever a Suggestion pre-filled.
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
    next.attachTo = null;
    return next;
}

// ─────────────────────────────────────────────────────────────────────────────
// Bulk dismiss-draft helpers. Pure helpers so the React component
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
