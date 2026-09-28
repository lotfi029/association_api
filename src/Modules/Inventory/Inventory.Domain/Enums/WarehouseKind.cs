namespace Inventory.Domain.Enums;

/// <summary>KS-A1 (S2/S3): the list filter separating the main inventory from the kitchen stores.
/// Every multi-warehouse list and report defaults to <see cref="Main"/>; an explicit warehouse id
/// bypasses it (the caller's scope still applies).</summary>
internal enum WarehouseKind : byte
{
    Main = 1,
    Kitchen = 2,
    All = 3,
}
