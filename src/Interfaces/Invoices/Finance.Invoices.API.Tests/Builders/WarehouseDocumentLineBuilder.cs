using Finance.ServiceModel.Integration.Warehouse.Events;

namespace Finance.Invoices.API.Tests.Builders;

/// <summary>
/// Builds <see cref="WarehouseDocumentLine"/> instances for the Warehouse inbound-consumer tests
/// (SDD-INT-WH-001 §6). Defaults to a usable line (quantity 2, unit price 50, product 10); a test overrides
/// only what it exercises, including omitting the price and the product data.
/// </summary>
public sealed class WarehouseDocumentLineBuilder
{
    private int _productId = 10;
    private decimal _quantity = 2m;
    private decimal? _unitPrice = 50m;
    private string? _productCode = "PROD-010";
    private string? _productName = "Bearing 6205-2RS";

    /// <summary>Starts a new builder with usable defaults.</summary>
    /// <returns>A fresh builder.</returns>
    public static WarehouseDocumentLineBuilder Create() => new();

    /// <summary>Sets the product reference.</summary>
    /// <param name="productId">The product id.</param>
    /// <returns>This builder.</returns>
    public WarehouseDocumentLineBuilder WithProductId(int productId)
    {
        _productId = productId;
        return this;
    }

    /// <summary>Sets the line quantity.</summary>
    /// <param name="quantity">The quantity.</param>
    /// <returns>This builder.</returns>
    public WarehouseDocumentLineBuilder WithQuantity(decimal quantity)
    {
        _quantity = quantity;
        return this;
    }

    /// <summary>Sets the per-unit net price (or <c>null</c> when Warehouse has none).</summary>
    /// <param name="unitPrice">The optional unit price.</param>
    /// <returns>This builder.</returns>
    public WarehouseDocumentLineBuilder WithUnitPrice(decimal? unitPrice)
    {
        _unitPrice = unitPrice;
        return this;
    }

    /// <summary>Sets the product code and name (or <c>null</c> when Warehouse could not look them up).</summary>
    /// <param name="code">The optional product code.</param>
    /// <param name="name">The optional product name.</param>
    /// <returns>This builder.</returns>
    public WarehouseDocumentLineBuilder WithProduct(string? code, string? name)
    {
        _productCode = code;
        _productName = name;
        return this;
    }

    /// <summary>Materializes the configured Warehouse line.</summary>
    /// <returns>The built <see cref="WarehouseDocumentLine"/>.</returns>
    public WarehouseDocumentLine Build() => new()
    {
        ProductId = _productId,
        Quantity = _quantity,
        UnitPrice = _unitPrice,
        ProductCode = _productCode,
        ProductName = _productName
    };
}
