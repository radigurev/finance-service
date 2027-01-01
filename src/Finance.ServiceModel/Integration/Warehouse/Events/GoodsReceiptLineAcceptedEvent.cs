using MassTransit;

namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>Warehouse's <c>GoodsReceiptLineAcceptedEvent</c>, which becomes a draft purchase invoice for one line (SDD-INT-WH-001 §2.2).</summary>
[MessageUrn("Warehouse.ServiceModel.Events:GoodsReceiptLineAcceptedEvent")]
[EntityName("Warehouse.ServiceModel.Events:GoodsReceiptLineAcceptedEvent")]
public sealed record GoodsReceiptLineAcceptedEvent : IWarehouseDocumentEvent
{
    /// <summary>The Warehouse number of the accepted receipt line.</summary>
    public required int GoodsReceiptLineId { get; init; }

    /// <summary>The document number of the goods receipt.</summary>
    public required string GoodsReceiptNumber { get; init; }

    /// <summary>The moment the line was accepted, in UTC.</summary>
    public required DateTime AcceptedAtUtc { get; init; }

    /// <summary>The Warehouse number of the supplier; <c>null</c> in a message of an older Warehouse.</summary>
    public int? SupplierId { get; init; }

    /// <summary>The Warehouse number of the product.</summary>
    public required int ProductId { get; init; }

    /// <summary>The accepted quantity.</summary>
    public required decimal Quantity { get; init; }

    /// <summary>The unit price of the order line, or <c>null</c> when Warehouse sends none.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>The product code, or <c>null</c> when Warehouse sends none.</summary>
    public string? ProductCode { get; init; }

    /// <summary>The product name, or <c>null</c> when Warehouse sends none.</summary>
    public string? ProductName { get; init; }

    /// <summary>Whether the receipt was already completed when the line was accepted.</summary>
    public bool ReceiptCompleted { get; init; }

    /// <inheritdoc />
    public string? CorrelationId { get; init; }

    int IWarehouseDocumentEvent.DocumentId => GoodsReceiptLineId;

    string IWarehouseDocumentEvent.DocumentNumber => GoodsReceiptNumber;

    DateTime IWarehouseDocumentEvent.OccurredAtUtc => AcceptedAtUtc;

    int? IWarehouseDocumentEvent.CounterpartyId => SupplierId;

    string? IWarehouseDocumentEvent.CurrencyCode => null;

    IReadOnlyList<WarehouseDocumentLine> IWarehouseDocumentEvent.Lines =>
    [
        new WarehouseDocumentLine
        {
            ProductId = ProductId,
            Quantity = Quantity,
            UnitPrice = UnitPrice,
            ProductCode = ProductCode,
            ProductName = ProductName
        }
    ];
}
