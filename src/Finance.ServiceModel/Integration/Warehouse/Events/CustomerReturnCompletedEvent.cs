using MassTransit;

namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>Warehouse's <c>CustomerReturnReceivedEvent</c>, which becomes a draft credit note (SDD-INT-WH-001 §2.2).</summary>
[MessageUrn("Warehouse.ServiceModel.Events:CustomerReturnReceivedEvent")]
[EntityName("Warehouse.ServiceModel.Events:CustomerReturnReceivedEvent")]
public sealed record CustomerReturnCompletedEvent : IWarehouseDocumentEvent
{
    /// <summary>The Warehouse number of the customer return.</summary>
    public required int CustomerReturnId { get; init; }

    /// <summary>The document number of the customer return.</summary>
    public required string CustomerReturnNumber { get; init; }

    /// <summary>The moment the return was received, in UTC.</summary>
    public required DateTime ReceivedAtUtc { get; init; }

    /// <summary>The Warehouse number of the customer.</summary>
    public required int CustomerId { get; init; }

    /// <inheritdoc />
    public string? CurrencyCode { get; init; }

    /// <summary>The Warehouse number of the shipment of the original order, or <c>null</c> when there is none.</summary>
    public int? ShipmentId { get; init; }

    /// <inheritdoc />
    public string? CorrelationId { get; init; }

    /// <inheritdoc />
    public required IReadOnlyList<WarehouseDocumentLine> Lines { get; init; }

    int IWarehouseDocumentEvent.DocumentId => CustomerReturnId;

    string IWarehouseDocumentEvent.DocumentNumber => CustomerReturnNumber;

    DateTime IWarehouseDocumentEvent.OccurredAtUtc => ReceivedAtUtc;

    int? IWarehouseDocumentEvent.CounterpartyId => CustomerId;
}
