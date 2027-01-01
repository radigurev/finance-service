using MassTransit;

namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>Warehouse's <c>SupplierReturnCompletedEvent</c>, which becomes a draft debit note (SDD-INT-WH-001 §2.2).</summary>
[MessageUrn("Warehouse.ServiceModel.Events:SupplierReturnCompletedEvent")]
[EntityName("Warehouse.ServiceModel.Events:SupplierReturnCompletedEvent")]
public sealed record SupplierReturnShippedEvent : IWarehouseDocumentEvent
{
    /// <summary>The Warehouse number of the supplier return.</summary>
    public required int SupplierReturnId { get; init; }

    /// <summary>The document number of the supplier return.</summary>
    public required string SupplierReturnNumber { get; init; }

    /// <summary>The moment the return was confirmed, in UTC.</summary>
    public required DateTime ConfirmedAtUtc { get; init; }

    /// <summary>The Warehouse number of the supplier.</summary>
    public required int SupplierId { get; init; }

    /// <inheritdoc />
    public string? CorrelationId { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<WarehouseDocumentLine> Lines { get; init; }

    int IWarehouseDocumentEvent.DocumentId => SupplierReturnId;

    string IWarehouseDocumentEvent.DocumentNumber => SupplierReturnNumber;

    DateTime IWarehouseDocumentEvent.OccurredAtUtc => ConfirmedAtUtc;

    int? IWarehouseDocumentEvent.CounterpartyId => SupplierId;

    string? IWarehouseDocumentEvent.CurrencyCode => null;
}
