using Finance.ServiceModel.Integration.Warehouse.Events;

namespace Finance.Invoices.API.Tests.Builders;

/// <summary>
/// Builds the Warehouse inbound event contracts for the consumer/factory tests (SDD-INT-WH-001 §6).
/// Defaults to a valid event (one usable line, a present counterparty, EUR currency); a test overrides only
/// what it exercises. The same field set drives all event shapes via the shared
/// <see cref="IWarehouseDocumentEvent"/> contract.
/// </summary>
public sealed class WarehouseEventBuilder
{
    private static readonly DateTime OccurredAtUtc = new(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc);

    private string _correlationId = "wh-correlation-id";
    private int _documentId = 2007;
    private string _documentNumber = "SH-20261227-0007";
    private int? _counterpartyId = 42;
    private string? _currencyCode = "EUR";
    private int? _shipmentId;
    private IReadOnlyList<WarehouseDocumentLine> _lines =
    [
        WarehouseDocumentLineBuilder.Create().Build()
    ];

    /// <summary>Starts a new builder with valid defaults.</summary>
    /// <returns>A fresh builder.</returns>
    public static WarehouseEventBuilder Create() => new();

    /// <summary>Sets the inbound correlation id.</summary>
    /// <param name="correlationId">The correlation id.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithCorrelationId(string correlationId)
    {
        _correlationId = correlationId;
        return this;
    }

    /// <summary>Sets the Warehouse number of the source document (the dedupe key).</summary>
    /// <param name="documentId">The document id.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithDocumentId(int documentId)
    {
        _documentId = documentId;
        return this;
    }

    /// <summary>Sets the document number shown on the lines.</summary>
    /// <param name="documentNumber">The document number.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithDocumentNumber(string documentNumber)
    {
        _documentNumber = documentNumber;
        return this;
    }

    /// <summary>Sets the customer or supplier (or <c>null</c> as an older Warehouse sends it).</summary>
    /// <param name="counterpartyId">The optional counterparty id.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithCounterpartyId(int? counterpartyId)
    {
        _counterpartyId = counterpartyId;
        return this;
    }

    /// <summary>Sets the currency (shipment and customer-return events only).</summary>
    /// <param name="currencyCode">The optional currency code.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithCurrencyCode(string? currencyCode)
    {
        _currencyCode = currencyCode;
        return this;
    }

    /// <summary>Sets the shipment of the original order (customer-return events only).</summary>
    /// <param name="shipmentId">The optional shipment id.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithShipmentId(int? shipmentId)
    {
        _shipmentId = shipmentId;
        return this;
    }

    /// <summary>Replaces the line collection with the supplied lines.</summary>
    /// <param name="lines">The line items.</param>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithLines(params WarehouseDocumentLine[] lines)
    {
        _lines = lines;
        return this;
    }

    /// <summary>Removes all lines (a zero-line event) for the permanent-failure path.</summary>
    /// <returns>This builder.</returns>
    public WarehouseEventBuilder WithNoLines()
    {
        _lines = [];
        return this;
    }

    /// <summary>Builds a <see cref="GoodsReceiptCompletedEvent"/> (→ draft purchase invoice).</summary>
    /// <returns>The built event.</returns>
    public GoodsReceiptCompletedEvent BuildGoodsReceipt() => new()
    {
        GoodsReceiptId = _documentId,
        GoodsReceiptNumber = _documentNumber,
        ReceivedAtUtc = OccurredAtUtc,
        SupplierId = _counterpartyId,
        CorrelationId = _correlationId,
        Lines = _lines
    };

    /// <summary>Builds a <see cref="GoodsReceiptLineAcceptedEvent"/> from the first line (→ draft purchase invoice).</summary>
    /// <param name="receiptCompleted">Whether the receipt was already completed.</param>
    /// <returns>The built event.</returns>
    public GoodsReceiptLineAcceptedEvent BuildGoodsReceiptLineAccepted(bool receiptCompleted) => new()
    {
        GoodsReceiptLineId = _documentId,
        GoodsReceiptNumber = _documentNumber,
        AcceptedAtUtc = OccurredAtUtc,
        SupplierId = _counterpartyId,
        ProductId = _lines[0].ProductId,
        Quantity = _lines[0].Quantity,
        UnitPrice = _lines[0].UnitPrice,
        ProductCode = _lines[0].ProductCode,
        ProductName = _lines[0].ProductName,
        ReceiptCompleted = receiptCompleted,
        CorrelationId = _correlationId
    };

    /// <summary>Builds a <see cref="ShipmentCompletedEvent"/> (→ draft sale invoice).</summary>
    /// <returns>The built event.</returns>
    public ShipmentCompletedEvent BuildShipment() => new()
    {
        ShipmentId = _documentId,
        ShipmentNumber = _documentNumber,
        DispatchedAtUtc = OccurredAtUtc,
        CustomerId = _counterpartyId,
        CurrencyCode = _currencyCode,
        CorrelationId = _correlationId,
        Lines = _lines
    };

    /// <summary>Builds a <see cref="CustomerReturnCompletedEvent"/> (→ draft credit note).</summary>
    /// <returns>The built event.</returns>
    public CustomerReturnCompletedEvent BuildCustomerReturn() => new()
    {
        CustomerReturnId = _documentId,
        CustomerReturnNumber = _documentNumber,
        ReceivedAtUtc = OccurredAtUtc,
        CustomerId = _counterpartyId ?? 0,
        CurrencyCode = _currencyCode,
        ShipmentId = _shipmentId,
        CorrelationId = _correlationId,
        Lines = _lines
    };

    /// <summary>Builds a <see cref="SupplierReturnShippedEvent"/> (→ draft debit note).</summary>
    /// <returns>The built event.</returns>
    public SupplierReturnShippedEvent BuildSupplierReturn() => new()
    {
        SupplierReturnId = _documentId,
        SupplierReturnNumber = _documentNumber,
        ConfirmedAtUtc = OccurredAtUtc,
        SupplierId = _counterpartyId ?? 0,
        CorrelationId = _correlationId,
        Lines = _lines
    };
}
