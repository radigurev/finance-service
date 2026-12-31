using System.Globalization;
using Finance.Common.ErrorCodes;
using Finance.Country.BG;
using Finance.Journal.API.Tests.Builders;
using Finance.Journal.API.Tests.Fixtures;
using Finance.Journal.API.Validators;
using Finance.ServiceModel.Journal;
using FluentValidation.Results;
using NUnit.Framework;

namespace Finance.Journal.API.Tests.Unit.Validators;

/// <summary>
/// Unit tests for the request-level FluentValidation shape rules of the journal endpoints
/// (SDD-FIN-001 §3.1, SDD-FIN-002 §3.1): the required entry date on create and the mandatory reversal
/// reason. The stateful balance/postability/currency invariants are covered by
/// <see cref="Validation.JournalEntryValidatorTests"/>.
/// </summary>
[TestFixture]
[Category("SDD-FIN-001")]
public sealed class JournalRequestValidatorTests
{
    private CreateJournalEntryRequestValidator _createValidator = null!;
    private ReverseJournalEntryRequestValidator _reverseValidator = null!;

    /// <summary>Builds fresh request validators before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        _createValidator = new CreateJournalEntryRequestValidator(new FakeCountryStrategy([]));
        _reverseValidator = new ReverseJournalEntryRequestValidator();
    }

    /// <summary>A create request with a default (missing) entry date fails INVALID_ENTRY_DATE (SDD-FIN-001 §3.1, §6.1).</summary>
    [Test]
    public void Validate_MissingEntryDate_ReturnsInvalidEntryDate()
    {
        // Arrange
        CreateJournalEntryRequest request = CreateJournalEntryRequestBuilder.Create()
            .WithEntryDate(default)
            .Build();

        // Act
        ValidationResult result = _createValidator.Validate(request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Has.Some.Matches<ValidationFailure>(
                failure => failure.ErrorCode == JournalErrorCodes.INVALID_ENTRY_DATE));
        });
    }

    [TestCase("2025-12-31", true)]
    [TestCase("2026-01-01", false)]
    [Category("SDD-FIN-002")]
    public void Validate_LevLine_OnlyBefore2026(string entryDate, bool expected)
    {
        // Arrange
        CreateJournalEntryRequestValidator validator = new(new BulgariaStrategy());
        CreateJournalEntryRequest request = CreateJournalEntryRequestBuilder.Create()
            .WithEntryDate(DateTimeOffset.Parse($"{entryDate}T00:00:00Z", CultureInfo.InvariantCulture))
            .Build();

        // Act
        ValidationResult result = validator.Validate(request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.EqualTo(expected));
            Assert.That(
                result.Errors.Count(failure => failure.ErrorMessage == CommonErrorCodes.CURRENCY_NOT_ALLOWED),
                Is.EqualTo(expected ? 0 : 1),
                "an entry with several lines in BGN is refused with one message");
        });
    }

    /// <summary>A reverse request with an empty reason fails REVERSAL_REASON_REQUIRED (SDD-FIN-002 §3.1).</summary>
    [Test]
    public void Validate_ReverseWithoutReason_ReturnsReversalReasonRequired()
    {
        // Arrange
        ReverseJournalEntryRequest request = new() { Reason = string.Empty, RowVersion = "AAAAAAAAAAA=" };

        // Act
        ValidationResult result = _reverseValidator.Validate(request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.Errors, Has.Some.Matches<ValidationFailure>(
                failure => failure.ErrorCode == JournalErrorCodes.REVERSAL_REASON_REQUIRED));
        });
    }
}
