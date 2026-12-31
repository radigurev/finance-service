using Finance.Common.ErrorCodes;
using Finance.Country.Abstractions;
using Finance.ServiceModel.Invoices;
using FluentValidation;

namespace Finance.Invoices.API.Validators;

/// <summary>
/// FluentValidation shape rules for <see cref="UpdateInvoiceRequest"/> (SDD-INV-001 §3.1): a present
/// counterparty, an ISO-4217 currency, its booking rate, valid issue/due dates, at least one line, and per-line shape. The
/// immutability check (only <c>Draft</c> is editable) runs in the service (SDD-INV-001 §2.6).
/// </summary>
public sealed class UpdateInvoiceRequestValidator : AbstractValidator<UpdateInvoiceRequest>
{
    /// <summary>Creates a new <see cref="UpdateInvoiceRequestValidator"/>.</summary>
    /// <param name="countryStrategy">The country strategy owning the legal tax-rate set (SDD-CTRY-001).</param>
    public UpdateInvoiceRequestValidator(ICountryStrategy countryStrategy)
    {
        ArgumentNullException.ThrowIfNull(countryStrategy);

        RuleFor(request => request.CounterpartyId)
            .NotEqual(Guid.Empty)
            .WithErrorCode(InvoiceErrorCodes.INVOICE_COUNTERPARTY_REQUIRED);

        RuleFor(request => request.CurrencyCode)
            .Matches("^[A-Z]{3}$")
            .WithErrorCode(InvoiceErrorCodes.INVALID_INVOICE_CURRENCY);

        RuleFor(request => request.IssueDate)
            .Must(date => date != default)
            .WithErrorCode(InvoiceErrorCodes.INVALID_INVOICE_DATE);

        RuleFor(request => request.DueDate)
            .GreaterThanOrEqualTo(request => request.IssueDate)
            .WithErrorCode(InvoiceErrorCodes.INVALID_INVOICE_DUE_DATE);

        RuleFor(request => request.Lines)
            .Must(lines => lines is { Count: >= 1 })
            .WithErrorCode(InvoiceErrorCodes.INVOICE_LINES_REQUIRED);

        RuleFor(request => request.ExchangeRate)
            .NotNull()
            .When(request => NeedsExchangeRate(countryStrategy, request.CurrencyCode))
            .WithErrorCode(CommonErrorCodes.EXCHANGE_RATE_REQUIRED)
            .WithMessage(CommonErrorCodes.EXCHANGE_RATE_REQUIRED);

        RuleFor(request => request.ExchangeRate)
            .Must(rate => rate > 0m)
            .When(request => request.ExchangeRate.HasValue)
            .WithErrorCode(CommonErrorCodes.VALIDATION_FAILED);

        RuleForEach(request => request.Lines)
            .SetValidator(new InvoiceLineRequestValidator(countryStrategy));
    }

    private static bool NeedsExchangeRate(ICountryStrategy countryStrategy, string currencyCode)
    {
        return !string.Equals(currencyCode, countryStrategy.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase)
            && countryStrategy.FixedExchangeRate(currencyCode) is null;
    }
}
