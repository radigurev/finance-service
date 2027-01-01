using Finance.Common.Enums;
using Finance.Country.BG;
using Finance.Invoices.API.Interfaces;
using Finance.Invoices.API.Tests.Builders;
using Finance.Invoices.API.Tests.Fixtures;
using Finance.Invoices.DBModel.Models;
using Finance.ServiceModel.Integration.Warehouse.Events;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace Finance.Invoices.API.Tests.Unit.Services;

/// <summary>Checks currency, price and text of the drafts built from Warehouse messages (SDD-INT-WH-001 §2.3).</summary>
[TestFixture]
[Category("SDD-INT-WH-001")]
public sealed class WarehouseInvoiceDraftFactoryTests
{
    private SqliteInvoicesDbContextScope _scope = null!;
    private IWarehouseInvoiceDraftFactory _sut = null!;

    /// <summary>Creates the factory with the Bulgarian rules over a fresh database before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        _scope = SqliteInvoicesDbContextFactory.Create();
        BulgariaStrategy country = new();
        InvoiceServiceTestHarness invoices = InvoiceServiceTestHarness.Build(_scope.Context, country);
        _sut = WarehouseConsumerTestHarness.Build(invoices, country).Factory;
    }

    /// <summary>Disposes the SQLite scope after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        _scope.Dispose();
    }

    [Test]
    public async Task CreateDraftAsync_LevOrder_CreatesEuroDraftWithOfficialRate()
    {
        // Arrange
        ShipmentCompletedEvent @event = WarehouseEventBuilder.Create()
            .WithCurrencyCode("BGN")
            .WithLines(WarehouseDocumentLineBuilder.Create().WithQuantity(150m).WithUnitPrice(1.00m).Build())
            .BuildShipment();

        // Act
        Invoice draft = await CreateAndReloadAsync(@event, InvoiceDocumentType.SaleInvoice);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(draft.CurrencyCode, Is.EqualTo("EUR"));
            Assert.That(draft.ExchangeRate, Is.EqualTo(1m));
            Assert.That(draft.Lines.Single().UnitPrice, Is.EqualTo(0.511292m));
            Assert.That(draft.NetTotal, Is.EqualTo(76.69m));
            Assert.That(draft.TaxTotal, Is.EqualTo(15.34m));
            Assert.That(draft.GrossTotal, Is.EqualTo(92.03m));
        });
    }

    [Test]
    public async Task CreateDraftAsync_ReturnWithoutOrder_CreatesEuroDraftWithPriceZero()
    {
        // Arrange
        CustomerReturnCompletedEvent @event = WarehouseEventBuilder.Create()
            .WithCurrencyCode(null)
            .WithLines(WarehouseDocumentLineBuilder.Create().WithUnitPrice(null).Build())
            .BuildCustomerReturn();

        // Act
        Invoice draft = await CreateAndReloadAsync(@event, InvoiceDocumentType.CreditNote);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(draft.CurrencyCode, Is.EqualTo("EUR"));
            Assert.That(draft.Lines.Single().UnitPrice, Is.Zero);
        });
    }

    [TestCase("PROD-010", "Bearing 6205-2RS", "PROD-010 Bearing 6205-2RS, SH-20261227-0007")]
    [TestCase(null, null, "Product 10, SH-20261227-0007")]
    public async Task CreateDraftAsync_LineText_NamesProductAndDocument(string? code, string? name, string expected)
    {
        // Arrange
        ShipmentCompletedEvent @event = WarehouseEventBuilder.Create()
            .WithDocumentNumber("SH-20261227-0007")
            .WithLines(WarehouseDocumentLineBuilder.Create().WithProductId(10).WithProduct(code, name).Build())
            .BuildShipment();

        // Act
        Invoice draft = await CreateAndReloadAsync(@event, InvoiceDocumentType.SaleInvoice);

        // Assert
        Assert.That(draft.Lines.Single().Description, Is.EqualTo(expected));
    }

    private async Task<Invoice> CreateAndReloadAsync(IWarehouseDocumentEvent @event, InvoiceDocumentType documentType)
    {
        await _sut.CreateDraftAsync(@event, documentType, "Warehouse", correctsInvoiceId: null, CancellationToken.None);

        _scope.Context.ChangeTracker.Clear();
        return await _scope.Context.Invoices
            .Include(invoice => invoice.Lines)
            .SingleAsync(CancellationToken.None);
    }
}
