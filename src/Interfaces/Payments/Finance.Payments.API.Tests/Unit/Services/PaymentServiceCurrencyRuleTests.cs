using Finance.Common.Enums;
using Finance.Common.ErrorCodes;
using Finance.Common.Results;
using Finance.Country.BG;
using Finance.Payments.API.Tests.Builders;
using Finance.Payments.API.Tests.Fixtures;
using Finance.Payments.DBModel.Models;
using Finance.ServiceModel.Payments;
using NUnit.Framework;

namespace Finance.Payments.API.Tests.Unit.Services;

/// <summary>Unit tests for the rule for payments in BGN, over the real <see cref="BulgariaStrategy"/> (SDD-PAY-001 §2.3, §2.6).</summary>
[TestFixture]
[Category("SDD-PAY-001")]
public sealed class PaymentServiceCurrencyRuleTests
{
    private SqlitePaymentsDbContextScope _scope = null!;
    private PaymentServiceTestHarness _harness = null!;

    /// <summary>Creates a fresh SQLite-backed harness before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        _scope = SqlitePaymentsDbContextFactory.Create();
        _harness = PaymentServiceTestHarness.Build(_scope.Context, new BulgariaStrategy());
    }

    /// <summary>Disposes the SQLite scope after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        _scope.Dispose();
    }

    [TestCase(100, InvoiceStatus.Confirmed, InvoiceDirection.AR)]
    [TestCase(0, InvoiceStatus.Cancelled, InvoiceDirection.AR)]
    [TestCase(0, InvoiceStatus.Confirmed, InvoiceDirection.AP)]
    public async Task Create_LevIn2026_WithoutOpenLevInvoice_ReturnsCurrencyNotAllowed(
        int settledAmount,
        InvoiceStatus invoiceStatus,
        InvoiceDirection direction)
    {
        // Arrange
        await SeedLevInvoiceAsync(settledAmount, invoiceStatus, direction);

        // Act
        Result<PaymentDto> result = await _harness.Service.CreateDraftAsync(LevPayment(), CancellationToken.None);

        // Assert
        Assert.That(result.ErrorCode, Is.EqualTo(CommonErrorCodes.CURRENCY_NOT_ALLOWED));
    }

    [Test]
    public async Task Create_LevIn2026_WithOpenLevInvoice_BooksAtTheOfficialRate()
    {
        // Arrange
        await SeedLevInvoiceAsync(settledAmount: 0.00m);

        // Act
        Result<PaymentDto> result = await _harness.Service.CreateDraftAsync(LevPayment(), CancellationToken.None);

        // Assert
        Assert.That(result.IsSuccess, Is.True, result.ErrorCode);
        Assert.Multiple(() =>
        {
            Assert.That(result.Value!.ExchangeRate, Is.EqualTo(0.511292m));
            Assert.That(result.Value.BaseAmount, Is.EqualTo(51.13m));
            Assert.That(result.Value.BaseCurrencyCode, Is.EqualTo("EUR"));
        });
    }

    [Test]
    public async Task Update_StoredLevDraftOf2026_StaysEditable()
    {
        // Arrange
        Payment draft = await SeedDraftAsync("BGN", 0.511292m);

        // Act
        Result<PaymentDto> result = await _harness.Service.UpdateDraftAsync(
            draft.Id, LevUpdate(draft), CancellationToken.None);

        // Assert
        Assert.That(result.IsSuccess, Is.True, result.ErrorCode);
    }

    [Test]
    public async Task Update_StoredLevDraftForAnotherCounterparty_ReturnsCurrencyNotAllowed()
    {
        // Arrange
        Payment draft = await SeedDraftAsync("BGN", 0.511292m);

        // Act
        Result<PaymentDto> result = await _harness.Service.UpdateDraftAsync(
            draft.Id, LevUpdate(draft, Guid.NewGuid()), CancellationToken.None);

        // Assert
        Assert.That(result.ErrorCode, Is.EqualTo(CommonErrorCodes.CURRENCY_NOT_ALLOWED));
    }

    [Test]
    public async Task Update_EurDraftSwitchedToLev_ReturnsCurrencyNotAllowed()
    {
        // Arrange
        Payment draft = await SeedDraftAsync("EUR", 1.000000m);

        // Act
        Result<PaymentDto> result = await _harness.Service.UpdateDraftAsync(
            draft.Id, LevUpdate(draft), CancellationToken.None);

        // Assert
        Assert.That(result.ErrorCode, Is.EqualTo(CommonErrorCodes.CURRENCY_NOT_ALLOWED));
    }

    private static CreatePaymentRequest LevPayment() => CreatePaymentRequestBuilder.Create()
        .WithCurrencyCode("BGN")
        .WithAmount(100.00m)
        .WithExchangeRate(1.000000m)
        .Build();

    private static UpdatePaymentRequest LevUpdate(Payment draft, Guid? counterpartyId = null) => UpdatePaymentRequestBuilder.Create()
        .WithCurrencyCode("BGN")
        .WithCounterpartyId(counterpartyId ?? draft.CounterpartyId)
        .WithRowVersion(Convert.ToBase64String(draft.RowVersion))
        .Build();

    private async Task SeedLevInvoiceAsync(
        decimal settledAmount,
        InvoiceStatus invoiceStatus = InvoiceStatus.Confirmed,
        InvoiceDirection direction = InvoiceDirection.AR)
    {
        _scope.Context.InvoiceOpenItems.Add(InvoiceOpenItemBuilder.Create()
            .WithCurrencyCode("BGN")
            .WithBaseCurrencyCode("EUR")
            .WithBookingExchangeRate(0.511292m)
            .WithGrossTotal(100.00m)
            .WithSettledAmount(settledAmount)
            .WithInvoiceStatus(invoiceStatus)
            .WithDirection(direction)
            .Build());
        await _scope.Context.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<Payment> SeedDraftAsync(string currencyCode, decimal exchangeRate)
    {
        Payment draft = PaymentBuilder.Create()
            .WithDocumentNumber(null)
            .WithStatus(PaymentStatus.Draft)
            .WithCurrencyCode(currencyCode)
            .WithBaseCurrencyCode("EUR")
            .WithExchangeRate(exchangeRate)
            .Build();
        _scope.Context.Payments.Add(draft);
        await _scope.Context.SaveChangesAsync(CancellationToken.None);
        return draft;
    }
}
