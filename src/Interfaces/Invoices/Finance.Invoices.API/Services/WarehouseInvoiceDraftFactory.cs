using Finance.Common.Enums;
using Finance.Common.ErrorCodes;
using Finance.Common.Results;
using Finance.Country.Abstractions;
using Finance.Invoices.API.Consumers;
using Finance.Invoices.API.Interfaces;
using Finance.ServiceModel.Integration.Warehouse.Events;
using Finance.ServiceModel.Invoices;

namespace Finance.Invoices.API.Services;

/// <summary>
/// Default <see cref="IWarehouseInvoiceDraftFactory"/> (SDD-INT-WH-001 §2.1-§2.3). Contract-checks the
/// inbound event, dedupes on the source document, maps to an SDD-INV-001 <see cref="CreateInvoiceRequest"/>,
/// and delegates to <see cref="IInvoiceService.CreateDraftAsync"/> — the SAME create path the manual
/// endpoint uses. It never constructs an invoice directly and never confirms/posts. Every line gets the
/// country's standard tax rate via <see cref="ICountryStrategy"/>, because Warehouse has none. Business failures
/// are returned as permanent-failure outcomes; transient infrastructure failures propagate as exceptions.
/// </summary>
public sealed class WarehouseInvoiceDraftFactory : IWarehouseInvoiceDraftFactory
{
    private const int IsoCurrencyLength = 3;
    private const decimal PiecesPerConversion = 10_000m;

    private readonly IInvoiceService _invoices;
    private readonly ICountryStrategy _country;

    /// <summary>Creates a new <see cref="WarehouseInvoiceDraftFactory"/>.</summary>
    /// <param name="invoices">The invoice application service (the shared create path).</param>
    /// <param name="country">The country strategy supplying the tax rate and the base currency (SDD-CTRY-001).</param>
    public WarehouseInvoiceDraftFactory(IInvoiceService invoices, ICountryStrategy country)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        ArgumentNullException.ThrowIfNull(country);

        _invoices = invoices;
        _country = country;
    }

    /// <inheritdoc />
    public async Task<WarehouseDraftOutcome> CreateDraftAsync(
        IWarehouseDocumentEvent @event,
        InvoiceDocumentType documentType,
        string sourceDocumentType,
        Guid? correctsInvoiceId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDocumentType);

        WarehouseDraftOutcome? contractFailure = ValidateContract(@event);
        if (contractFailure is not null)
        {
            return contractFailure;
        }

        InvoiceDto? existing = await _invoices
            .FindBySourceDocumentAsync(
                sourceDocumentType,
                WarehouseIds.ForDocument(@event.DocumentId),
                cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return WarehouseDraftOutcome.AlreadyExists(existing);
        }

        CreateInvoiceRequest request = BuildRequest(@event, documentType, sourceDocumentType, correctsInvoiceId);

        Result<InvoiceDto> created = await _invoices
            .CreateDraftAsync(request, allowEmptyLines: false, cancellationToken)
            .ConfigureAwait(false);

        return created.IsSuccess
            ? WarehouseDraftOutcome.Created(created.Value!)
            : WarehouseDraftOutcome.PermanentFailure(created.ErrorCode!, created.Detail);
    }

    private static WarehouseDraftOutcome? ValidateContract(IWarehouseDocumentEvent @event)
    {
        if (@event.DocumentId <= 0)
        {
            return WarehouseDraftOutcome.PermanentFailure(
                InvoiceErrorCodes.INVOICE_NOT_FOUND, "The Warehouse event carried no valid document id.");
        }

        if (@event.CounterpartyId is not > 0)
        {
            return WarehouseDraftOutcome.PermanentFailure(
                InvoiceErrorCodes.INVOICE_COUNTERPARTY_REQUIRED, "The Warehouse event carried no customer or supplier.");
        }

        if (@event.CurrencyCode is not null && !IsValidCurrency(@event.CurrencyCode))
        {
            return WarehouseDraftOutcome.PermanentFailure(
                InvoiceErrorCodes.INVALID_INVOICE_CURRENCY, "The Warehouse event carried an invalid currency code.");
        }

        if (CountUsableLines(@event.Lines) == 0)
        {
            return WarehouseDraftOutcome.PermanentFailure(
                InvoiceErrorCodes.INVOICE_LINES_REQUIRED, "The Warehouse event carried no usable lines.");
        }

        return null;
    }

    private static bool IsValidCurrency(string? currencyCode)
    {
        return !string.IsNullOrWhiteSpace(currencyCode) && currencyCode.Trim().Length == IsoCurrencyLength;
    }

    private static int CountUsableLines(IReadOnlyList<WarehouseDocumentLine> lines)
    {
        int usable = 0;
        foreach (WarehouseDocumentLine line in lines)
        {
            if (line.Quantity > 0m && (line.UnitPrice ?? 0m) >= 0m)
            {
                usable++;
            }
        }

        return usable;
    }

    private CreateInvoiceRequest BuildRequest(
        IWarehouseDocumentEvent @event,
        InvoiceDocumentType documentType,
        string sourceDocumentType,
        Guid? correctsInvoiceId)
    {
        string currencyCode = @event.CurrencyCode ?? _country.BaseCurrencyCode;
        bool hasFixedRate = _country.FixedExchangeRate(currencyCode) is not null;
        DateTimeOffset documentDay = new(DateTime.SpecifyKind(@event.OccurredAtUtc.Date, DateTimeKind.Utc));

        return new CreateInvoiceRequest
        {
            DocumentType = documentType,
            CounterpartyId = ResolveCounterpartyId(documentType, @event.CounterpartyId!.Value),
            CurrencyCode = hasFixedRate ? _country.BaseCurrencyCode : currencyCode,
            IssueDate = documentDay,
            DueDate = documentDay,
            Lines = MapLines(@event, currencyCode, hasFixedRate),
            CorrectsInvoiceId = correctsInvoiceId,
            SourceDocumentId = WarehouseIds.ForDocument(@event.DocumentId),
            SourceDocumentType = sourceDocumentType,
            CorrelationId = @event.CorrelationId
        };
    }

    private static Guid ResolveCounterpartyId(InvoiceDocumentType documentType, int counterpartyId)
    {
        return documentType is InvoiceDocumentType.SaleInvoice or InvoiceDocumentType.CreditNote
            ? WarehouseIds.ForCustomer(counterpartyId)
            : WarehouseIds.ForSupplier(counterpartyId);
    }

    private IReadOnlyList<InvoiceLineRequest> MapLines(
        IWarehouseDocumentEvent @event,
        string currencyCode,
        bool hasFixedRate)
    {
        List<InvoiceLineRequest> mapped = new(@event.Lines.Count);
        foreach (WarehouseDocumentLine line in @event.Lines)
        {
            decimal unitPrice = line.UnitPrice ?? 0m;
            if (line.Quantity <= 0m || unitPrice < 0m)
            {
                continue;
            }

            mapped.Add(new InvoiceLineRequest
            {
                Description = ResolveDescription(line, @event.DocumentNumber),
                Quantity = line.Quantity,
                UnitPrice = hasFixedRate ? ConvertUnitPrice(unitPrice, currencyCode) : unitPrice,
                TaxRate = _country.StandardTaxRate
            });
        }

        return mapped;
    }

    /// <summary>Converts the price of 10,000 pieces, because the country strategy rounds to cents; this keeps six decimals.</summary>
    private decimal ConvertUnitPrice(decimal unitPrice, string currencyCode) =>
        _country.ConvertToBase(unitPrice * PiecesPerConversion, currencyCode, exchangeRate: 0m) / PiecesPerConversion;

    private static string ResolveDescription(WarehouseDocumentLine line, string documentNumber)
    {
        return string.IsNullOrWhiteSpace(line.ProductCode)
            ? $"Product {line.ProductId}, {documentNumber}"
            : $"{line.ProductCode} {line.ProductName}, {documentNumber}";
    }
}
