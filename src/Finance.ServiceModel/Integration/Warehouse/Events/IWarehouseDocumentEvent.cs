namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>What Finance reads from every Warehouse message that becomes a draft invoice (SDD-INT-WH-001 §2.3).</summary>
public interface IWarehouseDocumentEvent
{
    /// <summary>The Warehouse number of the source document, the key against a second draft.</summary>
    int DocumentId { get; }

    /// <summary>The document number people see in Warehouse.</summary>
    string DocumentNumber { get; }

    /// <summary>The moment the change happened in Warehouse, in UTC.</summary>
    DateTime OccurredAtUtc { get; }

    /// <summary>The Warehouse number of the customer or supplier, or <c>null</c> when it is missing.</summary>
    int? CounterpartyId { get; }

    /// <summary>The currency of the order, or <c>null</c> when Warehouse sends none.</summary>
    string? CurrencyCode { get; }

    /// <summary>The correlation id of the Warehouse request, stamped onto the draft and the log scope.</summary>
    string? CorrelationId { get; }

    /// <summary>The lines the draft is built from.</summary>
    IReadOnlyList<WarehouseDocumentLine> Lines { get; }
}
