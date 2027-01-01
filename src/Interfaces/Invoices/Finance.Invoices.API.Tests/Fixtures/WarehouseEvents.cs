namespace Warehouse.ServiceModel.Events;

/// <summary>Warehouse's message for a dispatched shipment, as Warehouse names and shapes it.</summary>
public sealed record ShipmentDispatchedEvent(
    int ShipmentId,
    string ShipmentNumber,
    int WarehouseId,
    DateTime DispatchedAtUtc,
    int? CustomerId,
    string? CurrencyCode,
    IReadOnlyList<WarehouseEventLine> Lines);

/// <summary>Warehouse's message for a completed goods receipt, as Warehouse names and shapes it.</summary>
public sealed record GoodsReceiptCompletedEvent(
    int GoodsReceiptId,
    string GoodsReceiptNumber,
    int WarehouseId,
    DateTime ReceivedAtUtc,
    int? SupplierId,
    IReadOnlyList<WarehouseEventLine> Lines);

/// <summary>Warehouse's message for a single accepted receipt line, as Warehouse names and shapes it.</summary>
public sealed record GoodsReceiptLineAcceptedEvent(
    int GoodsReceiptId,
    int GoodsReceiptLineId,
    string GoodsReceiptNumber,
    int WarehouseId,
    DateTime AcceptedAtUtc,
    int ProductId,
    decimal Quantity,
    int? SupplierId,
    decimal? UnitPrice,
    string? ProductCode,
    string? ProductName,
    bool ReceiptCompleted);

/// <summary>Warehouse's message for a received customer return, as Warehouse names and shapes it.</summary>
public sealed record CustomerReturnReceivedEvent(
    int CustomerReturnId,
    string CustomerReturnNumber,
    DateTime ReceivedAtUtc,
    int CustomerId,
    string? CurrencyCode,
    int? ShipmentId,
    IReadOnlyList<WarehouseEventLine> Lines);

/// <summary>Warehouse's message for a confirmed supplier return, as Warehouse names and shapes it.</summary>
public sealed record SupplierReturnCompletedEvent(
    int SupplierReturnId,
    string SupplierReturnNumber,
    DateTime ConfirmedAtUtc,
    int SupplierId,
    IReadOnlyList<WarehouseEventLine> Lines);

/// <summary>A line of a Warehouse message, including the warehouse id that Finance does not know.</summary>
public sealed record WarehouseEventLine(
    int ProductId,
    int WarehouseId,
    decimal Quantity,
    decimal? UnitPrice,
    string? ProductCode,
    string? ProductName);
