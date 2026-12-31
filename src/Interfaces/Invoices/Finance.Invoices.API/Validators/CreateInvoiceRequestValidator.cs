using Finance.Common.Enums;
using Finance.Common.ErrorCodes;
using Finance.Country.Abstractions;
using Finance.ServiceModel.Invoices;
using FluentValidation;

namespace Finance.Invoices.API.Validators;

/// <summary>
/// FluentValidation shape rules for <see cref="CreateInvoiceRequest"/> (SDD-INV-001 §3.1): a valid document
/// type, a present counterparty, an ISO-4217 currency that is accepted on the issue date, valid issue/due dates,
/// at least one line for a manual create, a booking rate for a foreign currency (SDD-INV-001 §2.14), and
/// per-line shape. Cross-field totals reconciliation runs in the
/// service (SDD-INV-001 §2.8).
/// </summary>
public sealed class CreateInvoiceRequestValidator : AbstractValidator<CreateInvoiceRequest>
{
    /// <summary>Creates a new <see cref="CreateInvoiceRequestValidator"/>.</summary>
    /// <param name="countryStrategy">The country strategy owning the legal tax-rate set (SDD-CTRY-001).</param>
    public CreateInvoiceRequestValidator(ICountryStrategy countryStrategy)
    {
        ArgumentNullException.ThrowIfNull(countryStrategy);

        RuleFor(request => request.DocumentType)
            .IsInEnum()
            .WithErrorCode(InvoiceErrorCodes.INVALID_INVOICE_DOCUMENT_TYPE);

        RuleFor(request => request.CounterpartyId)
            .NotEqual(Guid.Empty)
            .WithErrorCode(InvoiceErrorCodes.INVOICE_COUNTERPARTY_REQUIRED);

        RuleFor(request => request.CurrencyCode)
            .Matches("^[A-Z]{3}$")
            .WithErrorCode(InvoiceErrorCodes.INVALID_INVOICE_CURRENCY)
            .Must((request, currencyCode) => countryStrategy.IsCurrencyAllowed(currencyCode, request.IssueDate))
            .WithErrorCode(CommonErrorCodes.CURRENCY_NOT_ALLOWED)
            .WithMessage(CommonErrorCodes.CURRENCY_NOT_ALLOWED);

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
