namespace Finance.Invoices.API.Consumers;

/// <summary>Turns the whole-number ids of Warehouse into the fixed GUIDs Finance stores (SDD-INT-WH-001 §2.3).</summary>
public static class WarehouseIds
{
    private const int CustomerKind = 1;
    private const int SupplierKind = 2;
    private const int DocumentKind = 3;

    /// <summary>Returns the GUID of a Warehouse customer.</summary>
    public static Guid ForCustomer(int id) => Build(CustomerKind, id);

    /// <summary>Returns the GUID of a Warehouse supplier.</summary>
    public static Guid ForSupplier(int id) => Build(SupplierKind, id);

    /// <summary>Returns the GUID of a Warehouse document.</summary>
    public static Guid ForDocument(int id) => Build(DocumentKind, id);

    private static Guid Build(int kind, int id) => Guid.Parse($"{kind:D8}-0000-0000-0000-{id:D12}");
}
