namespace Finance.Payments.API.Services;

/// <summary>
/// The two monetary figures a single allocation row derives from the payment's and the invoice's own FROZEN
/// exchange rates (SDD-PAY-002 §2.1, §2.9). Both are <c>decimal</c> and both are rounded through the country
/// strategy — no rounding mode is inlined in core code, and <c>double</c>/<c>float</c> never appear on the
/// allocation path.
/// </summary>
public sealed record AllocationAmounts
{
    /// <summary>
    /// The payment's share in the base currency; the match that uses up the payment takes what the other
    /// matches left.
    /// </summary>
    public required decimal BaseAllocatedAmount { get; init; }

    /// <summary>
    /// The SIGNED base-currency difference between the payment's share and the invoice's share, posted by
    /// Journal. It is never netted into the allocated amount, the invoice's settled amount, or the derived
    /// settlement status.
    /// </summary>
    public required decimal RealizedFxDifference { get; init; }
}
