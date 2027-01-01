using MassTransit;

namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>Warehouse's <c>GoodsReceiptCompletedEvent</c>, which becomes a draft purchase invoice (SDD-INT-WH-001 §2.2).</summary>
[MessageUrn("Warehouse.ServiceModel.Events:GoodsReceiptCompletedEvent")]
[EntityName("Warehouse.ServiceModel.Events:GoodsReceiptCompletedEvent")]
public sealed record GoodsReceiptCompletedEvent : IWarehouseDocumentEvent
{
    /// <summary>The Warehouse number of the goods receipt.</summary>
    public required int GoodsReceiptId { get; init; }

    /// <summary>The document number of the goods receipt.</summary>
    public required string GoodsReceiptNumber { get; init; }

    /// <summary>The moment the goods were received, in UTC.</summary>
    public required DateTime ReceivedAtUtc { get; init; }

    /// <summary>The Warehouse number of the supplier; <c>null</c> in a message of an older Warehouse.</summary>
    public int? SupplierId { get; init; }

    /// <inheritdoc />
    public string? CorrelationId { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<WarehouseDocumentLine> Lines { get; init; }

    int IWarehouseDocumentEvent.DocumentId => GoodsReceiptId;

    string IWarehouseDocumentEvent.DocumentNumber => GoodsReceiptNumber;

    DateTime IWarehouseDocumentEvent.OccurredAtUtc => ReceivedAtUtc;

    int? IWarehouseDocumentEvent.CounterpartyId => SupplierId;

    string? IWarehouseDocumentEvent.CurrencyCode => null;
}
