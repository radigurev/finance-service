using System.Reflection;
using Finance.EventLog.API.Consumers;
using Finance.Invoices.API.Consumers;
using Finance.Journal.API.Consumers;
using Finance.Payments.API.Consumers;
using MassTransit;
using NUnit.Framework;

namespace Finance.Infrastructure.Stateful.Tests.Messaging;

/// <summary>Checks that every consumer class name, and so every queue name, belongs to one service (SDD-INFRA-006 §2.3).</summary>
[TestFixture]
[Category("SDD-INFRA-006")]
public sealed class ConsumerClassNameTests
{
    private static readonly Assembly[] ConsumingServices =
    [
        typeof(AccountCreatedEventConsumer).Assembly,
        typeof(ShipmentCompletedConsumer).Assembly,
        typeof(PaymentConfirmedEventConsumer).Assembly,
        typeof(PaymentPostedEventConsumer).Assembly
    ];

    private static readonly string[] WarehouseConsumerNames =
    [
        "AuthAuditLoggedEventConsumer",
        "CustomerEventOccurredEventConsumer",
        "FulfillmentEventOccurredEventConsumer",
        "InventoryEventOccurredEventConsumer",
        "ProductionEventOccurredEventConsumer",
        "PurchaseEventOccurredEventConsumer",
        "QualityEventOccurredEventConsumer",
        "GoodsReceiptCompletedConsumer",
        "GoodsReceiptLineAcceptedConsumer",
        "InventoryStockEventsConsumer",
        "MaterialConsumedEventConsumer",
        "ProductionOutputEventConsumer",
        "GoodsReceiptCompletedEventConsumer",
        "ProductionOutputInspectionConsumer"
    ];

    /// <summary>No two Finance services have a consumer class with the same name.</summary>
    [Test]
    public void ConsumerClassNames_AcrossFinanceServices_AreUnique()
    {
        // Arrange & Act
        string[] consumerNames = FinanceConsumerNames();

        // Assert
        Assert.That(consumerNames, Is.Unique);
    }

    /// <summary>No Finance consumer class has the name of a Warehouse consumer class.</summary>
    [Test]
    public void ConsumerClassNames_AcrossFinanceServices_AreNotUsedByWarehouse()
    {
        // Arrange
        string[] consumerNames = FinanceConsumerNames();

        // Act
        IEnumerable<string> sharedNames = consumerNames.Intersect(WarehouseConsumerNames);

        // Assert
        Assert.That(sharedNames, Is.Empty);
    }

    private static string[] FinanceConsumerNames()
    {
        return ConsumingServices
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IConsumer)))
            .Select(type => type.Name)
            .ToArray();
    }
}
