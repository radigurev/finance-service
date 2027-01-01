using Finance.Common.Enums;
using Finance.Country.BG;
using Finance.Infrastructure.Messaging;
using Finance.Invoices.API.Consumers;
using Finance.Invoices.API.Interfaces;
using Finance.Invoices.API.Services;
using Finance.Invoices.API.Tests.Fixtures;
using Finance.Invoices.DBModel.Models;
using MassTransit;
using MassTransit.Testing;
using MassTransit.Transports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Warehouse.ServiceModel.Events;

namespace Finance.Invoices.API.Tests.Unit.Consumers;

/// <summary>Publishes the messages exactly as Warehouse sends them and checks that each creates its draft (SDD-INT-WH-001 §2.3).</summary>
[TestFixture]
[Category("SDD-INT-WH-001")]
public sealed class WarehouseEventDeliveryTests
{
    private static readonly DateTime CompletedAtUtc = new(2026, 12, 30, 0, 2, 19, DateTimeKind.Utc);

    private static readonly IReadOnlyList<WarehouseEventLine> Lines =
    [
        new WarehouseEventLine(10, 1, 150m, 1.00m, "PROD-010", "Bearing 6205-2RS")
    ];

    [TestCaseSource(nameof(PublishedMessages))]
    public async Task WarehouseEvent_PublishedByWarehouse_CreatesItsDraft(
        object message,
        InvoiceDocumentType documentType,
        string sourceDocumentType,
        string sourceDocumentId,
        string counterpartyId,
        string lineText)
    {
        // Arrange
        using SqliteInvoicesDbContextScope scope = SqliteInvoicesDbContextFactory.Create();
        await using ServiceProvider provider = BuildProvider(scope);
        ITestHarness harness = provider.GetRequiredService<ITestHarness>();
        await harness.Start();

        // Act
        await harness.Bus.Publish(message);
        await harness.InactivityTask;

        // Assert
        scope.Context.ChangeTracker.Clear();
        List<Invoice> invoices = await scope.Context.Invoices
            .Include(invoice => invoice.Lines)
            .ToListAsync(CancellationToken.None);
        Assert.That(invoices, Has.Count.EqualTo(1));

        Invoice draft = invoices[0];
        DateTimeOffset expectedDay = new(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);
        Assert.Multiple(() =>
        {
            Assert.That(draft.DocumentType, Is.EqualTo(documentType));
            Assert.That(draft.SourceDocumentType, Is.EqualTo(sourceDocumentType));
            Assert.That(draft.SourceDocumentId, Is.EqualTo(Guid.Parse(sourceDocumentId)));
            Assert.That(draft.CounterpartyId, Is.EqualTo(Guid.Parse(counterpartyId)));
            Assert.That(draft.CurrencyCode, Is.EqualTo("EUR"));
            Assert.That(draft.IssueDate, Is.EqualTo(expectedDay));
            Assert.That(draft.DueDate, Is.EqualTo(expectedDay));
            Assert.That(draft.Lines.Select(line => line.Description), Is.EqualTo(new[] { lineText }));
        });
    }

    private static IEnumerable<TestCaseData> PublishedMessages()
    {
        yield return Case(
            new ShipmentDispatchedEvent(2007, "SH-20261227-0007", 1, CompletedAtUtc, 42, "EUR", Lines),
            InvoiceDocumentType.SaleInvoice,
            "Shipment",
            "00000003-0000-0000-0000-000000002007",
            "00000001-0000-0000-0000-000000000042",
            "PROD-010 Bearing 6205-2RS, SH-20261227-0007");

        yield return Case(
            new GoodsReceiptCompletedEvent(
                2026,
                "GR-20261230-0009",
                1,
                DateTime.SpecifyKind(CompletedAtUtc, DateTimeKind.Unspecified),
                42,
                Lines),
            InvoiceDocumentType.PurchaseInvoice,
            "GoodsReceipt",
            "00000003-0000-0000-0000-000000002026",
            "00000002-0000-0000-0000-000000000042",
            "PROD-010 Bearing 6205-2RS, GR-20261230-0009");

        yield return Case(
            new GoodsReceiptLineAcceptedEvent(
                2026,
                2069,
                "GR-20261230-0009",
                1,
                CompletedAtUtc,
                10,
                150m,
                42,
                1.00m,
                "PROD-010",
                "Bearing 6205-2RS",
                ReceiptCompleted: true),
            InvoiceDocumentType.PurchaseInvoice,
            "GoodsReceiptLine",
            "00000003-0000-0000-0000-000000002069",
            "00000002-0000-0000-0000-000000000042",
            "PROD-010 Bearing 6205-2RS, GR-20261230-0009");

        yield return Case(
            new CustomerReturnReceivedEvent(2003, "RMA-20261227-0003", CompletedAtUtc, 42, "EUR", 2007, Lines),
            InvoiceDocumentType.CreditNote,
            "CustomerReturn",
            "00000003-0000-0000-0000-000000002003",
            "00000001-0000-0000-0000-000000000042",
            "PROD-010 Bearing 6205-2RS, RMA-20261227-0003");

        yield return Case(
            new SupplierReturnCompletedEvent(1002, "SR-20261227-0003", CompletedAtUtc, 42, Lines),
            InvoiceDocumentType.DebitNote,
            "SupplierReturn",
            "00000003-0000-0000-0000-000000001002",
            "00000002-0000-0000-0000-000000000042",
            "PROD-010 Bearing 6205-2RS, SR-20261227-0003");
    }

    private static TestCaseData Case(
        object message,
        InvoiceDocumentType documentType,
        string sourceDocumentType,
        string sourceDocumentId,
        string counterpartyId,
        string lineText)
    {
        return new TestCaseData(message, documentType, sourceDocumentType, sourceDocumentId, counterpartyId, lineText)
            .SetArgDisplayNames(message.GetType().Name);
    }

    private static ServiceProvider BuildProvider(SqliteInvoicesDbContextScope scope)
    {
        BulgariaStrategy country = new();
        InvoiceService service = InvoiceServiceTestHarness.Build(scope.Context, country).Service;

        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IInvoiceService>(service);
        services.AddSingleton<IWarehouseInvoiceDraftFactory>(new WarehouseInvoiceDraftFactory(service, country));
        services.AddFinanceMessagingTestHarness(ConfigureBus);

        return services.BuildServiceProvider(true);
    }

    /// <summary>Registers all consumers on an in-memory bus that names its exchanges as RabbitMQ does.</summary>
    private static void ConfigureBus(IBusRegistrationConfigurator registration)
    {
        registration.AddConsumers(typeof(ShipmentCompletedConsumer).Assembly);
        registration.UsingInMemory((context, bus) =>
        {
            bus.MessageTopology.SetEntityNameFormatter(
                new MessageNameFormatterEntityNameFormatter(new DefaultMessageNameFormatter("::", "--", ":", "-")));
            bus.ConfigureEndpoints(context);
        });
    }
}
