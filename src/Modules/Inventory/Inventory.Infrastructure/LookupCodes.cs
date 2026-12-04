namespace Inventory.Infrastructure;

/// <summary>
/// J (D-6): the server-generated codes of the inventory setup lookups - one Postgres sequence each (migration
/// <c>JAutoCodes</c>), read inside the caller's create transaction through <see cref="DocumentNumbering"/>. A code is never
/// taken from the client and never changes. Formats: <c>WH-0001</c>, <c>UOM-0001</c>, <c>GRP-0001</c>, <c>ATT-0001</c>.
/// </summary>
internal static class LookupCodes
{
    public static Task<string> WarehouseAsync(InventoryDbContext db, CancellationToken ct) =>
        DocumentNumbering.NextAsync(db, "wh_code_seq", "WH", 4, "-", ct);

    public static Task<string> UnitAsync(InventoryDbContext db, CancellationToken ct) =>
        DocumentNumbering.NextAsync(db, "uom_code_seq", "UOM", 4, "-", ct);

    public static Task<string> ItemGroupAsync(InventoryDbContext db, CancellationToken ct) =>
        DocumentNumbering.NextAsync(db, "grp_code_seq", "GRP", 4, "-", ct);

    public static Task<string> ItemAttributeAsync(InventoryDbContext db, CancellationToken ct) =>
        DocumentNumbering.NextAsync(db, "att_code_seq", "ATT", 4, "-", ct);

    /// <summary>D12: warehouse categories, <c>WC-0001</c> (migration PNKProductionWithoutKitchens).</summary>
    public static Task<string> WarehouseCategoryAsync(InventoryDbContext db, CancellationToken ct) =>
        DocumentNumbering.NextAsync(db, "wc_code_seq", "WC", 4, "-", ct);
}
