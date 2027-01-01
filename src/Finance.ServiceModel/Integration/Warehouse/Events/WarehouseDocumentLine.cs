namespace Finance.ServiceModel.Integration.Warehouse.Events;

/// <summary>A line of a Warehouse message, with Warehouse's field names (SDD-INT-WH-001 §2.3).</summary>
public sealed record WarehouseDocumentLine
{
    /// <summary>The Warehouse number of the product.</summary>
    public required int ProductId { get; init; }

    /// <summary>The line quantity (must be strictly positive for the line to be usable).</summary>
    public required decimal Quantity { get; init; }

    /// <summary>The per-unit net price, or <c>null</c> when Warehouse has none.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>The product code, or <c>null</c> when Warehouse sends none.</summary>
    public string? ProductCode { get; init; }

    /// <summary>The product name, or <c>null</c> when Warehouse sends none.</summary>
    public string? ProductName { get; init; }
}
