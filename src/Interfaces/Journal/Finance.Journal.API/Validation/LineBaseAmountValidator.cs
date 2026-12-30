using Finance.Common.ErrorCodes;
using Finance.Common.Validation;
using Finance.Country.Abstractions;
using Finance.ServiceModel.Journal;

namespace Finance.Journal.API.Validation;

/// <summary>
/// Cross-aggregate validator asserting per-line base-amount reconciliation and rate rules
/// (SDD-FIN-001 §2.7). For a base-currency line the rate MUST be exactly <c>1.000000</c>; for a foreign
/// line the rate MUST be <c>&gt; 0</c>, equal to the fixed rate when there is one, and each
/// <c>Base*Amount</c> MUST be at most one cent away from the converted amount. Any mismatch fails with
/// <c>INVALID_LINE_BASE_AMOUNT</c>.
/// </summary>
public sealed class LineBaseAmountValidator : IChainValidator<JournalEntryValidationContext>
{
    private const decimal RoundingTolerance = 0.01m;

    private readonly ICountryStrategy _country;

    /// <summary>Creates a new <see cref="LineBaseAmountValidator"/>.</summary>
    /// <param name="country">The country strategy owning the conversion and the fixed rates.</param>
    public LineBaseAmountValidator(ICountryStrategy country)
    {
        ArgumentNullException.ThrowIfNull(country);
        _country = country;
    }

    /// <inheritdoc />
    public Task<ChainValidationResult> ValidateAsync(
        JournalEntryValidationContext request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        foreach (JournalEntryLineRequest line in request.Lines)
        {
            ChainValidationResult result = ValidateLine(line, request.BaseCurrencyCode);
            if (!result.IsValid)
            {
                return Task.FromResult(result);
            }
        }

        return Task.FromResult(ChainValidationResult.Success());
    }

    private ChainValidationResult ValidateLine(JournalEntryLineRequest line, string baseCurrencyCode)
    {
        bool isBaseCurrency = string.Equals(line.CurrencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase);
        decimal? fixedRate = isBaseCurrency ? 1.000000m : _country.FixedExchangeRate(line.CurrencyCode);

        if (fixedRate.HasValue && line.ExchangeRate != fixedRate)
        {
            return ChainValidationResult.Failure(
                JournalErrorCodes.INVALID_LINE_BASE_AMOUNT,
                $"A line in {line.CurrencyCode} MUST carry an exchange rate of {fixedRate} but carried {line.ExchangeRate}.");
        }

        if (line.ExchangeRate <= 0m)
        {
            return ChainValidationResult.Failure(
                JournalErrorCodes.INVALID_LINE_BASE_AMOUNT,
                $"A foreign-currency line MUST carry a positive exchange rate but carried {line.ExchangeRate}.");
        }

        bool reconciles = isBaseCurrency
            ? line.BaseDebitAmount == line.DebitAmount && line.BaseCreditAmount == line.CreditAmount
            : Reconciles(line, line.DebitAmount, line.BaseDebitAmount)
                && Reconciles(line, line.CreditAmount, line.BaseCreditAmount);
        if (!reconciles)
        {
            return ChainValidationResult.Failure(
                JournalErrorCodes.INVALID_LINE_BASE_AMOUNT,
                "A line base amount does not reconcile with the converted transactional amount.");
        }

        return ChainValidationResult.Success();
    }

    private bool Reconciles(JournalEntryLineRequest line, decimal transactionalAmount, decimal baseAmount)
    {
        if (transactionalAmount == 0m)
        {
            return baseAmount == 0m;
        }

        decimal expected = _country.ConvertToBase(transactionalAmount, line.CurrencyCode, line.ExchangeRate);
        return Math.Abs(expected - baseAmount) <= RoundingTolerance;
    }
}
