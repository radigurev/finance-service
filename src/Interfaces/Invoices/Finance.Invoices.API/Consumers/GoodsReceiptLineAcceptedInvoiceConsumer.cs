using Finance.Common.Enums;
using Finance.Invoices.API.Interfaces;
using Finance.ServiceModel.Integration.Warehouse.Events;
using Microsoft.Extensions.Logging;

namespace Finance.Invoices.API.Consumers;

/// <summary>Turns a goods receipt line accepted after its receipt was completed into a draft purchase invoice (SDD-INT-WH-001 §2.2).</summary>
public sealed class GoodsReceiptLineAcceptedInvoiceConsumer : WarehouseInvoiceConsumerBase<GoodsReceiptLineAcceptedEvent>
{
    /// <summary>Creates a new <see cref="GoodsReceiptLineAcceptedInvoiceConsumer"/>.</summary>
    /// <param name="factory">The shared map-and-create draft factory.</param>
    /// <param name="logger">The consumer logger.</param>
    public GoodsReceiptLineAcceptedInvoiceConsumer(
        IWarehouseInvoiceDraftFactory factory,
        ILogger<GoodsReceiptLineAcceptedInvoiceConsumer> logger)
        : base(factory, logger)
    {
    }

    /// <inheritdoc />
    protected override InvoiceDocumentType DocumentType => InvoiceDocumentType.PurchaseInvoice;

    /// <inheritdoc />
    protected override string SourceDocumentType => WarehouseSourceDocumentTypes.GoodsReceiptLine;

    /// <inheritdoc />
    protected override bool CreatesDraft(GoodsReceiptLineAcceptedEvent message) => message.ReceiptCompleted;
}
