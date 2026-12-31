using System.Globalization;
using Finance.Common.ErrorCodes;
using Finance.Country.BG;
using Finance.Invoices.API.Tests.Builders;
using Finance.Invoices.API.Validators;
using Finance.ServiceModel.Invoices;
using FluentValidation.Results;
using NUnit.Framework;

namespace Finance.Invoices.API.Tests.Unit.Validators;

/// <summary>Unit tests for the booking-rate rule of <see cref="UpdateInvoiceRequestValidator"/>.</summary>
[TestFixture]
[Category("SDD-INV-001")]
public sealed class UpdateInvoiceRequestValidatorTests
{
    [TestCase("USD", "2026-06-01", true)]
    [TestCase("EUR", "2026-06-01", false)]
    [TestCase("BGN", "2025-12-31", false)]
    public void Validate_RateRequired_OnlyForForeignCurrency(string currencyCode, string issueDate, bool expected)
    {
        // Arrange
        DateTimeOffset date = DateTimeOffset.Parse($"{issueDate}T00:00:00Z", CultureInfo.InvariantCulture);
        UpdateInvoiceRequestValidator validator = new(new BulgariaStrategy());
        UpdateInvoiceRequest request = new()
        {
            CounterpartyId = Guid.NewGuid(),
            CurrencyCode = currencyCode,
            IssueDate = date,
            DueDate = date,
            Lines = [InvoiceLineRequestBuilder.Create().Build()],
            RowVersion = "AAAAAAAAAAA="
        };

        // Act
        ValidationResult result = validator.Validate(request);

        // Assert
        Assert.That(
            result.Errors.Any(error => error.ErrorMessage == CommonErrorCodes.EXCHANGE_RATE_REQUIRED),
            Is.EqualTo(expected));
    }
}
