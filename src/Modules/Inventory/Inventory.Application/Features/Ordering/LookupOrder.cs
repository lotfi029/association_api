using BuildingBlocks.Persistence;
using Inventory.Application.Features.Categories;
using Inventory.Contracts.Ordering;
using Inventory.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Ordering;

/// <summary>
/// J (D-7): the display order of the inventory setup lookups. One rule for every lookup:
/// <list type="bullet">
/// <item>every write that sets an order first takes the lookup's advisory key, so two creates can't both take max + 1;</item>
/// <item>no order given → max + 1 within the scope; an order already held in the scope → 409 <c>Lookup.SortOrderTaken</c>;</item>
/// <item>a reorder names each row once with distinct orders ≥ 1, all in one scope, and is applied in the caller's one transaction -
/// the unique constraints are <c>DEFERRABLE INITIALLY DEFERRED</c> (migration <c>JUniqueOrder</c>), so a swap is legal and only the
/// final state is checked at commit (a violation there is mapped to the same code by <c>GlobalExceptionHandler</c>).</item>
/// </list>
/// Inactive rows keep their slot (deactivation is not deletion). Scopes: units and attributes are global, item groups are per
/// parent (roots share one scope), attribute values are per attribute.
/// </summary>
internal static class LookupOrder
{
    public const long UnitsKey = 0x4A4F_0000_0000_0001;
    public const long AttributesKey = 0x4A4F_0000_0000_0002;
    public const long AttributeValuesKey = 0x4A4F_0000_0000_0003;
    public const long WarehouseCategoriesKey = 0x4A4F_0000_0000_0004;

    /// <summary>Item groups share the tree's key: every tree edit already takes it.</summary>
    public const long GroupsKey = CategoryTree.LockKey;

    public static Task LockAsync(DbContext db, long key, CancellationToken ct) => AdvisoryLock.AcquireXactAsync(db, [key], ct);

    public static async Task<int> NextAsync(IQueryable<int> scopeOrders, CancellationToken ct) =>
        (await scopeOrders.MaxAsync(o => (int?)o, ct) ?? 0) + 1;

    /// <summary>Checks a reorder payload's shape: at least one row, each id once, each order once and ≥ 1.</summary>
    public static Result CheckPayload(IReadOnlyList<ReorderItem> items)
    {
        if (items.Count == 0 || items.Count > 1000
            || items.Select(i => i.Id).Distinct().Count() != items.Count
            || items.Select(i => i.SortOrder).Distinct().Count() != items.Count
            || items.Any(i => i.SortOrder < 1 || i.Id == Guid.Empty))
        {
            return LookupErrors.ReorderInvalid;
        }

        return Result.Success();
    }
}

/// <summary>J (D-8): a unit's name is unique after trimming, folding inner whitespace and case - the same rule as the
/// <c>UX_UnitsOfMeasure_NameNormalized</c> index (JUnitNameUnique), which is the backstop.</summary>
internal static class UnitNames
{
    public static string Normalize(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    /// <summary>Whether another unit already holds the name (call under <see cref="LookupOrder.UnitsKey"/>).</summary>
    public static async Task<bool> TakenAsync(Infrastructure.InventoryDbContext db, string name, Guid? exceptId, CancellationToken ct)
    {
        string wanted = Normalize(name);
        List<string> names = await db.UnitsOfMeasure.Where(u => exceptId == null || u.Id != exceptId).Select(u => u.NameAr).ToListAsync(ct);
        return names.Any(n => Normalize(n) == wanted);
    }
}
