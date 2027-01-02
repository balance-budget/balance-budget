using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// Read-side of the Loan domain (ADR-0025): the amortization engine applied to live ledger
/// anchors. Nothing here is materialized — every call recomputes from (balance now, rate now,
/// remaining term), which is also what makes posted extra repayments self-recalculate.
/// </summary>
public interface ILoanProjectionService
{
    /// <summary>
    /// The engine-computed payment proposal for one month, feeding the loan-aware categorize
    /// pre-fill. Amounts are editable defaults — the bank's actual charge wins.
    /// </summary>
    Task<Result<LoanPaymentProposalOutput>> GetPaymentProposalAsync(
        LoanId id,
        DateOnly month,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Ledger actuals (left of today) plus the baseline projection (right of today), with an
    /// optional ephemeral what-if scenario overlaid and its totals reported.
    /// </summary>
    Task<Result<LoanProjectionOutput>> GetProjectionAsync(
        LoanId id,
        LoanScenarioInput? scenario,
        CancellationToken cancellationToken
    );
}

/// <summary>An ephemeral simulator scenario; never persisted (ADR-0025).</summary>
public sealed record LoanScenarioInput(
    IReadOnlyList<LoanScenarioExtraRepaymentInput> ExtraRepayments,
    ExtraRepaymentPolicy Policy,
    decimal? AssumedAnnualRatePercent
);

public sealed record LoanScenarioExtraRepaymentInput(
    LoanPartId LoanPartId,
    DateOnly Date,
    long Amount
);
