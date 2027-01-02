namespace Balance.Services.Contracts;

/// <summary>
/// How an extra repayment reshapes the schedule. <see cref="LowerPayment"/> is the default:
/// the end date stays fixed and the payment drops. <see cref="KeepPayment"/> holds the payment
/// and finishes earlier — a simulator-only lever (ADR-0025).
/// </summary>
public enum ExtraRepaymentPolicy
{
    LowerPayment,
    KeepPayment,
}
