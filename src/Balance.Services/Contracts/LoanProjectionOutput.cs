using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

public sealed record LoanPaymentProposalOutput(
    LoanId LoanId,
    DateOnly Month,
    CurrencyCode CurrencyCode,
    AccountId InterestExpenseAccountId,
    IReadOnlyList<LoanPaymentProposalLineOutput> Lines,
    long Total,
    LoanDepositSettlementOutput? DepositSettlement
);

/// <summary>
/// The Deposit settlement funding leg to pre-fill on the loan payment during construction
/// (ADR-0037): a credit to the Construction deposit <see cref="DepositAccountId"/> of
/// <see cref="Amount"/> minor units, so the entry's cash (bank) leg is <c>gross + principal −
/// settlement</c> — the reduced debit the lender collects. The amount is the actual posted
/// Deposit-interest credit of the same month (ledger truth), falling back to <c>deposit balance ×
/// monthly deposit rate</c> when none is posted yet. Null when the loan has no Construction
/// deposit, or in the first construction month before any credit or balance exists (€0).
/// <see cref="LoanPaymentProposalOutput.Total"/> stays gross (sum of part payments); the net is
/// <c>Total − DepositSettlement.Amount</c>.
/// </summary>
public sealed record LoanDepositSettlementOutput(AccountId DepositAccountId, long Amount);

public sealed record LoanPaymentProposalLineOutput(
    LoanPartId LoanPartId,
    string Label,
    AccountId PartAccountId,
    long Interest,
    long Principal,
    long Payment
);

public sealed record LoanProjectionOutput(
    LoanId LoanId,
    CurrencyCode CurrencyCode,
    DateOnly AnchorMonth,
    IReadOnlyList<LoanProjectionPartOutput> Parts,
    IReadOnlyList<LoanPeriodRowOutput> Actuals,
    IReadOnlyList<LoanPeriodRowOutput> Baseline,
    IReadOnlyList<LoanPeriodRowOutput>? Scenario,
    LoanScenarioTotalsOutput? Totals
);

/// <summary>
/// <see cref="FixedUntil"/> is the rate-fixation boundary of the rate in force at the anchor —
/// where the projection stops being contractual and becomes an assumption.
/// </summary>
public sealed record LoanProjectionPartOutput(
    LoanPartId Id,
    string Label,
    AccountId AccountId,
    DateOnly? FixedUntil
);

public sealed record LoanPeriodRowOutput(
    DateOnly Period,
    LoanPartId LoanPartId,
    long Interest,
    long Principal,
    long ExtraRepayment,
    long Payment,
    long EndBalance
);

/// <summary>
/// <see cref="NextPaymentDelta"/> compares the month after the first hypothetical extra
/// repayment (scenario minus baseline, so negative means a lower payment).
/// </summary>
public sealed record LoanScenarioTotalsOutput(
    long InterestSaved,
    long NextPaymentDelta,
    DateOnly? BaselineEndDate,
    DateOnly? ScenarioEndDate
);
