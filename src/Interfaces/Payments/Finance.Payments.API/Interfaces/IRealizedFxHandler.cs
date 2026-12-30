using Finance.Common.Results;

namespace Finance.Payments.API.Interfaces;

/// <summary>
/// Receives the exchange difference of each allocation row INSIDE the allocation transaction, also when it is
/// <c>0.00</c> (SDD-PAY-002 §2.9). A non-success result FAILS the whole allocation.
/// </summary>
public interface IRealizedFxHandler
{
    /// <summary>
    /// Handles the realized-FX difference for a single allocation row inside the allocation transaction.
    /// </summary>
    /// <param name="context">The two frozen rates, the allocated amount, and the computed signed difference.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <returns>
    /// A success result when the difference has been handled (always, for the v1 no-op); a failure result,
    /// which fails the whole allocation and writes nothing.
    /// </returns>
    Task<Result> HandleAsync(RealizedFxContext context, CancellationToken cancellationToken);
}
