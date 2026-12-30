using Finance.Common.Results;
using Finance.Payments.API.Interfaces;
using Microsoft.Extensions.Logging;

namespace Finance.Payments.API.Services;

/// <summary>
/// The registered <see cref="IRealizedFxHandler"/>: it always succeeds and only logs a non-zero difference;
/// Journal posts the difference from the allocation events (SDD-PAY-002 §2.9).
/// </summary>
public sealed class NoOpRealizedFxHandler : IRealizedFxHandler
{
    private readonly ILogger<NoOpRealizedFxHandler> _logger;

    /// <summary>Creates a new <see cref="NoOpRealizedFxHandler"/>.</summary>
    /// <param name="logger">The structured logger used for the difference trace.</param>
    public NoOpRealizedFxHandler(ILogger<NoOpRealizedFxHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<Result> HandleAsync(RealizedFxContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.RealizedFxDifference != 0m)
        {
            _logger.LogDebug(
                "Realized FX difference computed for payment {PaymentId} against invoice {InvoiceId}: "
                + "{RealizedFxDifference} {BaseCurrencyCode}. Journal posts it from the allocation event.",
                context.PaymentId,
                context.InvoiceId,
                context.RealizedFxDifference,
                context.BaseCurrencyCode);
        }

        return Task.FromResult(Result.Success());
    }
}
