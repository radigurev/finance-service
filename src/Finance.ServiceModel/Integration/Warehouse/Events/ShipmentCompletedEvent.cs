using MassTransit;

namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>Warehouse's <c>ShipmentDispatchedEvent</c>, which becomes a draft sale invoice (SDD-INT-WH-001 §2.2).</summary>
[MessageUrn("Warehouse.ServiceModel.Events:ShipmentDispatchedEvent")]
[EntityName("Warehouse.ServiceModel.Events:ShipmentDispatchedEvent")]
public sealed record ShipmentCompletedEvent : IWarehouseDocumentEvent
{
    /// <summary>The Warehouse number of the shipment.</summary>
    public required int ShipmentId { get; init; }

    /// <summary>The document number of the shipment.</summary>
    public required string ShipmentNumber { get; init; }

    /// <summary>The moment the shipment was dispatched, in UTC.</summary>
    public required DateTime DispatchedAtUtc { get; init; }

    /// <summary>The Warehouse number of the customer; <c>null</c> in a message of an older Warehouse.</summary>
    public int? CustomerId { get; init; }

    /// <inheritdoc />
    public string? CurrencyCode { get; init; }

    /// <inheritdoc />
    public string? CorrelationId { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<WarehouseDocumentLine> Lines { get; init; }

    int IWarehouseDocumentEvent.DocumentId => ShipmentId;

    string IWarehouseDocumentEvent.DocumentNumber => ShipmentNumber;

    DateTime IWarehouseDocumentEvent.OccurredAtUtc => DispatchedAtUtc;

    int? IWarehouseDocumentEvent.CounterpartyId => CustomerId;
}
