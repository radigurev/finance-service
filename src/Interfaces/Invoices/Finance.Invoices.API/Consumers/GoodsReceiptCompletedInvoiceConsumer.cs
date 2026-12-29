using Finance.Common.Enums;
using Finance.Invoices.API.Interfaces;
using Finance.ServiceModel.Integration.Warehouse.Events;
using Microsoft.Extensions.Logging;

namespace Finance.Invoices.API.Consumers;

/// <summary>
/// MassTransit consumer that turns a Warehouse <see cref="GoodsReceiptCompletedEvent"/> into a draft
/// <b>Purchase Invoice</b> (counterparty = supplier) via the SDD-INV-001 create path (SDD-INT-WH-001 §2.2).
/// Wrapped transparently by <c>UseFinanceIdempotency()</c> (SDD-INFRA-006); it never confirms or posts.
/// </summary>
public sealed class GoodsReceiptCompletedInvoiceConsumer : WarehouseInvoiceConsumerBase<GoodsReceiptCompletedEvent>
{
    /// <summary>Creates a new <see cref="GoodsReceiptCompletedInvoiceConsumer"/>.</summary>
    /// <param name="factory">The shared map-and-create draft factory.</param>
    /// <param name="logger">The consumer logger.</param>
    public GoodsReceiptCompletedInvoiceConsumer(
        IWarehouseInvoiceDraftFactory factory,
        ILogger<GoodsReceiptCompletedInvoiceConsumer> logger)
        : base(factory, logger)
    {
    }

    /// <inheritdoc />
    protected override InvoiceDocumentType DocumentType => InvoiceDocumentType.PurchaseInvoice;

    /// <inheritdoc />
    protected override string SourceDocumentType => WarehouseSourceDocumentTypes.GoodsReceipt;
}
